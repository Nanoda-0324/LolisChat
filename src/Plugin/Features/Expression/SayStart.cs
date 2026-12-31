#nullable enable
using System;
using System.Windows.Threading;
using LolisChat.Core;
using VPet_Simulator.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 看着说话的起手别被顶掉。气泡是跟着起手播完才出的，起手没播完，这句就一直不冒出来，看着像她不理人。
    /// VPet 自己会顶掉它的有两种，都不是有别的事：
    /// 1. 起手刚换上时，她原来那段闲着的动画正好也播完，后台照旧接着播它的下一段 → 再起手一次，播完自己把气泡补上
    ///    （不重新 Main.Say，读出声的 mod 会念两遍）；
    /// 2. 上一句的气泡字打完一秒多以后让她收嘴，见到说话的动画就收，不管是不是下一句的 → 下一句起手时不让它收（<see cref="MayClose"/>）；
    ///    收嘴和起手正好挤在同一下、没拦住的，也再起手一次。
    /// 正要开口就被叫去干活的（自己到点、他派的、会派活的 mod），嘴让给干活，话照样冒气泡。
    /// 他摸她、拎她、别人说话把起手打断的，照旧让路。只看最近的一句；姿势自己有一套（<see cref="PoseTalk"/>）。
    /// </summary>
    internal sealed class SayStart
    {
        /// <summary>起手换上以后这么久以内被顶掉，才算是撞上了。电脑忙的时候，那一下会晚来（量到过 317 毫秒）。</summary>
        internal const int EchoMs = 450;
        /// <summary>等它那一下换完再起手，不然两边还会再撞。</summary>
        internal const int SettleMs = 80;
        private const int Tries = 2;

        private static readonly object Sync = new object();
        private static SayStart? _now;
        /// <summary>
        /// 这条线程上刚交给 VPet 的那句。VPet 在同一条线程上先叫一遍 SayProcess、再换起手，所以紧跟着换上的起手就是这句的；
        /// 别人的话也会起手（读出声的 mod 把这句拖着的时候尤其容易碰上），不能见了起手就当是自己的。
        /// </summary>
        [ThreadStatic] private static SayInfo? _handing;

        private readonly LolisChatPlugin _host;
        private readonly LolisSay _say;
        private readonly string _graph;
        private long _started;   // 起手几时换上的；0 = 还没轮到
        private long _shut;      // 起手之前，上一句几时收的嘴
        private int _ticket, _tries;
        private bool _yield;     // 起手以后别人开过气泡：再出岔子也不补
        private bool _working;   // 最近一次是被干活的动画顶掉的：不再起手，只把气泡补上

        private SayStart(LolisChatPlugin host, LolisSay say, string graph) { _host = host; _say = say; _graph = graph; }

        /// <summary>开始听 VPet 几时轮到哪一句（模块启动时，界面线程）。</summary>
        public static void Listen(LolisChatPlugin host) => host.MW.Main.SayProcess.Add(Handing);

        /// <summary>模块关了：不听了，正看着的那句也放手。</summary>
        public static void StopListening(LolisChatPlugin host)
        {
            lock (Sync) _now?.End();
            host.MW.Main.SayProcess.Remove(Handing);
        }

        private static void Handing(SayInfo say) => _handing = say;

        /// <summary>这句要带着起手说了（交给 VPet 之前调）。</summary>
        public static void Watch(LolisChatPlugin host, LolisSay say, string graph)
        {
            if (!BubbleHoldModule.On) return;   // 认不出气泡开没开，就不插手，免得补成两个
            var it = new SayStart(host, say, graph);
            lock (Sync) { _now?.End(); _now = it; }
            host.Pet.GraphShown += it.OnGraph;
        }

        /// <summary>这句有结果了（气泡要开了、等太久当没说成了）：不用再看，也别再补。</summary>
        public static void Done(string text)
        {
            lock (Sync) if (_now != null && ReferenceEquals(_now._say.Text, text)) _now.End();
        }

        /// <summary>
        /// 别的一句开了气泡（别的 mod、VPet 自己）：正等着补起手的那句让给它，补了会把它盖掉。
        /// 起手了、还没出岔子的照 VPet 原来的次序来，只是记着：之后再出岔子也不补了。
        /// </summary>
        public static void Other(string? text)
        {
            lock (Sync)
            {
                if (_now is not { _started: > 0 } it || ReferenceEquals(it._say.Text, text)) return;
                if (it._ticket > 0) it.End(); else it._yield = true;
            }
        }

        // Harmony 前缀（<see cref="VPetPatches.SayMouth"/>）：气泡到点要她收嘴了。返回 false = 不收，下一句正起手呢
        internal static bool MayClose() { lock (Sync) return _now is not { _started: > 0 }; }

        /// <summary>她闲着时自己接着播的那几种；别的都是真有事。</summary>
        internal static bool Idle(GraphInfo.GraphType type) =>
            type is GraphInfo.GraphType.Default or GraphInfo.GraphType.Idel or GraphInfo.GraphType.StateONE or GraphInfo.GraphType.StateTWO;

        /// <summary>VPet 换动画了（在换动画的那条线程上）。</summary>
        private void OnGraph(GraphInfo graph)
        {
            int ticket;
            lock (Sync)
            {
                if (_now != this) return;
                long now = Environment.TickCount64;
                bool work = graph.Type == GraphInfo.GraphType.Work;
                bool shut = graph.Type == GraphInfo.GraphType.Say && graph.Animat == GraphInfo.AnimatType.C_End;
                if (graph.Type == GraphInfo.GraphType.Say && graph.Animat == GraphInfo.AnimatType.A_Start
                    && ReferenceEquals(_handing, _say) && string.Equals(graph.Name, _graph, StringComparison.OrdinalIgnoreCase))
                {
                    _handing = null;
                    _started = now;
                    // 上一句收嘴（另一条线程，MayClose 问的时候这句还没起手）和起手挤在一起：谁压住了谁说不准，按被顶掉算
                    bool crowded = _shut > 0 && now - _shut < SettleMs;
                    _shut = 0;
                    if (!crowded) return;
                }
                else if (_started == 0) { if (shut) _shut = now; return; }
                else if (_yield || !work && (!(Idle(graph.Type) || shut) || now - _started >= EchoMs)) { End(); return; }
                if (!work && _tries++ >= Tries) { End(); return; }
                _working = work;
                ticket = ++_ticket;
            }
            _host.MW.Dispatcher.BeginInvoke(new Action(() =>
            {
                var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(SettleMs) };
                wait.Tick += (_, __) =>
                {
                    wait.Stop();
                    bool work;
                    lock (Sync) { if (_now != this || ticket != _ticket) return; work = _working; }
                    if (work) Plain(); else Again();
                };
                wait.Start();
            }));
        }

        /// <summary>她已经在干活了：只冒气泡，不张嘴，手里的活不停。界面线程。</summary>
        private void Plain()
        {
            Log.Write("说话：正要开口就去干活了，只冒气泡");
            _host.MW.Main.MsgBar?.Show(_host.MW.Core.Save?.Name ?? "", _say.Text, null, _say.MsgContent);
        }

        private void Again()
        {
            var main = _host.MW.Main;
            Log.Write("说话：起手和她原来那段动画撞上了，再起手一次");
            _handing = _say;
            main.Display(_graph, GraphInfo.AnimatType.A_Start, (Action)(() =>
            {
                // 排队等界面线程的工夫里，他可能摸了她、把她拎起来，她可能去干活了、换了一句说：轮到时再认一次，不是这句的事了就什么都不做
                main.Dispatcher.Invoke(() =>
                {
                    lock (Sync) if (_now != this) return;
                    main.MsgBar?.Show(_host.MW.Core.Save?.Name ?? "", _say.Text, _graph, _say.MsgContent);
                    main.DisplayBLoopingForce(_graph);   // 和开气泡在同一下里做完：分开的话，中间他摸了她、把气泡关了，会被抢回来接着张嘴
                });
            }));
        }

        private void End()
        {
            if (_now == this) _now = null;
            _host.Pet.GraphShown -= OnGraph;
        }
    }
}
