using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;

namespace LolisChat.Features.Dialogue
{
    /// <summary>交给她回的一次：他这几句，和收回用的记号。</summary>
    public sealed class TalkTurn
    {
        internal TalkTurn(IReadOnlyList<UserLine> lines, Dictionary<Func<string>, string> once, CancellationToken stop) { Lines = lines; Once = once; Stop = stop; }
        public IReadOnlyList<UserLine> Lines { get; }
        /// <summary>实况里只说一次的那几段：收回重发时还带上一次读到的（读过就没了）。</summary>
        public Dictionary<Func<string>, string> Once { get; }
        public CancellationToken Stop { get; }
        public string Text => UserLine.Join(Lines);
    }

    /// <summary>
    /// 他发来的话，一轮一轮交给她。她正说着别的时又来的，留到下一轮，几条并成一次。
    /// 开着「连发合并」（<see cref="TalkConfig"/>，默认关）时，短时间里连着发的几条也当一次说，她只回一次：
    /// 1. 发来以后先等一会儿（<see cref="TalkConfig.RestSeconds"/>），又来一条就重新等；他在打字就等他发出来，或者停手 <see cref="TalkConfig.TypingSeconds"/>。从头一条起最多等 <see cref="TalkConfig.MostSeconds"/>。
    /// 2. 已经在问模型了又来一条：她想了还不到 <see cref="Redo"/>、也还没动手做事，就收回那次，合在一起重新问。一轮只收回一次，免得他一直发、她一直开不了口。
    /// 等的时候 <see cref="AgentLoop.Held"/> 是开着的：别处看着是「他正在跟她说话」，不会插进来开口。
    /// </summary>
    public sealed class TalkQueue
    {
        /// <summary>毫秒。</summary>
        public const int Redo = 15000;

        private readonly AgentLoop _agent;
        private readonly HistoryStore _history;
        private readonly Func<TalkConfig> _cfg;
        private readonly Action<IReadOnlyList<UserLine>> _heard;
        private readonly Func<TalkTurn, Task> _answer;
        private readonly Action _done;

        /// <summary>钟（毫秒，只往前走，拨系统时间不影响）和等一会儿：测试里换掉。</summary>
        internal Func<long> Clock = () => Environment.TickCount64;
        internal Func<int, Task> Wait = Task.Delay;

        private readonly object _sync = new object();
        private readonly List<UserLine> _queue = new List<UserLine>();   // 还没交给她的
        private long _first, _last, _typed;   // 没交的里头一条、最后一条几时来的；输入框几时变过
        private bool _text;                   // 输入框里有字
        private bool _draining;
        private List<UserLine> _sending;      // 正在回的
        private Msg _before;                  // 交给她那会儿历史里的最后一条
        private CancellationTokenSource _stop;
        private long _asked;
        private bool _acted, _redone;

        /// <param name="heard">开始等了（她可以先有个反应）；收回重发的不再叫。</param>
        /// <param name="answer">回这一次：跑一轮、说出来，出错自己处理。<see cref="TurnTakenBackException"/> 要原样抛出来。</param>
        /// <param name="done">这一次回完了。</param>
        public TalkQueue(AgentLoop agent, HistoryStore history, Func<TalkConfig> cfg, Action<IReadOnlyList<UserLine>> heard, Func<TalkTurn, Task> answer, Action done)
        {
            _agent = agent; _history = history; _cfg = cfg; _heard = heard; _answer = answer; _done = done;
            _agent.ToolStarted += _ => { lock (_sync) if (_sending != null && ReferenceEquals(_agent.Turn?.Lines, _sending)) _acted = true; };
        }

        /// <summary>正在回他的话。</summary>
        public bool Answering { get { lock (_sync) return _sending != null; } }

        /// <summary>收到了、还没进聊天历史的（聊天记录接在后面显示）。</summary>
        public List<UserLine> Waiting
        {
            get
            {
                lock (_sync)
                {
                    var l = new List<UserLine>();
                    if (_sending != null && !Kept()) l.AddRange(_sending);
                    l.AddRange(_queue);
                    return l;
                }
            }
        }

        /// <summary>
        /// 正在回的进历史了没有。他连着说两句一样的，光比字分不清进去的是哪句：只看交出去以后新加的。
        /// 认的是那一条，不是条数：交出去以后历史可能正好裁短。
        /// </summary>
        private bool Kept()
        {
            string text = UserLine.Join(_sending);
            var all = _history.Messages;
            for (int i = all.Count - 1; i >= 0 && !ReferenceEquals(all[i], _before); i--)
                if (all[i].Role == "user" && all[i].Content?.EndsWith(text, StringComparison.Ordinal) == true) return true;
            return false;
        }

        /// <summary>输入框里的字变了（只看有没有字）。</summary>
        public void Typed(bool hasText)
        {
            lock (_sync) { _text = hasText; _typed = Clock(); }
        }

        /// <summary>他发来一条。不等她回。</summary>
        public void Add(UserLine line)
        {
            bool merge = _cfg() is { Enabled: true, WhileThinking: true };
            lock (_sync)
            {
                long now = Clock();
                if (_queue.Count == 0) _first = now;
                _last = now;
                _queue.Add(line);
                if (_draining)
                {
                    if (merge && _stop != null && !_acted && !_redone && now - _asked <= Redo)
                    {
                        _redone = true;
                        _ = _stop.CancelAsync();   // 记号当场就立起来了，善后的不在这把锁里跑
                    }
                    return;
                }
                _draining = true;
            }
            Task.Run(Drain);
        }

        /// <summary>还要等多少毫秒他才算说完；0 = 可以交给她了。</summary>
        private int Left()
        {
            var c = _cfg();   // 等到一半关掉了：不再等
            if (!c.Enabled) return 0;
            static long Ms(double seconds) => (long)(seconds * 1000);
            lock (_sync)
            {
                long until = _last + Ms(c.RestSeconds);
                if (_text) until = Math.Max(until, _typed + Ms(c.TypingSeconds));
                return (int)Math.Max(0, Math.Min(until, _first + Ms(c.MostSeconds)) - Clock());
            }
        }

        private async Task Drain()
        {
            Dictionary<Func<string>, string> once = null;   // 不是空的：这一次是收回来重发的
            while (true)
            {
                if (once == null) await _agent.IdleAsync().ConfigureAwait(false);   // 她正说着别的（上一句、自己开的口）：等它结束
                List<UserLine> lines;
                lock (_sync)
                {
                    if (_queue.Count == 0) { _draining = false; return; }
                    _agent.Held = true;
                    lines = new List<UserLine>(_queue);
                }
                if (once == null) { once = new Dictionary<Func<string>, string>(); Try(() => _heard(lines)); }
                while (Left() is > 0 and var ms) await Wait(Math.Min(ms, 200)).ConfigureAwait(false);   // 他可能把打了一半的删了：隔一会儿看一眼
                TalkTurn turn;
                lock (_sync)
                {
                    _sending = lines = new List<UserLine>(_queue);
                    _queue.Clear();
                    _before = _history.Messages.LastOrDefault();
                    _asked = Clock();
                    _acted = false;
                    _stop = new CancellationTokenSource();
                    turn = new TalkTurn(lines, once, _stop.Token);
                }
                bool back = false;
                try { await _answer(turn).ConfigureAwait(false); }
                catch (TurnTakenBackException) { back = true; }
                catch (Exception ex) { Log.Write("回他这句时出错：" + ex.GetType().Name); }
                lock (_sync)
                {
                    _stop = null;
                    _sending = null;
                    if (back) { _queue.InsertRange(0, lines); Log.Write($"他又补了一条：正在想的那次收回，{_queue.Count} 条合起来重新想"); continue; }
                    _redone = false;
                }
                once = null;
                _agent.Held = false;
                Try(_done);
            }
        }

        private static void Try(Action a)
        {
            try { a?.Invoke(); } catch (Exception ex) { Log.Write("他发来的话：旁边的事没做成 " + ex.GetType().Name); }
        }
    }
}
