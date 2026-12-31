using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using LolisChat.Core;
using LolisChat.Features.Expression;
using VPet_Simulator.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 播姿势：坐着聊天、听他打字、悄悄话、准备睡觉时说话、说梦话、举牌子、伸着手等他来接。什么时候用哪个在 <see cref="PoseChoice"/>，一段接一段怎么走在 <see cref="PoseRun"/>，
    /// 这里只管把每一段交给 VPet 播、播完看下一段、最后送她回原来的样子。气泡照旧由 <see cref="PetSpeech"/> 出，不等姿势。
    /// VPet 换成别的动画（他摸她、拎她、她去干活）就马上作废，不抢回来：每交给 VPet 一段换一个号，号对不上的回调不理。
    /// 除了 <see cref="OnGraph"/> 都只在 UI 线程上调。
    /// </summary>
    internal sealed partial class PoseTalk : IDisposable
    {
        private static readonly Random Rnd = new Random();
        private readonly LolisChatPlugin _host;
        private readonly TypingWatch _typing = new TypingWatch();
        private readonly DispatcherTimer _watch;
        private readonly PoseBoard _board;
        private readonly HandHint _hint;
        private PoseRun _run;
        private int _ticket;
        private bool _mine;
        // 现在播着的这一段、几时开始的；起手时被她原来那段动画顶回来过几次
        private IGraph _graph;
        private Action _then;
        private long _since;
        private int _echoes;
        // 起手那一刻她的样子，收尾以后送回去
        private Posture _from;
        private string _was;
        private Main.WorkingState _state;
        private IGameSave.ModeType _mode;
        // 正在说的这句
        private string _text;
        private DateTime _spokeAt;

        public PoseTalk(LolisChatPlugin host)
        {
            _host = host;
            _board = new PoseBoard(host);
            _hint = new HandHint(host);
            _watch = new DispatcherTimer(DispatcherPriority.Background, host.MW.Dispatcher) { Interval = TimeSpan.FromMilliseconds(200) };
            _watch.Tick += (_, __) => WatchTyping();
            host.Pet.GraphShown += OnGraph;
        }

        private Main Main => _host.MW.Main;
        private GraphCore Graphs => _host.MW.Core.Graph;
        private BubbleConfig Cfg => _host.Settings.Bubble.Value;

        /// <summary>正保持着哪个姿势；没有是 null。</summary>
        public string Now => _run?.Pose;

        /// <summary>包里有这个姿势（起手、循环、收尾都在），她低落时还得有低落的那一份。</summary>
        public bool Have(string pose) =>
            LowArt.Allows(_host.MW, pose) && Find(pose, GraphInfo.AnimatType.A_Start) != null && Find(pose, GraphInfo.AnimatType.B_Loop) != null && Find(pose, GraphInfo.AnimatType.C_End) != null
            && (pose != Poses.Board || _board.Ready)
            && (Hands.Reaching(pose) is not Hand hand || LowArt.Allows(_host.MW, hand.Got) && Find(hand.Got, GraphInfo.AnimatType.Single) != null);

        /// <summary>她这会儿是什么样子；正保持着姿势时，算起手前的样子。</summary>
        public Posture At()
        {
            if (_run != null) return _from;
            var now = Main.DisplayType;
            if (Main.State == Main.WorkingState.Sleep) return now?.Type == GraphInfo.GraphType.Sleep && now.Animat == GraphInfo.AnimatType.B_Loop ? Posture.Sleeping : Posture.Other;
            if (Main.State != Main.WorkingState.Nomal) return Posture.Other;
            return now?.Type switch
            {
                GraphInfo.GraphType.StateONE => Posture.Sitting,
                GraphInfo.GraphType.StateTWO => Posture.Lying,
                GraphInfo.GraphType.Default or GraphInfo.GraphType.Idel or GraphInfo.GraphType.Say => Posture.Standing,
                _ => Posture.Other,
            };
        }

        private PoseScene Scene(bool force) => new PoseScene(At(), Have)
        {
            Free = force || _run != null && _from != Posture.Sleeping || PetSpeech.Interruptible(_host.MW),
            SitOn = Cfg.SitTalk, ListenOn = Cfg.ListenPose, DreamOn = Cfg.DreamTalk, BoardOn = Cfg.ShowBoard, ReachOn = Cfg.ReachHand,
        };

        /// <summary>调试命令「姿势」看的。</summary>
        public string Describe()
        {
            string have = string.Join("、", Poses.All.Concat(Hands.All.Select(h => h.Reach)).Concat(Stays.All.Select(s => s.Pose)).Where(Have));
            return $"她现在：{At()}（{Main.State} · {Main.DisplayType}）；保持着：{(_run == null ? "没有" : _run.Pose + " " + _run.Step)}；包里有：{(have.Length == 0 ? "没有" : have)}";
        }

        // ---------------- 外面叫的 ----------------

        /// <summary>要说一句了：这句该摆姿势就摆上，返回 true（气泡照出，别再播别的动作）；不该摆的返回 false。</summary>
        /// <param name="act">这句要做的动作的动画名。</param>
        /// <param name="board">举牌子时牌面上放什么；没有东西给他看是 null。</param>
        /// <param name="force">刚收起思考，她本来就闲着。</param>
        /// <param name="murmur">这句是梦话。</param>
        public bool Speak(string text, string act, Func<UIElement> board, bool force, bool murmur = false)
        {
            if (SpeakUp(text)) return true;
            string pose = PoseChoice.ToSpeak(Scene(force) with { Act = act, Card = board != null, Murmur = murmur });
            if (pose == null) return false;
            _text = text;
            _spokeAt = _host.Now;
            if (_run?.Pose != pose || _run is HandRun { Open: false }) Begin(pose);
            _run.Speak();
            _board.Content = pose == Poses.Board ? board : null;   // 只有举牌子有牌面，别盖在别的姿势上
            if (_run.Step is PoseStep.Talk or PoseStep.Hold) _board.Show();   // 牌子已经举着：换上这回的
            if (_run.Step == PoseStep.Hold) Advance();   // 闭着嘴停着的：不等这一段转完
            return true;
        }

        /// <summary>不是一口气演完的动作：要伸手等他接的就伸手，能一直待着的就待着（包里也得有），返回 true。</summary>
        /// <param name="alone">她闲着时自己起意的，不是说着话做的。</param>
        public bool Offer(string act, bool alone = false)
        {
            if (Settle(act, alone)) return true;
            if (Hands.Of(act) == null || PoseChoice.ToSpeak(Scene(false) with { Act = act }) is not string pose) return false;
            _text = null;
            Begin(pose);
            return true;
        }

        /// <summary>她正伸着手等他接，或者刚接上。</summary>
        public bool Reaching => _run is HandRun { Busy: true };

        /// <summary>他短短点了她一下。她伸着手就当场接上；返回 true = 这一下算在伸手里，不算摸她。</summary>
        public bool Clicked()
        {
            if (_run is not HandRun { Busy: true } run) return false;
            if (!run.Take()) return true;
            Log.Write($"伸手：他接了（{run.Hand.Why}）");
            _hint.Show(null);
            if (run.Step == PoseStep.Hold) Advance();
            _host.Pet.RaiseHandTaken(run.Hand.Why);
            _host.Events.RaiseInteracted(run.Hand.Why);
            return true;
        }

        /// <summary>他发了话，在等回复：坐着的就坐着等，返回 true。</summary>
        public bool Wait()
        {
            _typing.Sent();
            if (_run is StayRun stay) return LookUp(stay, talked: true);
            string pose = PoseChoice.ToWait(Scene(false));
            if (pose == null) return false;
            if (_run?.Pose != pose) Begin(pose);
            _run.Waiting = true;
            _listening = false;   // 从听他打字接到等回复，不归输入框管了
            return true;
        }

        /// <summary>刚说的那句最后没说：别张着嘴了，伸着的手也放下。</summary>
        public void Hush()
        {
            _text = null;
            if (_run is not HandRun run) return;
            run.Lower();
            if (run.Step == PoseStep.Hold) Advance();
        }

        /// <summary>不等了（回复说完了、这一轮没成、他不打字了）：没话要说就收尾。</summary>
        public void StopWaiting()
        {
            if (_run is not { Waiting: true }) return;
            _run.Waiting = false;
            if (_run.Step == PoseStep.Hold) Advance();
        }

        /// <summary>不要姿势了，接下来要播别的（动作、思考）。返回 true = 刚才有，而且她醒着：别的动作可以直接接上。</summary>
        public bool Release()
        {
            if (_run == null) return false;
            Drop();
            if (_from != Posture.Sleeping) return true;
            GoBack();   // 睡着的不会有别的动作接上来：让她接着睡
            return false;
        }

        /// <summary>他的输入框里字变了（只看有没有字）。</summary>
        public void Typed(bool hasText)
        {
            _typing.Changed(_host.Now, hasText);
            if (!_watch.IsEnabled) _watch.Start();
        }

        private bool _listening;

        private void WatchTyping()
        {
            bool on = Cfg.ListenPose && _typing.Tick(_host.Now);
            if (on && !_listening && _run is StayRun { Waiting: false } stay) LookUp(stay, talked: false);
            bool free = _run == null || !_run.Waiting && _run.Pose is Poses.Listen or Poses.Sit;   // 举着牌子、说着悄悄话、伸着手的先完；已经在等回复的照样等
            if (on && !_listening && free && Main.DisplayType?.Type != GraphInfo.GraphType.Say && PoseChoice.ToListen(Scene(false)) is string pose)   // 她正说着话就先完
            {
                if (_run?.Pose != pose) Begin(pose);
                _run.Waiting = true;
                _listening = true;
            }
            else if (!on && _listening)
            {
                _listening = false;
                StopWaiting();
            }
            if (_typing.Idle && !_listening) _watch.Stop();
        }

        // ---------------- 一段接一段 ----------------

        /// <param name="minutes">一直待着的那种，待多少分钟。</param>
        private void Begin(string pose, double minutes = 0)
        {
            if (_run == null)
            {
                _from = At();
                _was = Main.DisplayType?.Name;
                _state = Main.State;
            }
            else Drop();
            bool rise = _from == Posture.Lying && Find(_was, GraphInfo.AnimatType.C_End, GraphInfo.GraphType.StateTWO) != null;
            _run = Hands.Reaching(pose) is Hand hand ? new HandRun(hand, rise) : Stays.Posing(pose) is Stay stay ? new StayRun(stay, _host.Now, minutes, rise) : new PoseRun(pose, rise);
            _mode = _host.MW.Core.Save.Mode;
            _echoes = 0;
            // 数哪个姿势用了几次就靠这一行。悄悄话有标签，记在「动作：」里；一直待着的另有「待着：」，都不重复记
            if (_run is not StayRun && ActCatalog.NameOf(pose) is string name) Log.Write($"姿势：做了「{name}」");
            Play(_run.Step);
        }

        private void Advance()
        {
            if (_run == null) return;
            if (Main.State != _state) { Drop(); if (Main.State == Main.WorkingState.Nomal) Main.DisplayToNomal(); return; }   // 被叫醒了
            var step = _run.Step;
            if (_run is StayRun stay && _host.MW.Core.Save.Mode != _mode) stay.Leave();   // 样子换了一档：这么待着不合适了
            var next = _run.Next(_host.Now, Typing(), BubbleWatch.Open(_host));
            if (step == PoseStep.Rise) _from = Posture.Sitting;
            if (step == PoseStep.Start) _board.Show();
            if (next == PoseStep.End) _board.Hide();
            Play(next);
        }

        private void Play(PoseStep step)
        {
            string pose = _run.Pose;
            var graph = step switch
            {
                PoseStep.Rise => Find(_was, GraphInfo.AnimatType.C_End, GraphInfo.GraphType.StateTWO),
                PoseStep.Start => Find(pose, GraphInfo.AnimatType.A_Start),
                PoseStep.Talk or PoseStep.Stay => Find(pose, GraphInfo.AnimatType.B_Loop),
                PoseStep.Hold => Find(Poses.Hold(pose), GraphInfo.AnimatType.B_Loop) ?? Find(Poses.Hold(pose), GraphInfo.AnimatType.Single) ?? Find(pose, GraphInfo.AnimatType.B_Loop),
                PoseStep.Got when _run is HandRun run => Find(run.Hand.Got, GraphInfo.AnimatType.Single),
                PoseStep.End => Find(pose, GraphInfo.AnimatType.C_End),
                _ => null,
            };
            _hint.Show(_run is HandRun { Open: true } open ? open.Hand : null);
            if (graph != null) Show(graph, Advance);
            else
            {
                var up = _up;
                _up = null;   // 不是被顶掉的
                Drop();
                _up = up;
                if (!TellUp(true)) GoBack();
            }
        }

        /// <summary>送她回起手前的样子：坐着的再坐几轮才站起来，睡着的接着睡，别的站好。</summary>
        private void GoBack()
        {
            if (_from is Posture.Sitting or Posture.Lying) { SitOn(Rnd.Next(2, 5)); return; }
            if (_from == Posture.Sleeping && Main.State == Main.WorkingState.Sleep && _was != null) { Main.DisplayBLoopingForce(_was); return; }
            Main.DisplayToNomal();
        }

        /// <summary>VPet 自己的坐姿循环是私有的，这里替它转几轮，再起身。</summary>
        private void SitOn(int rounds)
        {
            var graph = Find(_was, rounds > 0 ? GraphInfo.AnimatType.B_Loop : GraphInfo.AnimatType.C_End, GraphInfo.GraphType.StateONE);
            if (graph == null) { Main.DisplayToNomal(); return; }
            Show(graph, rounds > 0 ? () => SitOn(rounds - 1) : Main.DisplayToNomal);
        }

        private void Show(IGraph graph, Action then)
        {
            int ticket = Interlocked.Increment(ref _ticket);
            (_graph, _then, _since) = (graph, then, Environment.TickCount64);
            _mine = true;
            try
            {
                Main.Display(graph, () => _host.MW.Dispatcher.BeginInvoke(new Action(() =>   // 播完是在后台报的
                {
                    if (ticket != Volatile.Read(ref _ticket)) return;
                    try { then(); }
                    catch (Exception ex) { Log.Write("姿势：没接上 " + ex.Message); Drop(); Main.DisplayToNomal(); }
                })));
            }
            finally { _mine = false; _since = Environment.TickCount64; }   // 换一段要读图，忙的时候能拖好一会儿
        }

        /// <summary>VPet 换动画了（任意线程）：不是我们换的，就是别的事来了。</summary>
        private void OnGraph(GraphInfo graph)
        {
            if (_mine && _host.MW.Dispatcher.CheckAccess()) return;
            int ticket = Interlocked.Increment(ref _ticket);
            long at = Environment.TickCount64;
            _host.MW.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (ticket != Volatile.Read(ref _ticket)) return;
                if (_run != null && Echo(graph, at)) After(SayStart.SettleMs, () => { if (ticket == Volatile.Read(ref _ticket) && _run != null) Show(_graph, _then); });   // 等它那一下换完再换，不然两边还会再撞
                else Drop();
            }));
        }

        private static void After(int ms, Action act)
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            timer.Tick += (_, __) => { timer.Stop(); act(); };
            timer.Start();
        }

        /// <summary>
        /// 我们换上起手的那一刻，她原来那段动画正好也播完了：VPet 在后台照旧接着播它的下一段，把起手顶掉。
        /// 这不是有别的事，再播一次就是（一个姿势最多两次）。
        /// </summary>
        private bool Echo(GraphInfo graph, long at) =>
            _run.Step is PoseStep.Rise or PoseStep.Start && string.Equals(graph.Name, _was, StringComparison.OrdinalIgnoreCase)
            && at - _since < SayStart.EchoMs && _echoes++ < 2;

        private void Drop()
        {
            Interlocked.Increment(ref _ticket);
            _run = null;
            TellUp(false);
            if (_listening) _typing.Interrupted();
            _listening = false;
            _board.Hide();
            _hint.Show(null);
        }

        // ---------------- 看一眼 ----------------

        /// <summary>这句的字还在往外打。看不到气泡就按字数估（VPet 每 0.15 秒两个字）。</summary>
        private bool Typing() =>
            BubbleWatch.Typing(_host, _text) ?? (_host.Now - _spokeAt).TotalSeconds < 0.6 + (_text?.Length ?? 0) * 0.075;

        private IGraph Find(string name, GraphInfo.AnimatType part, GraphInfo.GraphType? type = null)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var list = Graphs.FindGraphs(name, part, _host.MW.Core.Save.Mode)?.Where(g => g != null && (type == null || g.GraphInfo.Type == type)).ToList();
            return list == null || list.Count == 0 ? null : list[Rnd.Next(list.Count)];
        }

        public void Dispose()
        {
            _host.Pet.GraphShown -= OnGraph;
            _watch.Stop();
            Drop();
            _board.Dispose();
        }
    }
}
