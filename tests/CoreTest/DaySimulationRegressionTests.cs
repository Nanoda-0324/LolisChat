#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Bond;
using LolisChat.Features.Companion;
using LolisChat.Kernel.Diagnostics;

/// <summary>丁_模拟一天：白天冷落、陪聊推进与不假完成、委托奖惩进模拟心气、同拍不吞过期与不重复报喜、金额和时分格式。</summary>
internal static partial class Program
{
    private sealed class SimRewardProbe : ISimPart
    {
        private readonly DateTime _at;
        private readonly SimEvent _ev;
        public SimRewardProbe(DateTime at, SimEvent ev) { _at = at; _ev = ev; }
        public void Tick(SimWorld w, IList<SimEvent> events) { if (w.Now == _at) events.Add(_ev); }
        public void UserSpoke(SimWorld w) { }
    }

    private static void DaySimFixTests()
    {
        Console.WriteLine("[模拟一天修复] 白天冷落、委托心气奖惩、陪聊推进、同拍不吞过期、不重复报喜、格式");
        var day = new DateTime(2026, 12, 15);
        var start = day.AddHours(4);

        // 1. 晚上才在的主人：白天（08:00–19:00）不说话，心气会因冷落而下降并掉进低档
        {
            var cfg = new ProactiveConfig { Enabled = false, ScheduledTime = "" };
            ProactiveConfig.Normalize(cfg);
            cfg.Morale.LonelyLossPerHour = 5; cfg.Morale.AwayLonelyFactor = 0.3;   // 掉多少写死：默认的数会再调
            var comp = new CompanionSim(cfg, cfg.Morale.Start, 0, start, seed: 1);
            var events = new List<SimEvent>();
            for (var t = start; t < day.AddHours(19); t += DaySim.Step)
                comp.Tick(new SimWorld { Now = t, Present = false, Quiet = AtNight(t), PetSleeping = t.Hour < 8 }, events);
            // 04:00–08:00 安静时段不扣；08:00–19:00（11 小时）按不在电脑前 5 * 0.3 = 1.5/小时扣 → 60 - 16.5 = 43.5
            Check(Math.Abs(comp.Morale - 43.5) < 0.05 && events.Any(e => e.Kind == "心气" && e.Text.Contains("有点低落")),
                $"晚上才在的主人：白天不说话心气从 60 降到约 43.5 并换档到有点低落（实际 {comp.Morale:0.0}）");

            var evening = DaySim.Run(day, new DayScript { AtComputer = DayScript.Evenings, ChatsPerHour = 0, ReplyChance = 0, PetSleepFrom = 23, PetSleepTo = 8, QuietAt = AtNight },
                new ISimPart[] { new CompanionSim(cfg, cfg.Morale.Start, 0, start, seed: 1) }, seed: 1);
            Check(evening.Events.Any(e => e.Kind == "心气" && e.At.Hour >= 8 && e.At.Hour < 19 && e.Text.Contains("有点低落")),
                "DaySim 整天跑晚上才在剧本：白天出现心气掉进有点低落的事件");
        }

        // 2a. 委托完成/过期心气奖惩通过 SimEvent.Reward + OnEvent 接进模拟心气（复用 QuestBook.DoneReward / ExpiredReward 与 CompanionLoop.ApplyReward）
        {
            double RunWithReward(SimEvent ev)
            {
                var cfg = new ProactiveConfig { Enabled = false, ScheduledTime = "" };
                ProactiveConfig.Normalize(cfg);
                cfg.Morale.LonelyAfterHours = 99;
                cfg.Morale.HighDecayPerHour = 0;
                var comp = new CompanionSim(cfg, 60, 0, start, seed: 1);
                var probe = new SimRewardProbe(day.AddHours(10), ev);
                DaySim.Run(day, new DayScript { AtComputer = DayScript.AllDay, ChatsPerHour = 0, ReplyChance = 0, PetSleepFrom = 0, PetSleepTo = 0 },
                    new ISimPart[] { comp, probe }, seed: 1);
                return comp.Morale;
            }
            var dailyPat = new Quest { Kind = QuestKind.Pat, Daily = true };
            var quickPat = new Quest { Kind = QuestKind.Pat, Daily = false };
            var quickWater = new Quest { Kind = QuestKind.Water, Daily = false };
            Check(Math.Abs(RunWithReward(new SimEvent { At = day.AddHours(10), Kind = "报喜", Reward = QuestBook.DoneReward(dailyPat) }) - 74) < 1e-6, "今日委托完成：模拟心气 +14（60 → 74）");
            Check(Math.Abs(RunWithReward(new SimEvent { At = day.AddHours(10), Kind = "报喜", Reward = QuestBook.DoneReward(quickPat) }) - 66) < 1e-6, "随口一句完成：模拟心气 +6（60 → 66）");
            Check(Math.Abs(RunWithReward(new SimEvent { At = day.AddHours(10), Kind = "过期", Reward = QuestBook.ExpiredReward(quickPat) }) - 57) < 1e-6, "非关怀类随口一句过期：模拟心气 -3（60 → 57）");
            Check(Math.Abs(RunWithReward(new SimEvent { At = day.AddHours(10), Kind = "过期", Reward = QuestBook.ExpiredReward(dailyPat) }) - 60) < 1e-6, "今日委托过期：不扣模拟心气");
            Check(Math.Abs(RunWithReward(new SimEvent { At = day.AddHours(10), Kind = "过期", Reward = QuestBook.ExpiredReward(quickWater) }) - 60) < 1e-6, "她管你的委托过期：不扣模拟心气");
        }

        // 2b. QuestSim：陪聊委托不走 60% 随机完成，无人说话必过期扣 -3；UserSpoke 可推进并完成报喜加心气
        {
            var onlyChatDisabled = new List<string> { "pat", "hold", "feed", "music", "sleep", "ask", "water", "walk" };
            var pc = new ProactiveConfig { Enabled = false, ScheduledTime = "" };
            ProactiveConfig.Normalize(pc);
            pc.Morale.LonelyAfterHours = 99;
            pc.Morale.HighDecayPerHour = 0;

            var qQuick = new QuestConfig { Daily = false, Quick = true, QuickMinGapMinutes = 1, QuickChancePerHour = 1, QuickMaxPerDay = 1, Disabled = onlyChatDisabled };
            var compExp = new CompanionSim(pc, 60, 0, start, seed: 1);
            // 零点前就关电脑：委托按自然日算，过了零点是新一天的份
            var resExp = DaySim.Run(day, new DayScript { AtComputer = new[] { (9.5, 23.5) }, ChatsPerHour = 0, ReplyChance = 0, PetSleepFrom = 0, PetSleepTo = 0 },
                new ISimPart[] { compExp, new QuestSim(qQuick, seed: 1) }, seed: 1);
            Check(resExp.Count("委托") == 1 && resExp.Count("过期") == 1 && resExp.Count("报喜") == 0 && Math.Abs(compExp.Morale - 57) < 1e-6,
                "陪聊随口委托：主人不说话不会随机做到，到点过期并扣心气 -3");

            // UserSpoke 推进随口陪聊（目标 3–5 句，说 5 句必完成）→ 报喜 +5，且不重复报喜
            var qsQuick = new QuestSim(qQuick, seed: 2);
            var compQuick = new CompanionSim(pc, 60, 0, start, seed: 1);
            var evsQuick = new List<SimEvent>();
            var w10 = new SimWorld { Now = day.AddHours(10), Present = true };
            qsQuick.Tick(w10, evsQuick);
            for (int i = 0; i < 5; i++) qsQuick.UserSpoke(w10);
            int before = evsQuick.Count;
            qsQuick.Tick(w10, evsQuick);
            for (int i = before; i < evsQuick.Count; i++) compQuick.OnEvent(evsQuick[i]);
            qsQuick.Tick(new SimWorld { Now = day.AddHours(10).AddMinutes(1), Present = true }, evsQuick);
            Check(evsQuick.Count(e => e.Kind == "委托") == 1 && evsQuick.Count(e => e.Kind == "报喜") == 1 && Math.Abs(compQuick.Morale - 66) < 1e-6,
                "陪聊随口委托：UserSpoke 说满 5 句完成、模拟心气 +6、只报喜一次");

            // UserSpoke 推进今日陪聊（目标 10–20 句，说 20 句必完成）→ 报喜 +12，且再走一拍不重复报喜
            var qDaily = new QuestConfig { Daily = true, Quick = false, Disabled = onlyChatDisabled };
            var qsDaily = new QuestSim(qDaily, seed: 3);
            var compDaily = new CompanionSim(pc, 60, 0, start, seed: 1);
            var evsDaily = new List<SimEvent>();
            qsDaily.Tick(w10, evsDaily);
            for (int i = 0; i < 20; i++) qsDaily.UserSpoke(w10);
            before = evsDaily.Count;
            qsDaily.Tick(w10, evsDaily);
            for (int i = before; i < evsDaily.Count; i++) compDaily.OnEvent(evsDaily[i]);
            qsDaily.Tick(new SimWorld { Now = day.AddHours(10).AddMinutes(1), Present = true }, evsDaily);
            Check(evsDaily.Count(e => e.Kind == "委托") == 1 && evsDaily.Count(e => e.Kind == "报喜") == 1 && Math.Abs(compDaily.Morale - 74) < 1e-6,
                "陪聊今日委托：UserSpoke 说满 20 句完成、模拟心气 +14、只报喜一次");
        }

        // 2c. QuestBook.Complete 与 Expire 同拍不吞过期；模拟历史日期同拍完成两个委托只各报喜一次；QuestSim 全天委托数守恒冒烟
        {
            var book = new QuestBook(null);
            var t0 = day.AddHours(10);
            var daily = new Quest { Kind = QuestKind.Pat, Daily = true, Target = 15, IssuedAt = t0, Deadline = t0.AddHours(18), Announced = true };
            var quick = new Quest { Kind = QuestKind.Pat, Daily = false, Target = 3, IssuedAt = t0, Deadline = t0.AddMinutes(10), Announced = true };
            book.Issue(daily);
            book.Issue(quick);
            Check(book.Complete(daily.Id, t0.AddTicks(-1)) == null && daily.Open && daily.Progress == 0
                && book.State.Stickers.Count == 0, "委托签发前不能完成，也不发贴纸");
            var tCheck = t0.AddMinutes(11);
            var gone = book.Expire(tCheck);
            var done = book.Complete(daily.Id, tCheck);
            Check(gone.Count == 1 && gone[0].Id == quick.Id && gone[0].Expired && done != null && done.Id == daily.Id && done.Done && !done.Expired
                && book.Complete(quick.Id, tCheck) == null && book.State.Stickers.Count == 1,
                "QuestBook：同拍完成一个不会吞掉已过期的另一个，且过期后不能再完成");

            // 模拟日期早于真实系统时间超过 12 小时：按模拟时间归档，防止同拍的另一条委托提前归档或重复报喜
            var bothChat = new QuestConfig { Daily = true, Quick = true, QuickMinGapMinutes = 1, QuickChancePerHour = 1, QuickMaxPerDay = 1,
                Disabled = new List<string> { "pat", "hold", "feed", "music", "sleep", "ask", "water", "walk" } };
            var qsBoth = new QuestSim(bothChat, seed: 5);
            var evsBoth = new List<SimEvent>();
            var wBoth = new SimWorld { Now = day.AddHours(10), Present = true };
            qsBoth.Tick(wBoth, evsBoth);   // 出今日陪聊（10–20 句）
            qsBoth.Tick(wBoth, evsBoth);   // 出随口陪聊（3–5 句）
            for (int i = 0; i < 20; i++) qsBoth.UserSpoke(wBoth);
            qsBoth.Tick(wBoth, evsBoth);
            qsBoth.Tick(new SimWorld { Now = day.AddHours(10).AddMinutes(1), Present = true }, evsBoth);
            Check(evsBoth.Count(e => e.Kind == "委托") == 2 && evsBoth.Count(e => e.Kind == "报喜") == 2,
                "QuestSim：模拟历史日期时同拍完成两个委托，只各报喜一次");

            // 冒烟断言：全天委托数守恒（注：因 3 个随口摸头会在 04:31:30 前结束、早于 10:00 今日委托，本条不专门覆盖同拍吞过期）
            var patOnly = new QuestConfig { Daily = true, Quick = true, QuickMinGapMinutes = 1, QuickChancePerHour = 1, QuickMaxPerDay = 3,
                Disabled = new List<string> { "hold", "feed", "music", "sleep", "ask", "water", "walk", "chat" } };
            var qs = new QuestSim(patOnly, seed: 4);
            var evs = new List<SimEvent>();
            for (var t = start; t <= day.AddHours(28).AddMinutes(1); t += DaySim.Step)
                qs.Tick(new SimWorld { Now = t, Present = t < day.AddHours(27) }, evs);
            int issued = evs.Count(e => e.Kind == "委托");
            int closed = evs.Count(e => e.Kind == "报喜") + evs.Count(e => e.Kind == "过期");
            Check(issued > 0 && closed == issued, $"QuestSim 全天跑完：出的 {issued} 个委托全部有报喜或过期结局（实际 {closed}）");
        }

        // 3. 格式化写法回归（DaySimulator 在 Plugin/ 不进 CoreTest，本条不拦截 DaySimulator.cs 漏改，套用后仍需手动验证或核对源码）
        {
            var was = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
                double cost = 0.21;
                Check(Num.Format($"大约花 ¥{cost:0.00}。") == "大约花 ¥0.21。"
                    && new DateTime(2026, 12, 15, 8, 5, 0).ToString("HH:mm", CultureInfo.InvariantCulture) == "08:05",
                    "德语区域下 Num.Format 金额与 InvariantCulture 时间仍为 ¥0.21 和 08:05");
            }
            finally { CultureInfo.CurrentCulture = was; }
        }
    }
}
