using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Life;
using LolisChat.Kernel.Journal;

/// <summary>回顾：什么时候写、数得对不对、给她的素材、存的文件回忆册读得回来。</summary>
internal static partial class Program
{
    private static void RecapTests()
    {
        Console.WriteLine("[回顾] 月度、年终");
        var cfg = new RecapConfig();

        // 什么时候写
        Check(Recap.Due(new DateTime(2026, 12, 16, 10, 0, 0), cfg, new RecapState()) == null, "第一次装上时已过 7 号：上个月不补");
        Check(Recap.Due(new DateTime(2027, 2, 1, 9, 0, 0), cfg, new RecapState { LastMonth = "2026-12", LastYear = 2026 })?.Key == "2027-01", "每月 1~7 号写上个月");
        Check(Recap.Due(new DateTime(2027, 2, 3, 9, 0, 0), cfg, new RecapState { LastMonth = "2027-01", LastYear = 2026 }) == null, "写过了不再写");
        Check(Recap.Due(new DateTime(2026, 12, 31, 17, 0, 0), cfg, new RecapState { LastMonth = "2026-11" }) == null
            && Recap.Due(new DateTime(2026, 12, 31, 19, 0, 0), cfg, new RecapState { LastMonth = "2026-11" })?.Key == "2026", "年终回顾 12-31 晚上 18 点起");
        Check(Recap.Due(new DateTime(2027, 1, 2, 9, 0, 0), cfg, new RecapState { LastMonth = "2026-11" })?.Key == "2026"
            && Recap.Due(new DateTime(2027, 1, 2, 9, 0, 0), cfg, new RecapState { LastMonth = "2026-11", LastYear = 2026 })?.Key == "2026-12", "元旦后补年终，先年后月");
        Check(Recap.Due(new DateTime(2027, 1, 2, 9, 0, 0), new RecapConfig { Monthly = false, Yearly = false }, new RecapState()) == null, "都关着不写");
        var st = new RecapState { LastMonth = "2026-12" };
        Recap.MarkDone(st, RecapPeriod.Month(2026, 11));
        Recap.MarkDone(st, RecapPeriod.Year(2026));
        Check(st.LastMonth == "2026-12" && st.LastYear == 2026, "记下写到哪：补写更早的不往回退");
        Check(RecapPeriod.Parse("2026-11")?.Name == "十一月" && RecapPeriod.Parse("2026")?.IsYear == true && RecapPeriod.Parse("十一月") == null, "段的写法");

        // 数
        var p = RecapPeriod.Month(2026, 11);
        DateTime d(int day, int h, int m = 0) => new DateTime(2026, 11, day, h, m, 0);
        JournalEntry J(DateTime at, string kind, string text = "", params (string k, string v)[] data) =>
            new JournalEntry { At = at, Kind = kind, Text = text, Data = data.Length == 0 ? null : data.ToDictionary(x => x.k, x => x.v) };
        var journal = new[]
        {
            J(d(2, 10), JournalKinds.ActivityStarted, "", ("name", "学画画")),
            J(d(2, 12), JournalKinds.ActivityEnded),
            J(d(3, 10), JournalKinds.ActivityStarted, "", ("name", "学画画")),
            J(d(3, 11, 30), JournalKinds.ActivityEnded),
            J(d(4, 10), JournalKinds.ActivityStarted, "", ("name", "打扫")),
            J(d(5, 20), JournalKinds.Music, "", ("minutes", "90")),
            J(d(6, 9), JournalKinds.Weather, "天气 · 小雨 3~8°C"),
            J(d(6, 15), JournalKinds.Weather, "天气 · 小雨 3~8°C"),
            J(d(7, 9), JournalKinds.Weather, "天气 · 小雪"),
            J(d(8, 9), JournalKinds.QuestDone),
            J(d(8, 10), JournalKinds.Focus, "专心 · 25 分钟（番茄钟第 1 轮）"),
            J(d(9, 10), JournalKinds.HerInitiative),
            J(new DateTime(2026, 12, 1, 9, 0, 0), JournalKinds.QuestDone),   // 下个月的不算
        };
        var chat = new List<(DateTime, string)> { (d(2, 9), "user"), (d(2, 9, 1), "assistant"), (d(2, 21), "user"), (d(5, 9), "user"), (d(5, 9, 1), "assistant"), (new DateTime(2026, 10, 31, 23, 0, 0), "user") };
        var album = new[]
        {
            new AlbumItem { At = d(10, 12), Kind = AlbumKind.Painting }, new AlbumItem { At = d(11, 12), Kind = AlbumKind.Research },
            new AlbumItem { At = d(12, 12), Kind = AlbumKind.Sticker }, new AlbumItem { At = d(13, 12), Kind = AlbumKind.Recap },
        };
        var s = Recap.Count(p, journal, chat, album, new[] { d(2, 23), d(3, 23) });
        Check(s.ChatDays == 2 && s.HisLines == 3 && s.HerLines == 2 && s.Initiatives == 1, "聊天：几天、各说几句（别的月不算）");
        Check(s.Activities == 3 && Math.Abs(s.ActivityHours - 3.5) < 0.01 && s.TopActivity == "学画画" && s.TopActivityCount == 2, "活：次数、开工到收工的小时（没收工的不算）、最常做的");
        Check(s.MusicSessions == 1 && Math.Abs(s.MusicHours - 1.5) < 0.01 && s.RainyDays == 1 && s.SnowyDays == 1, "应援小时；同一天的天气只算一次");
        Check(s.Quests == 1 && s.FocusRounds == 1 && s.FocusMinutes == 25 && s.Paintings == 1 && s.Research == 1 && s.Stickers == 1 && s.Diaries == 2, "委托、专心（从文字里读分钟）、作品、贴纸、日记；回顾本身不算");
        var spent = Recap.Count(p, new[] { J(d(2, 10), JournalKinds.ActivityStarted, "", ("name", "学画画")), J(d(2, 20), JournalKinds.ActivityEnded, "", ("spend", "30.0")), J(new DateTime(2026, 11, 1, 0, 10, 0), JournalKinds.ActivityEnded, "", ("spend", "60.0")) }, new List<(DateTime, string)>(), Array.Empty<AlbumItem>(), Array.Empty<DateTime>());
        Check(Math.Abs(spent.ActivityHours - 1.5) < 0.01, "记着实际用时的照它算：中间电脑睡着的不算，跨月收工的也算上", $"{spent.ActivityHours}");
        Msg M(string role, string text, DateTime at) => new Msg { Role = role, Content = text, At = at };
        var twice = M("user", "在吗", d(2, 9)); string sent = HisPic.Mark("比心", "喜欢");
        var talk = Recap.Talk(new[] { twice, M("assistant", "在呀", d(2, 9, 1)), M("user", "在吗", d(2, 9)), M("user", sent, d(2, 10)), M("assistant", "嘿嘿", d(2, 10, 1)), M("user", "［系统·主动搭话］", d(2, 11)), M("assistant", "在忙吗", d(2, 11, 1)), M("user", "［系统·自言自语］", d(2, 12)), M("assistant", "好困", d(2, 12, 1)), M("user", "晚安", d(2, 13)), M("assistant", "……", d(2, 13, 1)) });
        Check(talk.Count(t => t.role == "user") == 2 && talk.Count(t => t.role == "assistant") == 2, "数聊天：归档和历史里重了的只算一次；表情图、她自己开口的、嘀咕的、没出声的不算", string.Join("｜", talk));
        var torn = new RecapState { LastMonth = null!, Unsaved = null!, Tries = null! }; RecapState.Fix(torn);
        Check(torn.LastMonth == "" && torn.Unsaved.Count == 0 && torn.Tries.Count == 0, "状态文件里缺了一截：补齐，不会一直写不了回顾");
        var lines = Recap.Lines(s);
        Check(lines[0].StartsWith("聊天 2 天，你说了 3 句") && lines.Any(l => l.Contains("最常做「学画画」")) && !lines.Any(l => l.Contains("游记")), "卡片上的几行：有的才写");
        Check(Recap.Lines(s, "他")[0].Contains("他说了") && new RecapStats().IsEmpty && !s.IsEmpty, "素材里称呼他；什么都没有算空");

        // 给她的素材
        var diaries = Recap.PickDiaries(Enumerable.Range(1, 30).Select(i => (d(i, 23), "第" + i + "天")), p, 10);
        Check(diaries.Count == 10 && diaries[0].StartsWith("11-01") && diaries.All(x => x.Contains("第")), "日记摘要多了就均匀挑");
        string ins = Recap.Instruction(p, s, diaries);
        Check(ins.Contains("十一月过完了") && ins.Contains("说成「常常」") && ins.Contains("只写素材里有的事") && ins.Contains("从日记里挑") && ins.Contains("他说了") && !Recap.Instruction(p, s, new List<string>()).Contains("从日记里挑"), "月度指令：素材、不念数字、不编；没有日记就不叫她挑事情说");
        string yins = Recap.Instruction(RecapPeriod.Year(2026), s, diaries, new[] { "十一月：聊天 2 天" });
        Check(yins.Contains("2026 年") && yins.Contains("每个月：") && yins.Contains("新的一年"), "年终指令带每个月的一行");
        Check(Recap.Parse("# 《慢慢的十一月》\n画了好多画。\n想你。", p) == ("慢慢的十一月", "画了好多画。\n想你。") && Recap.Parse("只有一句", p).title == "十一月回顾", "拆标题");

        // 存的文件回忆册读得回来
        string dir = Path.Combine(Path.GetTempPath(), "lolis-recap-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, Recap.FileName(p)), Recap.Markdown(p, new DateTime(2026, 12, 1, 9, 0, 0), "慢慢的十一月", lines, "画了好多画。"));
            File.WriteAllText(Path.Combine(dir, Recap.FileName(RecapPeriod.Year(2026))), Recap.Markdown(RecapPeriod.Year(2026), new DateTime(2026, 12, 31, 20, 0, 0), "这一年", lines, null));
            File.WriteAllText(Path.Combine(dir, "别的.md"), "# 不是回顾");
            var items = Album.Recaps(dir);
            Check(items.Count == 2 && items[0].Title == "这一年" && items[1].Title == "慢慢的十一月" && items[1].At.Month == 11, "回忆册：认文件名、新的在前、十一月的算在十一月");
            Check(items[1].Meta == "十一月回顾 · 12-01 写" && items[1].Text.Contains("- 聊天 2 天") && items[1].Text.EndsWith("画了好多画。") && !items[0].Text.Contains("画了好多画"), "旁注、数字行、她写的话；没写话的只有数字");
            Check(!Album.Days(items, t => t.Date).Any(), "「那天」不翻回顾");
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }
}
