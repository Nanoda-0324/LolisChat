using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;
using LolisChat.Kernel.Time;
using VPet_Simulator.Windows.Interface;

namespace LolisChat.Plugin
{
    /// <summary>做动作的那一半：她腾不腾得出来、最近做没做过、一段动画怎么播。说话的那一半在 PetSpeech.cs。</summary>
    internal sealed partial class PetSpeech
    {
        /// <summary>最近做过的三个动作（防重复用，也免得两个动作来回换着做）。只在 UI 线程用。</summary>
        private readonly Queue<(string tag, DateTime at)> _recentActions = new Queue<(string tag, DateTime at)>();
        private DateTime _lastActionAt = DateTime.MinValue;

        /// <summary>上一次做动作是什么时候（说话带的、身体语言自己做的都算）。</summary>
        public DateTime LastActionAt => _lastActionAt;

        private bool DidRecently(string tag)
        {
            foreach (var (t, at) in _recentActions) if (MoodActions.Repeats(tag, t, at, _host.Now)) return true;
            return false;
        }

        /// <summary>这个动作她这会儿做得出来，最近也没做过。UI 线程。</summary>
        public bool Fresh(string tag) => CanAct(tag) && !DidRecently(tag);

        /// <summary>她自己起意做的上一个动作（闲着、有事时、被摸了）的动画名。</summary>
        private string _own;

        /// <summary>正做着自己起意的动作：不是说话带的，要开口就可以收掉。UI 线程。</summary>
        internal bool OwnAct => _own != null && MW.Main.State == VPet_Simulator.Core.Main.WorkingState.Nomal && Showing(_own);

        /// <summary>干着活，正停下手做着自己起意的动作（伸懒腰、听见他说话招个手）：要说话做别的，换掉它就行。UI 线程。</summary>
        private bool OwnBreak => _own != null && MW.Main.State == VPet_Simulator.Core.Main.WorkingState.Work && Showing(_own);

        private void Remember(string tag)
        {
            _lastActionAt = _host.Now;
            _recentActions.Enqueue((tag, _lastActionAt));
            while (_recentActions.Count > 3) _recentActions.Dequeue();
        }

        /// <summary>
        /// 播一个动作：她闲着、走着路、跟着音乐跳着（或者刚收起思考）就播；干着活就停下手做，做完接着干（和歇一下伸懒腰一样，计时不断）；
        /// 睡觉、被摸、旅行时冒个小表情代替。UI 线程。
        /// </summary>
        /// <param name="after">动作做完时问一声还有没有后面的，见 <see cref="PlayAction"/>。</param>
        /// <param name="bed">做完就躺下，见 <see cref="PlayAction"/>。</param>
        private void Act(string graph, string mood, bool force, Func<bool> after = null, bool bed = false)
        {
            if (!force && !Interruptible(MW) && !AtWork(MW) && !OwnBreak)
            {
                Log.Write($"动作：「{mood}」没做，她腾不出来（{MW.Main.State}，{MW.Main.DisplayType?.Name}），冒个小表情代替");
                try { _host.BusyEmote?.Invoke(mood); } catch { }
                return;
            }
            _own = null;
            if (!PlayAction(graph, after: after, bed: bed)) { if (force) MW.Main.DisplayToNomal(); return; }
            Remember(mood);
            Log.Write($"动作：做了「{mood}」" + (MW.Main.State == VPet_Simulator.Core.Main.WorkingState.Work ? "（停下手里的活）" : ""));
        }

        /// <summary>剩这么多字还没打完，才值得动作做完再张嘴说一段：太短的话嘴刚张开就要闭上。</summary>
        private const int WorthTalking = 10;

        /// <summary>
        /// 动作做完了，话还没说完（字还在往外打、还在出声）：接着张嘴说，别干站着。说完由 VPet 收嘴。返回接上没有。任意线程。
        /// 等 UI 线程的工夫已经被摸了、换成别的动画了：也答接上了，不能再去动它（正起手的那段被顶掉就没了）。
        /// </summary>
        /// <param name="was">刚做完的那个动作的动画。</param>
        private bool KeepTalking(string was, string text, string graph)
        {
            if (graph == null) return false;
            return MW.Dispatcher.Invoke(() =>
            {
                var main = MW.Main;
                if (!Showing(was)) return true;
                // VPet 只在字打完（出完声）那一刻收一次嘴：它还没打完才能张，不然没人来收
                if (main.State != VPet_Simulator.Core.Main.WorkingState.Nomal || main.MsgBar is not VPet_Simulator.Core.MessageBar { IsVisible: true } bar || !bar.ShowTimer.Enabled) return false;
                int typed = bar.TText.Text.Length;
                if (!text.StartsWith(bar.TText.Text, StringComparison.Ordinal) || text.Length - typed < WorthTalking && !main.PlayingVoice) return false;
                main.Display(graph, VPet_Simulator.Core.GraphInfo.AnimatType.A_Start, (Action)(() => { if (Showing(graph)) main.DisplayBLoopingForce(graph); }));
                return true;
            });
        }

        /// <summary>正播着这段动画。</summary>
        internal bool Showing(string graph) => string.Equals(MW.Main.DisplayType?.Name, graph, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// 不说话、自己做个动作（身体语言用）：形象里有、设置开着、她能打断、最近没做过才做。返回做了没有。UI 线程。
        /// duringWork：干活时也做（歇一下），播完 VPet 自己接着播干活的动画。again：最近做过也做（调试用）。
        /// </summary>
        /// <param name="reply">是在应他的话：跟着音乐跳着也停下来做。</param>
        public bool TryAct(string tag, bool duringWork = false, bool again = false, bool reply = false)
        {
            if (!again && DidRecently(tag) || !(AtEase || reply && Dancing(MW)) || !duringWork && AtWork(MW) || !Play(tag, alone: true)) return false;
            _own = ActionGraph(tag);
            return true;
        }

        /// <summary>
        /// 她手上空着：站着、发呆、做闲时小动作，或者干着活（插一下不影响）；正说话、正要开口、走着路、保持着姿势都不算。
        /// 跟着音乐跳着也不算：那是 VPet 在带她跳，她自己起意的不去打断。UI 线程。
        /// </summary>
        public bool AtEase => !Dancing(MW) && (AtWork(MW) || Interruptible(MW)) && MW.Main.DisplayType?.Type is not (VPet_Simulator.Core.GraphInfo.GraphType.Say or VPet_Simulator.Core.GraphInfo.GraphType.Move);

        /// <summary>她正想着怎么回：换成这个动作演一遍，演完做 then（在动画的线程上来；中途被顶掉就不来）。返回播的是哪个动画，没播是 null。UI 线程。</summary>
        public string ActAside(string tag, Action then)
        {
            if (!Fresh(tag) || ActionGraph(tag) is not string graph || !Perform(graph, then, chain: true)) return null;
            Remember(tag);
            return graph;
        }

        /// <summary>
        /// 马上做一个动作（调试命令「动作」用）：刚做过也照做，上一个动作没播完就换掉它；干活时也行，做完接着干。
        /// 睡觉、被摸、被拎、走路、旅行时不做。返回做了没有。UI 线程。
        /// </summary>
        public bool ActNow(string tag)
        {
            if (FoodShow.On(MW.Main)) return false;
            bool acting = MW.Main.State is VPet_Simulator.Core.Main.WorkingState.Nomal or VPet_Simulator.Core.Main.WorkingState.Work
                && MW.Main.DisplayType?.Type is VPet_Simulator.Core.GraphInfo.GraphType.Common or VPet_Simulator.Core.GraphInfo.GraphType.Idel;
            return (acting || Interruptible(MW) || AtWork(MW)) && Play(tag);
        }

        /// <summary>
        /// 他碰了她，当场做一个：手上的动作、说着话的样子都先放下，做完接着原来的。做没做过不管，轮着挑归 <see cref="LolisChat.Features.Companion.ActTurns"/>。
        /// 返回播的是哪段动画，没做成是 null。UI 线程。
        /// </summary>
        public string Answer(string tag)
        {
            if (!CanDrop || Opening || ActionGraph(tag) is not string graph) return null;
            _host.Pose?.Release();
            if (!PlayAction(graph)) { MW.Main.DisplayToNomal(); return null; }
            Remember(tag);
            _own = graph;
            return graph;
        }

        /// <summary>几样动作里挑一样现在做得出来的：靠前的先挑，最近做过的让一让；一样都做不出来是 null。UI 线程。</summary>
        public string Choose(IReadOnlyList<string> tags)
        {
            string again = null;
            foreach (string t in tags)
            {
                if (ActionGraph(t) == null) continue;
                if (!DidRecently(t)) return t;
                again ??= t;
            }
            return again;
        }

        /// <summary>一句话正起手，气泡还没出来：这会儿换动画，那句话就没了。</summary>
        internal bool Opening => MW.Main.DisplayType is { Type: VPet_Simulator.Core.GraphInfo.GraphType.Say, Animat: VPet_Simulator.Core.GraphInfo.AnimatType.A_Start };

        /// <summary>不说话，从几样动作里挑一样做，干着活也停下手做；她腾不出来（上一个动作还没播完、正要开口）就不做。返回做了没有。UI 线程。</summary>
        public bool React(IReadOnlyList<string> tags) => (Interruptible(MW) || AtWork(MW)) && !Opening && Choose(tags) is string tag && Play(tag);

        /// <summary>
        /// 他点的事来了（小游戏的出拳、掷骰子），手上的先放下：干活、走路、跳舞、被摸着、正做着别的动作都行，做完接着原来的。
        /// 睡着、出门、被拎着、躲在屏幕边上、正在出场退场时放不下。UI 线程。
        /// </summary>
        public bool CanDrop => MW.Main.State is VPet_Simulator.Core.Main.WorkingState.Nomal or VPet_Simulator.Core.Main.WorkingState.Work
            && MW.Main.DisplayType?.Type is not (null or VPet_Simulator.Core.GraphInfo.GraphType.Raised_Dynamic or VPet_Simulator.Core.GraphInfo.GraphType.Raised_Static
                or VPet_Simulator.Core.GraphInfo.GraphType.StartUP or VPet_Simulator.Core.GraphInfo.GraphType.Shutdown or VPet_Simulator.Core.GraphInfo.GraphType.Sleep)
            && !FoodShow.On(MW.Main) && !PetPlace.AtEdge(MW.Main);

        /// <summary>
        /// 播一段指了名的动画（小游戏的出拳、掷骰子：不在她能自己挑的动作里），播完做 then。形象里没有、设置关着、她腾不出来、低落着又没有低落时的画：返回 false，什么都不做。
        /// then 在动画的线程上来，要自己接下一段动画或者回站姿；中途被别的动作顶掉就不会来。chain：接在自己那段后面，或者直接换掉它。UI 线程。
        /// </summary>
        public bool Perform(string graph, Action then, bool chain = false)
        {
            if (string.IsNullOrEmpty(graph) || !_host.Settings.Bubble.Value.Actions || FoodShow.On(MW.Main) || !chain && !Interruptible(MW) || Opening) return false;
            string name = MW.Core.Graph.GraphsList.Keys.FirstOrDefault(k => string.Equals(k, graph, StringComparison.OrdinalIgnoreCase));
            if (name == null || !LowArt.Allows(MW, name) || MW.Core.Graph.FindGraph(name, VPet_Simulator.Core.GraphInfo.AnimatType.Single, MW.Core.Save.Mode) is not VPet_Simulator.Core.IGraph one) return false;
            _performing = name;
            // 播到最后一格时正好被换掉，VPet 照样会来叫 then：不是还播着这一段就不接，免得把新换上的顶掉
            ActStart.Play(_host, name, over => MW.Main.Display(one, over(() => { if (Showing(name)) then(); })));
            _lastActionAt = _host.Now;
            return true;
        }

        private string _performing;

        /// <summary>正播着指了名的那一段（出拳、掷骰子）。UI 线程。</summary>
        internal bool Performing => _performing != null && Showing(_performing);

        private bool Play(string tag, bool alone = false)
        {
            string g = ActionGraph(tag);
            if (g == null) return false;
            if (!PlayAction(g, alone)) return false;
            Remember(tag);
            return true;
        }

        /// <summary>让 VPet 从它自己的闲时动作里挑一个做（按她现在的样子挑）；闲着时偶尔是发呆。干活时也能做，正跟着音乐跳着就不用。返回做了没有。UI 线程。</summary>
        /// <param name="roll">0~1 的随机数。</param>
        /// <param name="idle">VPet 原来挑闲时动作的那个方法（<see cref="IdleSwap"/> 换掉了 Main 上的）。</param>
        public bool TryNative(double roll, Func<bool> idle)
        {
            if (!AtEase) return false;
            if (!AtWork(MW) && roll < 0.2) MW.Main.DisplayIdel_StateONE();
            else if (!idle()) return false;
            _lastActionAt = _host.Now;
            return true;
        }

        /// <summary>这个动作现在的形象做不做得出来（设置里关了动作就都不行），这会儿的心情合不合适。任意线程。</summary>
        public bool CanAct(string tag) => MoodTag.Can(tag) || _extras.TryGetValue(tag, out var e) && _host.Settings.Bubble.Value.Actions && Suits(e);

        /// <summary>这会儿做得出来，而且不是正做着的那个。UI 线程。</summary>
        public bool CanStart(string tag) => ActionGraph(tag) is string g && !Showing(g);

        /// <summary>刚做过的那个动作；隔得比 within 久了是 null。UI 线程。</summary>
        public string Acted(TimeSpan within) => _recentActions.Count > 0 && Later.Within(_recentActions.Last().at, _host.Now, within) ? _recentActions.Last().tag : null;

        /// <summary>先做一个动作，做完再接 then（在动画的线程上来，返回 true 就是它接着往下播了；半路被换掉就不来）。手上的都先放下。返回做了没有。UI 线程。</summary>
        /// <param name="bed">做完就躺下，见 <see cref="PlayAction"/>。</param>
        public bool First(string tag, Func<bool> then, bool bed = false)
        {
            if (!CanDrop || Opening || ActionGraph(tag) is not string graph) return false;
            _host.Pose?.Release();
            if (!PlayAction(graph, after: then, bed: bed)) return false;
            Remember(tag);
            return true;
        }

        /// <summary>正播着干活的动画，或者干着活跟着音乐跳起来了（VPet 自己也会在这时插一段闲时动作）。</summary>
        private static bool AtWork(IMainWindow mw) =>
            mw.Main.State == VPet_Simulator.Core.Main.WorkingState.Work && (mw.Main.DisplayType?.Type == VPet_Simulator.Core.GraphInfo.GraphType.Work || Dancing(mw));

        /// <summary>他放着音乐，VPet 让她一直跟着跳（闲着、干着活都会）。他来找她的，换成别的也不要紧，十几秒后 VPet 自己会再让她跳起来；她自己起意的不去打断。</summary>
        private static bool Dancing(IMainWindow mw) => mw.Main.DisplayType is { Type: VPet_Simulator.Core.GraphInfo.GraphType.Common, Name: "music" };

        /// <summary>
        /// 她这会儿能被打断去做表情、动作：闲站、发呆（StateONE / TWO）、闲时小动作（Idel）、正在说话、走着路、跟着音乐跳着——这些打断了也无所谓；
        /// 干活、睡觉、被摸、被拎、旅行时不行。UI 线程。
        /// </summary>
        internal static bool Interruptible(IMainWindow mw)
        {
            var main = mw.Main;
            if (main.State != VPet_Simulator.Core.Main.WorkingState.Nomal) return false;
            var t = main.DisplayType?.Type;
            return t is VPet_Simulator.Core.GraphInfo.GraphType.Default or VPet_Simulator.Core.GraphInfo.GraphType.Idel
                or VPet_Simulator.Core.GraphInfo.GraphType.StateONE or VPet_Simulator.Core.GraphInfo.GraphType.StateTWO or VPet_Simulator.Core.GraphInfo.GraphType.Say
                or VPet_Simulator.Core.GraphInfo.GraphType.Move || Dancing(mw);
        }

        /// <summary>按动画有的段来播：起手 → 一轮 → 收尾回站姿（干着活的接着干）；只有单段就播一遍；只有循环就转一轮。返回播上了没有。UI 线程。</summary>
        /// <param name="after">做完时问一声：返回 true 就是它接着往下播了，不用回站姿。在动画的线程上来；中途被换掉就不来。</param>
        /// <param name="bed">做完就躺下：画的末尾站好的那几格不播（<see cref="MoodAction.Upright"/>），犯着困直接躺。</param>
        private bool PlayAction(string name, bool alone = false, Func<bool> after = null, bool bed = false)
        {
            try
            {
                var main = MW.Main;
                // 要他来接的伸着手等，能一直待着的就待着；干活时插一下的，做完就接着干，不等也不待
                if (main.State != VPet_Simulator.Core.Main.WorkingState.Work && _host.Pose?.Offer(name, alone) == true) return true;
                var graphs = MW.Core.Graph;
                var mode = MW.Core.Save.Mode;
                // 播到最后一格时正好被换掉（他发来话、摸了她），VPet 照样会来叫下一步：不是还播着这个动作就不接，免得把新换上的顶掉
                void Next(Action then) { if (string.Equals(main.DisplayType?.Name, name, StringComparison.OrdinalIgnoreCase)) then(); }
                void Step(VPet_Simulator.Core.GraphInfo.AnimatType animat, Action then) => main.Display(name, animat, (Action)(() => Next(then)));
                void Done() { if (after?.Invoke() != true) main.DisplayToNomal(); }
                if (graphs.FindGraph(name, VPet_Simulator.Core.GraphInfo.AnimatType.A_Start, mode) != null)
                    ActStart.Play(_host, name, over => main.Display(name, VPet_Simulator.Core.GraphInfo.AnimatType.A_Start, over(() => Next(() => Step(VPet_Simulator.Core.GraphInfo.AnimatType.B_Loop, () => Step(VPet_Simulator.Core.GraphInfo.AnimatType.C_End, Done))))));
                else if (graphs.FindGraph(name, VPet_Simulator.Core.GraphInfo.AnimatType.Single, mode) is VPet_Simulator.Core.IGraph single)
                {
                    ActStart.Play(_host, name, over =>
                    {
                        main.Display(single, over(() => Next(Done)));
                        if (bed) StopShort(single, () => Next(Done));
                    });
                }
                else if (graphs.FindGraph(name, VPet_Simulator.Core.GraphInfo.AnimatType.B_Loop, mode) != null)
                    Step(VPet_Simulator.Core.GraphInfo.AnimatType.B_Loop, Done);
                else { Log.Write("动作没播成：" + name + " 一段动画都没找到"); return false; }
                return true;
            }
            catch (Exception ex) { Log.Write("动作没播成：" + name + " " + ex.Message); return false; }
        }

        private System.Windows.Threading.DispatcherTimer _short;

        /// <summary>播到末尾站好的那几格之前就算做完，做 done。没写有几格的、不是一格格的图：什么都不做，照常播完。UI 线程。</summary>
        private void StopShort(VPet_Simulator.Core.IGraph graph, Action done)
        {
            _short?.Stop();
            if (graph is not VPet_Simulator.Core.PNGAnimation { IsReady: true } png) return;
            var upright = MoodActions.All.FirstOrDefault(a => a.Graphs.Contains(png.GraphInfo.Name, StringComparer.OrdinalIgnoreCase))?.Upright ?? default;
            int skip = png.GraphInfo.ModeType switch
            {
                VPet_Simulator.Core.IGameSave.ModeType.Happy => upright.Happy,
                VPet_Simulator.Core.IGameSave.ModeType.Nomal => upright.Normal,
                _ => upright.Low,
            };
            if (skip <= 0 || png.Animations.Count < skip * 3) return;   // 别家换过的短画，对不上，照常播完
            // VPet 播得只会比图上写的慢一点，按写的时长停，不会漏出站好的那格
            _short = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Normal, MW.Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(png.Animations.SkipLast(skip).Sum(f => f.Time)),
            };
            var mine = _short;
            mine.Tick += (_, __) => { mine.Stop(); done(); };
            mine.Start();
        }
    }
}
