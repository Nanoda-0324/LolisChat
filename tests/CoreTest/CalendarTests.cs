#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Bond;
using LolisChat.Features.Calendar;
using LolisChat.Features.Companion;
using LolisChat.Features.Life;
using LolisChat.Kernel.World;

/// <summary>日历：农历落在哪天、她会过的日子、过节祝贺走到哪一步、跨年夜。</summary>
internal static partial class Program
{
    private static void CalendarTests()
    {
        static DateTime D(string s) => DateTime.Parse(s, CultureInfo.InvariantCulture);
        static string S(DateTime? d) => d?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "无";

        Console.WriteLine("[日历] 农历、冬至落在哪天");
        string got = string.Join(" ", new[] { 2024, 2025, 2026, 2027, 2028, 2029, 2030 }.Select(y => S(Lunar.SpringFestival(y))));
        Check(got == "2024-02-10 2025-01-29 2026-02-17 2027-02-06 2028-01-26 2029-02-13 2030-02-03", "春节", got);
        got = string.Join(" ", new[] { 2023, 2024, 2025, 2026, 2027, 2028 }.Select(y => S(Lunar.Date(y, 8, 15))));
        Check(got == "2023-09-29 2024-09-17 2025-10-06 2026-09-25 2027-09-15 2028-10-03", "中秋：2023 闰二月、2025 闰六月、2028 闰五月也对", got);
        got = S(Lunar.Date(2025, 5, 5)) + " " + S(Lunar.Date(2025, 7, 7)) + " " + S(Lunar.Date(2028, 5, 5)) + " " + S(Lunar.Date(2026, 1, 15));
        Check(got == "2025-05-31 2025-08-29 2028-05-28 2026-03-03", "端午、七夕（闰月前后）、元宵", got);
        got = string.Join(" ", new[] { 2021, 2024, 2025, 2026, 2027, 2028 }.Select(y => S(Lunar.Solstice(y))));
        Check(got == "2021-12-21 2024-12-21 2025-12-21 2026-12-22 2027-12-22 2028-12-21", "冬至", got);
        Check(S(Lunar.NewYearsEve(2025)) == "2025-01-28" && Lunar.Date(1900, 1, 1) == null && Lunar.Date(2101, 1, 1) == null && Lunar.Solstice(2100) == null, "除夕是春节前一天；历表外面当没有");
        Check(Festivals.Of(D("2027-02-06")) == "春节" && Festivals.Of(D("2027-02-05")) == "除夕" && Festivals.Of(D("2026-12-22")) == "冬至" && Festivals.Of(D("2026-12-23")) == null
            && Festivals.Canonical("中秋") == "中秋节" && Festivals.Canonical("圣诞") == "圣诞节" && Festivals.Canonical("搬家纪念日") == "搬家纪念日", "不用自己写 holidays.txt 也认得；两种写法算一个");

        Console.WriteLine("[日历] 接下来一年");
        var mine = Festivals.Parse("2027-02-05 春节\n2027-02-06 春节\n2027-02-07 春节\n2027-05-20 搬家纪念日\n2026-12-01 过去的");
        var rows = SpecialDays.Ahead(D("2026-12-25"), D("1999-03-08"), mine, Milestones.DaysAhead(D("2026-09-25"), D("2026-12-25")));
        got = string.Join("｜", rows.Select(r => S(r.From).Substring(2) + (r.To > r.From ? "～" + r.To.Day : "") + r.Name));
        const string Want = "26-12-25圣诞节｜27-01-01元旦｜27-01-02认识 100 天｜27-02-05除夕｜27-02-06～7春节｜27-02-14情人节｜27-02-20元宵节｜27-03-08你的生日｜27-05-20搬家纪念日｜27-06-01儿童节｜27-06-09端午节｜27-08-08七夕｜27-09-15中秋节｜27-09-25认识一周年｜27-10-31万圣节｜27-12-22冬至｜27-12-24平安夜";
        Check(got == Want, "一年里的日子排好；连着放假的几天并成一段", got);
        Check(SpecialDays.On(D("2027-02-28"), D("2000-02-29")).Single().Id == SpecialDays.Birthday && SpecialDays.On(D("2027-01-01"), null).Single().Id == SpecialDays.NewYear, "2 月 29 日生的平年算 28 日；没填生日不会当成元旦过生日");
        Check(SpecialDays.Table.Select(d => d.Id).Distinct().Count() == SpecialDays.Table.Count && SpecialDays.Table.All(d => Festivals.Names(d.On(2027)!.Value).Contains(d.Name)), "表里的名字和实况里说的一样，编号不重");
        string ask = SpecialDays.Instruction(SpecialDays.Table.First(d => d.Id == "solstice"), photos: false), ny = SpecialDays.Instruction(SpecialDays.Table[0], photos: true, missed: true);
        Check(ask.Contains("今天是冬至") && ask.Contains("饺子") && !ask.Contains("照片") && ny.Contains("没赶上") && ny.Contains("照片"), "让她写的那句：说清是什么日子；有照片才提照片；跨年没赶上的补一句", ask);

        Console.WriteLine("[日历] 过节祝贺走到哪一步");
        var st = new DaysState();
        var xmas = SpecialDays.On(D("2026-12-25"), D("1999-12-25"));
        DateTime At(int h, int m = 0) => D("2026-12-25").AddHours(h).AddMinutes(m);
        Check(xmas.Count == 2 && DayBook.Due(st, xmas, At(7, 59)) == null && DayBook.CardsWait(st, xmas, At(8, 30)), "早上 8 点以前不说；早上的卡片先等着");
        Check(DayBook.Meet(st, xmas, At(9)) && !DayBook.Meet(st, xmas, At(9, 1)) && DayBook.Due(st, xmas, At(9))?.Id == "xmas", "见到他就轮到圣诞");
        var mark = DayBook.Mark(st, DayBook.Key("xmas", At(9)));
        DayBook.Failed(mark, tried: true, At(9));
        Check(DayBook.Due(st, xmas, At(9, 29)) == null && DayBook.Due(st, xmas, At(9, 30))?.Id == "xmas" && !DayBook.CardsWait(st, xmas, At(9, 15)), "没写成：过半小时再来；卡片等 15 分钟就不等了");
        DayBook.Failed(mark, tried: true, At(10)); DayBook.Failed(mark, tried: false, At(11));
        Check(DayBook.Due(st, xmas, At(12))?.Id == "xmas" && mark.Tries == 2, "没额度、线路歇着的不算一次");
        DayBook.Failed(mark, tried: true, At(12));
        Check(DayBook.Due(st, xmas, At(13))?.Id == SpecialDays.Birthday, "三次都没写成就算了，轮到生日");
        DayBook.Wrote(mark, "圣诞快乐", "欢呼");
        Check(DayBook.Due(st, xmas, At(13))?.Id == "xmas", "写好了没说成的：接着用，不受次数限制");
        DayBook.Say(st, "xmas", At(13), "圣诞快乐");
        DayBook.Say(st, SpecialDays.Birthday, At(13), "生日快乐");
        Check(DayBook.Due(st, xmas, At(20)) == null && !DayBook.CardsWait(st, xmas, At(20)) && DayBook.Due(st, SpecialDays.On(D("2027-12-25"), null), D("2027-12-25 09:00"))?.Id == "xmas", "说过就不再说；明年是新的一次");
        var b = new DaysState();
        DayBook.Meet(b, xmas, At(9)); DayBook.Say(b, "xmas", At(9), "好");
        Check(DayBook.Due(b, xmas, At(9, 20)) == null && DayBook.Due(b, xmas, At(9, 30))?.Id == SpecialDays.Birthday, "生日等 VPet 先说，晚半小时");

        // 到手的装扮等着并进祝贺：还有祝贺要说就等，说过了、三回没写成就不等了
        var c = new DaysState();
        var one = SpecialDays.On(D("2026-12-25"), null);
        Check(DayBook.Coming(c, one, At(9)) && !DayBook.Coming(c, SpecialDays.On(D("2026-12-27"), null), D("2026-12-27")), "过节那天等祝贺；平常日子不等");
        var cm = DayBook.Mark(c, DayBook.Key("xmas", At(9)));
        DayBook.Wrote(cm, "圣诞快乐", null, new[] { "xmas-bubble" });
        Check(DayBook.Coming(c, one, At(10)) && cm.Gifts!.Single() == "xmas-bubble", "写好了还没说：接着等，提了哪几件记着");
        DayBook.Say(c, "xmas", At(10), "圣诞快乐");
        Check(!DayBook.Coming(c, one, At(10)), "说过了：不等了");
        var f = new DaysState();
        for (int i = 0; i < DayBook.MaxTries; i++) DayBook.Failed(DayBook.Mark(f, DayBook.Key("xmas", At(9))), tried: true, At(9 + i));
        Check(!DayBook.Coming(f, one, At(13)), "三回都没写成：不等了");
        var g = new DaysState();
        var gm = DayBook.Mark(g, DayBook.Key("xmas", At(9)));
        DayBook.Wrote(gm, "圣诞快乐，还有新装扮", null, new[] { "xmas-bubble" });
        for (int i = 0; i < DayBook.MaxTries; i++) DayBook.Failed(gm, tried: true, At(9 + i));
        Check(!DayBook.Coming(g, one, At(13)) && DayBook.Due(g, one, At(13)) == null && gm.Line == null && gm.Gifts == null, "提到的装扮用不了了、重写也没写成：一样最多三回，不会每半小时问到天黑");
        DayBook.Wrote(cm, "只有祝贺", null);
        Check(cm.Gifts == null, "重写的没提装扮：不留着上一句的");

        // 时钟往回拨过：记下的「过了这时再说」停在很远的以后，不能傻等
        var back = new DaysState();
        DayBook.Meet(back, xmas, At(20)); DayBook.Failed(DayBook.Mark(back, DayBook.Key("xmas", At(20))), tried: true, At(20));
        Check(DayBook.Due(back, xmas, At(9))?.Id == "xmas" && !DayBook.CardsWait(back, xmas, At(9)), "时间从晚上拨回早上：祝贺照说，卡片不一直等");

        NewYearTests();
        FireworkTests();
    }

    private static void NewYearTests()
    {
        Console.WriteLine("[跨年] 先不睡，等到零点");
        static DateTime T(string s) => DateTime.Parse((s.StartsWith("1-") ? "2027-01-01 " : "2026-12-31 ") + s.Substring(s.IndexOf(' ') + 1), CultureInfo.InvariantCulture);
        var path = System.IO.Path.Combine(KTemp("卡片重启"), "days.json");
        LolisChat.Kernel.StateFile<DaysState> LoadNight() => new(path, JsonOptions.Data, fix: DaysState.Fix);
        var saved = LoadNight();
        saved.Value.Night = new NewYearNight { Year = 2027, Began = true, CardClosed = true };
        Check(saved.Save() && LoadNight().Value.Night is { } closed && !NewYear.ShouldCount(closed, T("31 23:56"))
            && NewYear.ShouldCry(closed, T("1-1 00:01")), "收起记录读回后不重开，尚未送达的仍可送达");
        saved.Value.Night.Blessed = true;
        Check(saved.Save() && LoadNight().Value.Night is { } done && !NewYear.ShouldCry(done, T("1-1 00:00:01"))
            && !NewYear.ShouldCry(done, T("31 23:59:57")), "已送达后重新加载或回拨都不再重发");
        NewYearNight? n = null;
        Check(NewYear.NightOf(T("31 18:59")) == null && NewYear.NightOf(T("31 19:00")) == 2027 && NewYear.NightOf(T("1-1 11:59")) == 2027 && NewYear.NightOf(T("1-1 12:00")) == null, "12-31 19 点到 1-1 中午算这一晚");
        Check(!NewYear.Beat(ref n, T("31 18:00"), true) && n == null && NewYear.Beat(ref n, T("31 19:00"), true) && n!.Began && n.Year == 2027, "到点开始记");
        Check(NewYear.ShouldInvite(n!, T("31 19:01")) && NewYear.ShouldWrite(n!, T("31 19:01")) && !NewYear.ShouldCount(n!, T("31 23:54")) && !NewYear.ShouldInvite(n!, T("31 23:31")), "先说一声、写好小纸条；23:30 还没碰上就不说了");
        n!.Invited = true; n.Line = "新年快乐";
        Check(NewYear.ShouldCount(n, T("31 23:55")) && NewYear.ShouldCall(n, T("31 23:55")) && !NewYear.ShouldCall(n, T("31 23:57")) && !NewYear.ShouldBless(n, T("31 23:56")) && NewYear.ShouldBless(n, T("31 23:57"))
            && !NewYear.ShouldCount(n, T("1-1 00:00")) && NewYear.ShouldBless(n, T("1-1 00:29")) && !NewYear.ShouldBless(n, T("1-1 00:30")), "23:55 出倒数、叫他一声；23:57 占上零点那声，零点半以后不再说");
        var blank = new NewYearNight { Year = 2027, Began = true };
        Check(!NewYear.ShouldBless(blank, T("31 23:56")) && NewYear.ShouldBless(blank, T("31 23:58")) && NewYear.ShouldBless(blank, T("1-1 00:05")) && NewYear.OnTimeUntil(2027) == T("1-1 00:05"), "小纸条没写成也照样喊；零点五分以后换「刚过零点」那种");
        int Tries(string from, string to, int had)
        {
            var w = new NewYearNight { Year = 2027, Began = true, Tries = had };
            DateTime next = T(from);
            for (var t = T(from); t < T(to); t = t.AddSeconds(30)) if (t >= next && NewYear.ShouldWrite(w, t)) { w.Tries++; next = t.AddMinutes(NewYear.WriteAgainMinutes(t)); }
            return w.Tries - had;
        }
        // 委托零点到期：那几分钟先不结，等过了「隔天、又超过 5 分钟」才结，任何一件都不扣心气、不泄气
        Check(!NewYear.QuestsWait(T("31 23:58:59")) && NewYear.QuestsWait(T("31 23:59")) && NewYear.QuestsWait(T("1-1 00:00")) && NewYear.QuestsWait(T("1-1 00:05:59")) && !NewYear.QuestsWait(T("1-1 00:06"))
            && !NewYear.QuestsWait(T("1-1 23:59:30")) && !NewYear.QuestsWait(T("31 00:01")) && !NewYear.QuestsWait(T("31 23:59:30").AddDays(-1)), "跨年零点前一分钟到零点过六分，委托先停一停；平常的零点不停");
        var wait = T("31 23:59");
        while (NewYear.QuestsWait(wait)) wait = wait.AddSeconds(1);
        Quest Missed(DateTime until) => new Quest { Kind = QuestKind.Pat, Target = 3, IssuedAt = T("31 23:49"), Deadline = until, Announced = true };
        Check(Enumerable.Range(0, 60).All(i => QuestBook.ExpiredReward(Missed(T("31 23:59").AddSeconds(i)), wait) == null)
            && QuestBook.ExpiredReward(Missed(QuestGen.DayEnd(T("31 23:59"))), T("1-1 00:00:20")) is { Morale: -3 }, "停完第一拍再结：最后一分钟到期的一件也不扣；不停的话零点过几秒就扣", wait.ToString("HH:mm:ss"));
        Check(Tries("31 19:00", "31 23:00", 0) == NewYear.EarlyTries && Tries("31 23:00", "1-1 00:00", NewYear.EarlyTries) == NewYear.MaxTries - NewYear.EarlyTries && Tries("31 23:50", "1-1 00:00", 0) == 2, "线路断一晚上：早的几回用完了，最后一小时还接着试",
            $"{Tries("31 19:00", "31 23:00", 0)} {Tries("31 23:00", "1-1 00:00", NewYear.EarlyTries)} {Tries("31 23:50", "1-1 00:00", 0)}");
        Check(!NewYear.ShouldCry(blank, T("31 23:59:45")) && NewYear.ShouldCry(blank, T("31 23:59:46")) && NewYear.ShouldCry(blank, T("1-1 00:04:59")) && !NewYear.ShouldCry(blank, T("1-1 00:05"))
            && !NewYear.ShouldCry(new NewYearNight { Year = 2027, Began = true, Blessed = true }, T("1-1 00:00:01")), "零点前十几秒准备喊，喊过了不再喊，零点五分以后不喊了");
        var cried = new NewYearNight { Year = 2027, Began = true, Blessed = true };
        Check(!NewYear.ShouldNote(cried, T("1-1 00:02:59")) && NewYear.ShouldNote(cried, T("1-1 00:03")) && NewYear.ShouldNote(cried, T("1-1 11:59")) && !NewYear.ShouldNote(cried, T("1-1 12:00")) && !NewYear.ShouldNote(blank, T("1-1 00:03"))
            && !NewYear.ShouldNote(new NewYearNight { Year = 2027, Began = true, Blessed = true, Noted = true }, T("1-1 00:10")), "喊完三分钟给小纸条，只给一张；没喊成的不给；关了 VPet 的中午之前开了再给");
        var sets = new[] { NewYearLines.Late, NewYearLines.NextDay };
        var lines = sets.SelectMany(l => l).ToList();
        Check(sets.All(l => l.Count >= 3) && lines.Distinct().Count() == lines.Count && lines.All(l => l.Contains("新年快乐") && l.Contains("主人") && l.Length is > 15 and < 70) && NewYearLines.NextDay.All(l => !l.Contains("零点到了")) && lines.All(l => !l.Contains("烟花") && !l.Contains("卡片")),
            "现成的祝福两套，不重样，每句都把新年快乐说出来", string.Join("｜", lines.Where(l => !l.Contains("新年快乐") || !l.Contains("主人") || l.Length is <= 15 or >= 70)));
        Check(NewYearLines.Note.Count >= 3 && NewYearLines.Note.Distinct().Count() == NewYearLines.Note.Count && NewYearLines.Note.All(l => l.Length is > 30 and < 120 && l.Split('\n').Length is 3 or 4 && !l.Contains("新年快乐") && !l.Contains("——") && !l.Contains("烟花")),
            "现成的小纸条：两三行，不重复喊过的「新年快乐」，落款另加", string.Join("｜", NewYearLines.Note.Select(l => l.Length)));
        Check(new[] { NewYear.NoteInstruction(2027, 100), NewYear.LateInstruction(2027, 8), SpecialDays.Instruction(SpecialDays.Table[0], false) }.All(a => a.Contains("傲娇")) && SpecialDays.Instruction(SpecialDays.Table[0], false).Contains("没碰上") && !SpecialDays.Instruction(SpecialDays.Table[1], false).Contains("傲娇"),
            "让她写的三种都带上口气；元旦白天补的说清昨晚没碰上，别的节不变");
        Check(NewYear.NoteInstruction(2027, 100).Contains("100 天") && !NewYear.NoteInstruction(2027, null).Contains("认识"), "认识多少天：知道才提");
        Check(QuestPrompts.NoteText("[害羞]「虚构的第一行，\n第二行。」") == "虚构的第一行，\n第二行。" && QuestPrompts.NoteText("……") == "" && QuestPrompts.NoteText("好呀") == "", "她写回来的收拾干净；没写出来的不算", QuestPrompts.NoteText("[害羞]「虚构的第一行，\n第二行。」"));
        Check(NewYear.StayUp(null, T("31 23:30")) && NewYear.StayUp(n, T("1-1 00:20")) && !NewYear.StayUp(null, T("1-1 00:40")) && !NewYear.StayUp(null, T("31 18:00")), "零点半之前都不睡；零点半以后才开机的照平常的夜里");
        for (var t = T("31 23:00"); t < T("1-1 02:00"); t = t.AddMinutes(1)) NewYear.Beat(ref n, t, true);
        Check(NewYear.StayUp(n, T("1-1 02:00")), "他一直在：陪着");
        NewYear.Beat(ref n, T("1-1 02:27"), false);
        bool still = NewYear.StayUp(n, T("1-1 02:27"));
        NewYear.Beat(ref n, T("1-1 02:30"), false);
        Check(still && !NewYear.StayUp(n, T("1-1 02:30")) && n!.Over && !NewYear.Beat(ref n, T("1-1 02:40"), true) && !NewYear.StayUp(n, T("1-1 02:40")), "走开半小时就结束，回来也不再熬");
        NewYearNight? gone = null;
        NewYear.Beat(ref gone, T("31 20:00"), true); NewYear.Beat(ref gone, T("1-1 00:29"), false);
        bool half = NewYear.StayUp(gone, T("1-1 00:29"));
        NewYear.Beat(ref gone, T("1-1 00:30"), false);
        Check(half && gone!.Over, "他早走了：她等到零点半");
        NewYearNight? wound = null;
        NewYear.Beat(ref wound, T("31 23:00"), true); wound!.Seen = T("1-1 05:00");
        NewYear.Beat(ref wound, T("31 23:55"), true); NewYear.Beat(ref wound, T("1-1 00:31"), false);
        Check(wound!.Over, "时间拨到凌晨又拨回来：照样走开了就去睡，不等到凌晨");
        NewYearNight? back = new NewYearNight { Year = 2027, Began = true, Over = true };
        Check(NewYear.Beat(ref back, T("31 20:00"), true) && !back!.Over && NewYear.StayUp(back, T("31 20:00")), "时钟错跳到零点半以后又校回来：今晚照样陪着");
        NewYearNight? late = new NewYearNight { Year = 2026, Over = true };
        Check(!NewYear.Beat(ref late, T("1-1 01:00"), true) && late!.Year == 2026 && !NewYear.StayUp(late, T("1-1 01:00")) && NewYear.StayUp(late, T("31 20:00")), "去年的账不算今年的");
        Check(!NewYear.AllEyes(T("31 23:59:34")) && NewYear.AllEyes(T("31 23:59:35")) && NewYear.AllEyes(T("1-1 00:00:59")) && !NewYear.AllEyes(T("1-1 00:01")) && !NewYear.AllEyes(T("31 12:00")), "倒数最后二十几秒到零点过一分：闲时小动作不做");
        Check(NewYear.Countdown(T("1-1 00:00"), T("31 23:55:28"), 2027) == ("4:32", false) && NewYear.Countdown(T("1-1 00:00"), T("31 23:59:49"), 2027) == ("0:11", false)
            && NewYear.Countdown(T("1-1 00:00"), T("31 23:59:50"), 2027) == ("0:10", true) && NewYear.Countdown(T("1-1 00:00"), T("1-1 00:00"), 2027) == ("2027", true), "倒数的卡片：几分几秒，到点变成新的一年");
        var whole = Enumerable.Range(0, NewYear.CheerWhole).ToArray();
        Check(NewYear.CheerPart(whole) is { Length: 18 } part && part[0] == 11 && part[^1] == 28 && NewYear.CheerPart(whole[1..]) == null && NewYear.CheerPart(Array.Empty<int>()) == null, "零点的动作：取官方那段的后 18 张；张数变了就不用");
        var cries = Enumerable.Range(1, NewYear.CryFrom).Reverse().Select(i => NewYear.Cry(i)!.Value).ToList();
        Check(string.Join(" ", cries.Select(c => c.text)) == "10! 9! 8! 7! 6! 5! 4! 3!! 2!! 1!!!" && cries.Zip(cries.Skip(1)).All(p => p.First.loud < p.Second.loud) && cries.All(c => c.loud is >= 0 and < 1) && NewYear.Cry(0) == null && NewYear.Cry(11) == null,
            "从 10 喊到 1，一声比一声使劲；零点那声最响", string.Join(" ", cries));
        var f = new NewYearNight { Year = 2027, Began = true };
        Check(NewYear.Fragment(f, T("31 21:30"))?.Contains("还有 2 小时 30 分钟") == true && NewYear.Fragment(f, T("1-1 00:05"))?.Contains("2027") == true && NewYear.Fragment(null, T("31 21:30")) == null, "聊天时她知道今晚在陪他", NewYear.Fragment(f, T("31 21:30")));
        string? At(string t) => NewYear.Fragment(f, T(t));
        Check(!At("1-1 00:30")!.Contains("困") && At("1-1 01:30")!.Contains("有点困") && At("1-1 03:30")!.Contains("困得厉害") && new[] { "1-1 00:30", "1-1 03:30" }.All(t => At(t)!.Contains("熬夜")), "过了零点陪着熬夜：一点以前精神着，越晚越困，都撑着", At("1-1 01:30"));
        Check(NewYear.Perky(T("31 23:30")) && NewYear.Perky(T("1-1 00:59")) && !NewYear.Perky(T("1-1 01:00")) && !NewYear.Perky(T("31 23:30").AddDays(-1)), "一点以前闲着时不犯困；平常的夜里不算");
        Check(NewYear.Chatty(T("31 23:30")) && !NewYear.Chatty(T("31 23:45")) && !NewYear.Chatty(T("1-1 00:04")) && NewYear.Chatty(T("1-1 00:05")) && NewYear.Chatty(T("1-1 04:00")) && !NewYear.Chatty(T("31 23:30").AddDays(-1)), "夜里照样来说话，零点前后那二十分钟除外");
        string Why(bool late)
        {
            var loop = new CompanionLoop(new ProactiveScheduler(new ProactiveState(), T("31 20:00"), () => 0), new SpeakDrive(() => 0), new Morale(60, "", T("31 20:00")), () => new ProactiveConfig(), () => 0);
            return loop.Tick(new CompanionInputs { Now = T("31 23:30"), PetState = "Nomal", InCharge = true, QuietRest = "安静时段：08:00 前不主动开口", ChatsLate = late }).Decision.Reason ?? "";
        }
        Check(Why(false).Contains("安静时段") && !Why(true).Contains("安静时段"), "平常 23 点以后不来搭话，跨年夜照样来", Why(false) + "｜" + Why(true));
        Check(Recap.NearNewYear(T("31 23:25")) && !Recap.NearNewYear(T("31 23:24")) && Recap.NearNewYear(T("1-1 07:59")) && !Recap.NearNewYear(T("1-1 08:00")) && Recap.Due(T("31 23:40"), new RecapConfig(), new RecapState()) == null && Recap.Due(T("1-1 07:00"), new RecapConfig(), new RecapState()) == null && Recap.Due(T("1-1 08:00"), new RecapConfig(), new RecapState()) != null, "回顾的卡片不来打岔：23:30 到早上 8 点不写");

        // 夜间睡眠让路
        var cfg = new NightSleepConfig();
        var night = new NightSleepLogic(T("31 22:00"));
        var acts = new List<string>();
        void Run(string from, string to, string pet, bool up, bool own = false)
        {
            for (var t = T(from); t < T(to); t = t.AddSeconds(5))
                if (night.Tick(cfg, t, pet, true, own, up) is { Action: not NightAction.None } d) acts.Add(t.ToString("HH:mm", CultureInfo.InvariantCulture) + d.Action);
        }
        Run("31 22:59", "31 23:30", "Nomal", true);
        Check(acts.Count == 0, "到点不去睡", string.Join("、", acts));
        Run("31 23:30", "31 23:31", "Work", true, own: true);
        Check(acts.Count > 0 && acts.All(a => a.EndsWith("StopOwnActivity")), "她自己挑的活停下来", string.Join("、", acts));
        acts.Clear();
        Run("31 23:31", "1-1 00:50", "Nomal", true); night.NoteUserActivity(T("1-1 00:50"));
        Run("1-1 00:50", "1-1 01:20", "Nomal", false);
        Check(acts.Count >= 2 && acts[0] == "01:05Announce" && acts[1] == "01:05Sleep", "陪完了：从他最后一次说话起静默够了，说一句、去睡", string.Join("、", acts));
        var rewound = new NightSleepLogic(T("31 22:00"));
        bool Slept(string from, string to)
        {
            var did = new List<NightAction>();
            for (var t = T(from); t < T(to); t = t.AddSeconds(1)) did.Add(rewound.Tick(cfg, t, "Nomal", true).Action);
            return did.Contains(NightAction.Announce) && did.Contains(NightAction.Sleep);
        }
        Check(Slept("1-1 03:00", "1-1 03:01") && !Slept("31 22:00", "31 22:01") && Slept("31 23:00", "31 23:01"), "夜里睡过以后时间拨回晚上：到点照样去睡");
        var nap = new NightSleepLogic(T("31 22:00"));
        nap.Tick(cfg, T("31 22:59"), "Nomal", true, false, true); nap.Tick(cfg, T("31 23:01"), "Nomal", true, false, true);
        var slept = nap.Tick(cfg, T("1-1 01:00"), "Sleep", true, false, true);
        nap.Tick(cfg, T("1-1 03:00"), "Sleep", true, false, false);
        Check(slept.Action == NightAction.None && nap.Tick(cfg, T("1-1 08:00"), "Sleep", true).Action == NightAction.Wake, "陪着时他让她睡了：不叫醒，天亮照样叫");
    }
}
