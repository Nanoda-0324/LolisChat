using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Features.Bond;
using LolisChat.Features.Companion;
using LolisChat.Features.Expression;
using LolisChat.Kernel.Diagnostics;
using LolisChat.Features.Life;

/// <summary>阶段四第一波：小计划、晨间小报、一天模拟器。</summary>
internal static partial class Program
{
    private static void DayPlanTests()
    {
        Console.WriteLine("[小计划] 定计划、认进度、挑活先照计划、晚上对一下");
        var options = new List<ActOption>
        {
            new ActOption { Kind = ActKind.Study, Name = "学书法", LevelLimit = 0 },
            new ActOption { Kind = ActKind.Study, Name = "学画画", LevelLimit = 0 },
            new ActOption { Kind = ActKind.Study, Name = "研究", LevelLimit = 0 },
            new ActOption { Kind = ActKind.Work, Name = "删错误", LevelLimit = 0 },
            new ActOption { Kind = ActKind.Play, Name = "跳舞", LevelLimit = 0 },
            new ActOption { Kind = ActKind.Work, Name = "高级工作", LevelLimit = 999 },
        };
        var input = new PlanInputs
        {
            Options = options, Level = 10, CanRead = true, CanPaint = true, PaintWorks = new[] { "学画画" }, CanResearch = true, ResearchWorks = new[] { "研究" },
            Recent = new HashSet<string> { "学书法", "删错误" },
        };
        bool allGood = true;
        for (int seed = 0; seed < 60; seed++)
        {
            var items = DayPlanner.Make(input, 3, new Random(seed));
            var act = items.Where(i => i.Kind == PlanKind.Activity).ToList();
            allGood &= items.Count >= 2 && items.Count <= 3 && act.Count == 1 && act[0].Activity == "跳舞" && act[0].Text == "玩一会儿跳舞"
                && items.Select(i => i.Kind).Distinct().Count() == items.Count;
        }
        Check(allGood, "定两到三件：一件活（等级够的、最近没干过的；画画研究的活不算）+ 画画 / 研究 / 读书里一两样，不重样");
        var noFresh = DayPlanner.Make(new PlanInputs { Options = options.Take(1).ToList(), Level = 10, Recent = new HashSet<string> { "学书法" } }, 3, new Random(1));
        Check(noFresh.Count == 1 && noFresh[0].Activity == "学书法" && noFresh[0].Text == "学一会儿学书法", "都干过了也照样定（只有一件能干就定它）；别的都关着就只一件");
        var hours = new PlanConfig();
        Check(!hours.TimeToMake(new DateTime(2026, 12, 28, 5, 59, 0)) && hours.TimeToMake(new DateTime(2026, 12, 28, 6, 0, 0)) && hours.TimeToMake(new DateTime(2026, 12, 28, 20, 59, 0)) && !hours.TimeToMake(new DateTime(2026, 12, 28, 21, 0, 0)), "小计划：到了晚上对账的点就不再定今天的");
        Check(DayPlanner.Make(new PlanInputs { Options = Array.Empty<ActOption>() }, 3, new Random(1)).Count == 0, "能干的一件都没有、别的也关着：空的");
        var paint = DayPlanner.Make(new PlanInputs { Options = options, Level = 10, CanPaint = true, PaintWorks = new[] { "学画画" } }, 2, new Random(3)).Single(i => i.Kind == PlanKind.Paint);
        Check(paint.Activity == "学画画" && paint.Text == "画一张画", "画画那件对应「学画画」这件活（自理先挑它）");

        var s = new DayPlanState
        {
            Day = "2026-12-15",
            Items = new List<PlanItem>
            {
                new PlanItem { Kind = PlanKind.Activity, Activity = "跳舞", Text = "玩一会儿跳舞" },
                new PlanItem { Kind = PlanKind.Read, Text = "读两页书", Target = 2 },
                new PlanItem { Kind = PlanKind.Paint, Activity = "学画画", Text = "画一张画" },
            },
        };
        var at = new DateTime(2026, 12, 15, 10, 0, 0);
        Check(DayPlanner.Prefer(s, options, 10)?.Name == "跳舞", "挑活：先挑计划里第一件还没做的活");
        Check(DayPlanner.NoteActivity(s, "删错误", at) == null && DayPlanner.NoteActivity(s, "跳舞", at)?.Text == "玩一会儿跳舞" && s.Items[0].DoneAt == at, "干完对上的那件活才算");
        Check(DayPlanner.Prefer(s, options, 10)?.Name == "学画画", "做完了就挑下一件（读书没有对应的活，跳过）");
        Check(DayPlanner.Note(s, PlanKind.Read, at) == null && s.Items[1].Progress == 1 && DayPlanner.Fragment(s).Contains("读两页书（读了 1 页）"), "读了一页：还没做完，实况里写读了几页");
        Check(DayPlanner.Note(s, PlanKind.Read, at)?.Text == "读两页书" && DayPlanner.Note(s, PlanKind.Read, at) == null, "读够两页做完；再读不重复算");
        Check(DayPlanner.Review(s) == "小计划做完了 2 件（玩一会儿跳舞、读两页书），画一张画没来得及。", "晚上对一下：做完几件、哪件没来得及");
        Check(DayPlanner.Fragment(s).StartsWith("你今天给自己定的小计划：玩一会儿跳舞（做完了）"), "实况：她今天给自己定的小计划");
        s.Review = DayPlanner.Review(s);
        Check(DayPlanner.Fragment(s).StartsWith("你今晚对了一下今天的小计划："), "对过以后实况换成那句小结");
        DayPlanner.Note(s, PlanKind.Paint, at);
        Check(DayPlanner.Review(s).StartsWith("小计划全做完了") && DayPlanner.Prefer(s, options, 10) == null, "全做完：不再偏向哪件活");
        Check(DayPlanner.Fragment(null) == null && DayPlanner.Fragment(new DayPlanState()) == null && DayPlanner.Review(new DayPlanState()) == "今天没定小计划。", "没计划：实况里不写");
    }

    private static void MorningTests()
    {
        Console.WriteLine("[晨间小报] 头条、两栏、梦，她那句的材料");
        var empty = new MorningInput { Yesterday = new DateTime(2026, 12, 14) };
        Check(!MorningReport.Worth(empty) && MorningReport.Lay(empty) is { Headline: "平平常常的一天", Yesterday.Count: 0, Today.Count: 0, Dream: null } && MorningReport.Facts(empty) == "平平常常的一天", "昨天什么都没有：不弹");
        var m = new MorningInput
        {
            Yesterday = new DateTime(2026, 12, 14),
            Summary = new DaySummary { Talks = 3, Mutters = 1, QuestsDone = 2, QuestsMissed = 1, Pages = 2, FirstMood = "有点闷", LastMood = "开心" },
            Chats = 12,
            Paintings = new[] { "雪地里的脚印", "戴着毛线帽的萝莉斯坐在任务栏上，晃着小脚丫接飘落的雪花。" },
            Research = new[] { "企鹅光脚踩冰居然不冻僵？" },
            PlanReview = "小计划做完 2/3 件",
            PlanToday = new[] { "学一会儿书法", "画一张画", "读两页书", "玩一会儿跳舞" },
            Dream = "我梦见雪落在画纸上，一片一片都变成了小猫。\n它们排着队要吃布丁，我一只一只地喂，喂到天亮布丁还剩下半碗，谁也不肯走。",
        };
        var lay = MorningReport.Lay(m);
        Check(MorningReport.Worth(m) && lay.Headline == "新画《戴着毛线帽的萝莉斯坐在任务栏上》，一天画了 2 张", "头条是最后画的那张，题目太长只留头一截：" + lay.Headline);
        Check(lay.Yesterday.SequenceEqual(new[] { "弄明白了企鹅光脚踩冰居然不冻僵", "一起做完 2 件小事", "聊了 12 句" }) && lay.Today.Count == MorningReport.MaxItems, "两栏各最多三条：" + string.Join("｜", lay.Yesterday));
        Check(lay.Dream == "雪落在画纸上，一片一片都变成了小猫。", "梦：去掉「我梦见」，太长停在说完的一句：" + lay.Dream);
        string facts = MorningReport.Facts(m), ask = MorningReport.Instruction(m);
        Check(facts.Contains("你画了「雪地里的脚印」") && facts.Contains("他陪你做完了 2 件小事") && facts.Contains("你今天打算：学一会儿书法") && facts.Contains("昨晚你梦见：雪落"), "她那句的材料：几件事、今天的打算、梦");
        Check(!facts.Contains("过期") && !facts.Contains("嘀咕") && !facts.Contains("找他") && !(lay.Headline + string.Join("", lay.Yesterday)).Contains("过期"), "找了几次、过期几个：给他看的、给她的都不写");
        Check(ask.Contains("不超过 30 个字") && ask.Contains($"头条是「{lay.Headline}」") && ask.Contains("别再念一遍"), "告诉她头条写了什么，别重复");
        var chatOnly = MorningReport.Lay(new MorningInput { Chats = 3, Summary = new DaySummary { FirstMood = "平常", LastMood = "平常" }, PlanReview = "小计划做完 1/2 件" });
        Check(chatOnly.Headline == "你们聊了 3 句" && chatOnly.Yesterday.SequenceEqual(new[] { "小计划做完 1/2 件", "心气一直平常" }) && MorningReport.Worth(new MorningInput { Chats = 3 }), "只聊了天也弹，头条就是聊天");
        Check(MorningReport.Lay(new MorningInput { Research = new[] { "为什么打哈欠会传染？" } }).Headline == "弄明白了：为什么打哈欠会传染" && MorningReport.Lay(new MorningInput { Paintings = new[] { "一二三四五六七八九十一二三四五六七八九十" } }).Headline == "新画《一二三四五六七八九十一二三四五六七八…》", "没画画：弄明白的问题做头条；没有标点的长题目截断");
        Check(MorningReport.Lay(new MorningInput { Dream = "我和他猜拳，" + new string('赢', 60) }).Dream == "我和他猜拳，" + new string('赢', 34) + "…", "梦里一句话太长：截断");
    }

    private sealed class KSimProbe : ISimPart
    {
        public int Ticks, Present, Sleeping, Working, Spoke, Asks;
        public void Tick(SimWorld w, IList<SimEvent> events)
        {
            Ticks++;
            if (w.Present) Present++;
            if (w.PetSleeping) Sleeping++;
            if (w.PetWorking) Working++;
            // 每天 10:00 整问他一句（看剧本会不会按几率回）
            if (w.Now.Hour == 10 && w.Now.Minute == 0 && w.Now.Second == 0) { Asks++; events.Add(new SimEvent { At = w.Now, Kind = "开口", Text = "问一句", WantsReply = true }); }
        }
        public void UserSpoke(SimWorld w) => Spoke++;
    }

    private static void DaySimTests()
    {
        Console.WriteLine("[一天模拟器] 剧本、她的作息、他回话；陪伴和小委托按真规则走一天");
        var day = new DateTime(2026, 12, 15);
        var probe = new KSimProbe();
        var script = new DayScript { AtComputer = DayScript.Office, ChatsPerHour = 0, ReplyChance = 1, PetSleepFrom = 23, PetSleepTo = 8, PetActivities = true, RestMinutes = 6, ActivityMinutes = 40 };
        var r = DaySim.Run(day, script, new ISimPart[] { probe }, seed: 3);
        Check(probe.Ticks == 2880, "从早上 4 点到第二天 4 点，每 30 秒一拍");
        Check(probe.Present == (3 + 4 + 3.5) * 120, "他在电脑前的拍数正好是剧本的那几段（上班族 10.5 小时）");
        Check(probe.Sleeping == 9 * 120 && r.Count("睡") == 1 && r.Count("醒") == 1, "她 23 点睡到 8 点");
        Check(probe.Working > 0 && r.Count("开活") > 5, "醒着时歇一会儿、干一件活，轮着来");
        Check(probe.Asks == 1 && probe.Spoke == 1 && r.Count("他回了") == 1, "她问的那句：他在、回话几率 100%，就回她");
        var again = DaySim.Run(day, script, new ISimPart[] { new KSimProbe() }, seed: 3);
        Check(again.Events.Count == r.Events.Count, "同一个种子跑出来一样");

        // 陪伴：真规则，看安静时段、她睡觉时不开口，开口次数也不离谱
        var cfg = new ProactiveConfig();
        ProactiveConfig.Normalize(cfg);
        cfg.ScheduledTime = "";
        cfg.Drive.Mode = "on";
        var quietScript = new DayScript { AtComputer = DayScript.AllDay, ChatsPerHour = 0.5, ReplyChance = 0.7, PetSleepFrom = 23, PetSleepTo = 8, QuietAt = cfg.InQuietHours };
        var comp = DaySim.Run(day, quietScript, new ISimPart[] { new CompanionSim(cfg, 60, 15, day.AddHours(4), seed: 5) }, seed: 5);
        var talks = comp.Events.Where(e => e.Kind == "开口" || e.Kind == "嘀咕").ToList();
        Check(talks.Count > 0 && talks.Count < 80, $"开口欲打开、整天在电脑前：一天开口和嘀咕 {talks.Count} 次（有，但不离谱）");
        Check(talks.All(e => !cfg.InQuietHours(e.At)), "安静时段里一句都不说");
        Check(comp.Count("他说话") > 0 && comp.Count("他回了") > 0, "他在电脑前也会自己找她说话、回她");
        var off = new ProactiveConfig();
        ProactiveConfig.Normalize(off);
        off.Enabled = false;
        off.ScheduledTime = "";
        var silent = DaySim.Run(day, quietScript, new ISimPart[] { new CompanionSim(off, 60, 15, day.AddHours(4), seed: 5) }, seed: 5);
        Check(silent.Count("开口") == 0, "主动找你说话关着：一句都不主动说");

        // 小委托：今日委托 10 点后、他在才出；随口一句不超过每天上限
        var qcfg = new QuestConfig();
        var quests = DaySim.Run(day, new DayScript { AtComputer = DayScript.Office, ChatsPerHour = 0, PetSleepFrom = 23, PetSleepTo = 8, QuietAt = cfg.InQuietHours }, new ISimPart[] { new QuestSim(qcfg, seed: 7) }, seed: 7);
        var issued = quests.Events.Where(e => e.Kind == "委托").ToList();
        Check(issued.Count(e => e.Text.StartsWith("今日委托")) == 1 && issued.First(e => e.Text.StartsWith("今日委托")).At.Hour >= 10, "今日委托一天一个、10 点以后");
        Check(issued.Count(e => e.Text.StartsWith("随口一句")) <= qcfg.QuickMaxPerDay, "随口一句不超过每天上限");
        Check(issued.All(e => DayScript.Office.Any(s => (e.At - day).TotalHours >= s.Item1 && (e.At - day).TotalHours < s.Item2)), "只在他在电脑前的时候出题");
        Check(quests.Count("报喜") + quests.Count("过期") <= issued.Count, "出的题要么做到（她报喜）、要么过期");
    }
}
