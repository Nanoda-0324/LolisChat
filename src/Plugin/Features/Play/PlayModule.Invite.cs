#nullable enable
using System;
using System.Security.Cryptography;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Features.Play;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.World;
using VPet_Simulator.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 她主动来叫他玩，和他打字答她。什么时候可以问、一天几次，规矩在 <see cref="PlayAsk"/>（一天模拟器用同一份）；
    /// 从想问到气泡画出来，中间每一步都再看一遍（<see cref="QuietReceipt"/>）。话真的说出来了，才开「来 / 不了」的卡片、才算问过。
    /// </summary>
    internal sealed partial class PlayModule
    {
        internal const string TurnTag = "play";
        private volatile Game? _asking;         // 她问了、他还没答的是哪种
        private volatile bool _answerable;      // 问完以后还没聊过别的：「好啊」「不了」算答她
        private string? _asked;                 // 她问的那句
        private string? _lastWhy;

        private void StartInvites()
        {
            _host.Events.UserSpoke += _ => _answerable = false;
            _host.Events.TurnCompleted += t => { if (t.Tag != TurnTag) _answerable = false; };   // 她问的那句自己也算一轮
            _host.Events.PetSaid += text => { if (text != _asked) _answerable = false; };
            _k.Heartbeat.Every("小游戏", TimeSpan.FromSeconds(30), _ => Tick());
        }

        private static Game Pick() => Games.All[RandomNumberGenerator.GetInt32(Games.All.Count)];

        /// <summary>每 30 秒：把玩完了的那一阵记进事件簿；看看要不要去叫他玩。</summary>
        private void Tick()
        {
            try { _desk.Flush(e => _k.Journal.Import(new[] { e })); }
            catch (Exception ex) { Log.Write("小游戏：这一阵没记进事件簿，下次再记 " + ex.Message); }
            if (!Allowed || !_desk.Played) return;
            bool go = _desk.ShouldAsk(Moment(), RandomNumberGenerator.GetInt32(10000) / 10000.0, out string? why);
            if (why != _lastWhy) { _lastWhy = why; if (why != null) SpeakLog.Write("叫他玩：先不问（" + why + "）"); }
            if (go) Invite(Pick());
        }

        private bool Allowed => On && Cfg.Invites && _host.ProactiveConfig.Enabled && _k.World.Current.InCharge;

        /// <summary>现在的情形。在界面线程上时，她在做什么是现看的；不在，用几秒前的。last：正要出第一个字，那时她已经在播说话的动作、气泡正要开。</summary>
        private PlayMoment Moment(bool last = false)
        {
            var now = _k.Clock.Now;
            var w = _k.World.Current;
            var main = _host.MW.Main;
            bool idle = !_host.MW.Dispatcher.CheckAccess() ? w.Activity == PetActivity.Idle
                : main.State == Main.WorkingState.Nomal && (last ? main.DisplayType?.Type is GraphInfo.GraphType.Say or GraphInfo.GraphType.Common or GraphInfo.GraphType.Default or GraphInfo.GraphType.Idel : PetSpeech.Interruptible(_host.MW));
            return new PlayMoment
            {
                Now = now,
                Allowed = Allowed,
                HasLines = _talk.Has(PlayCue.Ask),
                PetIdle = idle,
                CanSee = w.CanSee && !Desktop.IsFullscreen(),
                HeIsFree = _host.Focus?.Running != true && _host.Codemate?.Writing(now) != true,
                MayTalk = w.MayStart,
                NothingOpen = !SideCard.AnyOpen && !_host.Agent.Busy && (last || !_host.MW.Dispatcher.CheckAccess() || !BubbleWatch.Open(_host)),
                InMood = (_host.Morale?.Value ?? 0) >= MoraleBand.NormalFrom,
                SinceTalkMinutes = _host.Codemate?.SinceTalkMinutes(now) ?? 0,
            };
        }

        /// <param name="force">调试用：不看时候合不合适。</param>
        private void Invite(Game g, bool force = false)
        {
            string? WhyNot(bool last) => !On ? "关着" : _card.Open ? "正玩着" : force ? null : _desk.WhyNot(Moment(last));
            _k.Voice.Offer(new Utterance("叫他玩", _ =>
            {
                string? text = _talk.Take(PlayCue.Ask);
                if (text == null) { SpeakLog.Write("叫他玩：话还没写好"); return Task.FromResult<SpokenLine?>(null); }
                return Task.FromResult<SpokenLine?>(new SpokenLine(text)
                {
                    Mood = _host.Speech.CanAct("眼巴巴") ? "眼巴巴" : "盯着看",
                    Tag = TurnTag,
                    HistoryStub = $"［系统·叫他玩｜你闲着，想叫他一起玩{g.Name}］",
                    Receipt = new QuietReceipt(_host, "叫他玩", text, WhyNot, () => Asked(g, text)),
                });
            })
            {
                NeedsAwake = true,
                Yields = true,
                DropWhenUserSpeaks = true,
                StillValid = () => WhyNot(false) == null,
                Expires = _k.Clock.Now.AddMinutes(3),
                Dropped = why => SpeakLog.Write("叫他玩：这次作罢（" + why + "）"),
            });
        }

        /// <summary>气泡里第一个字画出来了：这才算问过，才开卡片等他。</summary>
        private void Asked(Game g, string text)
        {
            var now = _k.Clock.Now;
            _desk.Asked();
            // 算她说过话了；不等他回，没理也不算晾着她
            _host.Companion?.Loop.TurnDone(now);
            _host.Companion?.Loop.SheSpoke(now, proactive: false, _k.World.Current.CanSee);
            SpeakLog.Write("叫他玩：她说了「" + Txt.Brief(text, 40) + "」");
            Ui(() =>
            {
                if (!On || _card.Open) return;
                _asked = text;
                _asking = g;
                _answerable = true;
                _card.Ask(g);
                Wait(TimeSpan.FromMinutes(PlayAsk.WaitMinutes));
            });
        }

        /// <summary>等了两分钟没理。卡片正收着（他在全屏、她藏起来了）：他没看见，不算没玩成。</summary>
        private void Unanswered()
        {
            if (_card.Showing) { Answer(false); return; }
            SpeakLog.Write("叫他玩：卡片他没看见，收了，不算没玩成");
            Close();
        }

        /// <summary>他点了、打字答了，或者等了两分钟没理。</summary>
        private void Answer(bool yes)
        {
            if (_asking is not Game g) return;
            Answered(yes);
            if (yes) Begin(g, true);
        }

        private void Answered(bool yes)
        {
            Close();
            Task.Run(() => _desk.Answered(yes));
        }

        /// <summary>输入框里的一句：就是在叫她玩，或者在答她刚问的，在这里办，不发给模型；长句子里叫她玩的，开了局照样发给她。</summary>
        private bool Heard(string text)
        {
            if (!On) return false;
            if (PlayInvite.Read(text) is Game g) return Open(g);
            if (_asking != null && _answerable && PlayInvite.Answer(text) is bool yes) { Ui(() => Answer(yes)); return true; }
            if (PlayInvite.Overhear(text) is Game said)
            {
                SpeakLog.Write($"小游戏：听出他想玩{said.Name}，开一局；这句照样说给她听");
                _host.MW.Dispatcher.Invoke(() => Safe(() => { if (CannotPlay() == null) Start(said, talking: true); }));   // 等它开好：这句的实况里要有「正在玩」
            }
            return false;
        }
    }
}
