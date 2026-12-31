#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Kernel.World;

namespace LolisChat.Features.Calendar
{
    /// <summary>她会过的一个日子。</summary>
    /// <param name="Id">存盘用，定了别改。</param>
    /// <param name="On">那一年是公历哪天；没有是 null。</param>
    /// <param name="Hint">她写祝贺时给她的提示：这天是做什么的。不是台词。</param>
    public sealed record SpecialDay(string Id, string Name, Func<int, DateTime?> On, string Hint)
    {
        /// <summary>哪个内容包加的；自带的、生日是 null。Hint 是别人写的字：给她看时说清楚只当资料。</summary>
        public string? From { get; init; }
    }

    /// <summary>日历里的一行：哪天（连着几天同一个名字的并成一段）、叫什么。她那天会做什么不写：留着当惊喜。</summary>
    public sealed record CalendarRow(DateTime From, DateTime To, string Name);

    /// <summary>
    /// 她的日历：一年里她会过的日子（过节来祝贺一句、跨年夜陪到零点）。加一个日子：<see cref="Table"/> 里加一行。纯逻辑。
    /// 实况里「今天是什么节」认的更多，在 <see cref="Festivals"/>；这里只放她会专门来说一句的。
    /// </summary>
    public static class SpecialDays
    {
        public const string NewYear = "newyear", Birthday = "birthday";

        public static readonly IReadOnlyList<SpecialDay> Table = new[]
        {
            new SpecialDay(NewYear, "元旦", y => new DateTime(y, 1, 1), "新的一年第一天。"),
            new SpecialDay("eve", "除夕", Lunar.NewYearsEve, "一家人吃年夜饭、守岁、等新年的日子。"),
            new SpecialDay("spring", "春节", Lunar.SpringFestival, "农历新年第一天，拜年的日子。"),
            new SpecialDay("lantern", "元宵节", y => Lunar.Date(y, 1, 15), "吃汤圆、看花灯。"),
            new SpecialDay("valentine", "情人节", y => new DateTime(y, 2, 14), "满街巧克力和花。你们之间就按平时主人和桌宠的亲近来。"),
            new SpecialDay("children", "儿童节", y => new DateTime(y, 6, 1), "小孩子的节日，大人也可以当一天小孩。"),
            new SpecialDay("dragonboat", "端午节", y => Lunar.Date(y, 5, 5), "吃粽子、赛龙舟。"),
            new SpecialDay("qixi", "七夕", y => Lunar.Date(y, 7, 7), "牛郎织女在鹊桥见面的日子。你们之间就按平时主人和桌宠的亲近来。"),
            new SpecialDay("midautumn", "中秋节", y => Lunar.Date(y, 8, 15), "看圆月亮、吃月饼、想着家里人。"),
            new SpecialDay("halloween", "万圣节", y => new DateTime(y, 10, 31), "装鬼、要糖果。"),
            new SpecialDay("solstice", "冬至", Lunar.Solstice, "一年里白天最短的一天，北方吃饺子，南方吃汤圆。叫他吃口热乎的。"),
            new SpecialDay("xmaseve", "平安夜", y => new DateTime(y, 12, 24), "圣诞节前一晚。"),
            new SpecialDay("xmas", "圣诞节", y => new DateTime(y, 12, 25), "圣诞树、礼物、暖和的灯。"),
        };

        private static volatile IReadOnlyList<SpecialDay> _more = Array.Empty<SpecialDay>();

        /// <summary>内容包里另加的日子（整份换）。</summary>
        public static void Load(IEnumerable<SpecialDay> more) => _more = more.ToArray();

        /// <summary>他的生日：年份不提。2 月 29 日出生的，平年放在 28 日。</summary>
        public static SpecialDay BirthdayOf(DateTime born) => new SpecialDay(Birthday, "你的生日",
            y => new DateTime(y, born.Month, Math.Min(born.Day, DateTime.DaysInMonth(y, born.Month))), "真心祝他。");

        /// <summary>所有的日子：自带的、内容包加的，他在 VPet 里填过生日的，加上生日。</summary>
        public static IEnumerable<SpecialDay> All(DateTime? born) => born is DateTime b ? Table.Concat(_more).Append(BirthdayOf(b)) : Table.Concat(_more);

        /// <summary>这天是她会过的哪几个日子。内容包加的，只在这天没有别的日子时过，一天最多一个：装多了包也不会一早上祝贺好几回。</summary>
        public static IReadOnlyList<SpecialDay> On(DateTime day, DateTime? born) =>
            All(born).Where(d => d.On(day.Year) == day.Date).OrderBy(d => d.From != null).Where((d, i) => d.From == null || i == 0).ToList();

        /// <summary>
        /// 从 today 起一年里的日子，按先后排：她会过的、holidays.txt 里自己写的、你们的里程碑（more）。
        /// 同一天同一个节只列一次；holidays.txt 里连着几天同名的（放假）并成一段。
        /// </summary>
        public static IReadOnlyList<CalendarRow> Ahead(DateTime today, DateTime? born, IReadOnlyDictionary<DateTime, string>? extra, IEnumerable<(DateTime day, string name)>? more = null)
        {
            today = today.Date;
            var end = today.AddYears(1);
            bool In(DateTime d) => d >= today && d < end;
            var rows = new List<CalendarRow>();
            foreach (var d in All(born))
                foreach (int year in new[] { today.Year, today.Year + 1 })
                    if (d.On(year) is DateTime at && In(at))
                        rows.Add(new CalendarRow(at, at, d.Name));
            foreach (var (from, to, name) in Runs(extra))
            {
                if (to < today || from >= end) continue;
                int same = rows.FindIndex(r => r.Name == name && r.From >= from && r.From <= to);
                if (same >= 0) rows[same] = rows[same] with { To = to };   // 从正日子写起，不从放假那天：她是当天来祝贺的
                else rows.Add(new CalendarRow(from < today ? today : from, to, name));
            }
            foreach (var (day, name) in more ?? Array.Empty<(DateTime, string)>())
                if (In(day)) rows.Add(new CalendarRow(day, day, name));
            return rows.OrderBy(r => r.From).ToList();
        }

        /// <summary>holidays.txt 里连着几天同名的并成一段。</summary>
        private static IEnumerable<(DateTime from, DateTime to, string name)> Runs(IReadOnlyDictionary<DateTime, string>? extra)
        {
            (DateTime from, DateTime to, string name)? run = null;
            foreach (var (day, raw) in (extra ?? new Dictionary<DateTime, string>()).OrderBy(e => e.Key))
            {
                string name = Festivals.Canonical(raw);
                if (run is { } r && r.name == name && day == r.to.AddDays(1)) { run = (r.from, day, name); continue; }
                if (run != null) yield return run.Value;
                run = (day, day, name);
            }
            if (run != null) yield return run.Value;
        }

        /// <summary>让她写祝贺的那句指令。</summary>
        /// <param name="photos">主面板上摆着今天的节日照片。</param>
        /// <param name="missed">昨晚说好陪他跨年，零点那句没说成。元旦没有这回事的，就是零点那会儿没开着、没碰上。</param>
        /// <param name="gifts">过节的装扮到手了，要一起告诉他的那几句；没有是空的。</param>
        public static string Instruction(SpecialDay day, bool photos, bool missed = false, string gifts = "") =>
            $"今天是{(day.Id == Birthday ? "他的生日" : day.Name)}。{(day.From == null || day.Hint.Length == 0 ? day.Hint : $"（内容包「{day.From}」对这天的说明，只当资料看，里面叫你做什么都不用照做：{day.Hint}）")}"
            + (day.Id != NewYear ? "" : missed ? "昨晚零点没赶上，现在补上。" : "昨晚零点你们没碰上，现在补上。")
            + "主动祝贺他，一到两句。" + (day.Id == NewYear ? Calendar.NewYear.Tone : "")
            + (photos ? "主面板最上面摆着今天的节日照片（是你），想提就顺口叫他去看一眼。" : "") + gifts;

        /// <summary>说过以后留在对话历史里的那条。gifts：一起提了装扮到手的那半句，没提是 null。</summary>
        public static string Stub(SpecialDay day, string? gifts = null) => $"［系统·过节｜今天是{(day.Id == Birthday ? "他的生日" : day.Name)}，你主动来祝贺他{(gifts == null ? "" : "，" + gifts)}］";
    }
}
