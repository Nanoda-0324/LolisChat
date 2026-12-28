#nullable enable
using System;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows.Threading;
using LolisChat.Core;
using LolisChat.Features.Expression;
using LolisChat.Features.Play;
using LolisChat.Kernel;
using LolisChat.Kernel.Journal;
using VPet_Simulator.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 小游戏：和她猜拳、掷骰子（设置是「play」节）。菜单、「/猜拳」、跟她说「来猜拳」都到 <see cref="Open"/>。
    /// 规矩都在 Features/Play（<see cref="Match"/> 判输赢、<see cref="PlayDesk"/> 记账、<see cref="PlayPace"/> 多久说一句、<see cref="PlayLines"/> 她的话），
    /// 这里把它们接到桌面上：卡片、动作、说话、心气。她主动来叫他玩在 PlayModule.Invite.cs。
    /// 他点了才开的局，她说的话是当面回他，直接说，不排开口仲裁的队。
    /// </summary>
    internal sealed partial class PlayModule : ILolisModule
    {
        /// <summary>赢了、输了、平了各做什么动作：前面的装了动作包才有，后面的 VPet 自带。</summary>
        private static readonly string[] Won = { "骄傲", "欢呼", "转圈", "乐" }, Lost = { "委屈", "蹲下", "撇头" }, Tied = { "摊手", "思考" };
        /// <summary>没有动画时，亮出来之前等这么久；有动画的，最多等这么久（中途被摸了一下，动画就不会来报播完）。</summary>
        private static readonly TimeSpan Beat = TimeSpan.FromMilliseconds(650), AtMost = TimeSpan.FromSeconds(5);
        /// <summary>这么久没点，卡片自己收。</summary>
        private static readonly TimeSpan Forgotten = TimeSpan.FromMinutes(10);

        private readonly PlayPace _pace = new PlayPace();
        private LolisChatPlugin _host = null!;
        private KernelHost _k = null!;
        private PlayDesk _desk = null!;
        private PlayTalk _talk = null!;
        private PlayCard _card = null!;
        private DispatcherTimer _expire = null!;
        private Match? _match;
        private volatile string? _playing;   // 一局正打着时，实况里的那句（别的线程要看）
        private bool _hidden;    // 他出了手、还没亮：再点不算
        private bool _sheAsked;
        private string? _mine;   // 她刚在游戏里说的那句：气泡里还是它，就不算「正在跟他聊天」

        public string Name => "小游戏";
        private PlayConfig Cfg => _host.Settings.Play.Value;
        internal bool On => Cfg.Enabled;
        /// <summary>他和她玩过没有（一天模拟器用：没玩过，她不会来叫）。</summary>
        internal bool Played => _desk.Played;
        /// <summary>一局正打着：她这会儿不找别的话说。</summary>
        internal bool Playing => _playing != null;

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，小游戏不启动");
            _desk = new PlayDesk(new StateFile<PlayState>(_k.Layout.State("play.json"), JsonOptions.Data, m => Log.Write("小游戏：" + m), PlayState.Fix, keepBackup: true), () => _k.Clock.Now, DayTimeline.DayOf);
            _talk = new PlayTalk(host, _k);
            host.MW.Dispatcher.Invoke(() =>
            {
                _card = new PlayCard(host) { Move = i => Safe(() => Throw(i)), Again = () => Safe(() => Begin(_match?.Game ?? Games.All[0], false)), Quit = () => Safe(Quit), Yes = () => Safe(() => Answer(true)) };
                _expire = new DispatcherTimer();
                _expire.Tick += (_, __) => Safe(() => { if (_asking == null) Close(); else Unanswered(); });
            });
            host.InputInterceptors.Add(Heard);
            host.State.AddFragment(() => _asking is Game g ? $"你刚问他要不要玩{g.Name}，他还没答" : _playing ?? _desk.Fragment());
            host.Settings.Play.Changed += (_, c) => { if (!c.Enabled) Ui(Close); };
            StartInvites();
            host.Play = this;
            _k.Console.Register("小游戏", "小游戏 [猜拳 / 骰子 / 问]：玩过几局、今天发过几次心气、为什么不来叫他玩；写名字就开一局，写「问」就让她现在来叫他玩", Command);
            Log.Write($"小游戏就绪：{(On ? "开着" : "关着")}；{_desk.Describe()}");
        }

        private string Command(string[] args)
        {
            if (args.Length > 0 && args[0] == "问") { Invite(Pick(), force: true); return "交给开口仲裁了，几秒后看气泡（要先玩过一局、话写好了才有）"; }
            if (args.Length > 0) return Games.Named(args[0]) is Game g ? Open(g) ? "开了一局" + g.Name : "关着" : "没有这种";
            return (On ? "" : "（关着）") + _desk.Describe() + "；" + (_desk.WhyNot(Moment()) is string why ? "现在不来叫：" + why : "现在可以来叫");
        }

        private void Ui(Action a) => _host.MW.Dispatcher.BeginInvoke(new Action(() => Safe(a)));

        private static void Safe(Action a)
        {
            try { a(); }
            catch (Exception ex) { Log.Write("小游戏出错：" + ex); }
        }

        // ---------------- 一局 ----------------

        /// <summary>开一局。关着返回 false。任意线程。</summary>
        internal bool Open(Game g)
        {
            if (!On) return false;
            Ui(() => Start(g));
            return true;
        }

        private void Start(Game g, bool talking = false)
        {
            if (_card.Open && _match is { Over: false } m && m.Game == g) return;   // 正玩着这个
            bool asked = _asking != null;   // 她正问着，他自己从菜单开了：也算答应
            if (asked) Answered(true);
            _host.Pose?.Rise(null);   // 正蹲着画圈：先站起来再玩
            PetPlace.ComeOut(_host.MW.Main);
            Begin(g, asked, talking);
        }

        /// <summary>她这会儿能不能玩；不能就给他看一句。</summary>
        private string? CannotPlay()
        {
            var main = _host.MW.Main;
            return main.State == Main.WorkingState.Sleep ? "她睡着了"
                : main.State == Main.WorkingState.Travel ? "她出门了，等她回来再玩"
                : main.DisplayType?.Type is GraphInfo.GraphType.Raised_Dynamic or GraphInfo.GraphType.Raised_Static ? "先把她放下来再玩"
                : null;
        }

        /// <param name="talking">他那句正要说给她听，她自己会接：不另外说开场白。</param>
        private void Begin(Game g, bool sheAsked, bool talking = false)
        {
            if (!On) { Close(); return; }
            if (_host.Asleep?.Refuse("玩") == true) { Close(); return; }
            if (CannotPlay() is string why) { Close(); _host.Say("（" + why + "）"); return; }
            var now = _k.Clock.Now;
            _match = new Match(g, RandomNumberGenerator.GetInt32);
            _hidden = false;
            _sheAsked = sheAsked;
            _playing = _match.Fragment();
            _desk.Touch();
            _host.Events.RaiseInteracted("小游戏");
            _talk.Prepare();
            _card.Turn(_match, null);
            Wait(Forgotten);
            if (_pace.Opened(now, sheAsked) && !talking) Speak(PlayCue.Start, Array.Empty<string>());
        }

        /// <summary>他出手了：先记下这一回合，再等她把动作做完才亮。</summary>
        private void Throw(int move)
        {
            if (_match is not Match m || !On || _hidden || m.Play(move) is not Round r) return;
            _hidden = true;
            Wait(Forgotten);
            _pace.Played(_k.Clock.Now);
            _desk.Touch();
            _host.Events.RaiseInteracted("小游戏");
            _card.Suspense(m, move);
            bool shown = false;
            // played：她那段动画正好播完（不是等到了时间）；bare：「准备猜拳」单独关着，直接出拳
            void Show(bool played, bool bare = false)
            {
                var main = _host.MW.Main;
                if (shown || _match != m)   // 动画播完了、等到了时间，先到的算；中间收了卡片、开了新的一局：不亮了
                {
                    if (played && !FoodShow.On(main)) main.DisplayToNomal();
                    return;
                }
                shown = true;
                // 她出的那一下也有动画（石头、剪刀、布）：接着播，播完再有反应
                bool more = (played || bare) && _host.Speech.Perform(m.Game.Faces[r.Hers].Graph, () => { main.DisplayToNomal(); Ui(() => React(m, r)); }, chain: true);
                if (played && !more && !FoodShow.On(main)) main.DisplayToNomal();
                Reveal(m, r);
                if (!more) React(m, r);
            }
            Spoken(() =>
            {
                if (_match == m) After(_host.Speech.Perform(m.Game.Graph, () => Ui(() => Show(true)), chain: Showing(m.Game) || _host.Speech.CanDrop) ? AtMost : Beat, () => Show(false, LowArt.Switches.Off(m.Game.Graph, LowArt.Low(_host.MW)) && _host.Speech.CanDrop));
            });
        }

        /// <summary>她正要开口：等那句话冒出来再动，不然话就没了（起手不到一秒，最多等一秒半）。</summary>
        private void Spoken(Action then, int tries = 15)
        {
            if (tries > 0 && _host.Speech.Opening) After(TimeSpan.FromMilliseconds(100), () => Spoken(then, tries - 1));
            else then();
        }

        /// <summary>她还伸着上一回合那只手：他手快，直接接着晃。</summary>
        private bool Showing(Game g) => _host.MW.Main.DisplayType?.Name is string name && g.Faces.Any(f => string.Equals(f.Graph, name, StringComparison.OrdinalIgnoreCase));

        private void After(TimeSpan wait, Action then)
        {
            var t = new DispatcherTimer { Interval = wait };
            t.Tick += (_, __) => { t.Stop(); Ui(then); };
            t.Start();
        }

        private void Reveal(Match m, Round r)
        {
            _hidden = false;
            _playing = m.Over ? null : m.Fragment();
            if (!m.Over) { _card.Turn(m, r); return; }
            _card.Result(m, r);
            if (m.Settle() is not MatchResult done) return;
            bool asked = _sheAsked;
            _sheAsked = false;   // 「再来一局」是他要的
            Task.Run(() =>
            {
                try
                {
                    if (_desk.Finished(done, asked)) _k.Journal.Add(JournalKinds.PlayReward, "一起玩 · " + m.Game.Name, new Reward { Morale = PlayLog.Morale, Why = MoraleWhy.Together }.ToData());
                    Log.Write($"小游戏：{m.Game.Name} {done.His}:{done.Hers}，{(done.HeWon ? "他" : "她")}赢");
                }
                catch (Exception ex) { Log.Write("小游戏：这一局没记上 " + ex.Message); }
            });
        }

        private void React(Match m, Round r)
        {
            if (_match != m || !ReferenceEquals(m.Rounds[^1], r)) return;   // 他手快，已经在下一回合了
            if (r.Winner == Side.Tie) Speak(PlayCue.Tied, Tied);
            else if (m.Over) Speak(m.HerWins > m.HisWins ? PlayCue.SheWon : PlayCue.SheLost, m.HerWins > m.HisWins ? Won : Lost);
        }

        /// <summary>说一句、做个动作（干着活也停下手做，做完接着干）。正跟他聊着天就都不做；没到该说的时候、话还没写好，只做动作。</summary>
        private void Speak(PlayCue cue, string[] acts)
        {
            if (_host.Agent.Busy || BubbleWatch.Open(_host) && (_mine == null || BubbleWatch.Typing(_host, _mine) == null)) return;
            var now = _k.Clock.Now;
            string? line = cue == PlayCue.Start || _pace.May(cue, now) ? _talk.Take(cue) : null;
            if (line == null) { _host.Speech.React(acts); return; }
            _pace.Said(cue, now);
            _mine = line;
            _host.Replay?.Skip(line);   // 过了这会儿就没意思了，不补给他看
            _host.Speech.Say(line, _host.Speech.Choose(acts));
        }

        // ---------------- 收 ----------------

        private void Wait(TimeSpan time)
        {
            _expire.Stop();
            _expire.Interval = time;
            _expire.Start();
        }

        /// <summary>点了 ×、「收起」、「不了」。没玩完的那局不算。</summary>
        private void Quit()
        {
            if (_asking != null) Answer(false);
            else Close();
        }

        private void Close()
        {
            _expire.Stop();
            _asking = null;
            _match = null;
            _playing = null;
            _card.Close();
        }

        public void Dispose()
        {
            _host.Play = null;
            try { _host.MW.Dispatcher.Invoke(() => { Close(); _card.Dispose(); }); } catch { }
        }
    }
}
