using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Features.Bond;
using LolisChat.Features.Companion;
using LolisChat.Features.Play;
using LolisChat.Kernel.Diagnostics;

/// <summary>
/// 心气的「正常范围」：九种用法各过两个星期（真规则、假时钟、几副骰子），平常的日子要落在定好的范围里，没人理的日子要掉下去。
/// 改了心气的数字先看这里。设 RANGE_TABLE=1 会把每种用法的数打出来（换数字比较时用）。
/// </summary>
internal static partial class Program
{
    /// <summary>一种用法。</summary>
    private sealed record Habit(string Name, IReadOnlyList<(double, double)> At, double Chats, double Reply, double Praise, double Touches, Func<int, bool> On = null, bool Ordinary = true);

    private static readonly Habit[] Habits =
    {
        new("上班族，偶尔聊", DayScript.Office, 0.5, 0.7, 0.1, 0.3),
        new("上班族，常聊", DayScript.Office, 1.2, 0.8, 0.15, 0.5),
        new("宅家，常聊", DayScript.AllDay, 1, 0.8, 0.15, 0.5),
        new("宅家，很少聊", DayScript.AllDay, 0.2, 0.4, 0.05, 0.15),
        new("晚上才在，偶尔聊", DayScript.Evenings, 0.5, 0.7, 0.1, 0.3),
        new("晚上才在，黏着她", DayScript.Evenings, 2, 0.95, 0.3, 1.5),
        new("工作日才开机", DayScript.Office, 0.5, 0.7, 0.1, 0.3, d => d % 7 < 5),
        new("只摸不聊", DayScript.Office, 0, 0, 0, 0.5, Ordinary: false),
        new("开着不理", DayScript.AllDay, 0, 0, 0, 0, Ordinary: false),
    };

    /// <summary>一种用法过完两星期：每天的区间、低着的时间占多少、低落了几天。</summary>
    private sealed record Fortnight(double Typical, double Low, double High, double Below50, double Above65, double Above75, double Swing, int HurtDays);

    private static Fortnight Live(Habit h, ProactiveConfig cfg, int seed)
    {
        var first = new DateTime(2026, 12, 28);
        var her = new CompanionSim(cfg, cfg.Morale.Start, 0, first.AddHours(4), seed);
        var book = new MoraleHistoryState();
        var hurt = new HashSet<DateTime>();
        var meter = new Meter(w => { MoraleHistory.Record(book, w.Now.AddHours(-4).Date, her.Morale, DaySim.Step.TotalMinutes); if (her.Hurt) hurt.Add(w.Now.AddHours(-4).Date); });
        var parts = new ISimPart[] { her, new QuestSim(new QuestConfig { Enabled = h.Ordinary }, seed + 1), new PlaySim(new PlayConfig(), h.Ordinary, true, () => her.Morale >= MoraleBand.NormalFrom, seed + 2), meter };
        for (int d = 0; d < 14; d++)
            if (h.On?.Invoke(d) != false)
                DaySim.Run(first.AddDays(d), new DayScript { AtComputer = h.At, ChatsPerHour = h.Chats, ReplyChance = h.Reply, PraiseChance = h.Praise, TouchesPerHour = h.Touches, RestMinutes = 90, QuietAt = cfg.InQuietHours }, parts, seed * 100 + d);
        var days = book.Days.Select(x => MoraleHistory.Range(book, DateTime.Parse(x.Day))).ToList();
        double all = book.Days.Sum(x => x.Minutes.Values.Sum());
        double Part(Func<int, bool> at) => book.Days.Sum(x => x.Minutes.Where(m => at(m.Key)).Sum(m => m.Value)) / all;
        double Mid(IEnumerable<double> xs) { var s = xs.OrderBy(x => x).ToList(); return s[s.Count / 2]; }
        return new Fortnight(Mid(days.Select(x => x.Typical)), days.Min(x => x.Min), days.Max(x => x.Max), Part(v => v < 50), Part(v => v >= 65), Part(v => v >= 75), Mid(days.Select(x => x.Max - x.Min)), hurt.Count);
    }

    private sealed class Meter : ISimPart
    {
        private readonly Action<SimWorld> _tick;
        public Meter(Action<SimWorld> tick) => _tick = tick;
        public void Tick(SimWorld w, IList<SimEvent> events) => _tick(w);
        public void UserSpoke(SimWorld w) { }
    }

    /// <summary>平常日子：大多时候落在这之间、最低不低于、低于 50 的时间最多占多少。12-25 和他一起定的（「陪得多看得出来」）：大多 60~72，这里两头各宽一点给骰子。</summary>
    private const double UsualFrom = 58, UsualTo = 74, NeverBelow = 40, DullAtMost = 0.15;

    private static void RangeTests()
    {
        Console.WriteLine("[心气的正常范围]");
        var bad = new List<string>();
        foreach (var h in Habits.Where(h => h.Ordinary))
        {
            var runs = Enumerable.Range(1, 6).AsParallel().Select(seed => Live(h, new ProactiveConfig(), seed)).ToList();
            double typical = runs.Average(r => r.Typical), low = runs.Min(r => r.Low), dull = runs.Average(r => r.Below50);
            if (typical < UsualFrom || typical > UsualTo || low < NeverBelow || dull > DullAtMost || runs.Any(r => r.HurtDays > 0)) bad.Add($"{h.Name}：大多 {typical:0}、最低 {low:0}、低于 50 占 {dull:P0}");
        }
        Check(bad.Count == 0, $"平常过日子（七种用法各两星期）：大多时候 {UsualFrom:0}~{UsualTo:0}、最低不低于 {NeverBelow:0}、不会低落" + (bad.Count == 0 ? "" : "　" + string.Join("；", bad)));
        double Of(string name, Func<Fortnight, double> what) { var h = Habits.First(x => x.Name == name); return Enumerable.Range(1, 6).AsParallel().Select(seed => what(Live(h, new ProactiveConfig(), seed))).Average(); }
        Check(Of("宅家，常聊", r => r.Above65) > Of("宅家，很少聊", r => r.Above65) + 0.2, "陪得多和陪得少看得出来：高兴的时间差两成以上");
        Check(Of("开着不理", r => r.HurtDays) >= 5 && Of("只摸不聊", r => r.HurtDays) == 0, "天天开着不理她会低落；光摸摸不说话不会");
        if (Environment.GetEnvironmentVariable("RANGE_TABLE") != "1") return;
        foreach (var (name, tune) in Tunes) RangeTable(name, tune);
    }

    /// <summary>换数字之前先在这儿摆几组比一比。</summary>
    private static readonly (string, Action<ProactiveConfig>)[] Tunes =
    {
        ("现在", _ => { }),
        ("起伏大：回落 4，冷落 7，晾着 15，回她、夸她 +12", c => { c.Morale.HighDecayPerHour = 4; c.Morale.LonelyLossPerHour = 7; c.Morale.IgnoredLoss = 15; c.Morale.AnsweredGain = 12; c.Morale.PraiseGain = 12; }),
        ("以前的：回落 6，冷落 5，晾着 12，摸 +2，不在时冷落算 0.3", c => { c.Morale.HighDecayPerHour = 6; c.Morale.LonelyLossPerHour = 5; c.Morale.IgnoredLoss = 12; c.Morale.PetGain = 2; c.Morale.AwayLonelyFactor = 0.3; }),
    };

    private static void RangeTable(string title, Action<ProactiveConfig> tune)
    {
        Console.WriteLine($"【{title}】用法｜大多时候｜最低｜最高｜低于50占｜65以上占｜75以上占｜一天起落｜低落几天");
        foreach (var h in Habits)
        {
            var runs = Enumerable.Range(1, 6).AsParallel().Select(seed => { var c = new ProactiveConfig(); tune(c); return Live(h, c, seed); }).ToList();
            Console.WriteLine($"  {h.Name}｜{runs.Average(r => r.Typical):0}｜{runs.Min(r => r.Low):0}｜{runs.Max(r => r.High):0}｜{runs.Average(r => r.Below50):P0}｜{runs.Average(r => r.Above65):P0}｜{runs.Average(r => r.Above75):P0}｜{runs.Average(r => r.Swing):0}｜{runs.Average(r => r.HurtDays):0.#}");
        }
    }
}
