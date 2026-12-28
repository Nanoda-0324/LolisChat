using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using LolisChat.Features.Expression;
using LolisChat.Features.Life;
using LolisChat.Kernel.Journal;

/// <summary>主面板：「她的一天」的时间线和小结、「回忆册」的画和笔记、按月、「那天」。</summary>
internal static partial class Program
{
    private static void PanelTests()
    {
        Console.WriteLine("[主面板] 她的一天、回忆册");
        JournalEntry E(string at, string kind, string text, string image = null) => new JournalEntry
        {
            At = DateTime.Parse("2026-12-15 " + at), Kind = kind, Text = text,
            Data = image == null ? null : new Dictionary<string, string> { ["image"] = image },
        };
        var entries = new[]
        {
            E("10:00", "note.life", "开始学习 · 研究"),
            E("09:00", JournalKinds.HerInitiative, "早呀，人家醒啦"),
            E("09:30", JournalKinds.MoraleBand, "心气 · 有点闷（他好久没跟你说话了）"),
            E("11:00", "note.up", "委托完成 · 摸摸头 ×3（连续 2 天）"),
            E("11:30", "note.down", "委托过期 · 一起听歌"),
            E("12:00", "note.paint", "草稿 · 雪夜", @"C:\画\过程\草稿.png"),
            E("12:30", "note.paint", "画作完成", @"C:\画\画_20261215_1230.png"),
            E("13:00", "note.ok", "研究笔记 · 企鹅为什么不冻脚"),
            E("13:10", "note.ok", "别的好事"),
            E("14:00", "note.sys", "VPet · 等级突破了"),
            E("15:00", "note.life", "读书 · 第 3 页"),
            E("16:00", JournalKinds.Monologue, "嘀咕一句"),
            E("17:00", JournalKinds.MoraleBand, "心气 · 开心"),
            E("18:00", JournalKinds.Debug, "调试台做的事"),
            E("18:30", "note.life", "   "),
        };
        var items = DayTimeline.Build(entries);
        Check(items.Count == 13 && items[0].Kind == DayKind.Talk && items.Select(i => i.At).SequenceEqual(items.Select(i => i.At).OrderBy(t => t)), "按时间排；调试记录、空的不上时间线");
        Check(items.Single(i => i.Text.StartsWith("草稿")).Image == @"C:\画\过程\草稿.png" && items.Single(i => i.Text == "等级突破了").Kind == DayKind.VPet, "画带图；VPet 的提示去掉前缀");
        Check(items.Single(i => i.Text.StartsWith("研究笔记")).Kind == DayKind.Research && items.Single(i => i.Text == "别的好事").Kind == DayKind.Up, "研究笔记单算，别的 ok 算好事");
        var sum = DayTimeline.Summarize(items);
        Check(sum.Talks == 1 && sum.Mutters == 1 && sum.Paintings == 1 && sum.Research == 1 && sum.QuestsDone == 1 && sum.QuestsMissed == 1 && sum.Pages == 1, "小结：开口、嘀咕、成画（草稿不算）、研究、委托完成和过期、读书");
        Check(sum.FirstMood == "有点闷" && sum.LastMood == "开心" && !sum.Empty && DayTimeline.Summarize(Array.Empty<DayItem>()).Empty, "心气从「有点闷」到「开心」；空的一天");
        Check(DayTimeline.DayOf(DateTime.Parse("2026-12-16 03:59", System.Globalization.CultureInfo.InvariantCulture)) == new DateTime(2026, 12, 15) && DayTimeline.DayOf(DateTime.Parse("2026-12-16 04:00", System.Globalization.CultureInfo.InvariantCulture)) == new DateTime(2026, 12, 16), "一天从早上 4 点算起：凌晨 3 点 59 还算前一天");
        var (from, to) = DayTimeline.Bounds(new DateTime(2026, 12, 15));
        Check(from == DateTime.Parse("2026-12-15 04:00", System.Globalization.CultureInfo.InvariantCulture) && to == DateTime.Parse("2026-12-16 04:00", System.Globalization.CultureInfo.InvariantCulture), "一天的起止");

        // 回忆册：画和笔记从文件夹里认
        string dir = Path.Combine(Path.GetTempPath(), "lolis_album_" + Guid.NewGuid().ToString("N").Substring(0, 6));
        string paint = Path.Combine(dir, "画"), notes = Path.Combine(dir, "笔记");
        Directory.CreateDirectory(Path.Combine(paint, "过程"));
        Directory.CreateDirectory(notes);
        File.WriteAllBytes(Path.Combine(paint, "画_20261205_1936.png"), new byte[] { 1 });
        File.WriteAllText(Path.Combine(paint, "画_20261205_1936.txt"), "\n戴着毛线帽的萝莉斯\n\n[英文提示词]", Encoding.UTF8);
        File.WriteAllBytes(Path.Combine(paint, "画_20261213_2228.png"), new byte[] { 1 });
        File.WriteAllBytes(Path.Combine(paint, "试画_20261214_1000.png"), new byte[] { 1 });
        File.WriteAllBytes(Path.Combine(paint, "过程", "草稿_20261213_2226.png"), new byte[] { 1 });
        File.WriteAllText(Path.Combine(paint, "说明.txt"), "不是图", Encoding.UTF8);
        File.WriteAllText(Path.Combine(notes, "研究_20261215_0155_为什么企鹅站在冰上脚不会冻僵.md"), "# 企鹅光脚踩冰居然不冻僵？\n\n正文", Encoding.UTF8);
        File.WriteAllText(Path.Combine(notes, "研究_20261130_2109_焦糖布丁.md"), "没有标题行的正文", Encoding.UTF8);
        var paintings = Album.Paintings(paint);
        Check(paintings.Count == 2 && paintings[0].At == DateTime.Parse("2026-12-13 22:28", System.Globalization.CultureInfo.InvariantCulture) && paintings[1].Title == "戴着毛线帽的萝莉斯" && paintings[0].Title == "画",
            "画：只认文件夹里直接放着的图（过程图、试画不算），时间取文件名，标题取同名 .txt 的第一行");
        var research = Album.ResearchNotes(notes);
        Check(research.Count == 2 && research[0].Title == "企鹅光脚踩冰居然不冻僵？" && research[1].Title == "焦糖布丁", "研究笔记：标题取「# …」，没有就用文件名里的题目");
        Check(Album.Paintings(Path.Combine(dir, "没有这个文件夹")).Count == 0 && Album.ResearchNotes((string)null).Count == 0, "文件夹不在：空的");
        Check(Album.StampOf("画_20261213_2228.png") == DateTime.Parse("2026-12-13 22:28", System.Globalization.CultureInfo.InvariantCulture) && Album.StampOf("随便.png") == null, "文件名里的时间");

        var all = paintings.Concat(research).Append(new AlbumItem { At = DateTime.Parse("2026-12-01 10:00", System.Globalization.CultureInfo.InvariantCulture), Kind = AlbumKind.Unlock, Title = "小笨蛋" }).ToList();
        var months = Album.ByMonth(all);
        Check(months.Count == 2 && months[0].month == new DateTime(2026, 12, 1) && months[0].items[0].At == DateTime.Parse("2026-12-15 01:55", System.Globalization.CultureInfo.InvariantCulture) && months[1].items.Single().Title == "焦糖布丁", "按月分组：新的月份在前，月里新的在前");
        var rng = new Random(7);
        var today = new DateTime(2026, 12, 15);
        var days = Album.Days(all, DayTimeline.DayOf).ToList();
        Check(days.Count == 4 && days.Contains(new DateTime(2026, 12, 14)) && !days.Contains(new DateTime(2026, 12, 1)),
            "「那天」能翻的日子：画和笔记那天（凌晨 1 点 55 的笔记算前一天）；小约定不算");
        var picks = Enumerable.Range(0, 40).Select(_ => Album.PickDay(days, today, rng)).ToList();
        Check(picks.All(p => p != null && p <= today.AddDays(-3)) && picks.Distinct().Count() > 1, "「那天」只翻三天以前的日子，随机");
        var again = Enumerable.Range(0, 20).Select(_ => Album.PickDay(days, today, rng, not: new DateTime(2026, 12, 13))).ToList();
        Check(again.All(p => p != new DateTime(2026, 12, 13)), "「再翻一天」不会翻回刚才那天");
        Check(Album.PickDay(new[] { today }, today, rng) == today && Album.PickDay(new[] { today.AddDays(2) }, today, rng) == null && Album.PickDay(Array.Empty<DateTime>(), today, rng) == null,
            "没有那么旧的就从今天和以前的里翻；以后的日子、一天都没有返回空");
        Check(Album.PickDay(new[] { today.AddDays(-5) }, today, rng, not: today.AddDays(-5)) == today.AddDays(-5), "只有一天可翻时还是它");
        var onDay = Album.OnDay(all, new DateTime(2026, 12, 14), DayTimeline.DayOf);
        Check(onDay.Count == 1 && onDay[0].Title == "企鹅光脚踩冰居然不冻僵？", "某一天的东西：按「她的一天」算日子");

        // 存放的地方换过：新旧两处合起来读，搬过去以后记录照样对得上
        string data = Path.Combine(dir, "数据"), was = Path.Combine(dir, "桌面上的画");
        Directory.CreateDirectory(Path.Combine(was, "过程"));
        File.WriteAllBytes(Path.Combine(was, "画_20261201_1000.png"), new byte[] { 1 });
        File.WriteAllText(Path.Combine(was, "画_20261201_1000.txt"), "旧的一张", Encoding.UTF8);
        File.WriteAllBytes(Path.Combine(was, "过程", "草稿_20261201_0950.png"), new byte[] { 1 });
        var at = OutputFolders.Of("", data, OutputFolders.Paintings, was);
        Check(at.Home == Path.Combine(data, "作品", "画") && Album.Paintings(at).Single().Title == "旧的一张", "默认存进数据目录的「作品」，以前那个文件夹里的照样读得到");
        Directory.CreateDirectory(at.Home);
        File.WriteAllBytes(Path.Combine(at.Home, "画_20261226_0900.png"), new byte[] { 1 });
        File.WriteAllBytes(Path.Combine(at.Home, "画_20261201_1000.png"), new byte[] { 2 });
        Check(Album.Paintings(at).Select(i => i.File).SequenceEqual(new[] { Path.Combine(at.Home, "画_20261226_0900.png"), Path.Combine(at.Home, "画_20261201_1000.png") }),
            "两处合起来，新的在前；同名的只算一张，认新地方那份");
        File.Delete(Path.Combine(at.Home, "画_20261201_1000.png"));
        string noted = Path.Combine(was, "画_20261201_1000.png"), draft = Path.Combine(was, "过程", "草稿_20261201_0950.png");
        Check(at.Find(noted) == noted && at.Left == 3, "记着的那张还在原处就是它");
        Check(at.BringOver() == (3, 0) && !Directory.Exists(was) && at.Left == 0, "搬过来：小文件夹照样，搬空的收掉");
        Check(at.Find(noted) == Path.Combine(at.Home, "画_20261201_1000.png") && at.Find(draft) == Path.Combine(at.Home, "过程", "草稿_20261201_0950.png")
            && OutputFolders.Same(noted, at.Find(noted)) && at.Find(Path.Combine(was, "没有.png")) == null && at.Find(null) == null, "搬了以后，记录里的老路径找得到新位置；真没有的返回空");
        Directory.CreateDirectory(was);
        File.WriteAllBytes(noted, new byte[] { 3 });
        Check(at.BringOver() == (0, 1) && File.Exists(noted) && File.ReadAllBytes(at.Find("画_20261201_1000.png")!)[0] == 1, "那边已经有同名的：不盖、不删，留在原处");
        var picked = OutputFolders.Of(notes, data, OutputFolders.Notes, was);
        Check(picked.Home == notes && !picked.Old.Any() && picked.Sub("游记").Home == Path.Combine(notes, "游记") && OutputFolders.Of(null, data, "笔记", null).All.Count() == 1, "他自己填了文件夹就只认那个");

        // 那天的活、有记录的日子、委托详情
        JournalEntry W(string at, string kind, string text, params (string k, string v)[] data) => new JournalEntry
        {
            At = DateTime.Parse("2026-12-15 " + at), Kind = kind, Text = text, Data = data.ToDictionary(d => d.k, d => d.v),
        };
        var digest = DayTimeline.Digest(new[]
        {
            E("09:00", "note.life", "完成 · 跳绳"), W("08:00", JournalKinds.ActivityStarted, "开始工作 · 清屏", ("name", "清屏")), E("11:00", "note.life", "完成 · 学画画"),
            W("10:00", JournalKinds.ActivityEnded, "玩耍 · 跳绳 · 用时 10 分钟（时间到）", ("name", "跳绳")), E("12:00", "note.life", "开始玩耍 · 跳舞"),
            W("13:00", JournalKinds.Music, "跟着音乐应援 · 5 分钟", ("minutes", "5")), W("13:30", JournalKinds.Music, "跟着音乐应援 · 1 分钟", ("minutes", "1")),
            E("07:00", JournalKinds.Weather, "天气 · 小雨 3~8°C"),
        });
        Check(digest.Activities.SequenceEqual(new[] { "清屏", "跳绳", "学画画" }), "那天干了什么：工作日志的开工收工 + 完成小标签，按先后、同一件只算一次（「开始」小标签不算，工作日志里有）");
        Check(digest.MusicSessions == 1 && digest.MusicMinutes == 5 && digest.Weather == "小雨 3~8°C", "应援只算够 2 分钟的；天气去掉前缀");
        Check(DayTimeline.Days(entries).SequenceEqual(new[] { new DateTime(2026, 12, 15) }) && !DayTimeline.Days(new[] { E("18:00", JournalKinds.Debug, "调试") }).Any()
            && DayTimeline.Days(new[] { W("10:00", JournalKinds.ActivityEnded, "收工", ("name", "x")) }).Count() == 1,
            "有记录的日子：时间线上有东西、或者开过工收过工（1.x 导进来的老日子只有工作日志）；调试记录不算");
        var chipsOnly = DayTimeline.Summarize(DayTimeline.Build(new[] { E("12:21", "note.up", "委托完成 · 投喂：零食"), E("12:21", "note.up", "委托完成 · 心气 +11"), E("13:00", "note.down", "委托过期 · 心气 −3") }));
        Check(chipsOnly.QuestsDone == 1 && chipsOnly.QuestsMissed == 0, "数委托时不把心气飘字的小标签（「委托完成 · 心气 +11」）也算进去");
        JournalEntry Q(string at, string kind, string text, Dictionary<string, string> data = null) => new JournalEntry { At = DateTime.Parse("2026-12-15 " + at), Kind = kind, Text = text, Data = data };
        var quests = DayTimeline.Quests(new[]
        {
            Q("20:00", JournalKinds.QuestExpired, "委托过期 · 陪聊 16 句", new Dictionary<string, string> { [DayTimeline.QuestKindKey] = "quick", [DayTimeline.QuestProgressKey] = "8/16", ["morale"] = "-3" }),
            Q("12:21", JournalKinds.QuestDone, "委托完成 · 投喂：零食", new Dictionary<string, string> { [DayTimeline.QuestKindKey] = "daily", [DayTimeline.QuestProgressKey] = "1/1" }),
            Q("13:00", JournalKinds.QuestExpired, "委托过期 · 去喝杯水"),
            Q("14:00", "note.down", "委托过期 · 去喝杯水"),
        });
        Check(quests.Count == 3 && quests[0].Done && quests[0].Title == "投喂：零食" && quests[0].Detail == "今日委托", "委托详情：按先后；完成的写种类（不写进度）；聊天小标签不重复算");
        Check(!quests[2].Done && quests[2].Detail == "随口一句 · 做到 8/16" && quests[1].Detail == null && quests[1].Title == "去喝杯水", "错过的写做到哪；早先没记种类的只有名字");
        try { Directory.Delete(dir, true); } catch { }
    }
}
