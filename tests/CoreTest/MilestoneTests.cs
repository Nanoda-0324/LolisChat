#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LolisChat.Features.Bond;
using LolisChat.Features.Companion;
using LolisChat.Features.Expression;
using LolisChat.Kernel;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Time;

/// <summary>你们之间的里程碑，和近 30 天的心气小图。</summary>
internal static partial class Program
{
    private static void MilestoneTests()
    {
        Console.WriteLine("[里程碑] 认识多久、听歌、画、笔记、交换日记");
        var d1 = new DateTime(2026, 9, 26);
        MilestoneCounts Met(DateTime? first = null, double songs = 0, int paintings = 0, int research = 0, int replies = 0) =>
            new MilestoneCounts { FirstDay = first ?? d1, SongMinutes = songs, Paintings = paintings, Research = research, Replies = replies };
        string Names(IEnumerable<MilestoneHit> hits) => string.Join("、", hits.Select(Milestones.NameOf));
        var none = new MilestoneState();

        // 第一次：一枚都没有也算补过了，以后到的才是「今天到的」
        var (s, news) = Milestones.Check(none, Met(), d1);
        Check(news.Count == 0 && s.Primed && s.FirstDay == "2026-09-26" && !none.Primed && none.FirstDay == null, "第一次一枚都没有：也记补过了；原来那份没动");
        Check(Milestones.Check(s, Met(), d1.AddDays(5)).news.Count == 0, "第 6 天：还没到");
        var (week, hit) = Milestones.Check(s, Met(), d1.AddDays(6));
        Check(Names(hit) == "认识 7 天" && hit[0].Day == "2026-10-02" && s.Reached.Count == 0, "第一天算第 1 天，隔 6 天就是第 7 天");
        Check(Milestones.Check(week, Met(), d1.AddDays(6)).news.Count == 0, "同一枚只到一次");
        Check(Names(Milestones.Check(week, Met(), new DateTime(2027, 9, 25)).news) == "认识 30 天、认识 100 天", "几个月没开：一次补上中间的");
        var (year, y1) = Milestones.Check(week, Met(), new DateTime(2028, 9, 26));
        Check(Names(y1) == "认识 30 天、认识 100 天、认识一周年、认识两周年" && y1[2].Day == "2027-09-26", "周年按日历算，写的是那天");
        Check(Names(Milestones.Check(year, Met(), new DateTime(2037, 9, 26)).news).EndsWith("认识十周年、认识 11 周年"), "往后每年一枚，没有尽头");
        Check(Milestones.Check(none, Met(new DateTime(2024, 2, 29)), new DateTime(2025, 2, 28)).news.Any(n => n.Key == "years"), "2 月 29 日认识的，平年算 2 月 28 日");

        // 补齐
        var (old, fill) = Milestones.Check(none, Met(songs: 3100, paintings: 12, research: 10, replies: 5), d1.AddDays(40));
        Check(Names(fill) == "认识 7 天、认识 30 天、一起听歌 10 小时、一起听歌 50 小时、她画了 10 张、研究笔记 10 篇、交换日记 5 次", "装上时早就到了的一次补齐");
        Check(fill.Single(f => f.Key == "paintings").Day == null && fill[0].Day == "2026-10-02", "说不清哪天到的不编日子；认识几天算得出来的照写");
        Check(Milestones.Check(old, Met(songs: 20), d1.AddDays(41)).state.Reached.Count == 7, "后来画删了、数字变小：到过的不收回");
        Check(Milestones.Check(old, Met(songs: 6000), d1.AddDays(41)).news.Single() is { Key: "songs", At: 100, Day: "2026-11-06" }, "后来到的写今天");

        // 认识那天只会改得更早
        Check(Milestones.Check(old, Met(d1.AddDays(9)), d1.AddDays(41)).state.FirstDay == "2026-09-26", "早先的事件簿没了：认识那天不往后挪");
        Check(Milestones.Check(old, Met(d1.AddDays(-3)), d1.AddDays(41)).state.FirstDay == "2026-09-23", "找到更早的：往前挪");
        var blank = Milestones.Check(none, new MilestoneCounts(), d1);
        Check(blank.news.Count == 0 && blank.state.FirstDay == null && Milestones.TodayLine(blank.state, d1) == null, "事件簿是空的：什么都不编");

        // 系统时间出过错
        Check(Milestones.Check(s, Met(new DateTime(2000, 1, 1)), d1.AddDays(1)) is { news.Count: 0, state.FirstDay: "2026-09-26" }, "事件簿里混进 2000 年的：不认，不会弹出一串周年");
        Check(Milestones.Check(new MilestoneState { FirstDay = "2000-01-01", Primed = true }, Met(), d1).state.FirstDay == "2026-09-26", "已经记错的第一天：自己改回来");
        Check(Milestones.Check(none, Met(d1.AddDays(3)), d1).state.FirstDay == null, "第一天在将来：先不认");
        var (ahead, _) = Milestones.Check(week, Met(), new DateTime(2027, 10, 1));
        var (back, none2) = Milestones.Check(ahead, Met(), d1.AddDays(8));
        Check(ahead.Reached.Count == 4 && none2.Count == 0 && Names(back.Reached) == "认识 7 天", "时间调到明年又调回来：还没到的周年收回");
        Check(Names(Milestones.Check(back, Met(), new DateTime(2027, 9, 26)).news) == "认识 30 天、认识 100 天、认识一周年", "…真到了那天照样算");

        var (wrong, _) = Milestones.Check(new MilestoneState { FirstDay = "2000-01-01", Primed = true, Reached = Enumerable.Range(1, 26).Select(y => new MilestoneHit { Key = "years", At = y, Day = $"{2000 + y}-01-01" }).Append(new MilestoneHit { Key = "days", At = 7, Day = "2000-01-07" }).Append(new MilestoneHit { Key = "songs", At = 10, Day = "2026-10-01" }).ToList() }, Met(), d1.AddDays(20));
        Check(Names(wrong.Reached) == "认识 7 天、一起听歌 10 小时" && wrong.Reached[0].Day == "2026-10-02", "按错的第一天记出来的二十几个周年：全收回；还到着的改成真正那天");
        var bogus = new MilestoneState { FirstDay = "2000-01-01", Primed = true, Reached = { new MilestoneHit { Key = "years", At = 23, Day = "2023-01-01" }, new MilestoneHit { Key = "songs", At = 10, Day = "2026-10-01" } } };
        Check(Milestones.Check(bogus, new MilestoneCounts(), d1).state is { FirstDay: null, Reached: [{ Key: "songs" }] }, "记错的第一天、又找不到对的：照它算的周年收回，别的留着");
        Check(Milestones.Same(week, Milestones.Check(week, Met(), d1.AddDays(6)).state) && !Milestones.Same(week, wrong), "没变就不用存");

        // 事件簿里记过的不再报（状态从旧的备份恢复）
        var prize = Reward.From(new JournalEntry { Kind = JournalKinds.Milestone, Data = Milestones.Prize.ToData(new Dictionary<string, string> { ["key"] = "days", ["at"] = "100" }) });
        var hurt = new Morale(60, null, new DateTime(2026, 12, 20)); var hc = new MoraleConfig(); hurt.Force(true, hc);
        for (int i = 0; i < 9; i++) hurt.Reward(hc, prize!.Morale, prize.Why!);
        Check(prize is { Morale: 10, Hearts: 18, Treat: false } && hurt.IsHurt, "到一枚：给心气和爱心；她正伤着心的，到了日子不算哄");
        Check(Milestones.NoteReason(new[] { "认识 100 天", "她画了 50 张" }) == "你们到了一个里程碑：认识 100 天、她画了 50 张", "一起到的几枚写在一张纸条里");
        JournalEntry Told(string key, int n, DateTime when) => new JournalEntry { At = when, Kind = JournalKinds.Milestone, Text = "里程碑", Data = new Dictionary<string, string> { ["key"] = key, ["at"] = n.ToString(System.Globalization.CultureInfo.InvariantCulture) } };
        var tenth = new MilestoneHit { Key = "paintings", At = 10, Day = "2026-11-06" };
        Check(Milestones.Noted(tenth, new[] { Told("paintings", 10, d1.AddDays(12).AddHours(9)) }, DayTimeline.DayOf) == d1.AddDays(12) && Milestones.Noted(tenth, new[] { Told("paintings", 50, d1), Told("songs", 10, d1) }, DayTimeline.DayOf) == null, "记过哪一枚、哪天记的，认得出来");
        var hundred = new MilestoneHit { Key = "days", At = 100, Day = "2027-01-03" };
        Check(Milestones.Noted(hundred, new[] { Told("days", 100, d1.AddDays(3)) }, DayTimeline.DayOf) == null && Milestones.Noted(hundred, new[] { Told("days", 100, new DateTime(2027, 1, 5, 9, 0, 0)) }, DayTimeline.DayOf) != null, "时间出过错、提前记的不算；真到了以后记的算");

        // 当天那一句
        Check(Milestones.TodayLine(s, d1.AddDays(6))?.StartsWith("今天是你和他认识的第 7 天") == true && Milestones.TodayLine(s, d1.AddDays(7)) == null, "只在正好那天提");
        Check(Milestones.TodayLine(s, new DateTime(2027, 9, 26))?.Contains("认识一周年") == true, "周年当天");
        Check(Milestones.TodayLine(old, d1.AddDays(40)) == null, "补上的不提");
        Check(Milestones.TodayLine(new MilestoneState { FirstDay = "2026-09-26", Told = { "2026-10-02", "2026-10-25" } }, d1.AddDays(6)) == null, "提过了不再提，日期往回调也一样");

        // 回忆册里那一行
        string Row(MilestoneState st, MilestoneCounts c, DateTime day) => string.Join("｜", Milestones.Rows(st, c, day).Select(m => (m.Reached ? "✓" : "") + m.Name + "：" + m.Tip));
        string rows = Row(old, Met(songs: 3100, paintings: 12, research: 10, replies: 5), d1.AddDays(40));
        Check(rows.StartsWith("✓认识 30 天：2026-10-25 达成｜认识 100 天：将在 2027-01-03 达成，还有 59 天｜✓一起听歌 50 小时：已经达成｜一起听歌 100 小时：还差 49 小时") && !rows.Contains("周年"), "每样最高的一枚和下一枚；一百天之前不排周年");
        Check(Row(year, Met(), new DateTime(2028, 9, 27)).Contains("✓认识两周年：2028-09-26 达成｜认识三周年：将在 2029-09-26 达成"), "一百天以后排周年");
        Check(Row(s, Met(), d1) == "认识 7 天：将在 2026-10-02 达成，还有 6 天｜一起听歌 10 小时：还差 10 小时｜她画了 10 张：还差 10 张｜研究笔记 10 篇：还差 10 篇｜交换日记 5 次：还差 5 次", "刚认识：都还没到，写着差多少");

        CompanyMilestones();

        // 听歌的总数：歌丢了总数不变小
        var songs = new SongBookState();
        var at = new DateTime(2026, 10, 1, 20, 0, 0);
        for (int i = 0; i < 601; i++) SongBook.Record(songs, "虚构歌 " + i, at.AddMinutes(i), 1);
        Check(songs.Songs.Count == SongBook.Keep && SongBook.Total(songs) == 601, "一直换新歌，歌只留最近的，听了多久照样记得");
        var before = new SongBookState { Songs = { new SongEntry { Title = "旧的", Minutes = 90, LastAt = at } } };
        Check(SongBook.Total(before) == 90, "旧记录没有总数：拿留着的歌加起来");
        var paths = new SongBookState { Songs = { new SongEntry { Title = @"D:\虚构\歌 - 某人.mp3", Minutes = 99 }, new SongEntry { Title = "歌 - 某人", Minutes = 5 } } };
        Check(SongBook.Top(paths, 5).Single().Title == "歌 - 某人" && SongBook.Total(paths) == 104, "早先记下的文件位置不往外拿，听过的时间照算");
        SongBook.Record(before, "新的", at.AddMinutes(1), 1);
        Check(before.TotalMinutes == 91, "…接着往上加");

        // 事件簿：找得到最早那天；她的一天看得到，不当做梦的素材
        string dir = Path.Combine(Path.GetTempPath(), "lolischat_first_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            DateTime? First(DateTime from = default) => new JournalBook(dir, new ManualClock(at)).TryFirstAt(from, out var first) ? first : DateTime.MaxValue;
            Check(First() == null, "事件簿是空的：没有最早那天");
            string month = Path.Combine(dir, "2026-10.jsonl");
            var book = new JournalBook(dir, new ManualClock(at));
            int told = 0;
            book.Added += _ => told++;
            Directory.CreateDirectory(month);
            Check(!book.TryAdd(JournalKinds.Milestone, "虚构") && told == 0 && book.Recent(5).Count == 0, "写不进文件：不算记过，也不通知");
            Directory.Delete(month);
            Check(book.TryAdd(JournalKinds.Milestone, "虚构") && told == 1 && File.ReadAllLines(month).Length == 1, "写得进了：再来一次就有了");
            File.Delete(month);
            File.WriteAllText(Path.Combine(dir, "2026-08.jsonl"), "坏的一行\n");
            File.WriteAllText(Path.Combine(dir, "2026-09.jsonl"), "{\"at\":\"2026-09-27T10:00:00\",\"kind\":\"life.start\",\"text\":\"虚构\"}\n{\"at\":\"2026-09-26T02:00:00\",\"kind\":\"life.start\",\"text\":\"虚构\"}\n");
            Check(First() == new DateTime(2026, 9, 26, 2, 0, 0), "最早那天：跳过坏的行，月里不按顺序也找得到");
            File.WriteAllText(Path.Combine(dir, "2000-01.jsonl"), "{\"at\":\"2000-01-01T00:03:00\",\"kind\":\"life.start\",\"text\":\"虚构\"}\n");
            Check(First(Milestones.Earliest) == new DateTime(2026, 9, 26, 2, 0, 0), "时间出过错的那几条跳过，接着往后找");
            string sept = Path.Combine(dir, "2026-09.jsonl"), aug = Path.Combine(dir, "2026-08.jsonl");
            File.WriteAllText(aug, "{\"at\":\"2026-08-01T10:00:00\",\"kind\":null,\"text\":\"虚构\"}\n");
            var whole = new JournalBook(dir, new ManualClock(at));
            Check(whole.TryRead(Milestones.Earliest, at, null, out var kept) && kept.Count == 2, "种类是空的那一行跳过，不出错");
            using (new FileStream(sept, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Check(!whole.TryRead(Milestones.Earliest, at, null, out _) && First(Milestones.Earliest) == DateTime.MaxValue, "有一个月的这会儿读不到：说得出来，不当成没记过");
                string wrote = "没拦住";
                try { whole.Import(new[] { new JournalEntry { At = new DateTime(2026, 9, 26, 2, 0, 0), Kind = JournalKinds.ActivityStarted, Text = "虚构" } }); } catch (IOException) { wrote = "拦住了"; }
                Check(wrote == "拦住了", "读不到时不导入：认不出哪些已经有了");
            }
        }
        finally { Directory.Delete(dir, true); }
        var only = DayTimeline.Build(new[] { new JournalEntry { At = at, Kind = JournalKinds.Milestone, Text = "里程碑 · 认识 7 天" } });
        Check(only.Single() is { Kind: DayKind.Milestone, Text: "里程碑 · 认识 7 天" }, "「她的一天」里看得到");
        Check(Dream.Facts(only, 0) == "", "只有里程碑的那天没有做梦的素材，不去问");

        Console.WriteLine("[心气小图] 近 30 天");
        var today = new DateTime(2026, 12, 22);
        var h = new MoraleHistoryState();
        MoraleHistory.Record(h, today, 40, 1);
        MoraleHistory.Record(h, today, 80, 1);
        MoraleHistory.Record(h, today.AddDays(-29), 60, 1);
        MoraleHistory.Record(h, today.AddDays(-30), 60, 1);
        var some = System.Text.Json.JsonSerializer.Deserialize<MoraleHistoryState>("{\"Days\":[{\"Day\":\"2026-12-20\",\"Minutes\":{\"60\":\"很久\"}},null,{\"Day\":\"2026-12-21\",\"Min\":50,\"Max\":50,\"Minutes\":{\"50\":3}}]}", LolisChat.Core.JsonOptions.Data)!;
        Check(some.Days.Single().Day == "2026-12-21" && System.Text.Json.JsonSerializer.Serialize(some, LolisChat.Core.JsonOptions.Data).Contains("2026-12-21"), "有一天写坏了：只丢那一天");
        var days = MoraleHistory.Window(d => MoraleHistory.Range(h, d), today, 30);
        Check(days.Count == 30 && days[^1].day == today && days[0].day == today.AddDays(-29) && days.Count(d => d.range != null) == 2, "从今天往前 30 天，没记录的空着，第 31 天不算");
        Check(MoraleHistory.Y(0, 90) == 90 && MoraleHistory.Y(100, 90) == 0 && MoraleHistory.Y(140, 90) == 0, "100 在顶上、0 在底下");
        Check(MoraleHistory.Span(days[^1].range!, 100, 10) is var (top, tall) && Math.Abs(top - 20) < 1e-9 && Math.Abs(tall - 40) < 1e-9, "竖条从最高画到最低");
        Check(MoraleHistory.Span(days[0].range!, 100, 10) == (35, 10), "一整天没动：也画得出来");
        Check(MoraleHistory.Span(new MoraleRange { Min = 100, Max = 100, Typical = 100 }, 100, 10) == (0, 10) && MoraleHistory.Span(new MoraleRange(), 100, 10) == (90, 10), "顶到头、掉到底：不画出界");
        Check(MoraleHistory.Slot(900, 30) == 22 && new[] { 660.0, 604, 430, 260 }.All(w => MoraleHistory.Slot(w, 30) * 30 <= w) && MoraleHistory.Slot(0, 30) == 8, "窗口窄了格子跟着收，30 天排得全");
    }

}
