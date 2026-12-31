#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Time;

namespace LolisChat.Kernel.Diagnostics
{
    /// <summary>一天模拟器里这一拍的世界：剧本说他在不在、她睡没睡、在不在干活。</summary>
    public sealed class SimWorld
    {
        public DateTime Now { get; internal set; }
        /// <summary>他在电脑前、看得见她。</summary>
        public bool Present { get; internal set; }
        /// <summary>他多久没动键鼠了。</summary>
        public double IdleSeconds { get; internal set; }
        /// <summary>他正对着编辑器写代码（剧本的 <see cref="DayScript.Desk"/> 给了才会有）。</summary>
        public bool Coding { get; internal set; }
        public bool PetSleeping { get; internal set; }
        /// <summary>她在干活（工作、学习、玩）。</summary>
        public bool PetWorking { get; internal set; }
        /// <summary>这一拍她刚开了一件活 / 刚收工。</summary>
        public bool ActivityStarted { get; internal set; }
        public bool ActivityEnded { get; internal set; }
        /// <summary>安静时段。</summary>
        public bool Quiet { get; internal set; }
        /// <summary>他这会儿说的这句是在夸她。</summary>
        public bool Praised { get; internal set; }
        /// <summary>VPet 心情比例。</summary>
        public double Feeling { get; internal set; } = 0.7;
        public Random Rng { get; internal set; } = new Random(1);
    }

    /// <summary>时间线上的一件事。</summary>
    public sealed class SimEvent
    {
        public DateTime At { get; init; }
        /// <summary>「开口」「嘀咕」「委托」「报喜」「他说话」「他回了」「开活」「心气」……</summary>
        public string Kind { get; init; } = "";
        public string Text { get; init; } = "";
        /// <summary>这件事要花一次请求：账本里的哪个来源（按那个来源的平均花费估钱）；不花钱是 null。</summary>
        public string? CostTag { get; init; }
        /// <summary>她这句是对他说的、等他回（他在的话剧本按几率回她）。</summary>
        public bool WantsReply { get; init; }
        /// <summary>他和她一起做了点什么、没说话（玩小游戏）：算理过她。</summary>
        public bool Together { get; init; }
        /// <summary>这件事附带的奖励或惩罚（跟事件簿里的 Reward 同一套规则）；没有是 null。</summary>
        public Reward? Reward { get; init; }
    }

    /// <summary>一天模拟器里的一块（陪伴、小委托……各出一块，用的都是真规则）。</summary>
    public interface ISimPart
    {
        /// <summary>走一拍（30 秒）：要说话、出委托就往 events 里加。</summary>
        void Tick(SimWorld w, IList<SimEvent> events);

        /// <summary>他跟她说了一句（剧本里他主动找她，或者回她的话）。</summary>
        void UserSpoke(SimWorld w);

        /// <summary>这一拍产生了事件（别的部件发出的奖励走这里，跟真运行的事件簿一样）。</summary>
        void OnEvent(SimEvent e) { }
    }

    /// <summary>排在最前面，每拍把一只假时钟拨到剧本的时间：给那些自己看钟的真规则用（分时段设置）。</summary>
    public sealed class SimClock : ISimPart
    {
        private readonly ManualClock _clock;
        public SimClock(ManualClock clock) { _clock = clock; }
        public void Tick(SimWorld w, IList<SimEvent> events) => _clock.Set(w.Now);
        public void UserSpoke(SimWorld w) { }
    }

    /// <summary>剧本：他一天里什么时候在电脑前、多爱找她说话、她说话他回不回；她几点睡、自己找不找事做。</summary>
    public sealed class DayScript
    {
        public string Name { get; init; } = "";
        /// <summary>他在电脑前的时间段（几点到几点，可以带小数：20.5 = 20:30；过了 24 点写 25 这样）。</summary>
        public IReadOnlyList<(double from, double to)> AtComputer { get; init; } = Array.Empty<(double, double)>();
        /// <summary>他在电脑前时，每小时自己找她说几次话。</summary>
        public double ChatsPerHour { get; init; } = 0.5;
        /// <summary>她主动说话、他看得见的时候，回她的几率。</summary>
        public double ReplyChance { get; init; } = 0.7;
        /// <summary>他说的话里，夸她的占多少。</summary>
        public double PraiseChance { get; init; }
        /// <summary>他在电脑前时，每小时摸她几次。</summary>
        public double TouchesPerHour { get; init; }
        /// <summary>她夜里睡觉：从几点到几点（夜间睡眠关着就填 0 和 0）。</summary>
        public double PetSleepFrom { get; init; } = 23;
        public double PetSleepTo { get; init; } = 8;
        /// <summary>她自己找事做：歇几分钟、一件活干几分钟。关着就一直闲着。</summary>
        public bool PetActivities { get; init; } = true;
        public double RestMinutes { get; init; } = 6;
        public double ActivityMinutes { get; init; } = 40;
        /// <summary>他在电脑前时手上在干嘛：（在不在写代码，键鼠停了几秒）。不给就照旧：不写代码，手上一直在动。</summary>
        public Func<DateTime, (bool coding, double idleSeconds)>? Desk { get; init; }
        /// <summary>某个时刻是不是安静时段。</summary>
        public Func<DateTime, bool> QuietAt { get; init; } = _ => false;

        /// <summary>上班族：早上、下午、晚上各一段在电脑前。</summary>
        public static readonly IReadOnlyList<(double, double)> Office = new[] { (9.0, 12.0), (14.0, 18.0), (20.0, 23.5) };
        /// <summary>一整天在电脑前（放假、在家干活）。</summary>
        public static readonly IReadOnlyList<(double, double)> AllDay = new[] { (9.5, 24.5) };
        /// <summary>晚上才在。</summary>
        public static readonly IReadOnlyList<(double, double)> Evenings = new[] { (19.0, 24.5) };
    }

    /// <summary>跑完一天的结果。</summary>
    public sealed class SimResult
    {
        public DateTime Day { get; init; }
        public List<SimEvent> Events { get; init; } = new List<SimEvent>();
        public int Count(string kind) => Events.Count(e => e.Kind == kind);
    }

    /// <summary>
    /// 一天模拟器：假时钟从早上 4 点走到第二天 4 点，每 30 秒一拍，按剧本摆好世界（他在不在、她睡没睡、在不在干活），
    /// 交给各块（陪伴、小委托……用的都是真规则）走一拍；她主动说的话他在就按几率回，他在电脑前也会自己找她说话。
    /// 不调模型、不花钱、不碰真的状态；结果是一条时间线，界面层再按账本估一估要花多少钱。
    /// </summary>
    public static class DaySim
    {
        public static readonly TimeSpan Step = TimeSpan.FromSeconds(30);

        public static SimResult Run(DateTime day, DayScript script, IReadOnlyList<ISimPart> parts, int seed = 1)
        {
            var rng = new Random(seed);
            var w = new SimWorld { Rng = rng };
            var events = new List<SimEvent>();
            var start = day.Date.AddHours(4);
            var end = start.AddDays(1);
            DateTime? leftAt = null;
            var replies = new List<DateTime>();
            DateTime restUntil = start.AddMinutes(rng.NextDouble() * script.RestMinutes);
            DateTime? workUntil = null;
            bool wasSleeping = script.PetSleepFrom != script.PetSleepTo && InHours(script.PetSleepFrom, script.PetSleepTo, start);   // 早上 4 点本来就睡着：不算「睡了」

            for (var t = start; t < end; t += Step)
            {
                w.Now = t;
                w.Quiet = script.QuietAt(t);
                // 他在不在：在剧本的时间段里就在；走开以后空闲秒数一直涨
                bool present = In(script.AtComputer, t, start);
                if (present) { leftAt = null; w.IdleSeconds = rng.NextDouble() * 20; }
                else
                {
                    leftAt ??= t;
                    w.IdleSeconds = (t - leftAt.Value).TotalSeconds;
                }
                w.Coding = false;
                if (present && script.Desk != null) (w.Coding, w.IdleSeconds) = script.Desk(t);
                w.Present = present;

                // 她：夜里睡觉；醒着时歇一会儿、干一件活，轮着来
                bool sleeping = script.PetSleepFrom != script.PetSleepTo && InHours(script.PetSleepFrom, script.PetSleepTo, t);
                w.ActivityStarted = w.ActivityEnded = false;
                if (sleeping)
                {
                    if (workUntil != null) { workUntil = null; w.ActivityEnded = true; }
                    if (!wasSleeping) events.Add(new SimEvent { At = t, Kind = "睡", Text = "她睡了" });
                }
                else
                {
                    if (wasSleeping) { events.Add(new SimEvent { At = t, Kind = "醒", Text = "她醒了" }); restUntil = t.AddMinutes(rng.NextDouble() * script.RestMinutes); }
                    if (workUntil is DateTime wu && t >= wu)
                    {
                        workUntil = null;
                        w.ActivityEnded = true;
                        restUntil = t.AddMinutes(script.RestMinutes * (0.5 + rng.NextDouble()));
                    }
                    else if (workUntil == null && script.PetActivities && t >= restUntil)
                    {
                        workUntil = t.AddMinutes(script.ActivityMinutes * (0.5 + rng.NextDouble()));
                        w.ActivityStarted = true;
                        events.Add(new SimEvent { At = t, Kind = "开活", Text = "她去干活了" });
                    }
                }
                wasSleeping = sleeping;
                w.PetSleeping = sleeping;
                w.PetWorking = workUntil != null;

                // 他：在电脑前时偶尔自己找她说话；她主动说的话，到点回她
                void Say(string kind, string text) { w.Praised = script.PraiseChance > 0 && rng.NextDouble() < script.PraiseChance; Talk(w, parts, events, kind, text); }
                if (present && rng.NextDouble() < script.ChatsPerHour * Step.TotalHours) Say("他说话", "他找她说了几句");
                if (present && !sleeping && script.TouchesPerHour > 0 && rng.NextDouble() < script.TouchesPerHour * Step.TotalHours)
                {
                    var touch = new SimEvent { At = t, Kind = "摸", Text = "他摸了摸她" };
                    events.Add(touch);
                    foreach (var p in parts) p.OnEvent(touch);
                }
                for (int i = replies.Count - 1; i >= 0; i--)
                {
                    if (replies[i] > t) continue;
                    replies.RemoveAt(i);
                    if (present) Say("他回了", "他回了她");
                }

                int before = events.Count;
                foreach (var p in parts) p.Tick(w, events);
                for (int i = before; i < events.Count; i++)
                {
                    var ev = events[i];
                    foreach (var p in parts) p.OnEvent(ev);
                    if (ev.WantsReply && present && rng.NextDouble() < script.ReplyChance)
                        replies.Add(t.AddMinutes(1 + rng.NextDouble() * 5));
                }
            }
            return new SimResult { Day = day.Date, Events = events };
        }

        private static void Talk(SimWorld w, IReadOnlyList<ISimPart> parts, List<SimEvent> events, string kind, string text)
        {
            events.Add(new SimEvent { At = w.Now, Kind = kind, Text = text, CostTag = "聊天" });
            foreach (var p in parts) p.UserSpoke(w);
        }

        /// <summary>t 在不在这几段里（从这一天 4 点起算的小时数，可以超过 24）。</summary>
        private static bool In(IReadOnlyList<(double from, double to)> spans, DateTime t, DateTime dayStart)
        {
            double h = (t - dayStart.Date).TotalHours;
            return spans.Any(s => h >= s.from && h < s.to);
        }

        /// <summary>t 在不在「几点到几点」里（可以跨午夜：23 到 8）。</summary>
        private static bool InHours(double from, double to, DateTime t)
        {
            double h = t.TimeOfDay.TotalHours;
            return from < to ? h >= from && h < to : h >= from || h < to;
        }
    }
}
