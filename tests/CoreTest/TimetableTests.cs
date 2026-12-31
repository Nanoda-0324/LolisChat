using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Features.Life;

internal static partial class Program
{
    /// <summary>她的日程：某一天有哪几条、几点该开哪条、等、错过、跨零点。</summary>
    private static void TimetableTests()
    {
        var fri = new DateTime(2026, 12, 25);   // 周五
        TimetableItem Do(string at, string what) => new TimetableItem { At = at, Do = what };
        TimetableItem Say(string at, string what, bool hers = false) => new TimetableItem { At = at, Say = what, Hers = hers };
        string Text(IEnumerable<Slot> l) => string.Join("、", l.Select(x => $"{x.At:dd HH:mm} {x.Item.What}"));
        var s = new TimetableState
        {
            Plans = { new TimetablePlan { Id = 1, Name = "工作日", Items = { Do("20:00", "翻资料"), Do("15:00", "随手画画"), Say("12:30", "该吃饭啦"), Do("23:50", "玩水") } } },
            Days = { new TimetableDay { Date = "2026-12-24", Plan = 1 }, new TimetableDay { Date = "2026-12-25", Plan = 1, Extra = { Do("9:30", "跳绳") } }, new TimetableDay { Date = "2026-12-26", Plan = 7 } },
        };
        Check(Text(Timetable.Of(s, fri)) == "25 09:30 跳绳、25 12:30 该吃饭啦、25 15:00 随手画画、25 20:00 翻资料、25 23:50 玩水", "日程：选的那套加上只在这天的，按钟点排好", Text(Timetable.Of(s, fri)));
        Check(Timetable.Of(s, fri.AddDays(1)).Count == 0 && Timetable.Of(s, fri.AddDays(2)).Count == 0 && Timetable.Of(s, fri).Count(x => x.Own) == 1, "那套删了、没排的日子：什么都没有");
        foreach (var x in Timetable.Of(s, fri.AddDays(-1)).Skip(2)) Timetable.Mark(s, x, RowState.Done, null, fri);
        Check(Timetable.Pending(s, fri.AddHours(9)).Count == 2, "…昨天没走完的两条还在（归模块去算错过）", Text(Timetable.Pending(s, fri.AddHours(9))));
        foreach (var x in Timetable.Pending(s, fri.AddHours(14))) Timetable.Mark(s, x, RowState.Missed, "她在睡觉", fri);
        Check(Timetable.Pending(s, fri.AddHours(14.9)).Count == 0 && Timetable.UntilNext(s, fri.AddHours(14.5)) == 30, "没到点：不开；离下一件半小时");
        var due = Timetable.Pending(s, fri.AddHours(15.2));
        Check(Text(due) == "25 15:00 随手画画" && !Timetable.Late(due[0], fri.AddHours(15.2), 45) && Timetable.Late(due[0], fri.AddHours(15.8), 45), "到点了：该开；四十五分钟后算过头");
        Check(Timetable.UntilNext(s, fri.AddHours(15.2)) == 0, "…在等的时候算 0 分钟");
        Timetable.Mark(s, due[0], RowState.Doing, null, fri.AddHours(15.2));
        const string Line = "今天给你排好的：09:30 跳绳（错过了）、15:00 随手画画（正在做）、20:00 翻资料、23:50 玩水；今天到点你要提醒他的：12:30 「该吃饭啦」（错过了）";
        Check(Timetable.Pending(s, fri.AddHours(15.3)).Count == 0 && Timetable.Fragment(s, fri.AddHours(15.3)) == Line, "开了就不再开；实况里那句", Timetable.Fragment(s, fri.AddHours(15.3))!);
        Check(Text(Timetable.Pending(s, fri.AddDays(1).AddMinutes(10))).Contains("25 23:50 玩水"), "深夜那条过了零点还算到点", Text(Timetable.Pending(s, fri.AddDays(1).AddMinutes(10))));
        s.Days.Add(new TimetableDay { Date = "2026-12-28", Plan = 1 });
        Timetable.Mark(s, Timetable.Of(s, fri.AddDays(3)).First(), RowState.Done, null, fri.AddDays(3).AddHours(15));
        Check(s.Marks.Count == 1, "只留最近两天的记号", s.Marks.Count.ToString());
        Check(Timetable.Fragment(new TimetableState(), fri) == null && Timetable.UntilNext(new TimetableState(), fri) == null, "没排：什么都没有");

        // 只有这天不一样：不做的、单独加的、撞了钟点的
        var p = new TimetableState
        {
            Plans = { new TimetablePlan { Id = 1, Items = { Do("09:00", "跳绳"), Do("15:00", "玩水"), Say("15:00", "喝水"), Do("20:00", "翻资料") } } },
            Days = { new TimetableDay { Date = "2026-12-25", Plan = 1, Skip = { "20:00 翻资料" }, Extra = { Do("15:00", "随手画画") } }, new TimetableDay { Date = "2026-12-26", Plan = 1 } },
        };
        Check(Text(Timetable.Of(p, fri)) == "25 09:00 跳绳、25 15:00 喝水、25 15:00 随手画画" && Timetable.Of(p, fri.AddDays(1)).Count == 4, "这天不做的不列；单独加的那件顶掉同一个钟点的；别的日子照旧", Text(Timetable.Of(p, fri)));
        Check(Timetable.Skipped(p, fri).Single().Do == "翻资料" && Timetable.Skipped(p, fri.AddDays(1)).Count == 0, "…不做的还列得出来，能恢复");
        Timetable.Mark(p, Timetable.Of(p, fri)[0], RowState.Past, null, fri);
        Check(Timetable.StateText(Timetable.Of(p, fri)[0], fri.AddHours(11)) == "安排时已经过了时间" && Timetable.Fragment(p, fri) == "今天给你排好的：15:00 随手画画；今天到点你要提醒他的：15:00 「喝水」" && Timetable.Fragment(p, fri, acts: false) == "今天到点你要提醒他的：15:00 「喝水」", "排上时已经过点的不跟她说；VPet 的日程表开着时只说提醒", Timetable.Fragment(p, fri) ?? "");
        var full = new TimetableState { Plans = { new TimetablePlan { Id = 1, Items = Enumerable.Range(8, 12).Select(h => Do($"{h:00}:00", "活" + h)).ToList() } }, Days = { new TimetableDay { Date = "2026-12-25", Plan = 1 } } };
        foreach (var x in Timetable.Of(full, fri).Take(5)) Timetable.Mark(full, x, RowState.Done, null, fri);
        Check(Timetable.Fragment(full, fri) == "今天给你排好的：11:00 活11（做完了）、12:00 活12（做完了）、13:00 活13、14:00 活14、15:00 活15、16:00 活16（一共 12 条）", "排得很满：只列眼前几条，写明一共几条", Timetable.Fragment(full, fri) ?? "");

        // 停了、重启
        var t = new TimetableState { Plans = { new TimetablePlan { Id = 1, Items = { Do("15:00", "随手画画"), Do("20:00", "翻资料"), Do("23:50", "玩水") } } }, Days = { new TimetableDay { Date = "2026-12-25", Plan = 1 } } };
        var three = Timetable.Of(t, fri);
        Timetable.Mark(t, three[0], RowState.Doing, null, fri);
        Check(!Timetable.Ended(t, "翻资料", true) && Timetable.Ended(t, "随手画画", true) && Timetable.Of(t, fri)[0].State == RowState.Done, "做到时间收工：做完了；别的活不算");
        Timetable.Mark(t, three[1], RowState.Doing, null, fri);
        Check(Timetable.Ended(t, "翻资料", false) && Timetable.StateText(Timetable.Of(t, fri)[1], fri) == "错过了：中途停止了", "做到一半停了：说清楚");
        Timetable.Mark(t, three[2], RowState.Doing, null, fri);
        Check(!Timetable.Restarted(t, "玩水") && Timetable.Restarted(t, null) && Timetable.Of(t, fri)[2] is { State: RowState.Missed, Why: "VPet 关闭了，没有做完" }, "重启后手上不是它了：不会一直挂着「在做」，也不重做");
        Check(Timetable.Pending(t, fri.AddHours(23.9)).Count == 0, "…有结果的不再开");
        var items = t.Plans[0].Items;
        Check(Timetable.Crowded(items, Do("15:00", "长活"), 400, 45)?.Do == "翻资料" && Timetable.Crowded(items, Do("15:00", "长活"), 300, 45) == null, "挨得太近：做完时后面那条已经等过头了才提醒");

        // 提醒
        var r = new TimetableState { Plans = { new TimetablePlan { Id = 1, Items = { Say("12:30", "吃饭", hers: true), Say("12:31", "喝水"), Do("13:00", "跳绳") } } }, Days = { new TimetableDay { Date = "2026-12-25", Plan = 1 } } };
        Check(Text(Timetable.SaySoon(r, fri.AddHours(12.49), 60)) == "25 12:30 吃饭" && !Timetable.SaySoon(r, fri.AddHours(12), 60).Any() && Timetable.UntilNext(r, fri.AddHours(12)) == 60, "快到点的提醒：要换成她自己的话的才提前想；自理让路只看活");
        Check(Timetable.SayStub(r.Plans[0].Items[0]).Contains("12:30") && Timetable.SayInstruction(r.Plans[0].Items[0]).Contains("「吃饭」"), "…她知道是几点、要说什么");

        // 手改坏的
        var broken = new TimetableState { Plans = { new TimetablePlan { Id = 3, Name = null!, Items = { Do("25:00", "写坏的"), Do("10:00", ""), null!, Do("10:00", "跳绳") } }, null! }, Days = null!, Marks = null! };
        TimetableState.Fix(broken);
        Check(broken.Plans.Count == 1 && broken.Plans[0].Items.Count == 1 && broken.Days.Count == 0 && broken.NextId == 4, "文件手改坏了：坏的去掉，别的照用");

        BookTests(fri, Do, Say);

        // 自理让路；自己的两样玩耍
        ActOption A(string name, ActKind kind, int minutes, int level = 0) => new ActOption { Name = name, Kind = kind, Minutes = minutes, LevelLimit = level };
        var acts = new List<ActOption> { A("学画画", ActKind.Study, 120), A("随手画画", ActKind.Play, 60), A("翻资料", ActKind.Play, 45), A("跳绳", ActKind.Play, 30), A("玩水", ActKind.Play, 90) };
        Check(SelfCareLogic.Before(acts, null).Count == 5 && string.Join("、", SelfCareLogic.Before(acts, 60).Select(o => o.Name)) == "随手画画、翻资料、跳绳" && SelfCareLogic.Before(acts, 0).Count == 0, "离下一条日程多久：来不及干完的不挑，到点了就都不挑");
        var plays = acts.Skip(1).ToList();
        var rnd = new Random(5);
        var got = Enumerable.Range(0, 400).Select(_ => SelfCareLogic.Choose(plays, 50, 1, 0.5, rnd).Name).ToList();
        Check(got.Count(Hobbies.Is) is > 230 and < 370 && got.Contains("跳绳"), "没套餐、心情好：多半随手画画、翻资料，也玩别的", got.Count(Hobbies.Is).ToString());
        Check(PaintLogic.IsPaintWork(new PaintConfig(), "随手画画") && PaintLogic.IsPaintWork(new PaintConfig { Works = new List<string>() }, "随手画画") && !PaintLogic.IsPaintWork(new PaintConfig(), "翻资料")
            && Research.IsResearchWork(new OutputsConfig { Works = new List<string>() }, "翻资料") && !Research.IsResearchWork(new OutputsConfig(), "随手画画"), "两样玩耍照样算画画、算研究，不用他去加名字");
        var plan = new DayPlanState { Items = { new PlanItem { Kind = PlanKind.Paint, Activity = "学画画", Text = "画一张画" } } };
        Check(DayPlanner.Prefer(plan, acts, 50)?.Name == "随手画画" && DayPlanner.Prefer(plan, acts.Take(1).ToList(), 50)?.Name == "学画画", "小计划里画一张画：先挑不用套餐的那样");
        var made = DayPlanner.Make(new PlanInputs { Options = acts, Level = 50, CanPaint = true, PaintWorks = new[] { "学画画" } }, 3, new Random(2));
        Check(made.Any(i => i.Kind == PlanKind.Paint && i.Activity == "随手画画") && !made.Any(i => i.Kind == PlanKind.Activity && Hobbies.Is(i.Activity)), "…早上定的也是它，不会写成「玩一会儿翻资料」");
        var given = Enumerable.Range(0, 20).Select(n => DayPlanner.Make(new PlanInputs { Options = acts, Level = 50, Scheduled = new[] { "玩水", "学画画" }, Recent = new[] { "玩水" } }, 1, new Random(n))[0].Activity).Distinct().ToList();
        Check(given.All(n => n is "玩水" or "学画画"), "日程里排了活：小计划的那件从里面挑", string.Join("、", given));
        var pass = new WorkPasses(null, new WorkPass("基础", true, 20, 0.2, fri.AddDays(3)));
        Check(pass.WhyNot(ActKind.Study, 5) == null && pass.WhyNot(ActKind.Study, 5, fri.AddDays(4)) == "学习套餐那时到期了" && (pass with { Study = pass.Study! with { Renews = true } }).WhyNot(ActKind.Study, 5, fri.AddDays(4)) == null, "排以后的日程：看那天套餐还在不在期里");
        Check(PaintLogic.IdeaSystem("猫") == PaintLogic.IdeaSystem("猫", "学画画") && PaintLogic.IdeaSystem("猫", "随手画画").Contains("「随手画画」"), "问她画什么：说的是手上这件");
        var ask = A("学书法", ActKind.Study, 30);
        Check(WorkAsk.Instruction(ask).StartsWith("你闲着，想去学点东西：学书法") && WorkAsk.Instruction(ask, planned: true).StartsWith("给你排好的日程到点了，该去学点东西：学书法"), "日程到点来问他：说清是排好的");
        var asking = new WorkAsk();
        asking.Open(ask, fri); asking.Drop(ask, fri);
        Check(asking.Resting(fri.AddMinutes(5)) && !asking.Resting(fri.AddMinutes(11)), "没问成：隔十分钟再试，不会一直问");
    }

    /// <summary>怎么排：存几套、套到哪几天、一个月的边、撤销、搬旧的。</summary>
    private static void BookTests(DateTime fri, Func<string, string, TimetableItem> Do, Func<string, string, bool, TimetableItem> Say)
    {
        string Days(IEnumerable<DateTime> l) => string.Join(" ", l.Select(d => d.ToString("MM-dd")));
        DateTime D(string s) => DateTime.Parse(s);
        var mon = fri.AddDays(3);
        Check(Days(TimetableBook.Span("week-work", fri)) == "12-25" && Days(TimetableBook.Span("week-rest", fri)) == "12-26 12-27" && Days(TimetableBook.Span("next-work", fri)) == "12-28 12-29 12-30 12-31 01-01"
            && Days(TimetableBook.Span("next-rest", fri)) == "01-02 01-03", "套用到：本周、下周的工作日和周末（从今天算起）", Days(TimetableBook.Span("next-work", fri)));
        Check(TimetableBook.Span("week-work", fri.AddDays(1)).Count == 0 && Days(TimetableBook.Span("week-rest", fri.AddDays(2))) == "12-27" && Days(TimetableBook.Span("next-work", fri.AddDays(2))).StartsWith("12-28") && TimetableBook.Span("week-work", mon).Count == 5, "周六再看「本周工作日」：已经过完了，是空的");
        Check(TimetableBook.Span("month-all", fri).Count == 32 && TimetableBook.Span("month-work", fri).Count + TimetableBook.Span("month-rest", fri).Count == 32 && TimetableBook.Last(D("2027-01-31")) == D("2027-02-28"), "一个月：到下个月的同一天；1 月 31 日到 2 月底");
        Check(TimetableBook.Allowed(fri, fri.AddHours(23)) && TimetableBook.Allowed(D("2027-01-25"), fri) && !TimetableBook.Allowed(D("2027-01-26"), fri) && !TimetableBook.Allowed(fri.AddDays(-1), fri), "过去的、一个月以外的不能排");

        var s = new TimetableState();
        var b = new TimetableBook(s);
        var now = fri.AddHours(10);
        var work = b.New(now).plan!;
        var place = TimetablePlace.In(work.Id);
        Check(work.Name == "日程 1" && b.Put(place, Do("15：00", "随手画画"), now) == null && work.Items[0].At == "15:00" && b.Put(place, Say("9:05", " 开工\n啦 ", false), now) == null && work.Items[1] is { At: "09:05", Say: "开工 啦" }, "新建一套、加两条：钟点、那句话都收拾整齐");
        Check(b.Put(place, Do("25:00", "跳绳"), now)!.Contains("时间写成") && b.Put(place, Do("15:00", "跳绳"), now)!.Contains("已经排了「随手画画」") && b.Put(place, Do("15:00", "随手画画"), now) == "这一条已经有了"
            && b.Put(place, Say("15:00", "", false), now)!.Contains("要她说什么") && b.Put(place, Say("15:00", new string('长', 101), false), now)!.Contains("100") && b.Put(place, Say("15:00", "喝水", false), now) == null, "加不了的都说为什么；同一个钟点可以再放一条提醒");
        Check(b.Put(place, Say("15:00", "喝水", true), now, Say("15:00", "喝水", false)) == null && work.Items.Single(i => i.Say == "喝水").Hers
            && b.Put(place, Say("15:30", "喝水", true), now, Say("15:00", "喝水", false)) == null && work.Items.Single(i => i.Say == "喝水").At == "15:30" && work.Items.Count == 3, "改一条：换掉原来的");
        Check(b.Put(place, Do("16:00", "跳绳"), now, Do("9:00", "没有的"))!.Contains("不在了") && b.Remove(place, Say("15:30", "喝水", true), now) == null && b.Remove(place, Say("15:30", "喝水", true), now) != null, "要改、要删的已经没了：说一声");

        // 套用、换掉、撤销
        int Used(int id) => TimetableBook.Used(s, id, fri);
        Check(b.Apply(work.Id, TimetableBook.Span("month-work", fri), now) == 22 && Used(work.Id) == 22 && Timetable.PlanOf(s, mon) == work && TimetableBook.Until(s, fri) == D("2027-01-25"), "套到一个月内的工作日", Used(work.Id).ToString());
        var rest = b.New(now, copyOf: work.Id).plan!;
        Check(rest.Name == "日程 1 2" && rest.Items.Count == 2 && rest.Items[0] != work.Items[0] && rest.Color != work.Color, "照着抄一套：各改各的，颜色不同", rest.Name);
        Check(b.Rename(rest.Id, "日程 1", now)!.Contains("已经有") && b.Rename(rest.Id, "  ", now) != null && b.Rename(rest.Id, new string('长', 13), now) != null && b.Rename(rest.Id, " 休息 ", now) == null && rest.Name == "休息", "改名：不能空、不能重、不能太长");
        var some = new[] { fri, mon, fri.AddDays(1), D("2027-02-01") };
        Check(TimetableBook.Taken(s, rest.Id, some) == 2 && b.Apply(rest.Id, some, now, onlyEmpty: true) == 1 && Used(rest.Id) == 1 && b.Undo(now) == null && Used(rest.Id) == 0, "只填空着的：排了别的不动");
        Check(b.Apply(rest.Id, some, now) == 3 && b.Undoable == "「休息」套用到了 3 天，替换了 2 天原来的安排", "换成另一套：一个月以外的不管，说清换掉了几天", b.Undoable ?? "没有");
        Check(b.Undo(now) == null && Timetable.PlanOf(s, mon)?.Id == work.Id && Timetable.PlanOf(s, fri.AddDays(1)) == null && Used(rest.Id) == 0, "撤销：回到刚才");
        Check(b.Undoable == "「日程 1 2」改名为「休息」" && b.Undo(now) == null && s.Plans[1].Name == "日程 1 2" && b.Undo(now) == null && s.Plans.Count == 1 && b.Undoable == "「日程 1」套用到了 22 天", "…能接着退", b.Undoable ?? "没有");
        work = s.Plans[0];
        Check(b.Apply(work.Id, new[] { mon }, now) == 0 && b.Undoable == "「日程 1」套用到了 22 天", "本来就是这套的：不动，也不算一步");
        var two = b.New(now).plan!;
        Check(b.Paint(two.Id, new[] { fri.AddDays(1), mon }, new[] { mon.AddDays(1) }, now) == 3 && b.Undoable == "「日程 2」套用到了 2 天，替换了 1 天原来的安排，清空了 1 天的安排" && Timetable.PlanOf(s, mon.AddDays(1)) == null && Used(work.Id) == 20, "月历上点好的一批：算一次改动", b.Undoable ?? "没有");
        b.Undo(now);

        // 只有这天
        work = s.Plans[0];
        var own = TimetablePlace.On(mon);
        Check(b.Put(own, Do("15:00", "跳绳"), now) == null && b.Undoable!.EndsWith("，这天不做「随手画画」了") && Timetable.Of(s, mon).Count(x => !x.Item.IsSay) == 1 && b.Put(own, Do("15:00", "玩水"), now)!.Contains("已经排了「跳绳」"), "只在这天加：和那套撞钟点的，这天做加的这件", b.Undoable ?? "");
        Check(b.Put(TimetablePlace.On(D("2027-01-26")), Do("17:00", "跳绳"), now)!.Contains("01-25"), "…一个月以外的不收");
        var tue = mon.AddDays(1);
        Check(b.Put(TimetablePlace.On(tue), Do("16:00", "随手画画"), now, Do("15:00", "随手画画")) == null && string.Join("、", Timetable.Of(s, tue).Select(x => x.Item.Row)) == "09:05 说：开工 啦、16:00 随手画画" && work.Items.Count == 2, "那套里的一条，只改这天：那套不动", string.Join("、", Timetable.Of(s, tue).Select(x => x.Item.Row)));
        Check(b.Skip(tue, Say("09:05", "开工 啦", false), true, now) == null && Timetable.Of(s, tue).Count == 1 && b.Skip(tue, Say("09:05", "开工 啦", false), false, now) == null && Timetable.Of(s, tue).Count == 2 && b.Skip(tue, Do("1:00", "没有的"), true, now) != null, "这天不做，又恢复");
        Check(b.Drop(work.Id, now) == null && s.Days.Count == 2 && Timetable.Of(s, mon).Single().Item.Do == "跳绳" && b.Undoable == "删除了「日程 1」" && b.Undo(now) == null && Used(work.Id) == 22, "删掉用着的一套：那些天空着，单独加的还在；能撤销", b.Undoable ?? "没有");
        work = s.Plans[0];
        Check(b.Apply(0, new[] { mon }, now) == 1 && b.Undoable == "清空了 1 天的安排" && Timetable.Of(s, mon).Count == 1 && b.Remove(own, Do("15:00", "跳绳"), now) == null && Timetable.DayOf(s, mon) == null, "不排了：空的日子不留", b.Undoable ?? "");
        b.Tidy(fri.AddDays(40));
        Check(s.Days.All(d => string.CompareOrdinal(d.Date, "2027-01-03") >= 0), "过了很久的日子清掉");
        while (s.Plans.Count < TimetableBook.MaxPlans) b.New(now);
        Check(b.New(now).why!.Contains("12") && s.Plans.Select(x => x.Name).Distinct().Count() == 12 && s.Plans.Select(x => x.Id).Distinct().Count() == 12, "最多十二套，名字不重");

        // 过了点的不补
        (TimetableState s, TimetableBook b, int a, int c) Fresh()
        {
            var st = new TimetableState();
            var bk = new TimetableBook(st);
            int a = bk.New(fri).plan!.Id, c = bk.New(fri).plan!.Id;
            foreach (var i in new[] { Say("12:30", "吃饭", false), Do("13:00", "跳绳"), Do("18:00", "玩水") }) bk.Put(TimetablePlace.In(a), i, fri);
            bk.Put(TimetablePlace.In(c), Do("16:00", "翻资料"), fri);
            return (st, bk, a, c);
        }
        var f = Fresh();
        f.b.Apply(f.a, new[] { fri }, fri.AddHours(15));
        Check(Timetable.Pending(f.s, fri.AddHours(15)).Count == 0 && Timetable.Of(f.s, fri).Select(x => x.State).SequenceEqual(new[] { RowState.Past, RowState.Past, RowState.Ahead }), "下午才套上：早上、中午的不补，也不算错过");
        f = Fresh();
        f.b.Apply(f.a, new[] { fri }, fri.AddHours(8));
        f.b.Apply(f.c, new[] { fri }, fri.AddHours(11));
        Check(f.b.Undo(fri.AddHours(15)) == null && Timetable.PlanOf(f.s, fri)!.Id == f.a && Timetable.Pending(f.s, fri.AddHours(15)).Count == 0, "上午换掉、下午撤销：中间那几条不会一股脑补出来");
        f = Fresh();
        f.b.Apply(f.a, new[] { fri }, fri.AddHours(8));
        f.b.Apply(0, new[] { fri }, fri.AddHours(13.1));
        Check(f.b.Undo(fri.AddHours(13.12)) == null && Timetable.Pending(f.s, fri.AddHours(13.12)).Count == 2, "手滑，马上撤销：正在等的还等着");
        Check(f.b.Put(TimetablePlace.In(f.a), Do("13:00", "随手画画"), fri.AddHours(13.2), Do("13:00", "跳绳")) == null && Timetable.Pending(f.s, fri.AddHours(13.2)).Any(x => x.Item.Do == "随手画画"), "正在等她腾空的那件换了个内容：接着等");
        f = Fresh();
        Check(f.b.Put(TimetablePlace.On(fri), Do("15:05", "跳绳"), fri.AddHours(15).AddMinutes(6)) == null && Timetable.Pending(f.s, fri.AddHours(15).AddMinutes(6)).Count == 1, "写的时候钟点刚过一分钟：照样去");

        // 快到头了：照前一周接着排
        f = Fresh();
        f.b.Apply(f.a, new[] { fri, mon, tue }, fri);
        f.b.Apply(f.c, new[] { fri.AddDays(1) }, fri);
        Check(TimetableBook.Until(f.s, fri) == tue && f.b.Extend(fri) == 15 && Timetable.PlanOf(f.s, D("2027-01-02"))!.Id == f.c && Timetable.PlanOf(f.s, D("2027-01-25"))!.Id == f.a && Timetable.PlanOf(f.s, D("2027-01-06")) == null && f.b.Extend(fri) == 0, "接着往后排：照前一周同一天的那套，空着的还空着", string.Join(" ", f.s.Days.Select(d => d.Date.Substring(5) + ":" + d.Plan)));

        // 搬旧的
        TimetableRow Old(string at, string what, string days = "every") => new TimetableRow { At = at, Do = what, Days = days };
        var one = new TimetableState();
        Check(new TimetableBook(one).Import(new[] { Old("15:00", "随手画画"), Old("坏的", "跳绳"), Old("9:00", "玩水") }, now, 45) && one.Plans.Single() is { Name: "每天" } && one.Days.Count == 32 && Timetable.Of(one, fri).Select(x => x.State).SequenceEqual(new[] { RowState.Past, RowState.Ahead }), "以前排的「每天」：搬成一套，套上一个月；今天早过了点的不补");
        one.Plans.Clear(); one.Days.Clear();
        Check(!new TimetableBook(one).Import(new[] { Old("9:00", "跳绳") }, now, 45) && one.Plans.Count == 0 && one.Copy().Moved, "只搬一次：存档删光了，旧的也不会回来");
        var wait = new TimetableState();
        new TimetableBook(wait).Import(new[] { Old("9:40", "随手画画") }, now, 45);
        Check(Timetable.Pending(wait, now).Count == 1, "搬的时候正在等她腾空的那件：接着等");
        var both = new TimetableState();
        new TimetableBook(both).Import(new[] { Old("15:00", "随手画画"), Old("9:00", "跳绳", "rest"), Old("20:00", "翻资料", "work") }, now, 45);
        Check(string.Join("｜", both.Plans.Select(x => x.Name + string.Join("、", x.Items.Select(i => i.Do)))) == "工作日随手画画、翻资料｜周末随手画画、跳绳" && Timetable.PlanOf(both, fri)!.Name == "工作日" && Timetable.PlanOf(both, fri.AddDays(1))!.Name == "周末", "分工作日、周末的：搬成两套", string.Join("｜", both.Plans.Select(x => x.Name)));
        Check(new TimetableBook(new TimetableState()).Import(Array.Empty<TimetableRow>(), now, 45), "没有旧的：记下搬过了");
    }
}
