#nullable enable
using System;
using System.Windows.Threading;
using LolisChat.Core;
using VPet_Simulator.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 看着动作的开头别被顶掉。动作刚换上时，她原来那段闲着的动画正好也播完，VPet 后台照旧接着播它的下一段，
    /// 动作就没了，看着像她没做 → 再播一次，最多两次。说话的起手是同一个毛病，那边还管着气泡，见 <see cref="SayStart"/>。
    /// 他摸她、拎她、她去干活、开口说话把动作打断的，照旧让路。只看最近的一个。
    /// </summary>
    internal sealed class ActStart
    {
        private const int Tries = 2;
        private static readonly object Sync = new object();
        private static ActStart? _now;

        private readonly LolisChatPlugin _host;
        private readonly string _graph;
        /// <summary>起手前她在播的那段：它接着来的也是顶掉，不是有别的事（干着活、走着路、跟着音乐跳着时）。</summary>
        private readonly string? _was;
        private readonly Action<Func<Action, Action>> _play;
        private long _started;   // 几时换上的；0 = 还没轮到
        private int _tries;

        private ActStart(LolisChatPlugin host, string graph, Action<Func<Action, Action>> play) { _host = host; _graph = graph; _play = play; _was = host.MW.Main.DisplayType?.Name; }

        /// <summary>播一段动作，看着它的开头。UI 线程。</summary>
        /// <param name="graph">动画名。</param>
        /// <param name="play">怎么播。交给 VPet 的「播完做什么」用传进来的函数包一下，好知道是自己播完的，不是被顶掉。</param>
        public static void Play(LolisChatPlugin host, string graph, Action<Func<Action, Action>> play)
        {
            var it = new ActStart(host, graph, play);
            lock (Sync) { _now?.End(); _now = it; }
            host.Pet.GraphShown += it.OnGraph;
            play(it.Over);
        }

        /// <summary>不用看了：要说话了、这一轮断了。</summary>
        public static void Cancel() { lock (Sync) _now?.End(); }

        private bool Echo(GraphInfo? now) => now == null || SayStart.Idle(now.Type) || string.Equals(now.Name, _was, StringComparison.OrdinalIgnoreCase);

        private Action Over(Action then) => () =>
        {
            lock (Sync) End();
            then();
        };

        /// <summary>VPet 换动画了（在换动画的那条线程上）。</summary>
        private void OnGraph(GraphInfo graph)
        {
            lock (Sync)
            {
                if (_now != this) return;
                long now = Environment.TickCount64;
                if (string.Equals(graph.Name, _graph, StringComparison.OrdinalIgnoreCase)) { if (_started == 0) _started = now; return; }
                if (_started == 0) return;
                if (!Echo(graph) || now - _started >= SayStart.EchoMs || _tries++ >= Tries) { End(); return; }
                _started = 0;
            }
            _host.MW.Dispatcher.BeginInvoke(new Action(() =>
            {
                var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(SayStart.SettleMs) };   // 等它那一下换完，不然两边还会再撞
                wait.Tick += (_, __) =>
                {
                    wait.Stop();
                    lock (Sync)
                    {
                        if (_now != this) return;
                        if (!Echo(_host.MW.Main.DisplayType)) { End(); return; }
                    }
                    Log.Write($"动作：「{_graph}」刚起手就被她原来那段动画顶掉了，再播一次");
                    _play(Over);
                };
                wait.Start();
            }));
        }

        private void End()
        {
            if (_now == this) _now = null;
            _host.Pet.GraphShown -= OnGraph;
        }
    }
}
