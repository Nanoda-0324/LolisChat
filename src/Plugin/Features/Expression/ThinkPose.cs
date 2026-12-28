using System;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Companion;
using VPet_Simulator.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 等回复时的「思考」动作：他发了话、她在想怎么回，就播 VPet 自带的 think 动画（起手 → 循环）；
    /// 回复到了先播 think 的收尾，再接说话动作（和 VPet 自己 TalkBox.DisplayThinkToSayRnd 一样的路子）。
    /// 只在她闲着时才思考（闲站、发呆、闲时小动作都算；干活、睡觉、被摸着时不打断）；形象里没有 think 动画就什么都不做。
    /// 她坐着、动作包里又有坐着聊天的姿势时，坐着等（<see cref="PoseTalk"/>）；正听他打字的，直接接上思考。
    /// 想到一半去查东西、记东西，就换成翻书、写笔记演一段，演完接着想（<see cref="Aside"/>）。
    /// 他的话意思明摆着（打招呼、夸她、说累了），就先当场做个反应再去想（<see cref="HeardCues"/>）；干着活的停下手反应一下，接着干。
    /// 点子来自创意工坊「SmartLolis」。只在 UI 线程调（Begin / End / Aside 自己切过去）。
    /// </summary>
    internal sealed class ThinkPose
    {
        private const string Graph = "think";
        private readonly LolisChatPlugin _host;
        private volatile bool _on;
        /// <summary>第几次思考；这一次插过的那段动画（一次只插一段）。</summary>
        private int _turn;
        private string _aside;
        /// <summary>插的那段是听见他的话当场的反应；它演着的时候又要翻书、写笔记，记在 _wish，演完接上。</summary>
        private bool _reacting;
        private string _wish;
        private static readonly Random Rnd = new Random();

        public ThinkPose(LolisChatPlugin host) { _host = host; }

        /// <summary>开始思考（任意线程）：设置关着、她不闲着、没有 think 动画就不做。</summary>
        /// <param name="heard">他说的话。</param>
        public void Begin(string heard = null)
        {
            if (!_host.Settings.Bubble.Value.ThinkPose) return;
            try { _host.MW.Dispatcher.BeginInvoke(new Action(() => Start(++_asked, up: false, heard))); }
            catch { }
        }

        /// <summary>第几次叫她想；收起来、答完了也加一：等她站起来的工夫里已经答完了，就不想了。UI 线程。</summary>
        private int _asked;

        /// <param name="up">她刚从蹲着的样子站起来，直接接上。</param>
        private void Start(int asked, bool up, string heard)
        {
            try
            {
                var main = _host.MW.Main;
                if (_host.Speech.Opening) return;   // 上一句正起手、气泡还没出来：换了动画那句就没了
                if (_host.Pose?.Wait() == true) return;
                if (_host.Pose?.Rise(done => { if (asked == _asked) Start(asked, done, heard); else if (done) main.DisplayToNomal(); }) == true) return;   // 正在站起来：站好了再想
                bool posing = _host.Pose?.Release() == true || up;
                // 闲站、发呆、闲时小动作、她自己起意做的动作才思考；干活、睡觉、被摸时不打断
                if (!posing && !PetSpeech.Interruptible(_host.MW) && !_host.Speech.OwnAct) { React(heard, tag => _host.Speech.TryAct(tag, duringWork: true, reply: true)); return; }
                var mode = _host.MW.Core.Save.Mode;
                var loop = _host.MW.Core.Graph.FindGraphs(Graph, GraphInfo.AnimatType.B_Loop, mode);
                var start = _host.MW.Core.Graph.FindGraphs(Graph, GraphInfo.AnimatType.A_Start, mode);
                if (loop == null || loop.Count == 0 || start == null || start.Count == 0) { if (posing) main.DisplayToNomal(); return; }
                _on = true;
                _aside = _wish = null;
                _reacting = false;
                int turn = ++_turn;
                if (_reacting = React(heard, tag => (_aside = Insert(tag, turn)) != null)) return;   // 做完再去想
                ActStart.Play(_host, Graph, over => main.Display(Graph, GraphInfo.AnimatType.A_Start, over(Loop)));
            }
            catch (Exception ex) { Log.Write("思考动作：没播成 " + ex.Message); }
        }

        /// <summary>听见他的话，当场先有个反应。play：播这个动作，返回播上了没有。</summary>
        private bool React(string heard, Func<string, bool> play)
        {
            if (!_host.Settings.Body.Value.Answer) return false;
            var (what, acts) = HeardCues.Of(heard, new ActRules(_host.Settings.Body.Value.Rules));
            if (acts.FirstOrDefault(t => _host.Speech.Fresh(t) && play(t)) is not string did) return false;
            Log.Write($"听见他说话（{what}）：当场做了「{did}」");
            return true;
        }

        /// <summary>在思考里插一段动作，演完从头接着想。返回播的是哪个动画，没播成是 null。</summary>
        private string Insert(string tag, int turn) => _host.Speech.ActAside(tag, () => _host.MW.Dispatcher.BeginInvoke(new Action(() => Resume(turn))));

        /// <summary>接着想一轮。播到最后一格时正好换成别的了，VPet 照样会来叫：不是还在想就不接。</summary>
        private void Loop()
        {
            if (Thinking) _host.MW.Main.Display(Graph, GraphInfo.AnimatType.B_Loop, Loop);
        }

        /// <summary>
        /// 想到一半做个动作（查东西时翻书、记东西时写笔记），演完从头接着想；一次思考只插一段。任意线程。
        /// 她没在站着思考（坐着等、干着活、主动开口的那几轮）、这个动作做不出来就不插。回复先到了由 <see cref="EndThen"/> 收掉。
        /// </summary>
        public void Aside(string tag)
        {
            _host.MW.Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    if (_on && _reacting) { _wish = tag; return; }   // 还在反应他那句话：做完接上
                    if (!Thinking || _aside != null) return;
                    _aside = Insert(tag, _turn);
                    if (_aside != null) Log.Write($"想到一半做了「{tag}」");
                }
                catch (Exception ex) { Log.Write("思考动作：想到一半没插成 " + ex.Message); }
            }));
        }

        /// <summary>插的那段演完了：还没等到回复就接着想。</summary>
        private void Resume(int turn)
        {
            if (!_on || turn != _turn || !Showing(_aside)) return;
            if (_reacting)
            {
                _reacting = false;
                _aside = _wish == null ? null : Insert(_wish, turn);
                if (_aside != null) { Log.Write($"想到一半做了「{_wish}」"); return; }
            }
            try { _host.MW.Main.Display(Graph, GraphInfo.AnimatType.A_Start, Loop); }
            catch (Exception ex) { Log.Write("思考动作：没接上 " + ex.Message); }
        }

        /// <summary>这会儿播的还是「想」那段（没被摸头、拎起来换掉）。</summary>
        private bool Thinking => _on && Showing(Graph);

        private bool Showing(string graph) => graph != null && string.Equals(_host.MW.Main.DisplayType?.Name, graph, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// 收起思考再做 next（UI 线程）：还在思考就先播收尾，播完做 next；已经不在思考了（被摸了、开始干活了）直接做 next。
        /// 收尾播到一半被别的动画顶掉（他摸了她），VPet 不会再来报播完了：也马上做 next，不然这句话就没了。
        /// 思考的循环正好在另一条线程上接下一轮，两边一起换动画，VPet 可能把刚换上的收尾停掉、谁也不通知：过 <see cref="EndMs"/> 还没回音就不等了。
        /// 返回 true = 刚才在思考（next 里说话要强制播动作：她本来就闲着，只是还没回到站姿）。
        /// </summary>
        private const int EndMs = 1200;   // VPet 自带的收尾是四分之一秒

        public bool EndThen(Action<bool> next)
        {
            bool was = _on;
            _on = false;
            _asked++;
            ActStart.Cancel();
            var main = _host.MW.Main;
            if (was && Showing(_aside)) { next(true); return true; }   // 正翻着书：不等它演完，直接换成说话
            if (!was || !Showing(Graph)) { next(false); return false; }
            try
            {
                var end = _host.MW.Core.Graph.FindGraphs(Graph, GraphInfo.AnimatType.C_End, _host.MW.Core.Save.Mode);
                if (end != null && end.Count > 0)
                {
                    int done = 0;
                    void Go(bool force)
                    {
                        if (System.Threading.Interlocked.Exchange(ref done, 1) != 0) return;
                        _host.Pet.GraphShown -= Cut;
                        next(force);
                    }
                    void Cut(GraphInfo now)   // 任意线程
                    {
                        bool mine = string.Equals(now.Name, Graph, StringComparison.OrdinalIgnoreCase);
                        if (!mine || now.Animat != GraphInfo.AnimatType.C_End) _host.MW.Dispatcher.BeginInvoke(new Action(() => Go(mine)));   // 思考自己的循环正好接上来，也是顶掉了：她还闲着
                    }
                    _host.Pet.GraphShown += Cut;
                    main.Display(end[Rnd.Next(end.Count)], () => _host.MW.Dispatcher.Invoke(() => Go(true)));
                    var late = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(EndMs) };
                    late.Tick += (_, __) =>
                    {
                        late.Stop();
                        if (System.Threading.Volatile.Read(ref done) != 0) return;
                        Log.Write("思考动作：收尾没了回音，接着说");
                        Go(Showing(Graph));
                    };
                    late.Start();
                    return true;
                }
                main.DisplayToNomal();
            }
            catch (Exception ex) { Log.Write("思考动作：收尾出错 " + ex.Message); }
            next(true);
            return true;
        }

        /// <summary>这一轮没出声就结束了（失败、只用了工具）：还在思考就收回站姿（任意线程）。</summary>
        public void End()
        {
            // 在不在思考，到了 UI 线程再看：一开口就断线的，Begin 那一下可能还排着没轮到
            try
            {
                _host.MW.Dispatcher.BeginInvoke(new Action(() =>
                {
                    _asked++;
                    _host.Pose?.StopWaiting();
                    if (_on) EndThen(thinking => { if (thinking) try { _host.MW.Main.DisplayToNomal(); } catch { } });
                }));
            }
            catch { }
        }
    }
}
