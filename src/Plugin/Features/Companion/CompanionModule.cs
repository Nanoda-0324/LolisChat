#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Companion;
using LolisChat.Features.Dialogue;
using LolisChat.Kernel;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.World;
// 旧插件里有个同名的 Presence 类，搬家期间用别名区分
using UserPresence = LolisChat.Kernel.World.Presence;
using LolisChat.Kernel.Time;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 陪伴：她自己找你说话、自己嘀咕，心气和开口欲随着你们之间的事涨落。规则都在 <c>Features/Companion</c>（不碰 VPet、有测试），
    /// 这里只做接线：
    /// · 每 30 秒（心跳）：从世界快照看他在不在、VPet 心情、她在干嘛 → 走一步心气和开口欲 → 交给搭话调度器决定开不开口。
    /// · 要开口：交给开口仲裁——主动搭话跑一整轮对话（带工具，长提示只给当次、历史里留一句短的），嘀咕走灵感服务（旁路、不带工具）。
    /// · 听：他说话（回她、夸她、凶她）、她那轮说完、她开活收工、VPet 冒出的结算台词。
    /// · 记：开口、嘀咕、心气换档写进事件簿；开口日志在 speak_log.txt。
    /// 设置在 proactive.json（2.0 迁移后进 settings.json 的 companion 节）；提示词 proactive_prompt.txt；状态 proactive_state.json。
    /// </summary>
    internal sealed partial class CompanionModule : ILolisModule
    {
        private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(30);

        private LolisChatPlugin _host = null!;
        private KernelHost _k = null!;
        private string _promptPath = "", _statePath = "";
        private StateFile<ProactiveState> _counts = null!;
        private MoraleDaysRecorder? _moraleDays;
        private FeelingPress _press = null!;
        private bool _countsUnread;
        private ProactiveConfig Cfg => _host.Settings.Proactive.Value.During(_k?.Hours.Here);
        private readonly Random _rand = new Random();
        private string? _lastReason;
        private DateTime _lastDriveSave = DateTime.MinValue, _lastDriveLog = DateTime.MinValue;

        public string Name => "陪伴";
        public ProactiveScheduler Scheduler { get; private set; } = null!;
        public ActivityLog Activity { get; private set; } = null!;
        public SpeakDrive Drive { get; } = new SpeakDrive();
        public Morale Morale { get; private set; } = null!;
        /// <summary>每一拍的规则（和一天模拟器共用）。</summary>
        public CompanionLoop Loop { get; private set; } = null!;

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            host.Companion = this;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，陪伴不启动");
            string dataDir = LolisChatPlugin.DataDir;
            SpeakLog.Path = LolisChatPlugin.DataFile("speak_log.txt");
            _promptPath = LolisChatPlugin.DataFile("proactive_prompt.txt");
            _statePath = LolisChatPlugin.DataFile("proactive_state.json");
            ProactivePrompts.EnsureFile(_promptPath);

            Activity = new ActivityLog(LolisChatPlugin.DataFile("activity_events.json"));
            _counts = ProactiveState.Open(_statePath);
            // 暂时读不到（被别的程序占着）：先从空的开始、不存盘，读到了再换上（见 Late）
            _countsUnread = !_counts.Ready;
            if (_countsUnread) SpeakLog.Write("搭话计数暂时读不到：先从零开始、不存盘，过一会儿再读");
            Scheduler = new ProactiveScheduler(_counts.Value, _k.Clock.Now) { Activity = Activity };

            // 心气：从上次存的接着来
            var st = Scheduler.State;
            Morale = new Morale(st.MoraleValue >= 0 ? st.MoraleValue : Cfg.Morale.Start, st.MoraleReason, st.LastUserTalk, st.Hurt, st.ContentMinutes);
            host.Morale = Morale;
            _press = host.FeelingPress = new FeelingPress(host, st.FeelingTaken);
            _press.Start();
            Morale.HurtChanged += OnHurt;
            host.CompanionStatus = StatusLine;
            Morale.FeelingDropped += DropVPetFeeling;
            _k.Journal.Added += OnReward;
            if (Morale.LiftToLine(Cfg.Morale)) SpeakLog.Write($"心气：没伤心却低着（旧版那时冷落半天就会低落），抬回 {Morale.Value:0}");
            // 每一拍的规则（心气、开口欲的涨速倍率、被晾着怎么算）都在 CompanionLoop 里，一天模拟器也用它
            Loop = new CompanionLoop(Scheduler, Drive, Morale, () => Cfg, () => _rand.NextDouble());
            Loop.Ignored += notCounted => SpeakLog.Write(!notCounted ? $"心气：主动说的话被晾着，{Morale.Value:0}"
                : !Cfg.Minds ? $"心气：主动说的那句他没回（「不理她会失落」关着，或者被动应答，不扣、不赌气），{Morale.Value:0}"
                // 他在全屏、人不在，或她睡着/在安静时段：不算被晾
                : $"心气：主动说的那句没算被晾（全屏、不在、睡着或安静时段），不扣心气、开口欲也不冷，{Morale.Value:0}");
            host.State.AddFragment(() => Morale.Word(Cfg.Morale));
            // 心气区间（最低、最高、大多时候）：每 30 秒记一笔，「她的一天」和回忆册读
            _moraleDays = new MoraleDaysRecorder(_k, () => Morale, () => Cfg.Morale.Enabled);
            host.MoraleRangeOf = day => _moraleDays.RangeOf(day)!;

            host.ExtraRules.Add(() => Cfg.Morale is { Enabled: true, HearTone: true } ? ToneTag.Rule : null);
            host.Events.UserSpoke += OnUserSpoke;
            host.Events.TurnCompleted += OnTurnCompleted;
            host.Events.Interacted += _ => Loop.Interacted(_k.Clock.Now);

            // 开口欲：从上次存的值接着涨；倍率 = 心气 × 各模块挂的（音乐，每拍算好交给 Loop）× 心情 × 深夜 × 他不在
            Drive.Restore(Scheduler.State.DriveValue, Scheduler.State.DriveColdUntil);
            host.SpeakDrive = Drive;
            host.Pet.WorkStarted += _ => { Loop.ActivityStarted(); SpeakLog.Write($"开口欲：开了一件活，+{Cfg.Drive.BumpActivityStart:0} → {Drive.Value:0}"); };
            host.Pet.WorkEnded += _ => { Loop.ActivityEnded(); SpeakLog.Write($"开口欲：活干完了，+{Cfg.Drive.BumpActivityEnd:0} → {Drive.Value:0}"); };
            host.Events.PetSaid += text => Activity.Observe(text);
            host.State.AddFragment(() => Activity.StateFragment(Cfg.ActivityEventLifeMinutes));

            _k.Heartbeat.Every("陪伴", CheckEvery, _ => Tick());
            _k.Console.Register("嘀咕", "嘀咕：马上让她自己嘀咕一句（走灵感服务和开口仲裁，花一个后台小请求）", _ =>
            {
                if (_k.Muse.RestingFor(Matter.Mutter) is string rest) return "没让她说：" + rest;
                OfferMonologue(_k.Clock.Now, 1);
                return "交给开口仲裁了，几秒后看气泡和开口日志";
            });
            _k.Console.Register("搭话", "搭话：马上让她主动找你说一句（跑一整轮对话，花一次主动开口）", _ =>
            {
                if (_k.Muse.RestingFor(Matter.Talk) is string rest) return "没让她说：" + rest;
                OfferInitiative(new ProactiveDecision { Kind = ProactiveKind.Idle, IdleMinutes = Math.Max(0, (_k.Clock.Now - Scheduler.LastActivity).TotalMinutes) }, _k.Clock.Now);
                return "交给开口仲裁了，跑完一轮对话后她会说出来";
            });
            var cfg = Cfg;
            Log.Write($"陪伴就绪：静默 {cfg.IdleMinutes} 分钟 + 抖动 0~{cfg.JitterMinutes}，冷却 {cfg.CooldownMinutes}，"
                + $"每日上限 {(cfg.DailyCap > 0 ? cfg.DailyCap.ToString() : "不限")}，最小间隔 {cfg.ProactiveMinGapMinutes}，"
                + $"分时段设置 {_k.Hours.Status() ?? "关"}，定点 {(cfg.TryScheduled(out _, out _) ? cfg.ScheduledTime : "关")}"
                + (cfg.Monologue.Enabled
                    ? $"；自言自语 心气{cfg.Monologue.LowMorale:0}/{cfg.Monologue.MidMorale:0}/{cfg.Monologue.HighMorale:0} → {cfg.Monologue.ChanceLow:P0}/{cfg.Monologue.ChanceMid:P0}/{cfg.Monologue.ChanceHigh:P0}，开口欲留 {cfg.Monologue.Keep:P0}，间隔 {cfg.Monologue.MinGapMinutes} 分钟"
                    : "；自言自语 关"));
        }

        // ---------------- 听 ----------------

        private void OnUserSpoke(string text)
        {
            var (answered, kind) = Loop.UserSpoke(_k.Clock.Now, text);
            if (!Cfg.Morale.Enabled) return;
            if (kind != null || answered)
                SpeakLog.Write($"心气：{(kind != null ? MoraleWhy.Of(kind) : (Drive.LastAnswerLate ? "他回来回了她之前主动说的那句（晚回也算）" : "他回了她主动说的那句"))}，{Morale.Value:0}");
        }

        private void OnTurnCompleted(TurnInfo t)
        {
            // 自理那轮是她自己在挑活、自言自语那轮不是对他说话：都不算聊过天（开口欲由嘀咕自己按 keep 降，不在这里清零）
            // 陪写代码、叫他玩那句说出口时自己结算过（不等他回），这里不再算一次
            if (t.Tag == SelfCareModule.TurnTag || t.Tag == Monologue.TurnTag || t.Tag == Codemate.TurnTag || t.Tag == PlayModule.TurnTag) return;
            Loop.TurnDone(t.At);
            if (t.Failed) return;
            if (Loop.Heard(_k.Clock.Now, t.Said, t.Tone) is string tone) SpeakLog.Write($"心气：她听出来的，{MoraleWhy.Of(tone)}，{Morale.Value:0}");
            bool own = t.Tag != null && t.Tag.StartsWith("proactive");
            var w = _k.World.Current;
            bool expectReply = w.MayStart && w.Activity != PetActivity.Sleeping;
            if (!own || !Speech.IsSilent(t.Reply)) Loop.SheSpoke(t.At, own, w.CanSee, expectReply);
        }

        /// <summary>她受了委屈，VPet 的心情也掉一点（比例 × 心情上限）。BeginInvoke：不在心气的锁里等 UI 线程。</summary>
        private void DropVPetFeeling(double ratio)
        {
            try
            {
                _host.MW.Dispatcher.BeginInvoke(new Action(() =>
                {
                    var s = _host.MW.Core.Save;
                    if (s == null || s.FeelingMax <= 0) return;
                    s.FeelingChange(-Math.Min(ratio * s.FeelingMax, s.Feeling));   // 减过头 VPet 会接着扣健康
                    _press.Press();
                    SpeakLog.Write($"心情：跟着心气 −{ratio:P0} → {Math.Min(1, s.Feeling / s.FeelingMax):P0}（{s.Feeling:0}/{s.FeelingMax:0}）");
                }));
            }
            catch { }
        }

        /// <summary>伤了心、被哄好了：马上存盘（崩了、重启了都不会自己好），VPet 的心情跟着压下去或者放开。</summary>
        private void OnHurt(bool hurt)
        {
            SpeakLog.Write(hurt ? $"心气：伤了心，{Morale.Value:0}（{Morale.Reason}）。不会自己好，要他哄" : $"心气：哄好了，{Morale.Value:0}");
            KeepMorale();
            SaveCounts();
            _host.MW.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (hurt) _press.Press(); else _press.Release();
                KeepMorale();
                Scheduler.Dirty = true;   // 压掉了多少也马上记下：不然这会儿崩了，哄好时还不回来
            }));
        }

        /// <summary>心气那几样抄进要存盘的状态里。</summary>
        private void KeepMorale()
        {
            var s = Scheduler.State;
            s.MoraleValue = Morale.Value;
            s.MoraleReason = Morale.Reason;
            s.LastUserTalk = Morale.LastUserTalk;
            s.Hurt = Morale.HurtState;
            s.ContentMinutes = Morale.ContentMinutes;
            s.FeelingTaken = _press.Taken;
        }

        /// <summary>启动时没读到的计数、心气、开口欲，这会儿读到了：从存的接着来。不然她忘了自己伤着心，这一回也什么都存不下。</summary>
        private void Late()
        {
            if (!_countsUnread || !_counts.TryReload()) return;
            var st = _counts.Value;
            Scheduler.Resume(st);
            if (st.MoraleValue >= 0) Morale.Resume(st.MoraleValue, st.MoraleReason, st.LastUserTalk, st.Hurt, st.ContentMinutes);
            Drive.Restore(st.DriveValue, st.DriveColdUntil);
            _press.Owe(st.FeelingTaken);
            _press.Press();
            _countsUnread = false;
            SpeakLog.Write($"搭话计数读到了，从存的接着来：心气 {Morale.Value:0}{(Morale.IsHurt ? "（还伤着心）" : "")}，开口欲 {Drive.Value:0}");
        }

        /// <summary>搭话计数存盘（还没读到就不存，见 <see cref="Late"/>）。</summary>
        /// <returns>没存上（文件被占着）返回 false，下一拍再存。</returns>
        private bool SaveCounts()
        {
            if (_countsUnread) return true;
            lock (Mutters) return _counts.Save();   // 嘀咕说出口时在别的线程上改这份列表
        }

        private List<string> Mutters => Scheduler.State.RecentMutterOpeners ??= new List<string>();

        // ---------------- 每 30 秒 ----------------

        private void Tick()
        {
            Late();
            var now = _k.Clock.Now;
            var w = _k.World.Current;
            double extra = 1;
            foreach (var f in _host.DriveRates) { try { extra *= f(Cfg.Drive); } catch { } }
            string? talk = _k.Hours.Wait(Matter.Talk);
            var step = Loop.Tick(new CompanionInputs
            {
                Now = now, Away = w.IsAway, IdleSeconds = w.IdleSeconds, Fullscreen = w.Fullscreen, Feeling = w.Feeling,
                PetState = PetStateWord(w.Activity), Busy = _muttering || _host.Agent.Busy || _host.Play?.Playing == true || w.Trip?.Watching == true, InCharge = w.InCharge && _host.ModelReady,   // 还没填密钥：不去试，也不算今天说过
                Quiet = !w.MayStart || talk != null, QuietRest = _k.Hours.Hush, ChatsLate = _host.ChatsLate(now), HushUntil = w.HushUntil, LineResting = _k.Muse.Resting, TalkRest = talk, MutterRest = _k.Hours.Wait(Matter.Mutter), ExtraRate = extra, Coding = w.Fullscreen ? null : _host.Codemate?.Now(now),   // 全屏打游戏时不去查前台是哪个程序

            });
            Narrate(step, now, w);
            if (step.BackAfterMinutes > 0) _host.Events.RaiseCameBack(step.BackAfterMinutes);
            var d = step.Decision;
            if (Scheduler.Dirty)
            {
                Scheduler.Dirty = false;
                if (!SaveCounts()) Scheduler.Dirty = true;
            }
            if (!d.Speak)
            {
                if (d.Reason != _lastReason) { _lastReason = d.Reason; SpeakLog.Write("主动搭话：暂不开口（" + d.Reason + "）"); }
                return;
            }
            _lastReason = null;
            if (d.Kind == ProactiveKind.Monologue) OfferMonologue(now, step.MonologueChance, d.Coding);
            else if (d.Kind == ProactiveKind.Coding) OfferCoding(d.Coding, now);
            else OfferInitiative(d, now);
        }

        /// <summary>搭话调度器认的桌宠状态写法（VPet 的 WorkingState 名字）。</summary>
        private static string PetStateWord(PetActivity a) => a switch
        {
            PetActivity.Sleeping => "Sleep",
            PetActivity.Traveling => "Travel",
            PetActivity.Working or PetActivity.Studying or PetActivity.Playing => "Work",
            PetActivity.Idle => "Nomal",
            _ => "Other",
        };

        /// <summary>
        /// 自言自语：不是说给他听的。不拼发言本的提醒（那些是对他说话的话头去重），不等他回、不算被晾着；
        /// 开口欲只降到 keep 成（嘀咕了还是会想找他说话）。走灵感服务（旁路：人设 + 最近几句 + 实况），补进历史（之后接得上）。
        /// 他正在写代码时（coding）：只带语气，不带最近几句和实况；冒气泡前他又动了手就不说，真说出口才记账。
        /// </summary>
        private void OfferMonologue(DateTime now, double chance, CodingNow? coding = null)
        {
            _muttering = true;
            var mc = Cfg.Monologue;
            double morale = Morale.Value;
            string mood = Monologue.Mood(morale, Cfg.Morale.LowStyle);
            string prompt = ProactivePrompts.Fill(ProactivePrompts.Load(_promptPath, ProactiveKind.Monologue), now, 0, null, mood);
            var recent = Mutters;
            string avoid;
            lock (recent) avoid = Monologue.AvoidHint(recent);
            if (avoid.Length > 0) prompt += "\n" + avoid;
            var on = Utterance.StillOn(() => Cfg.Enabled && Cfg.Monologue.Enabled && !Cfg.OnlyAsked);
            SpeakLog.Write($"自言自语：触发（心气 {morale:0}，几率 {chance:P0}{(Loop.Away ? "，他不在" : "")}，今日第 {Scheduler.State.TodayMonologue} 次）");

            _k.Voice.Offer(new Utterance("自言自语", async ct =>
            {
                _host.ReloadConfig();
                // 有的模型关了思考也会先想几句，给小了话没说出来就用光了
                var r = await _k.Muse.AskAsync(new MuseRequest(Monologue.TurnTag, prompt) { Shape = MuseShape.Mutter, WithState = coding == null, RecentChat = coding == null ? 8 : 0, MaxTokens = 400, Matter = Matter.Mutter }, ct).ConfigureAwait(false);
                if (!r.Ok) { SpeakLog.Write("自言自语调用失败：" + r.Error); return null; }
                if (r.Silent) { SpeakLog.Write("自言自语：她没出声"); return null; }
                SpeakLog.Write($"自言自语：想嘀咕「{Txt.Brief(r.Text, 40)}」" + avoid);
                void Said()
                {
                    Drive.Muttered(mc.Keep);
                    lock (recent) Monologue.Remember(recent, r.Text);
                    Scheduler.Dirty = true;
                    _k.Journal.Add(JournalKinds.Monologue, Txt.Brief(r.Text, 80));
                }
                if (coding != null) return _host.Codemate!.Line(coding, r.Text, r.Mood, Monologue.TurnTag, ProactivePrompts.MonologueStub, Said);
                return new SpokenLine(r.Text)
                {
                    Mood = r.Mood,
                    Tag = Monologue.TurnTag,
                    HistoryStub = ProactivePrompts.MonologueStub,
                    HistoryState = r.StateLine,
                    RequireHistory = true,   // 他正好在说话：不弹，免得顶掉他那边的气泡
                    Settle = said => { if (said) Said(); },   // 没说出口的不记：不算嘀咕过，下次也不用避开它
                };
            })
            {
                Key = "companion:monologue",
                Priority = VoicePriority.Mutter,
                Expires = now.AddMinutes(3),
                NeedsPresence = false,
                AllowInQuiet = true,
                DropWhenUserSpeaks = true,
                Yields = true,
                StillValid = () => on() && (coding == null || _host.Codemate!.Moved(coding) == null),
                Spoken = _ => _muttering = false,
                Dropped = why => { _muttering = false; SpeakLog.Write("自言自语：这次作罢（" + why + "）"); },
            });
        }

        /// <summary>有一句嘀咕还在排队、在想：开口欲要说出口了才降，这会儿先别又起一次搭话。</summary>
        private volatile bool _muttering;

        /// <summary>这一拍顺带发生的事写进开口日志和事件簿（他走了 / 回来了、心气换档、开口欲）；状态隔 5 分钟存一次。</summary>
        private void Narrate(CompanionStep s, DateTime now, WorldSnapshot w)
        {
            if (s.AwayChanged)
                SpeakLog.Write(Loop.Away ? "离开：他不在电脑前了（" + (w.Presence == UserPresence.ScreenOff ? "熄屏" : "好久没动键鼠") + "），心气掉得慢、开口少、多嘀咕" : "离开：他回到电脑前了");
            if (s.MoraleTo != null)
            {
                SpeakLog.Write($"心气：{s.MoraleFrom} → {s.MoraleTo}（{Morale.Value:0}）");
                _k.Journal.Add(JournalKinds.MoraleBand, $"心气 · {Morale.Plain(Cfg.Morale)}", new Dictionary<string, string> { ["value"] = Morale.Value.ToString("0") });
            }
            bool save = !Later.Within(_lastDriveSave, now, TimeSpan.FromMinutes(5));
            if (save) KeepMorale();
            var c = Cfg.Drive;
            if (s.DriveOff)
            {
                if (save) { _lastDriveSave = now; Scheduler.Dirty = true; }
                return;
            }
            if (s.ReturnedAfterMinutes > 0) SpeakLog.Write($"开口欲：他离开 {s.ReturnedAfterMinutes:0} 分钟后回来了，+{c.BumpReturn:0}");
            if (save)   // 她睡着也存：夜里缓回来的心气、涨的开口欲，断了电不能没了
            {
                _lastDriveSave = now;
                Scheduler.State.DriveValue = Drive.Value;
                Scheduler.State.DriveColdUntil = Drive.ColdUntil;
                Scheduler.Dirty = true;
            }
            if (PetStateWord(w.Activity) == "Sleep") return;
            if (!Later.Within(_lastDriveLog, now, TimeSpan.FromMinutes(10)) || s.Fired)
            {
                _lastDriveLog = now;
                SpeakLog.Write($"开口欲：{Drive.Value:0}（涨速 ×{s.Rate:0.##}，每分钟开口概率 {SpeakDrive.Probability(Drive.Value, c):P1}；心气 {Morale.Value:0}）" + (s.Fired ? (c.On ? " → 想开口" : " → 本来会开口（影子模式，不说）") : ""));
            }
        }

        /// <summary>聊天记录窗口输入框上面那行小字。</summary>
        private string StatusLine()
        {
            var c = Cfg;
            var w = _k.World.Current;
            double v = Drive.Value;
            string word = Morale.Plain(c.Morale);
            var sb = new System.Text.StringBuilder();
            sb.Append(c.OnlyAsked ? "被动应答" : Num.Format($"开口欲 {v:0}（每分钟 {SpeakDrive.Probability(v, c.Drive):P1}）"));
            sb.Append(Num.Format($" · 心气 {Morale.Value:0} {word}"));
            if (w.Feeling >= 0) sb.Append(Num.Format($" · 心情 {w.Feeling:P0}"));
            if (Loop.Away) sb.Append(w.Presence == UserPresence.ScreenOff ? " · 你已熄屏离开" : $" · 你离开了 {w.IdleSeconds / 60:0} 分钟");
            if (!c.OnlyAsked && _k.Clock.Now < Drive.ColdUntil) sb.Append($" · {Drive.ColdUntil:HH:mm} 前不太想开口");
            if (_host.Focus?.Describe() is string focus) sb.Append(" · " + focus);
            else if (w.HushUntil is DateTime hush) sb.Append($" · 安静到 {hush:HH:mm}");
            string? line = _host.Line?.Text();
            if (line != null) sb.Insert(0, "线路：" + line + " · ");
            return sb.ToString();
        }

        /// <summary>
        /// 别的领域在事件簿里记的奖励（委托完成、贴贴、心愿成真、委托过期……，见 <see cref="LolisChat.Kernel.Journal.Reward"/>）：
        /// 心气这一项归陪伴管。
        /// </summary>
        private void OnReward(LolisChat.Kernel.Journal.JournalEntry e)
        {
            try
            {
                Loop?.ApplyReward(Reward.From(e), e.Text);
            }
            catch (Exception ex) { Log.Write("陪伴：奖励没记上心气 " + ex.Message); }
        }

        public void Dispose()
        {
            if (_k != null) _k.Journal.Added -= OnReward;
            _moraleDays?.Dispose();
            try
            {
                if (Scheduler == null) return;
                Scheduler.State.DriveValue = Drive.Value;
                Scheduler.State.DriveColdUntil = Drive.ColdUntil;
                if (Morale != null) { Morale.HurtChanged -= OnHurt; KeepMorale(); }
                _press?.Stop();
                SaveCounts();
            }
            catch { }
        }
    }
}
