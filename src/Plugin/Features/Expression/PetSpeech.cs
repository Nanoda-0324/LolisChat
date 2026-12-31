using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Companion;
using LolisChat.Features.Expression;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Voice;
using VPet_Simulator.Windows.Interface;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 她怎么「说出来」：VPet 原版气泡（纯文字 / 带图 / 带卡片），配上说话动作；只做动作不说话（比心）。
    /// 表情标签 → VPet 说话动画名的对应在这里查（第一次用时从 VPet 的说话动画里抽样）；
    /// 动作标签（[打哈欠] [撇头]……，见 <see cref="MoodActions"/>）→ 气泡照常出，同时播那个动画（她闲着时；忙时冒小表情）。
    /// 插件里到处用的 host.Say / SayWithImage / SayWithCard / PlayMood 都转到这里。任意线程可调（内部切到 UI 线程）。
    /// 开着旁白时，括号里的小动作对得上哪个动作就做哪个（<see cref="Narration"/>）。动作怎么播在 PetSpeech.Acts.cs，气泡里带图、带卡片在 PetSpeech.With.cs。
    /// 别的 mod（VPetTTS 读出她的话）靠 Main.Say 听到她说话，所以一律走 Main.Say，不自己画文字。
    /// </summary>
    internal sealed partial class PetSpeech
    {
        private readonly LolisChatPlugin _host;

        public PetSpeech(LolisChatPlugin host) { _host = host; MoodTag.Suits = Suits; }

        private VPet_Simulator.Windows.Interface.IMainWindow MW => _host.MW;

        /// <summary>交给 VPet 说出来（UI 线程）。一律走 Main.Say，别的 mod 才听得到。</summary>
        private void Speak(string text, string graph, bool force, System.Windows.UIElement content = null, IShowReceipt receipt = null)
        {
            var say = new LolisSay(text, Narration.Show(text, null).aloud, graph, force, content) { Dropped = () => Hush(force ? graph : null) };
            BubbleHoldModule.Mark(say.Text);
            if (receipt != null) BubbleWatch.Follow(_host, say, receipt);
            if (force && graph != null) SayStart.Watch(_host, say, graph);
            MW.Main.Say(say);
        }

        /// <summary>最后一刻不说了：VPet 播完起手，接着就要一直张嘴，过一小会儿替它收掉。</summary>
        private void Hush(string graph)
        {
            _host.Pose?.Hush();
            if (graph == null) return;
            var wait = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            wait.Tick += (_, __) =>
            {
                wait.Stop();
                var now = MW.Main.DisplayType;
                if (now?.Animat == VPet_Simulator.Core.GraphInfo.AnimatType.B_Loop && string.Equals(now.Name, graph, StringComparison.OrdinalIgnoreCase)) MW.Main.DisplayCEndtoNomal(graph);
            };
            wait.Start();
        }

        /// <summary>气泡说一句（任意线程可调）。</summary>
        /// <param name="receipt">要知道气泡真的画出来没有时给一个；返回时气泡多半还没画。</param>
        /// <param name="murmur">这句是梦话。</param>
        /// <param name="again">那个动作刚做过也照做。</param>
        public void Say(string text, string mood = null, IShowReceipt receipt = null, bool murmur = false, bool again = false)
        {
            mood = Narration.Show(text, mood).mood;
            bool hint = Array.IndexOf(LolisTalkBox.Hints, text) >= 0;
            try
            {
                MW.Dispatcher.Invoke(() =>
                {
                    // 「（想一想…）」这种过程提示：气泡冒出来，她接着想（不收思考动作）
                    if (hint) { BubbleHoldModule.Mark(text, hold: false); MW.Main.Say(text, null, false, null); return; }
                    // 她睡着时冒出来的系统提示：不是她在说话，别让她睡眼惺忪地张嘴
                    if (receipt == null && MW.Main.State == VPet_Simulator.Core.Main.WorkingState.Sleep && SaidBook.IsHint(text)) { Speak(text, null, false); return; }
                    string act = again ? ActionGraph(mood) : ActionFor(mood);
                    string g = act != null ? null : SayGraph(mood) ?? AutoGraph(text);
                    AfterThinking(force =>
                    {
                        // 收起思考要一两秒：这时候可能已经不用说了
                        if (receipt != null && !receipt.Before(last: false)) { if (force) MW.Main.DisplayToNomal(); return; }
                        try { Bubble(text, mood, act, g, force, receipt: receipt, murmur: murmur); }
                        catch { receipt?.After(false); throw; }
                    });
                });
            }
            catch (Exception ex) { Log.Write("气泡显示失败：" + ex.Message); receipt?.After(false); }
        }

        /// <summary>只冒个气泡，不算她开口：正做着什么接着做（调试命令的回执，不然刚叫她做的动作会被这句收掉）。任意线程。</summary>
        public void Notice(string text)
        {
            try { MW.Dispatcher.Invoke(() => Speak(text, null, false)); }
            catch (Exception ex) { Log.Write("气泡显示失败：" + ex.Message); }
        }

        /// <summary>出气泡，同时摆姿势、做动作或者播说话动画。UI 线程。</summary>
        /// <param name="content">气泡里带的图、卡片。</param>
        /// <param name="board">装了举牌子的动作时，牌面上放什么。</param>
        private void Bubble(string text, string mood, string act, string graph, bool force, System.Windows.UIElement content = null, Func<System.Windows.UIElement> board = null, IShowReceipt receipt = null, bool murmur = false)
        {
            // VPet 正带着她跟着音乐跳：她自己起头说的只冒气泡，接着跳；他刚跟她说过话的，停下来好好回
            if (FoodShow.On(MW.Main) || !force && Dancing(MW) && !Later.Within(_host.Kernel?.World.Current.LastUserMessage ?? DateTime.MinValue, _host.Now, TimeSpan.FromMinutes(3)))
            {
                Speak(text, null, false, content, receipt);
                try { _host.BusyEmote?.Invoke(mood); } catch { }
                return;
            }
            force |= (act ?? graph) != null && OwnAct;   // 她自己起意做的动作：收掉，张嘴说
            // 正蹲着待着：光说话就抬头说；要做别的动作、举东西给他看，先起来
            if (_host.Pose?.Staying is { } stay && (board != null || act != null && act != stay.Graph) && _host.Pose.Rise(up =>
            {
                try { Bubble(text, mood, act, graph, up, content, board, receipt, murmur); }
                catch (Exception ex) { Log.Write("气泡显示失败：" + ex.Message); receipt?.After(false); if (up) MW.Main.DisplayToNomal(); }
            })) return;
            if (_host.Pose?.Speak(text, act, board, force, murmur) == true)
            {
                Speak(text, null, false, content, receipt);
                if (act != null) { Remember(mood); Log.Write($"动作：说着话做了「{mood}」（{_host.Pose.Now}）"); }
                return;
            }
            force |= _host.Pose?.Release() == true;
            if (act != null)
            {
                Speak(text, null, false, content, receipt);
                bool bed = _host.Bedtime?.Telling(mood) == true;   // 「先去睡了」：做完接着就躺，不站着等
                Act(act, mood, force, () => bed && _host.Bedtime.Down() || KeepTalking(act, text, SayGraph(mood)), bed);
                return;
            }
            // 她闲站、发呆、做闲时小动作时都能打断去播说话动作（VPet 自己只在默认站姿时才播，发呆时就只剩气泡）
            bool go = (force || Interruptible(MW)) && graph != null;
            Speak(text, graph, go, content, receipt);
            if (force && !go) MW.Main.DisplayToNomal();   // 思考、姿势刚收掉，又没有说话的动画接上来：站回去，别停在最后一格
            if (!go) try { _host.BusyEmote?.Invoke(mood); } catch { }
        }

        /// <summary>她要是正在「思考」（等回复那会儿），先播完思考的收尾再说；force = 刚才在思考，说话动作要强制播。UI 线程。</summary>
        private void AfterThinking(Action<bool> show)
        {
            void Safe(bool force)   // 多半是动画播完才来的，出了错没人接
            {
                try { show(force); }
                catch (Exception ex) { Log.Write("气泡显示失败：" + ex.Message); if (force) MW.Main.DisplayToNomal(); }
            }
            if (_host.Think != null) _host.Think.EndThen(Safe);
            else Safe(false);
        }

        private System.Collections.Generic.Dictionary<string, string> _moodGraphs;
        private System.Collections.Generic.Dictionary<string, string> _actionGraphs = new System.Collections.Generic.Dictionary<string, string>();

        /// <summary>VPet 自带的「凑凑的爱」：比个心。</summary>
        private const string Heart = "like520";

        /// <summary>张嘴说话的动画名：说话表情是它自己的；动作标签挑个合得来的表情（<see cref="MoodActions.FaceOf"/>）。</summary>
        private string SayGraph(string mood) => MoodGraph(MoodActions.FaceOf(mood));

        /// <summary>
        /// 这个标签要播的动作动画；不是动作、形象里没有、设置关着都返回 null。
        /// [比心] 没有「比心心」的说话动作时，用形象自带的「凑凑的爱」代替。
        /// </summary>
        private string ActionGraph(string mood)
        {
            if (string.IsNullOrEmpty(mood)) return null;
            MoodGraph(mood);   // 确保查过一遍动画
            mood = MoodActions.Now(mood);
            if (!_host.Settings.Bubble.Value.Actions) return null;
            if (_extras.TryGetValue(mood, out var extra)) return Suits(extra) ? extra.Graph : null;
            if (mood == "比心" && MoodGraph("比心") == null) return MW.Core.Graph.GraphsList.ContainsKey(Heart) && Suits("贴贴", Heart) ? Heart : null;
            if (!MoodTag.IsAction(mood)) return null;
            return _actionGraphs.TryGetValue(mood, out var g) && Suits(mood, g) ? g : null;   // 她低落时做不来的：改播普通说话动作
        }

        /// <summary>这个动作合不合她现在的样子（低落时，动作包里没为低落画过的不做；低落专用的，平时不做）。任意线程。</summary>
        private bool Suits(string tag) => !_actionGraphs.TryGetValue(tag, out var g) || Suits(tag, g);

        private bool Suits(string tag, string graph) => LowArt.WhenSick(MW, graph) && (LowArt.Low(MW) || LowArt.Allows(MW, graph)) && MoodActions.Fits(tag, LowArt.Low(MW),
            MoodActions.Find(tag) is { Packed: true } ? LowArt.Drawn(MW.Core.Graph, graph) : LowArt.Has(MW.Core.Graph, graph), MoodLookModule.Sad);

        /// <summary>她低落着时实况里加的一句：动作标签这会儿做得出哪些；没低落、或者只是饿着病着是 null。任意线程。</summary>
        public string LowNote() => LowArt.Low(MW) && MoodLookModule.Sad && MoodTag.WhileTalking ? MoodActions.LowNote(MoodTag.Actions, Suits) : null;

        /// <summary>说话时要播的动作：同 <see cref="ActionGraph"/>，另外挡住重复的（最近三个动作里有、5 分钟内）——那就改播普通说话动作。</summary>
        private string ActionFor(string mood)
        {
            if (!MoodTag.WhileTalking) return null;
            string g = ActionGraph(mood);
            if (g == null && MoodTag.IsAction(mood)) Log.Write($"动作：「{mood}」这会儿做不出来（{(MoodTag.Actions.Contains(mood) ? "和她现在的心情不合" : "形象里没有，或者设置关着")}），改成说话动作");
            if (g == null || !DidRecently(mood)) return g;
            Log.Write($"动作：刚做过「{mood}」，这次改成说话动作");
            return null;
        }

        /// <summary>动作、旁白的设置改了：重新决定告诉她哪些动作、写不写小动作。返回给她的规矩变了没有。UI 线程。</summary>
        public bool RefreshActions()
        {
            string was = MoodTag.TalkRule;
            var cfg = _host.Settings.Bubble.Value;
            var body = _host.Settings.Body.Value;
            LowArt.Switch(MW.Core.Graph, _host.ProactiveConfig.Morale.LowActions, new ActSwitches(_catalog, body.Off));
            var usual = _actionGraphs.Where(kv => MoodActions.Find(kv.Key) is { LowOnly: false } && !LowArt.Switches.Off(kv.Value, low: false)).Select(kv => kv.Key).ToHashSet();
            var able = _actionGraphs.Where(kv => usual.Contains(kv.Key) || LowArt.Drawn(MW.Core.Graph, kv.Value)).Select(kv => kv.Key).ToList();
            (MoodTag.Actions, MoodTag.OnlyLow) = (cfg.Actions ? able : new List<string>(), able.Where(t => !usual.Contains(t)).ToHashSet());
            MoodTag.WhileTalking = body.Talk;
            IdleRoster.Keep(MW.Core.Graph, LowArt.Switches.Usual);
            Narration.On = cfg.Narration;
            return MoodTag.TalkRule != was;
        }

        /// <summary>启动时先查一遍有哪些说话动作（决定要不要跟她提 [比心]）。UI 线程。</summary>
        public void ProbeMoodGraphs() { try { MoodGraph("自若"); } catch { } }

        /// <summary>报喜用的动作：装了比心心就比心，没装就闪亮。</summary>
        public static string HeartOr(string fallback) => MoodTag.HeartAvailable ? "比心" : fallback;

        /// <summary>
        /// 不说话、只做个动作（贴贴成功时比个心）：她闲着就按「开始 → 一轮 → 收尾」播一遍这个表情的说话动作；
        /// 在忙或者没有这个动作（比心心没装）就在头顶冒个小表情代替。任意线程。
        /// </summary>
        public void PlayMood(string mood)
        {
            try
            {
                MW.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        if (Opening) { _host.BusyEmote?.Invoke(mood); return; }   // 正要开口：换了动画那句话就没了
                        if (ActionGraph(mood) is string act) { Act(act, mood, false); return; }
                        string g = MoodGraph(mood);
                        var main = MW.Main;
                        if (g == null || !Interruptible(MW)) { _host.BusyEmote?.Invoke(mood); return; }
                        void Next(Action then) { if (Showing(g)) then(); }   // 中途被换掉就到此为止
                        main.Display(g, VPet_Simulator.Core.GraphInfo.AnimatType.A_Start, (Action)(() => Next(() =>
                            main.Display(g, VPet_Simulator.Core.GraphInfo.AnimatType.B_Loop, (Action)(() => Next(() => main.DisplayCEndtoNomal(g)))))));
                    }
                    catch (Exception ex) { Log.Write("播动作失败：" + ex.Message); }
                }));
            }
            catch { }
        }

        /// <summary>
        /// 没带表情标签：用 VPet 自己的 SayRndFunction 挑一个说话动作（VPet 的「随机说话」就是这么挑的）。
        /// 只在 UI 线程调。VPet 只在她闲着（默认状态）时播，干活、睡觉时不会被打断。设置里关了就不挑。
        /// </summary>
        private string AutoGraph(string text)
        {
            try
            {
                if (!_host.Settings.Bubble.Value.AutoMotion) return null;
                string g = MW.Main.SayRndFunction?.Invoke(text);
                return string.IsNullOrEmpty(g) ? null : g;
            }
            catch { return null; }
        }

        /// <summary>
        /// 表情标签 → VPet 说话动画名。动画名因形象包而异：第一次用时抽样 VPet 的「说话」动画名（FindName 随机返回一个），
        /// 按关键片段（shining / serious / self / shy）对上；对不上的标签就不放动画。只在 UI 线程调。
        /// </summary>
        private string MoodGraph(string mood)
        {
            if (string.IsNullOrEmpty(mood)) return null;
            if (_moodGraphs == null)
            {
                _moodGraphs = new System.Collections.Generic.Dictionary<string, string>();
                var names = new System.Collections.Generic.HashSet<string>();
                try { for (int i = 0; i < 60; i++) { var n = MW.Core.Graph.FindName(VPet_Simulator.Core.GraphInfo.GraphType.Say); if (!string.IsNullOrEmpty(n)) names.Add(n); } } catch { }
                if (names.Count == 0) { _moodGraphs = null; return null; }   // 动画还没载好：下次再查，别把空表存下来
                foreach (var m in MoodTag.Moods)
                {
                    string hint = MoodTag.GraphHint(m);
                    string hit = System.Linq.Enumerable.FirstOrDefault(names, n => n.IndexOf(hint, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (hit != null) _moodGraphs[m] = hit;
                }
                // 动作：按形象里实际有的动画名对出来（IDEL\yawning → yawning……），设置开着就告诉她
                InstallCuts();
                try { _actionGraphs = MoodActions.Resolve(MW.Core.Graph.GraphsList.Keys); } catch { _actionGraphs = new System.Collections.Generic.Dictionary<string, string>(); }
                Import();
                RefreshActions();
                MoodTag.HeartAvailable = _moodGraphs.ContainsKey("比心") || MW.Core.Graph.GraphsList.ContainsKey(Heart);
                Log.Write("表情动画：VPet 说话动画 " + string.Join("/", names) + "；对上 " + string.Join("，", System.Linq.Enumerable.Select(_moodGraphs, kv => kv.Key + "=" + kv.Value))
                    + (MoodTag.HeartAvailable ? (_moodGraphs.ContainsKey("比心") ? "" : "；比心用形象自带的「凑凑的爱」") : "；没有比心动作，不跟她提 [比心]")
                    + $"；动作 {_actionGraphs.Count}/{MoodActions.All.Count} 个：{string.Join("、", _actionGraphs.Keys)}");
            }
            return _moodGraphs.TryGetValue(mood, out var g) ? g : null;
        }
    }
}
