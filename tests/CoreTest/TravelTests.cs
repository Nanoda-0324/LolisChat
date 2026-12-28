using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using LolisChat.Features.Companion;
using LolisChat.Features.Expression;
using LolisChat.Features.Life;
using LolisChat.Kernel;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.World;

/// <summary>出门旅行（旅行 DLC）：出门回来进事件簿、停在半路不算回来、路上照常说话、路上的事写进游记。</summary>
internal static partial class Program
{
    private static async Task TravelTests()
    {
        Console.WriteLine("[旅行] 出门回来进事件簿、重启接着算、路上照常说话、路上的事写进游记");
        var t0 = new DateTime(2026, 12, 25, 10, 0, 0);

        var log = new TravelLog();
        Check(log.Step(false, null, t0) == null, "没出门：什么都不记");
        var start = log.Step(true, null, t0.AddMinutes(1));
        Check(start?.kind == JournalKinds.TravelStarted && start?.text == "出门旅行" && start?.data.Count == 0, "出门那一拍记一条；还不知道去哪就不写");
        Check(log.Step(true, "  海边 ", t0.AddMinutes(2)) == null, "旅行中不重复记");
        var back = log.Step(false, null, t0.AddMinutes(96));
        Check(back?.kind == JournalKinds.TravelEnded && back?.data["destination"] == "海边" && back?.data["minutes"] == "95"
            && back?.text == "旅行回来 · 海边（走了 1.6 小时）", "回来记一条：去哪（后来才读到的也补上）、走了多久");
        Check(log.Step(false, null, t0.AddMinutes(97)) == null, "回来以后不再记");
        var s2 = log.Step(true, "雪山", t0.AddHours(3));
        var b2 = log.Step(false, "", t0.AddHours(3).AddMinutes(30));
        Check(s2?.text == "出门旅行 · 去雪山" && s2?.data["destination"] == "雪山" && b2?.text == "旅行回来 · 雪山（走了 30 分钟）", "第二趟：出门就知道去哪；不到一个半小时写分钟");

        // 旅行中重启 VPet：事件簿里最后一条是「出门」，接着算，不重记出门
        var resumed = new TravelLog();
        resumed.Resume(new JournalEntry { At = t0, Kind = JournalKinds.TravelStarted, Text = "出门旅行 · 去古镇", Data = new Dictionary<string, string> { ["destination"] = "古镇" } }, t0.AddMinutes(20));
        Check(resumed.Step(true, "古镇", t0.AddMinutes(21)) == null, "重启后接着算：不再记一次出门");
        var rb = resumed.Step(false, null, t0.AddMinutes(40));
        Check(rb?.data["minutes"] == "40" && rb?.data["destination"] == "古镇", "回来时从当初出门算起");
        var stale = new TravelLog();
        stale.Resume(new JournalEntry { At = t0, Kind = JournalKinds.TravelStarted, Text = "出门旅行" }, t0.AddDays(3));
        Check(stale.Step(false, null, t0.AddDays(3)) == null, "三天前的「出门」没有「回来」（那次没正常关）：不接着算");
        var ended = new TravelLog();
        ended.Resume(new JournalEntry { At = t0, Kind = JournalKinds.TravelEnded, Text = "旅行回来" }, t0.AddMinutes(5));
        ended.Resume(null, t0);
        Check(ended.Step(false, null, t0.AddMinutes(6)) == null && ended.Step(true, null, t0.AddMinutes(7))?.kind == JournalKinds.TravelStarted, "最后一条是「回来」或者没有：照常");

        // 「她的一天」时间线
        var day = DayTimeline.Build(new[]
        {
            new JournalEntry { At = t0, Kind = JournalKinds.TravelStarted, Text = "出门旅行 · 去雪山" },
            new JournalEntry { At = t0.AddMinutes(30), Kind = JournalKinds.TravelEnded, Text = "旅行回来 · 雪山（走了 30 分钟）" },
        });
        Check(day.Count == 2 && day.All(i => i.Kind == DayKind.Life) && day[0].Text == "出门旅行 · 去雪山", "出门、回来都上「她的一天」");

        // 路上她还在桌面上：照常搭话、嘀咕、掷骰子；他正看故事（Busy）时不搭
        var cfg = new ProactiveConfig { JitterMinutes = 0, QuietEnabled = false };
        ProactiveDecision Ask(bool watching) => new ProactiveScheduler(new ProactiveState(), t0, () => 0.5)
            .Check(cfg, t0.AddHours(1), new ProactiveEnv { IsActiveApi = true, DriveWants = true, PetState = "Travel", Busy = watching });
        Check(Ask(false).Speak && !Ask(true).Speak, "旅行路上照常搭话；他正看这一站的故事就不搭");
        var drive = new SpeakDrive(() => 0);
        drive.Restore(100, DateTime.MinValue);
        var loop = new CompanionLoop(new ProactiveScheduler(new ProactiveState(), t0, () => 0), drive, new Morale(60, "", DateTime.MinValue), () => cfg, () => 0);
        Check(loop.Tick(new CompanionInputs { Now = t0.AddHours(2), PetState = "Travel" }).Fired, "旅行路上照常掷开口骰子");

        // 开口仲裁：路上照说；故事窗口开着时一般的话先等，紧急的照说，关了再说
        var clock = new ManualClock(t0);
        var speaker = new KSpeaker();
        var voice = new VoiceArbiter(speaker, clock, () => new VoiceRules(), new MemoryLog());
        var road = new TripNow { Id = "a", Stage = TripStage.OnRoad, Place = "梦想乡", Region = "二次元", Vehicle = "电单车", MinutesLeft = 100 };
        async Task Beat(TripNow trip)
        {
            clock.Advance(TimeSpan.FromMinutes(2));
            var t = voice.Tick(new WorldSnapshot { Now = clock.Now, Activity = trip?.Stage == TripStage.OnRoad ? PetActivity.Traveling : PetActivity.Idle, Trip = trip });
            if (t != null) await t;
        }
        voice.Offer(KSay("展台", "看我的画"));
        await Beat(road);
        Check(speaker.Lines.Count == 1, "旅行路上：一般的话照说");
        var story = road with { Stage = TripStage.AtPlace, MinutesLeft = 0, Watching = true };
        voice.Offer(KSay("展台", "再看一张"));
        voice.Offer(KSay("线路", "断网了", VoicePriority.Urgent, busy: true));
        await Beat(story); await Beat(story);
        Check(speaker.Lines.Count == 2 && speaker.Lines[1].Text == "断网了", "他正看故事：一般的话先等，紧急的照说");
        await Beat(story with { Watching = false });
        Check(speaker.Lines.Count == 3 && speaker.Lines[2].Text == "再看一张", "故事窗口关了：接着说");

        // DLC 报了细节的一趟：停在半路、等他看故事都还算在外面，走完了才记回来
        var dlc = new TravelLog();
        var go = dlc.Step(true, "二次元", t0, road);
        Check(go?.text == "出门旅行 · 去梦想乡" && go?.data["region"] == "二次元" && go?.data["vehicle"] == "电单车" && go?.data["trip"] == "a", "出门：记到景点、哪一带、坐什么");
        Check(dlc.Step(false, null, t0.AddMinutes(30), road with { Paused = true, PauseReason = "正在睡觉" }) == null && dlc.Step(true, null, t0.AddMinutes(60), road) == null
            && dlc.Step(false, null, t0.AddMinutes(200), story) == null, "停在半路又接着走、到了等他看故事：都不算回来");
        string asked = null;
        var home = dlc.Step(false, null, t0.AddMinutes(230), road with { Stage = TripStage.Home }, id => { asked = id; return new TripDone(120, "神社的朋友", new[] { "[11:02] 路上遇到了「路边摊」：买了一串丸子" }); });
        Check(asked == "a" && home?.text == "旅行回来 · 梦想乡（走了 2 小时）" && home?.data["result"] == "神社的朋友" && home?.data["events"].Contains("路边摊") == true, "回来：净走了多久、结局、路上的事都从 DLC 的记录里拿");
        Check(dlc.Step(false, null, t0.AddMinutes(231), road with { Stage = TripStage.Home }) == null && dlc.Step(false, null, t0.AddMinutes(240)) == null, "等他看结算、结算完：不重复记");

        // 旅行中重启：DLC 读存档要一会儿，看着像没在旅行，别急着记「回来」
        JournalEntry Left(DateTime at) => new JournalEntry { At = at, Kind = JournalKinds.TravelStarted, Text = "出门旅行 · 去梦想乡", Data = go.Value.data };
        var boot = new TravelLog();
        boot.Resume(Left(t0), t0.AddMinutes(20));
        Check(boot.Step(false, null, t0.AddMinutes(20.2)) == null && boot.Step(true, null, t0.AddMinutes(20.5), road) == null && boot.Step(false, null, t0.AddMinutes(21)) != null, "刚启动时先等等；看到在路上以后，没了就是真回来了");
        var gone = new TravelLog();
        gone.Resume(Left(t0), t0.AddMinutes(20));
        Check(gone.Step(false, null, t0.AddMinutes(21)) == null && gone.Step(false, null, t0.AddMinutes(23))?.data["trip"] == "a", "等了两分钟还没有：回来了");
        var days = new TravelLog();
        days.Resume(Left(t0), t0.AddDays(5));
        Check(days.Step(true, null, t0.AddDays(5).AddMinutes(1), road) == null, "停在半路好几天的同一趟：不重记出门");
        var other = new TravelLog();
        other.Resume(Left(t0), t0.AddHours(5));
        var next = road with { Id = "b", Place = "英雄联邦" };
        Check(other.Step(true, null, t0.AddHours(5).AddSeconds(10), next)?.text == "旅行回来 · 梦想乡（走了 5 小时）" && other.Step(true, null, t0.AddHours(5).AddSeconds(15), next)?.text == "出门旅行 · 去英雄联邦", "没开 VPet 时走完了、又出了新的一趟：先记回来再记出门");

        // 写给她看的那一句
        Check(TripWords.OnRoad(road, "梦想乡").StartsWith("在旅行的路上，去梦想乡（载具：电单车），还要 1.7 小时到") && TripWords.OnRoad(null, null).StartsWith("在旅行的路上。")
            && TripWords.OnRoad(road with { RoadEvent = "路边摊" }, "梦想乡").Contains("碰上了「路边摊」，正等他选"), "实况：去哪、坐什么、还要多久、碰上了什么");
        Check(TripWords.Aside(null) == null && TripWords.Aside(road with { Paused = true, PauseReason = "正在睡觉" }) == "旅行停在半路（去梦想乡；正在睡觉），他在旅行界面里点继续才接着走"
            && TripWords.Aside(story).Contains("正陪你看") && TripWords.Aside(story with { Watching = false }).Contains("等他来一起看") && TripWords.Aside(road with { Stage = TripStage.Home }).Contains("刚从梦想乡"), "没在走的几种：停着、看故事、等他看、等结算");
        var worth = TripDone.Worth(new[] { "[10:00] 小测 出发前往二次元（载具：电单车）", "[10:20] 小测 从旅行书包吃了 面包 x1", "[10:31] 路上遇到了「路边摊」：\n买了一串丸子", "[12:00] 小测 抵达了目的地：梦想乡", "[12:03] 错过了路上的「大雨」" });
        Check(worth.Count == 2 && worth[0] == "[10:31] 路上遇到了「路边摊」： 买了一串丸子" && worth[1].Contains("大雨"), "旅行日志：只留碰到的事，吃喝赶路不要");
        var full = TravelTrip.From(new JournalEntry { At = t0.AddHours(3), Kind = JournalKinds.TravelEnded, Data = home.Value.data });
        string note = TravelNote.Instruction(full);
        Check(full.Events.Count == 1 && note.Contains("从梦想乡旅行回来（在二次元）") && note.Contains("坐的是电单车") && note.Contains("「神社的朋友」") && note.Contains("买了一串丸子") && !note.Contains("没记下来"), "游记：路上真的碰到的事写进素材");

        Console.WriteLine("[兼容检查] VPet 版本号两种写法互转");
        Check(LolisChat.Core.GameVersion.Text(11083) == "1.10.83" && LolisChat.Core.GameVersion.Text(11071) == "1.10.71" && LolisChat.Core.GameVersion.Text(9905) == "99.05", "整数转文字：跟 VPet 的 INTtoVER 一样");
        Check(LolisChat.Core.GameVersion.Number("1.10.83") == 11083 && LolisChat.Core.GameVersion.Number("v1.10.71") == 11071 && LolisChat.Core.GameVersion.Number(" 1.11.02.0 ") == 11102, "文字转整数");
        Check(LolisChat.Core.GameVersion.Number("1.10") == null && LolisChat.Core.GameVersion.Number("（读不到）") == null && LolisChat.Core.GameVersion.Number(null) == null && LolisChat.Core.GameVersion.Number("1.100.3") == null, "认不出来的是 null");

        TravelNoteTests();
    }

    private static void TravelNoteTests()
    {
        Console.WriteLine("[游记] 写不写、指令、标题正文、文件、回忆册、记忆、实况提一句");
        var end = new DateTime(2026, 12, 25, 16, 35, 0);
        var ended = new JournalEntry { At = end, Kind = JournalKinds.TravelEnded, Text = "旅行回来 · 海边（走了 1.6 小时）", Data = new Dictionary<string, string> { ["destination"] = "海边", ["minutes"] = "95" } };
        var trip = TravelTrip.From(ended);
        Check(trip?.Destination == "海边" && trip?.Minutes == 95 && trip?.End == end && trip?.Start == end.AddMinutes(-95), "从「旅行回来」读出这一趟");
        Check(TravelTrip.From(new JournalEntry { At = end, Kind = JournalKinds.TravelStarted, Text = "出门旅行" }) == null, "别的事件不算");
        var unknown = TravelTrip.From(new JournalEntry { At = end, Kind = JournalKinds.TravelEnded, Text = "旅行回来", Data = new Dictionary<string, string> { ["minutes"] = "30" } });
        Check(TravelNote.Where(trip) == "去海边" && TravelNote.Where(unknown) == "出门转了一圈" && TravelNote.Duration(95) == "1.6 小时" && TravelNote.Duration(30) == "30 分钟", "去哪、走了多久的写法");

        var cfg = new TravelConfig();
        var st = new TravelNoteState();
        Check(TravelNote.WhyNot(cfg, trip, st, end) == null, "开着、够久：写");
        Check(TravelNote.WhyNot(new TravelConfig { Notes = false }, trip, st, end) == "游记关着", "关着不写");
        Check(TravelNote.WhyNot(cfg, new TravelTrip { Destination = "海边", End = end, Minutes = 4 }, st, end)?.Contains("不到 10 分钟") == true, "出门不到 10 分钟不写");
        Check(TravelNote.WhyNot(cfg, trip, new TravelNoteState { Day = "2026-12-25", Today = 3 }, end)?.Contains("已经写了 3 篇") == true
            && TravelNote.WhyNot(cfg, trip, new TravelNoteState { Day = "2026-12-24", Today = 3 }, end) == null, "一天最多 3 篇，第二天重新算");

        string ins = TravelNote.Instruction(trip);
        Check(ins.Contains("海边") && ins.Contains("下午出的门") && ins.Contains("1.6 小时") && ins.Contains("第一行写一个小标题") && ins.Contains("只写感受"), "指令：去哪、几点出的门、走了多久、先标题后正文、不编旅途中的事");
        Check(TravelNote.Instruction(unknown).Contains("去了哪没记下来"), "不知道去哪也能写");

        var (t1, b1) = TravelNote.Parse("海边的风\n海风比想象中大。\n捡了一块白石头。", trip);
        var (t2, _) = TravelNote.Parse("# 《海边的风》\n正文", trip);
        var (t3, _) = TravelNote.Parse("标题：海边的风\n正文", trip);
        var (t4, b4) = TravelNote.Parse("海风好大，捡了一块白石头。", trip);
        var (t5, b5) = TravelNote.Parse("这一行太长了不像标题，海风好大好大，捡了一块白石头想给你看\n第二行", trip);
        Check(t1 == "海边的风" && b1 == "海风比想象中大。\n捡了一块白石头。" && t2 == "海边的风" && t3 == "海边的风", "第一行当标题（去掉 #、书名号、「标题：」），后面当正文");
        Check(t4 == "去海边" && b4 == "海风好大，捡了一块白石头。" && t5 == "去海边" && b5.StartsWith("这一行太长了"), "只有一行、第一行太长：都当正文，标题用去哪");

        Check(TravelNote.FileName(trip, "海边/的:风?") == "游记_20261225_1635_海边的风.md" && TravelNote.FileName(trip, "...") == "游记_20261225_1635_游记.md"
            && TravelNote.FileName(trip, new string('长', 30)).Length == "游记_20261225_1635_.md".Length + 20, "文件名：回来的时间、去掉不能用的字、太长截到 20 个字");

        // 写成文件，回忆册读回来；研究笔记不会把「游记」子文件夹里的算进去
        string notes = KTemp("travelnotes");
        string dir = System.IO.Path.Combine(notes, "游记");
        System.IO.Directory.CreateDirectory(dir);
        System.IO.File.WriteAllText(System.IO.Path.Combine(dir, TravelNote.FileName(trip, t1)), TravelNote.Markdown(trip, t1, b1));
        System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "随手记.md"), "没有格式的一段\n第二行");
        System.IO.File.WriteAllText(System.IO.Path.Combine(notes, "研究_20261225_1000_企鹅.md"), "# 企鹅\n正文");
        var album = Album.TravelNotes(dir);
        var item = album.FirstOrDefault(i => i.Title == "海边的风");
        Check(album.Count == 2 && album.All(i => i.Kind == AlbumKind.Travel) && item?.At == new DateTime(2026, 12, 25, 16, 35, 0)
            && item?.Meta == "12-25 16:35 回来 · 去海边 · 走了 1.6 小时" && item?.Text == b1, "回忆册读回来：标题、时间、旁注、正文");
        Check(album.Any(i => i.Title == "随手记" && i.Text == "没有格式的一段\n第二行" && i.Meta == null), "格式对不上的也收：文件名当标题");
        Check(Album.ResearchNotes(notes).Count == 1, "研究笔记只认文件夹里直接放着的，游记不算");
        Check(Album.TravelNotes(System.IO.Path.Combine(notes, "没有")).Count == 0 && Album.TravelNotes((string)null).Count == 0, "文件夹没有：空的");
        try { System.IO.Directory.Delete(notes, true); } catch { }

        // 记忆：走事件簿的奖励，记忆那边订着
        var (content, summary, topic) = TravelNote.Memory(trip, t1, b1);
        var data = new Reward { Remember = content, RememberSummary = summary, RememberTopic = topic }.ToData(new Dictionary<string, string> { ["file"] = "x.md" });
        var reward = Reward.From(new JournalEntry { At = end, Kind = JournalKinds.TravelNote, Text = "游记 · 海边的风", Data = data });
        Check(reward?.Remember?.Contains("《海边的风》") == true && reward.Remember.Contains("去海边") && reward.RememberTopic == "旅行" && reward.Morale == 0 && reward.Hearts == 0, "记忆：一趟一条，主题「旅行」；不碰心气和爱心");
        Check(DayTimeline.Build(new[] { new JournalEntry { At = end, Kind = JournalKinds.TravelNote, Text = "游记 · 海边的风" } }).Single().Kind == DayKind.Life, "游记上「她的一天」");

        // 写好以后三个小时里，实况提她一句（提一次就算）
        var s = new TravelNoteState { Title = t1, Text = b1, At = end };
        string f = TravelNote.Fragment(s, end.AddMinutes(20));
        Check(f != null && f.Contains("《海边的风》") && f.Contains("16:35") && s.Told && TravelNote.Fragment(s, end.AddMinutes(30)) == null, "实况提一句，只提一次");
        Check(TravelNote.Fragment(new TravelNoteState { Title = t1, Text = b1, At = end }, end.AddHours(4)) == null && TravelNote.Fragment(null, end) == null, "过了三个小时不提");
    }
}
