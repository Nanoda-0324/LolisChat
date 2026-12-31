using System;
using System.Globalization;
using System.IO;
using LolisChat.Core;
using LolisChat.Kernel;
using LolisChat.Kernel.Time;

namespace LolisChat.Features.Companion
{
    public enum ProactiveKind { None, Idle, Scheduled, Activity, Monologue, Coding }

    /// <summary>"活儿干完了"事件的来源（M2 的活动结算迁过来后接上；没接时为 null，这条线就不触发）。</summary>
    public interface IActivityEventSource
    {
        /// <summary>有没有 lifeMinutes 内、还没拿来搭过话的结算。</summary>
        bool HasFresh(double lifeMinutes);
        /// <summary>填进 {events} 的文字。</summary>
        string NudgeText(double lifeMinutes);
        /// <summary>这批事件已经拿来搭过话了。</summary>
        void MarkNudged(double lifeMinutes);
    }

    /// <summary>检查时刻的外部情况。由插件层采集，调度器本身不碰 VPet。</summary>
    public struct ProactiveEnv
    {
        /// <summary>VPet 当前选中的聊天接口是不是 LolisChat。不是就整套不动（他选了别的聊天接口）。</summary>
        public bool IsActiveApi;
        /// <summary>正在跑一轮对话，或者正和他玩着一局。</summary>
        public bool Busy;
        /// <summary>VPet 的 WorkingState 名：Nomal / Work / Sleep / Travel；拿不到为 null。</summary>
        public string PetState;
        /// <summary>线路都不通、正在歇着（一句「几点再试」）；能发请求是 null。歇着时先不挑话头：定点那句欠着，线路通了、还没过补的时限就补上。</summary>
        public string LineResting;
        /// <summary>分时段设置里，这会儿停用主动搭话（一句为什么）；能说是 null。定点那句是他定的，不看它。</summary>
        public string TalkRest;
        /// <summary>同上，自言自语。</summary>
        public string MutterRest;
        /// <summary>安静时段（一句为什么）；不在安静是 null。定点那句是他定的，不看它。</summary>
        public string QuietRest;
        /// <summary>开口欲这一轮摇中了（drive.mode = on 时代替静默/冷却/抖动）。</summary>
        public bool DriveWants;
        /// <summary>开口欲摇中后按心气又摇中了自言自语（monologue.enabled 关时永远 false）。</summary>
        public bool MonologueWants;
        /// <summary>他正在写代码、「陪写代码」开着：平常的搭话换成陪写，自言自语也要等他停手。不在写、开关关着是 null。</summary>
        public CodingNow Coding;
    }

    public sealed class ProactiveDecision
    {
        public ProactiveKind Kind;
        /// <summary>没开口时的原因（给日志用）。</summary>
        public string Reason;
        /// <summary>排队期间仍用原定点的截止时间，不重新开始计时。</summary>
        public DateTime? ScheduledUntil;
        public double IdleMinutes;
        /// <summary>Activity 时填进 {events} 的文字。</summary>
        public string Events;
        /// <summary>他正在写代码：陪写（或那时的自言自语）用；不在写是 null。</summary>
        public CodingNow Coding;
        public bool Speak => Kind != ProactiveKind.None;

        internal static ProactiveDecision Skip(string reason) => new ProactiveDecision { Kind = ProactiveKind.None, Reason = reason };
    }

    /// <summary>要跨重启保留的计数（旧版放在静态字段里，重启一次今天的计数就清零了）。</summary>
    public sealed class ProactiveState
    {
        public string TodayKey { get; set; }
        public int TodayCount { get; set; }
        public int TodayActivityNudge { get; set; }
        public DateTime LastProactive { get; set; } = DateTime.MinValue;
        public DateTime LastActivityNudge { get; set; } = DateTime.MinValue;
        public string LastScheduledKey { get; set; }
        public string ScheduledPendingKey { get; set; }
        public DateTime ScheduledPendingAt { get; set; } = DateTime.MinValue;
        public double DriveValue { get; set; }
        public DateTime DriveColdUntil { get; set; } = DateTime.MinValue;
        /// <summary>心气；-1 = 还没有（用配置里的起始值）。</summary>
        public double MoraleValue { get; set; } = -1;
        public string MoraleReason { get; set; }
        /// <summary>「心满意足」还剩多少分钟（见 <see cref="Morale.ContentMinutes"/>）。</summary>
        public double ContentMinutes { get; set; }
        /// <summary>她伤没伤心、晾了几天、凶了几次，见 <see cref="Hurt"/>；null = 还没有。</summary>
        public HurtState Hurt { get; set; }
        /// <summary>低落时从 VPet 心情里压掉了、还没还的，见 <see cref="FeelingHold"/>。</summary>
        public double FeelingTaken { get; set; }
        public DateTime LastUserTalk { get; set; } = DateTime.MinValue;
        public DateTime LastMonologue { get; set; } = DateTime.MinValue;
        public int TodayMonologue { get; set; }
        /// <summary>最近几句嘀咕的开头（去重用）。</summary>
        public System.Collections.Generic.List<string> RecentMutterOpeners { get; set; } = new System.Collections.Generic.List<string>();

        /// <summary>打开 proactive_state.json（读写规矩见 <see cref="StateFile{T}"/>）。</summary>
        public static StateFile<ProactiveState> Open(string path) =>
            new StateFile<ProactiveState>(path, JsonOptions.Data, Log.Write, s => s.RecentMutterOpeners ??= new System.Collections.Generic.List<string>());
    }

    /// <summary>
    /// 主动搭话的"什么时候开口"。纯逻辑：输入配置、时刻和外部情况，输出开不开口、哪一种。
    /// 决定开口时就把计数记上（与旧版一致：先记账再去调模型，模型失败也算用掉一次）。
    ///
    /// 三条线，按顺序检查，前一条接手了这一轮后面就不看：
    ///   1. 定点（scheduledTime）：到点记一笔"欠着"，满足最小间隔、不忙、3 分钟内没聊过就说；30 分钟内补不上作废。
    ///      不看安静时段、静默时长、睡觉（时间是他自己定的；睡着时就迷迷糊糊说一句，接着睡），不占每日上限。
    ///   2. 活动结算（activityNudge）：有新鲜结算事件、过了自己的冷却和上限、不在安静时段、没睡、（工作中需 allowWhenWorking）。
    ///   3. 普通（idle；他在写代码时换成陪写，多一道门）：上限、安静时段、静默时长、冷却 → 达标后随机抖动 0~jitter 分钟 → 不忙、没睡、（工作中需 allowWhenWorking）。
    /// 任何主动开口之间都要隔 proactiveMinGapMinutes（定点和活动两条线检查它；普通线的冷却本来就更长）。
    /// </summary>
    public sealed class ProactiveScheduler
    {
        /// <summary>定点搭话前至少静默这么久：刚聊过就别硬插一句。</summary>
        public const double ScheduledMinIdleMinutes = 3;
        /// <summary>定点被挡住后最多拖多久再补。</summary>
        public const double ScheduledMakeupWindowMinutes = 30;

        private readonly Func<double> _rand;
        private DateTime _dueAt = DateTime.MinValue;

        public ProactiveState State { get; private set; }
        /// <summary>启动时没读到、这会儿才读到的计数：换上接着数。</summary>
        public void Resume(ProactiveState state) { lock (_sync) State = state; }
        public IActivityEventSource Activity { get; set; }
        /// <summary>最近一次对话（他说话或她开口）的时刻。启动时算作刚聊过。</summary>
        public DateTime LastActivity { get; private set; }
        /// <summary>计数有变化，需要存盘。</summary>
        public bool Dirty { get; set; }

        public ProactiveScheduler(ProactiveState state, DateTime startedAt, Func<double> rand = null)
        {
            State = state ?? new ProactiveState();
            LastActivity = startedAt;
            var rng = new Random();
            _rand = rand ?? rng.NextDouble;
        }

        /// <summary>他说了话，或者她刚开过口。等待中的抖动作废。</summary>
        public void NoteActivity(DateTime at)
        {
            lock (_sync)
            {
                if (at > LastActivity || LastActivity - at >= TimeSpan.FromMinutes(1)) LastActivity = at;   // 早了一分钟以上（和 Later.Within 一个尺度）：时钟往回拨过，照新的算
                _dueAt = DateTime.MinValue;
            }
        }

        /// <summary>定时器线程调 Check，对话线程调 NoteActivity：两边共用一把锁。</summary>
        private readonly object _sync = new object();

        public ProactiveDecision Check(ProactiveConfig cfg, DateTime now, ProactiveEnv env)
        {
            lock (_sync) return CheckLocked(cfg, now, env);
        }

        private ProactiveDecision CheckLocked(ProactiveConfig cfg, DateTime now, ProactiveEnv env)
        {
            var pending = State.ScheduledPendingKey;
            if (pending != null && (!cfg.Enabled || !cfg.TryScheduled(out _, out _)
                || pending != State.TodayKey + " " + cfg.ScheduledTime.Trim())) ClearPending();
            if (!cfg.Enabled) return ProactiveDecision.Skip("配置里 enabled = false");
            if (!env.IsActiveApi) { _dueAt = DateTime.MinValue; return ProactiveDecision.Skip("当前聊天接口不是 LolisChat"); }

            NewDay(now);
            var d = CheckScheduled(cfg, now, env);
            if (d != null) return d;
            if (cfg.OnlyAsked) return ProactiveDecision.Skip("对话模式是「被动应答」");   // 定点那句是他自己定的，照说
            if (!cfg.Drive.On)
            {
                d = CheckActivity(cfg, now, env);
                if (d != null) return d;
            }
            return cfg.Drive.On ? CheckDrive(cfg, now, env) : CheckIdle(cfg, now, env);
        }

        /// <summary>这会儿不让说（安静一会儿）：定点那句到点了只记下。</summary>
        public void NoteDue(ProactiveConfig cfg, DateTime now, ProactiveEnv env)
        {
            lock (_sync)
            {
                if (!cfg.Enabled || !env.IsActiveApi || !cfg.TryScheduled(out int h, out int m)) return;
                NewDay(now);
                MarkDue(cfg, now, h, m);
            }
        }

        private void NewDay(DateTime now)
        {
            string today = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (State.TodayKey != today)
            {
                State.TodayKey = today;
                State.TodayCount = 0;
                State.TodayActivityNudge = 0;
                State.TodayMonologue = 0;
                State.ScheduledPendingKey = null;          // 不补昨天的定点
                State.ScheduledPendingAt = DateTime.MinValue;
                _dueAt = DateTime.MinValue;
                Dirty = true;
            }
        }

        private void MarkDue(ProactiveConfig cfg, DateTime now, int h, int m)
        {
            if (now.Hour != h || now.Minute != m) return;
            string dueKey = State.TodayKey + " " + cfg.ScheduledTime.Trim();
            if (State.LastScheduledKey == dueKey || State.ScheduledPendingKey == dueKey) return;
            State.ScheduledPendingKey = dueKey;
            State.ScheduledPendingAt = now;
            Dirty = true;
            SpeakLog.Write("定点搭话：到点，先记下（" + cfg.ScheduledTime + "）");
        }

        // 返回 null = 这条线不接手，交给下一条
        private ProactiveDecision CheckScheduled(ProactiveConfig cfg, DateTime now, ProactiveEnv env)
        {
            if (!cfg.TryScheduled(out int h, out int m)) return null;

            MarkDue(cfg, now, h, m);
            string key = State.ScheduledPendingKey;
            if (string.IsNullOrEmpty(key)) return null;
            if (State.LastScheduledKey == key)
            {
                ClearPending();
                return ProactiveDecision.Skip("今天的定点搭话已经说过了");
            }
            if ((now - State.ScheduledPendingAt).TotalMinutes > ScheduledMakeupWindowMinutes || State.ScheduledPendingAt - now > TimeSpan.FromMinutes(1))
            {
                ClearPending();
                SpeakLog.Write("定点搭话：耽搁超过 " + (int)ScheduledMakeupWindowMinutes + " 分钟，这条不补了");
                return null;
            }
            if (MinGapViolated(cfg.ScheduledGapMinutes, State.LastProactive, now))
                return ProactiveDecision.Skip("距上一次主动开口还不到 " + cfg.ScheduledGapMinutes + " 分钟，定点搭话等会儿补");
            if (env.Busy) return ProactiveDecision.Skip("正在说别的，或者正一起玩着（定点搭话等下一轮）");
            if (env.LineResting != null) return ProactiveDecision.Skip(env.LineResting + "（定点搭话等会儿补）");
            if (Later.Within(LastActivity, now, TimeSpan.FromMinutes(ScheduledMinIdleMinutes)))
                return ProactiveDecision.Skip("刚聊过，定点搭话等会儿补");

            State.LastScheduledKey = key;
            var until = State.ScheduledPendingAt.AddMinutes(ScheduledMakeupWindowMinutes);
            ClearPending();
            var decision = Fire(ProactiveKind.Scheduled, now, null);
            decision.ScheduledUntil = until.Date == now.Date ? until : now.Date.AddDays(1).AddTicks(-1);
            return decision;
        }

        private ProactiveDecision CheckActivity(ProactiveConfig cfg, DateTime now, ProactiveEnv env)
        {
            var src = Activity;
            if (src == null || !cfg.ActivityNudge) return null;
            if (QuotaExhausted(cfg.ActivityNudgeDailyCap, State.TodayActivityNudge)) return null;
            if (Later.Within(State.LastActivityNudge, now, TimeSpan.FromMinutes(cfg.ActivityNudgeCooldownMinutes))) return null;
            if (MinGapViolated(cfg.ProactiveMinGapMinutes, State.LastProactive, now)) return null;
            // 不看安静时段：安静时段是不让她半夜自己找话说；夜里还醒着干完一件活，多半是他让干的，顺口提一句合理。
            // 她要是睡着了照样不开口（下面那条）。
            if (!src.HasFresh(cfg.ActivityEventLifeMinutes)) return null;
            if ((env.TalkRest ?? Blocked(cfg, env)) != null) return null;

            string events = src.NudgeText(cfg.ActivityEventLifeMinutes);
            src.MarkNudged(cfg.ActivityEventLifeMinutes);
            State.LastActivityNudge = now;
            State.TodayActivityNudge++;
            return Fire(ProactiveKind.Activity, now, events);
        }

        private ProactiveDecision CheckIdle(ProactiveConfig cfg, DateTime now, ProactiveEnv env)
        {
            if (QuotaExhausted(cfg.DailyCap, State.TodayCount))
                return Reset("今天已经主动说过 " + State.TodayCount + " 次，到上限了");
            if (env.QuietRest != null) return Reset(env.QuietRest);
            if (Later.Within(LastActivity, now, TimeSpan.FromMinutes(cfg.IdleMinutes)))
                return Reset("距上次对话还不够静默时长");
            if (Later.Within(State.LastProactive, now, TimeSpan.FromMinutes(cfg.CooldownMinutes)))
                return Reset("距上次主动搭话还没过冷却时间");
            if (MinGapViolated(cfg.ProactiveMinGapMinutes, State.LastProactive, now))
                return Reset("距上一次主动开口还不到 " + cfg.ProactiveMinGapMinutes + " 分钟");

            // 抖动：达标后再随机等一会儿，免得"静默 30 + 冷却 60"咬合成整点报时。
            // 等待中途有人说话/进安静时段/到上限，上面的分支会把 _dueAt 清掉重摇。
            switch (JitterDecide(now, _dueAt, cfg.JitterMinutes, _rand, out _dueAt))
            {
                case JitterVerdict.StartWaiting: return ProactiveDecision.Skip("已达标，随机等到 " + _dueAt.ToString("HH:mm", CultureInfo.InvariantCulture) + " 再开口");
                case JitterVerdict.KeepWaiting: return ProactiveDecision.Skip("随机等待中（到 " + _dueAt.ToString("HH:mm", CultureInfo.InvariantCulture) + "）");
            }

            string blocked = env.TalkRest ?? Blocked(cfg, env) ?? CodingBlocked(env);
            if (blocked != null) return ProactiveDecision.Skip(blocked);

            State.TodayCount++;
            return FireSmallTalk(now, env);
        }

        /// <summary>开口欲接管普通搭话：只剩硬闸（上限、安静时段、最小间隔、忙、睡、工作），什么时候开口由骰子定。</summary>
        private ProactiveDecision CheckDrive(ProactiveConfig cfg, DateTime now, ProactiveEnv env)
        {
            if (env.QuietRest != null) return ProactiveDecision.Skip(env.QuietRest);
            string blocked = !env.DriveWants ? "开口欲还没到" : Blocked(cfg, env) ?? CodingBlocked(env);
            // 自言自语：不占每日上限和主动开口间隔，只看自己的间隔；不算对话（不动 LastActivity / LastProactive）
            if (env.MonologueWants && cfg.Monologue != null && cfg.Monologue.Enabled)
            {
                if (MinGapViolated(cfg.Monologue.MinGapMinutes, State.LastMonologue, now))
                    return ProactiveDecision.Skip("刚嘀咕过，还不到 " + cfg.Monologue.MinGapMinutes + " 分钟");
                if ((env.MutterRest ?? blocked) is string hush) return ProactiveDecision.Skip(hush);
                State.LastMonologue = now;
                State.TodayMonologue++;
                Dirty = true;
                return new ProactiveDecision { Kind = ProactiveKind.Monologue, IdleMinutes = (now - LastActivity).TotalMinutes, Coding = env.Coding };
            }
            if (QuotaExhausted(cfg.DailyCap, State.TodayCount))
                return ProactiveDecision.Skip("今天已经主动说过 " + State.TodayCount + " 次，到上限了");
            if (MinGapViolated(cfg.ProactiveMinGapMinutes, State.LastProactive, now))
                return ProactiveDecision.Skip("距上一次主动开口还不到 " + cfg.ProactiveMinGapMinutes + " 分钟");
            if ((env.TalkRest ?? blocked) is string why) return ProactiveDecision.Skip(why);
            State.TodayCount++;
            return FireSmallTalk(now, env);
        }

        /// <summary>他在写代码时的那道门（见 <see cref="Codemate.WhyNot"/>）：没开就这次不说，也不改说别的。不在写代码返回 null。</summary>
        private static string CodingBlocked(ProactiveEnv env) => env.Coding == null ? null : Codemate.WhyNot(env.Coding);

        /// <summary>平常的搭话；他在写代码时换成陪写那句。</summary>
        private ProactiveDecision FireSmallTalk(DateTime now, ProactiveEnv env)
        {
            var d = Fire(env.Coding == null ? ProactiveKind.Idle : ProactiveKind.Coding, now, null);
            d.Coding = env.Coding;
            return d;
        }

        /// <summary>开口前的硬闸：正说着别的、睡着、干活时不让开口。能开口返回 null。</summary>
        private static string Blocked(ProactiveConfig cfg, ProactiveEnv env) =>
            env.Busy ? "正在说别的，或者正一起玩着"
            : env.LineResting != null ? env.LineResting
            : env.PetState == "Sleep" ? "桌宠在睡觉"
            : env.PetState == "Work" && !cfg.AllowWhenWorking ? "桌宠在工作（想让它工作时也能开口，把 allowWhenWorking 改成 true）"
            : null;

        private ProactiveDecision Fire(ProactiveKind kind, DateTime now, string events)
        {
            double idle = (now - LastActivity).TotalMinutes;
            State.LastProactive = now;
            Dirty = true;
            NoteActivity(now);
            return new ProactiveDecision { Kind = kind, IdleMinutes = idle, Events = events };
        }

        private ProactiveDecision Reset(string reason)
        {
            _dueAt = DateTime.MinValue;
            return ProactiveDecision.Skip(reason);
        }

        private void ClearPending()
        {
            State.ScheduledPendingKey = null;
            State.ScheduledPendingAt = DateTime.MinValue;
            Dirty = true;
        }

        // ---- 纯函数（旧版三个测试工程测的就是它们） ----

        public enum JitterVerdict { Speak, StartWaiting, KeepWaiting }

        public static JitterVerdict JitterDecide(DateTime now, DateTime dueAt, double jitterMinutes, Func<double> nextUnit, out DateTime newDueAt)
        {
            newDueAt = dueAt;
            if (jitterMinutes <= 0) return JitterVerdict.Speak;
            if (dueAt == DateTime.MinValue)
            {
                double u = Math.Clamp(nextUnit(), 0, 0.999999);
                newDueAt = now.AddMinutes(u * jitterMinutes);
                return JitterVerdict.StartWaiting;
            }
            return now < dueAt ? JitterVerdict.KeepWaiting : JitterVerdict.Speak;
        }

        public static bool MinGapViolated(double minGapMinutes, DateTime last, DateTime now)
            => minGapMinutes > 0 && last != DateTime.MinValue && Later.Within(last, now, TimeSpan.FromMinutes(minGapMinutes));

        public static bool QuotaExhausted(int cap, int used) => cap > 0 && used >= cap;
    }
}
