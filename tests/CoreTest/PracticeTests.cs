#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Features.Expression;
using LolisChat.Features.Life;
using LolisChat.Kernel.Journal;

/// <summary>做熟了的事：从收工记录里数。</summary>
internal static partial class Program
{
    private static void PracticeTests()
    {
        Console.WriteLine("[做熟了的事] 名字、算不算一回、哪天升的档");
        foreach (var (name, want) in new (string?, string)[]
        {
            ("写代码LV10", "写代码"), ("写代码LV20", "写代码"), ("写代码 Lv.3", "写代码"), (@"\应援/", "应援"), ("卷!!", "卷"), ("学书法", "学书法"),
            ("C#", "C#"), ("C++", "C++"), ("画画（水彩）", "画画（水彩）"), ("LV99", "LV99"), ("solve", "solve"), ("5G基站", "5G基站"), ("！！", "！！"), (@"\/", @"\/"), ("  ", ""), (null, ""),
        })
            Check(Practices.Clean(name) == want, $"名字「{name}」→「{want}」（{Practices.Clean(name)}）");

        var t0 = new DateTime(2026, 9, 1, 15, 0, 0);
        JournalEntry End(DateTime at, string name = "烧烤", double spend = 30, string reason = "TimeFinish", string? inner = null) => WorkLog.Ended(at, "Work", name, spend, 1, reason, at.AddMinutes(-spend), null, inner);
        PracticeRound? R(JournalEntry e) => Practices.Round(e, DayTimeline.DayOf);
        Check(R(End(t0)) == new PracticeRound(t0.Date, "烧烤", "烧烤"), "做满时间：算一回");
        Check(R(End(t0, spend: 5)) != null && R(End(t0, spend: 5, reason: "MenualStop")) == null && R(End(t0, spend: 10, reason: "MenualStop")) != null, "半路停下的：做了十分钟才算");
        Check(R(End(t0.Date.AddHours(27))) is { } late && late.Day == t0.Date, "凌晨三点收工：算前一天");
        Check(R(End(t0, "BBQ LV2", inner: "烧烤LV2")) is { Key: "烧烤", Name: "BBQ" } && End(t0, inner: "烧烤").Get("inner") == "烧烤" && End(t0).Get("inner") == null, "收工记着内部名：换了语言还认得是同一样");
        Check(R(WorkLog.Started(t0, "Work", "烧烤", "烧烤", 30, 1, 1, 1)) == null && R(new JournalEntry { At = t0, Kind = JournalKinds.ActivityEnded }) == null, "开工、没有名字的：不算");

        // 一天三回，第 10 天够 30 回、10 天
        var rounds = Enumerable.Range(0, 90).Select(i => new PracticeRound(t0.Date.AddDays(i / 3), "烧烤", "烧烤")).ToList();
        var today = t0.Date.AddDays(29);
        var p = Practices.From(rounds, today).Single();
        Check(p.Level == 3 && p.Word == "拿手" && p.Times == 90 && p.Days == 30 && p.First == t0.Date && p.Last == today, $"90 回、30 天：拿手（{p.Word}）");
        Check(p.Reached.SequenceEqual(new[] { t0.Date.AddDays(2), t0.Date.AddDays(9), t0.Date.AddDays(26) }), "每一档是哪天到的：" + string.Join(" ", p.Reached.Select(d => d.ToString("MM-dd"))));
        Check(p.Next is { Word: "看家本领", Times: 200, Days: 60 }, "下一档要什么");
        Check(Practices.From(Enumerable.Repeat(new PracticeRound(t0.Date, "跳绳", "跳绳"), 300), today).Single() is { Level: 0, Word: "" }, "一天刷三百回：不算会");
        Check(Practices.From(Enumerable.Range(0, 300).Select(i => new PracticeRound(t0.Date.AddDays(i / 3), "跳绳", "跳绳")), today.AddDays(300)).Single() is { Level: 4, Next: null }, "到顶了：没有下一档");
        Check(Practices.From(rounds, t0.Date.AddDays(3)).Single().Times == 12, "系统时间往回调过：将来的先不算");
        Check(Practices.From(rounds.Append(new PracticeRound(today, "烧烤", "BBQ")), today).Single() is { Name: "BBQ", Times: 91 }, "换了语言：接着算，名字用最近的");
        Check(Practices.From(Array.Empty<PracticeRound>(), today).Count == 0, "什么都没做过：空的");
        var many = rounds.Concat(rounds.Select(r => r with { Key = "文案", Name = "文案" })).Append(new PracticeRound(today, "文案", "文案")).Append(new PracticeRound(today, "跳绳", "跳绳"));
        Check(string.Join(" ", Practices.From(many, today).Select(x => x.Name)) == "文案 烧烤 跳绳", "熟的在前，一样熟的做得多的在前");
    }

    private static void GrowthTests()
    {
        Console.WriteLine("[成长] 他说到时给她哪一句");
        var today = new DateTime(2026, 12, 25);
        Practice P(string name, int level, int daysAgo = 30) => new Practice { Key = name, Name = name, Reached = Enumerable.Range(0, level).Select(i => today.AddDays(-daysAgo - (level - 1 - i) * 10)).ToList() };
        var all = new[] { P("写代码", 3), P("文案", 3), P("学书法", 2), P("烧烤", 2), P("卷", 2), P("跳绳", 1) };
        GrowthLine? For(string? text, GrowthState? s = null, IReadOnlyList<Practice>? of = null, DateTime? on = null) => Growth.For(text, "萝莉斯", of ?? all, s ?? new GrowthState(), on ?? today);

        Check(For("你最拿手什么呀")?.Text == "你做熟了的事：写代码、文案、学书法" && For("萝莉斯会什么")!.Told == null, "问她拿手什么：说三样，问几次答几次");
        Check(For("你书法练得怎么样了") is { Said: "学书法" } a && a.Text == "「学书法」这事你常做，已经熟了（想提就提）", "说到她常做的：「书法」认得是学书法");
        Check(For("你写代码累不累")!.Text.Contains("很拿手"), "…拿手的说拿手");
        Check(!all.Select(p => For("你" + p.Name + "吗")?.Text ?? "").Any(t => t.Any(char.IsDigit) || t.Contains("回") || t.Contains("熟手")), "给她的话里没有回数、日期、档位名");
        Check(For("我今天写代码写了一天") == null && For("写代码") == null, "说的是他自己：不给");
        Check(For("你跳绳去吧") == null, "才会一点的：不提");
        Check(For("你别卷了") == null, "一个字的名字：不认");
        Check(For("你看这段：" + new string('长', 80) + "写代码") == null, "贴进来的长文：不在里面找");
        Check(For(null) == null && For(" ") == null && For("你最拿手什么", of: Array.Empty<Practice>()) == null && For("你拿手什么", of: new[] { P("跳绳", 1) }) == null, "没说话、没有做熟的事：没有");

        var used = Growth.Used(new GrowthState(), For("你书法练得怎么样了")!, today);
        Check(For("你写代码累不累", used) == null && For("你写代码累不累", used, on: today.AddDays(1)) != null, "一天最多一次");
        Check(For("你书法呢", used, on: today.AddDays(6)) == null && For("你书法呢", used, on: today.AddDays(7)) != null, "同一样隔七天");
        Check(For("你最拿手什么", used) != null, "…直接问的不受这个限制");

        var fresh = new[] { P("写代码", 3, 1), P("烧烤", 2, 2) };
        var line = For("晚上好", of: fresh);
        Check(line?.Text == "你最近把「写代码」练得很拿手了（想提就顺口提一句，不提也行）" && line.Told == "写代码:3", $"昨天刚练到拿手：提一句（{line?.Text}）");
        Check(For("晚上好", Growth.Used(new GrowthState(), line!, today), fresh) == null, "…提过了不再提");
        Check(For("晚上好", of: new[] { P("烧烤", 2, 2) }) == null && For("晚上好", of: new[] { P("跳绳", 1, 0) }) == null && For("晚上好") == null, "过了两天、才会一点、早就会的：不提（以前练的不会一下子报一串）");
        Check(For("晚上好", of: new[] { P("烧烤", 4, 0) })!.Text.Contains("看家本领"), "到顶了的说法");

        var hidden = Growth.Hide(new GrowthState(), "写代码", true);
        Check(For("你写代码累不累", hidden) == null && !For("你最拿手什么", hidden)!.Text.Contains("写代码") && For("晚上好", hidden, fresh) == null, "他不让提的：哪种都不提");
        Check(For("你写代码累不累", Growth.Hide(hidden, "写代码", false)) != null, "放回来了：又提");
        Check(Growth.Steps(new[] { P("烧烤", 2, 5), P("跳绳", 1, 8) }).Select(x => $"{(today - x.day).Days} {x.text}").SequenceEqual(new[] { "5 烧烤练到「熟手」", "8 跳绳会一点了", "15 烧烤会一点了" }), "一路上：新的在前");

        var month = Growth.Within(new[] { P("写代码", 3, 5), P("烧烤", 2, 2), P("跳绳", 1, 3), P("文案", 4, 60), P("书法", 2, 1) }, new[] { "书法" }, d => (today - d).Days < 30);
        Check(string.Join("，", month) == "写代码练到「拿手」，烧烤练到「熟手」", "回顾里：这个月练熟的，每样只说最高那一档：" + string.Join("，", month));
        Check(Recap.Lines(new RecapStats { Paintings = 1, Grown = month, Quests = 1 }).SequenceEqual(new[] { "画了 1 张画", "写代码练到「拿手」，烧烤练到「熟手」", "完成小委托 1 个" }), "…回顾多一行");

        var job = new ResearchJob { Topic = "彩虹", Why = "好看", Points = new List<string> { "折射" } };
        const string Old = "【这次】你研究完了「彩虹」，把要点写成一份研究笔记给他看。当初想研究它是因为：好看。\n要点：\n- 折射\n\n格式：第一行「# 」加标题；正文三到五百字，用你自己的口吻（像写给他看的小报告，可以有一点自己的感想），分两三段，只展开上面的要点；最后一行写「—— 萝莉斯 · 12-25」。";
        Check(Research.NoteAsk(job, today, false) == Old && Research.NoteAsk(job, today, false, 0) == Old, "研究还在学：不多要求");
        Check(Research.NoteAsk(job, today, false, 1).Contains("还有没弄明白的，落款前写一句；最后一行写") && Research.NoteAsk(job, today, false, 2).Contains("先一句话说清") && Research.NoteAsk(job, today, false, 9) == Research.NoteAsk(job, today, false, 2), "越熟越讲究，落款还在最后");
        Check(Research.NoteAsk(job, today, true, 2) == Research.NoteAsk(job, today, true), "写到一半的：不讲究");
    }
}
