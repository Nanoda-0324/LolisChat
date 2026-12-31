#nullable enable
using System;
using System.Collections.Generic;
using LolisChat.Core;
using LolisChat.Kernel.Journal;

namespace LolisChat.Features.Companion
{
    /// <summary>陪伴每一拍要知道的外面的事（陪伴模块从世界快照里取，一天模拟器从剧本里取）。</summary>
    public sealed class CompanionInputs
    {
        public DateTime Now { get; init; }
        /// <summary>他不在电脑前（熄屏，或好久没动键鼠）。</summary>
        public bool Away { get; init; }
        public double IdleSeconds { get; init; }
        public bool Fullscreen { get; init; }
        /// <summary>VPet 心情比例（0~1；读不到是 -1）。</summary>
        public double Feeling { get; init; } = -1;
        /// <summary>VPet 的状态名：Nomal / Work / Sleep / Travel / Other。</summary>
        public string PetState { get; init; } = "Nomal";
        /// <summary>正在跑一轮对话，或者正和他玩着一局。</summary>
        public bool Busy { get; init; }
        /// <summary>VPet 选的聊天接口是 LolisChat。</summary>
        public bool InCharge { get; init; } = true;
        /// <summary>安静时段（或者他让她安静一会儿、分时段设置停用了主动搭话）：心气不算被冷落。</summary>
        public bool Quiet { get; init; }
        /// <summary>在安静时段里（一句为什么）；不在是 null。和上面那个分开：他让她安静一会儿不算这个。</summary>
        public string? QuietRest { get; init; }
        /// <summary>跨年夜陪他熬着：安静时段照样来说话，深夜话也不变少。</summary>
        public bool ChatsLate { get; init; }
        /// <summary>他让她安静一会儿，到几点；没有是 null。</summary>
        public DateTime? HushUntil { get; init; }
        /// <summary>线路都不通、正在歇着：一句「几点再试」（先不主动开口）；能发请求是 null。</summary>
        public string? LineResting { get; init; }
        /// <summary>分时段设置里这会儿停用主动搭话、停用自言自语：一句为什么；能说是 null。</summary>
        public string? TalkRest { get; init; }
        public string? MutterRest { get; init; }
        /// <summary>别的模块挂的开口欲倍率乘起来（放歌之类；1 = 不影响）。</summary>
        public double ExtraRate { get; init; } = 1;
        /// <summary>他正在写代码、「陪写代码」开着；不然是 null。</summary>
        public CodingNow? Coding { get; init; }
    }

    /// <summary>这一拍走完的结果：要不要开口（给搭话调度器决定的），以及顺带发生的事（日志用）。</summary>
    public sealed class CompanionStep
    {
        public ProactiveDecision Decision { get; internal set; } = ProactiveDecision.Skip("");
        /// <summary>开口欲这拍摇中了。</summary>
        public bool Fired { get; internal set; }
        /// <summary>摇中了，又按心气摇了一次「嘀咕」：嘀咕的几率。</summary>
        public double MonologueChance { get; internal set; }
        /// <summary>开口欲这拍的涨速倍率。</summary>
        public double Rate { get; internal set; }
        /// <summary>开口欲关着（drive.mode = off）。</summary>
        public bool DriveOff { get; internal set; }
        /// <summary>他「在不在」这拍变了。</summary>
        public bool AwayChanged { get; internal set; }
        /// <summary>他离开好久又回来了：离开了几分钟（开口欲加了一点）；没回来是 0。</summary>
        public double ReturnedAfterMinutes { get; internal set; }
        /// <summary>他这拍回来了，离开了几分钟（<see cref="Absence"/>：跟开口欲开不开无关，电脑睡过去也算，全屏看片不算）；没有是 0。</summary>
        public double BackAfterMinutes { get; internal set; }
        /// <summary>心气换档了：从哪个词换成哪个词（第一拍不算换档）。</summary>
        public string? MoraleFrom { get; internal set; }
        public string? MoraleTo { get; internal set; }
        /// <summary>他让她安静一会儿，这拍没交给调度器。</summary>
        public bool Hushed { get; internal set; }
    }

    /// <summary>
    /// 陪伴每一拍的规则（纯逻辑，每 30 秒一拍）：心气走一步 → 他离开好久回来了加一点开口欲 → 开口欲涨一步、摇骰子
    /// → 摇中了按心气再摇要不要嘀咕 → 交给搭话调度器（上限、安静时段、间隔、她忙不忙）定开不开口。
    /// 也管「他说了话」「她说完一轮」「被晾着」这几件事对心气和开口欲的影响。
    /// 陪伴模块用真的世界调它，一天模拟器用假的时钟和剧本调它——两边走的是同一套规则。
    /// </summary>
    public sealed class CompanionLoop
    {
        public static readonly TimeSpan Every = TimeSpan.FromSeconds(30);

        private readonly Func<ProactiveConfig> _cfg;
        private readonly Func<double> _rand;
        private DateTime _now;
        private bool _away;
        private double _feel = -1;
        private double _extraRate = 1;
        private double _lastIdleSeconds;
        private readonly Absence _absence = new Absence();
        private string? _lastWord;
        private bool _driveWasOff;
        private volatile bool _unseen;
        private volatile bool _quiet, _late;
        private volatile bool _sleeping;

        public CompanionLoop(ProactiveScheduler scheduler, SpeakDrive drive, Morale morale, Func<ProactiveConfig> config, Func<double>? rand = null)
        {
            Scheduler = scheduler;
            Drive = drive;
            Morale = morale;
            _cfg = config;
            var rng = new Random();
            _rand = rand ?? rng.NextDouble;
            // 他多半没看见那句、或者「不理她会失落」关着：被晾着也不赌气（开口欲不冷）
            drive.Unseen = () => _unseen || !_cfg().Minds;
            drive.Ignored += OnIgnored;
            // 开口欲的涨速倍率 = 心气 × 别的模块挂的（放歌）× 心情 × 深夜 × 他不在
            drive.AddRate(() => morale.Rate(_cfg().Morale));
            drive.AddRate(() => _extraRate);
            drive.AddRate(MoodAndNightRate);
        }

        public ProactiveScheduler Scheduler { get; }
        public SpeakDrive Drive { get; }
        public Morale Morale { get; }

        /// <summary>他现在不在电脑前（上一拍取的）。</summary>
        public bool Away => _away;

        /// <summary>她主动说的那句，他是不是多半没看见（说的时候或之后他在全屏、人不在）：没看见就不算被晾着。</summary>
        public bool Unseen { get => _unseen; set => _unseen = value; }

        /// <summary>主动说的话等太久没人回：参数 = 不算被晾（他多半没看见，或者「不理她会失落」关着），心气不扣。</summary>
        public event Action<bool>? Ignored;

        private void OnIgnored()
        {
            if (_unseen || !_cfg().Minds) { Ignored?.Invoke(true); return; }
            Morale.Ignored(_cfg().Morale);
            Ignored?.Invoke(false);
        }

        public CompanionStep Tick(CompanionInputs i)
        {
            var cfg = _cfg();
            var r = new CompanionStep();
            _now = i.Now;
            _extraRate = i.ExtraRate;
            _quiet = i.Quiet;
            _late = i.ChatsLate;
            _sleeping = i.PetState == "Sleep";
            bool wasAway = _away;
            _away = i.Away;
            r.AwayChanged = wasAway != _away;
            _feel = i.Feeling;
            r.BackAfterMinutes = _absence.Step(i.Now, i.IdleSeconds, i.Fullscreen, Every.TotalSeconds * 2);

            // 心气跟开口欲开不开无关，每拍都走（他好几个小时不说话就往下掉；安静时段、安静一会儿不算冷落；夜里睡着时慢慢缓回来）
            Morale.Style = MoraleStyle.Normalize(cfg.Morale.LowStyle);
            if (cfg.Morale.Enabled) Morale.Step(i.Now, cfg.Morale, i.Quiet, _away, _feel, nightSleep: _sleeping && i.QuietRest != null,
                reachable: i.InCharge && !i.Fullscreen && !_sleeping && i.PetState != "Travel", asleep: _sleeping, minds: cfg.Minds);   // 「安静一会儿」不算夜里，所以不看 i.Quiet
            string word = Morale.Word(cfg.Morale) ?? "平常";
            if (word != _lastWord)
            {
                if (_lastWord != null) { r.MoraleFrom = _lastWord; r.MoraleTo = word; }
                _lastWord = word;
            }

            bool wants = false;
            var c = cfg.Drive;
            r.DriveOff = c == null || cfg.OnlyAsked || string.Equals(c.Mode, "off", StringComparison.OrdinalIgnoreCase);   // 被动应答：开口欲停着，换回来从头攒
            if (r.DriveOff) _driveWasOff = true;
            else
            {
                if (_driveWasOff) { _driveWasOff = false; Drive.Resume(i.Now); }
                // 他离开 awayMinutes 以上又动了键鼠 = 回来了
                if (_lastIdleSeconds >= c!.AwayMinutes * 60 && i.IdleSeconds < Every.TotalSeconds * 2)
                {
                    Drive.Bump(c.BumpReturn, c);
                    r.ReturnedAfterMinutes = _lastIdleSeconds / 60;
                }
                _lastIdleSeconds = i.IdleSeconds;
                // 等他回的这段时间里只要进过全屏、人走开了、她睡着了或进了安静时段，就当他没看见那句（不扣心气、不赌气）
                if (Drive.AwaitingSince != DateTime.MinValue && !_unseen && (_away || i.Fullscreen || i.Quiet || i.PetState == "Sleep")) _unseen = true;
                r.Rate = Drive.Step(i.Now, c);
                if (i.PetState != "Sleep")   // 睡着时不掷（开口欲照涨，醒了更想说）
                {
                    bool fire = Drive.Roll(Every.TotalMinutes, c);
                    r.Fired = fire;
                    if (fire && c.Shadow) Drive.SheSpoke(i.Now, false, c);
                    wants = fire && c.On;
                }
            }

            var env = new ProactiveEnv { Busy = i.Busy, IsActiveApi = i.InCharge, PetState = i.PetState, LineResting = i.LineResting, TalkRest = i.TalkRest, MutterRest = i.MutterRest, DriveWants = wants, Coding = i.Coding, QuietRest = i.ChatsLate ? null : i.QuietRest };
            if (wants)
            {
                r.MonologueChance = Monologue.Chance(Morale.Value, cfg.Monologue, _away);
                env.MonologueWants = r.MonologueChance > 0 && _rand() < r.MonologueChance;
            }
            // 他让她安静一会儿：主动搭话、嘀咕、定点那句都先不说（开口欲照涨，安静完再说）
            if (i.HushUntil is DateTime hush)
            {
                r.Hushed = true;
                Scheduler.NoteDue(cfg, i.Now, env);   // 定点那句到点了先记着，安静完还在补说的时间里就补
                r.Decision = ProactiveDecision.Skip($"他让她安静一会儿（到 {hush:HH:mm}）");
                return r;
            }
            r.Decision = Scheduler.Check(cfg, i.Now, env);
            return r;
        }

        /// <summary>他跟她说了一句：搭话计时清零；回的是她主动说的那句就算回了；心气看夸 / 凶。返回（算不算回了她，夸 / 凶 / null）。</summary>
        public (bool answered, string? kind) UserSpoke(DateTime now, string text)
        {
            var cfg = _cfg();
            Scheduler.NoteActivity(now);
            bool answered = Drive.UserSpoke(now, cfg.Drive);
            if (!cfg.Morale.Enabled) return (answered, null);
            string? kind = Morale.UserSaid(text, now, cfg.Morale);
            if (answered) Morale.Answered(cfg.Morale, Drive.LastAnswerLate);
            lock (_words)
            {
                _words.Add(((text ?? "").Trim(), kind));
                if (_words.Count > 20) _words.RemoveAt(0);
            }
            return (answered, kind);
        }

        /// <summary>他说过、她还没回的话，词表当场认成了什么：她回的时候也听出同一种，不重复算。</summary>
        private readonly List<(string text, string? kind)> _words = new List<(string, string?)>();

        /// <summary>她回他这几句时听出来的口气（<see cref="ToneTag"/>；没写是 null）。返回这次算进去的；词表已经算过、不用算的是 null。</summary>
        public string? Heard(DateTime now, IReadOnlyList<string> said, string? tone)
        {
            bool counted = false;
            lock (_words)
                foreach (string s in said)
                {
                    int at = _words.FindIndex(w => w.text == s);
                    if (at < 0) continue;
                    counted |= _words[at].kind == tone;
                    _words.RemoveAt(at);
                }
            var c = _cfg().Morale;
            return tone == null || counted || said.Count == 0 || !c.Enabled || !c.HearTone ? null : Morale.Heard(tone, now, c);
        }

        /// <summary>
        /// 他和她一起做了点什么、没说话（玩小游戏）：搭话计时清零，「好久没说话」重新算。不算聊天（不加心气）；
        /// 她之前主动说的那句，不算他回了，也不再算被晾着。
        /// </summary>
        public void Interacted(DateTime now)
        {
            Scheduler.NoteActivity(now);
            Drive.Accompanied();
            Morale.Accompanied(now);
            if (Drive.AwaitingSince != DateTime.MinValue) _unseen = true;
        }

        /// <summary>一轮对话结束（他发起的或她主动的，挑活、嘀咕那种不算）：算聊过天。</summary>
        public void TurnDone(DateTime at) => Scheduler.NoteActivity(at);

        /// <summary>她真的说出口了：proactive = 她主动开的口；canSee = 那时他看得见；expectReply 为 null 时按上一拍是否睡着/安静时段定。</summary>
        public void SheSpoke(DateTime at, bool proactive, bool canSee, bool? expectReply = null)
        {
            bool awaitReply = proactive && (expectReply ?? (!_sleeping && !_quiet));
            if (proactive) _unseen = !canSee || !awaitReply;
            Drive.SheSpoke(at, proactive, _cfg().Drive, awaitReply);
        }

        /// <summary>开活 / 收工：开口欲加一点（干完活有话想说）。</summary>
        public void ActivityStarted() { var c = _cfg().Drive; Drive.Bump(c.BumpActivityStart, c); }
        public void ActivityEnded() { var c = _cfg().Drive; Drive.Bump(c.BumpActivityEnd, c); }

        /// <summary>别的领域经事件簿（或一天模拟器）送来的奖励：心气这一项归陪伴管（Treat / Reward / Letdown）。</summary>
        public void ApplyReward(Reward? r, string fallbackWhy = "")
        {
            if (r == null || (r.Morale == 0 && !r.Treat)) return;
            var mc = _cfg().Morale;
            if (!mc.Enabled) return;
            string why = r.Why ?? fallbackWhy;
            if (r.Treat) Morale.Treat(mc, why, r.Level);
            else if (r.Morale > 0) Morale.Reward(mc, r.Morale, why);
            else if (_cfg().Minds) Morale.Letdown(mc, -r.Morale, why);
        }

        /// <summary>心情 × 深夜（22 点到 7 点）× 他不在。</summary>
        private double MoodAndNightRate()
        {
            var c = _cfg().Drive;
            double r = 1;
            int h = _now.Hour;
            if ((h >= 22 || h < 7) && !_late) r *= c.NightRate;
            if (_away) r *= c.AwayRate;
            if (_feel >= 0.8) r *= c.HighMoodRate;
            else if (_feel >= 0 && _feel < 0.4) r *= c.LowMoodRate;
            return r;
        }
    }
}
