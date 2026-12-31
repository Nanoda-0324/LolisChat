#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LolisChat.Core;
using LolisChat.Kernel.Journal;

namespace LolisChat.Features.Bond
{
    /// <summary>达成过的一枚。</summary>
    public sealed class MilestoneHit
    {
        public string Key { get; set; } = "";
        public int At { get; set; }
        /// <summary>哪天达成的（yyyy-MM-dd）；装上这一版时已经达到、说不清是哪天的是 null。</summary>
        public string? Day { get; set; }
    }

    /// <summary>到了、还没报完的一批：要记进事件簿、弹一张卡，两样都做完才清掉。</summary>
    public sealed class MilestoneOwed
    {
        /// <summary>装上这一版时补齐的：事件簿里只记一条「补上了几枚」。</summary>
        public bool Fill { get; set; }
        public List<MilestoneHit> Hits { get; set; } = new List<MilestoneHit>();
    }

    /// <summary>state\milestones.json。</summary>
    public sealed class MilestoneState
    {
        /// <summary>认识的第一天（yyyy-MM-dd）：以后只会改得更早。</summary>
        public string? FirstDay { get; set; }
        /// <summary>早就达到的那些补过了：第一次数过就是 true，一枚都没有也算。</summary>
        public bool Primed { get; set; }
        public List<MilestoneHit> Reached { get; set; } = new List<MilestoneHit>();
        /// <summary>哪几天在实况里跟她提过「今天是第几天」（一年也没几天）。</summary>
        public List<string> Told { get; set; } = new List<string>();
        /// <summary>每样数过没有、照哪个来源数的：头一回数（以后新加的一样）、换了来源时，已经到了的直接补上，不当成今天到的。旧文件没有这一项是 null。</summary>
        public Dictionary<string, string>? Counted { get; set; }
        /// <summary>还没报完的一批；没有是 null。和「到了」存在同一次盘里：哪一步没成，下次接着做，不靠翻事件簿猜。</summary>
        public MilestoneOwed? Owed { get; set; }

        /// <summary>同一份，换掉「还没报完的」。</summary>
        public MilestoneState With(MilestoneOwed? owed) => new MilestoneState { FirstDay = FirstDay, Primed = Primed, Reached = Reached, Told = Told, Counted = Counted, Owed = owed };
    }

    /// <summary>这会儿的几个数，插件层数好交进来。</summary>
    public sealed class MilestoneCounts
    {
        /// <summary>事件簿里最早的那一天；还不知道是 null。</summary>
        public DateTime? FirstDay { get; init; }
        public double SongMinutes { get; init; }
        public int Paintings { get; init; }
        public int Research { get; init; }
        public int Replies { get; init; }
        /// <summary>陪伴了多久；还没读到是 null，这一样就先不数。</summary>
        public CompanyTime? Company { get; init; }
        /// <summary>认识第几天、满几周年（<see cref="Milestones"/> 自己算，不用给）。</summary>
        internal int Days { get; set; }
        internal int Years { get; set; }
    }

    /// <summary>一样里程碑：怎么叫、数什么（这会儿数不出来是 null）、到多少算一枚。Steps 是空的 = 一年一枚这样没有尽头的。</summary>
    public sealed record MilestoneLine(string Key, int[] Steps, Func<int, string> Name, Func<MilestoneCounts, int?> Count, string Unit)
    {
        /// <summary>数到 n 时已经到了哪几档。</summary>
        public IEnumerable<int> Upto(int n) => Steps.Length > 0 ? Steps.Where(s => s <= n) : Enumerable.Range(1, Math.Max(0, n));

        /// <summary>下一档；都到了是 null。</summary>
        public int? Next(int n) => Steps.Length == 0 ? Math.Max(0, n) + 1 : Steps.Where(s => s > n).Select(s => (int?)s).FirstOrDefault();
    }

    /// <summary>
    /// 你们之间的里程碑：认识多久、一起听了多少歌、她画了多少张……到了就记下来，之后数字变小（画删了、纸条清了）也不收回。纯逻辑，状态由插件层存盘。
    /// 加一样：<see cref="Lines"/> 里加一行，<see cref="MilestoneCounts"/> 里加它数的那个数，模块（MilestoneModule.Count）里数好。
    /// 委托的贴纸、连续天数另有一套，在委托簿里（<see cref="QuestBook.Milestones"/>）。
    /// </summary>
    public static class Milestones
    {
        private const string Days = "days", Years = "years";
        public const string Company = "company";
        /// <summary>还没有 <see cref="MilestoneState.Counted"/> 时就在数的那几样。</summary>
        private static readonly string[] Old = { Days, Years, "songs", "paintings", "research", "replies" };

        /// <summary>认识她不会早于这天：那时还没有 VPet。更早的是系统时间出过错，不算。</summary>
        public static readonly DateTime Earliest = new DateTime(2023, 1, 1);

        public static readonly IReadOnlyList<MilestoneLine> Lines = new[]
        {
            new MilestoneLine(Days, new[] { 7, 30, 100 }, n => $"认识 {n} 天", c => c.Days, "天"),
            new MilestoneLine(Years, Array.Empty<int>(), n => $"认识{Year(n)}周年", c => c.Years, "年"),
            new MilestoneLine(Company, new[] { 100, 500, 1000, 2000, 3000, 5000 }, n => $"陪伴 {n} 小时", c => (int?)c.Company?.Hours, "小时"),
            new MilestoneLine("songs", new[] { 10, 50, 100 }, n => $"一起听歌 {n} 小时", c => (int)(c.SongMinutes / 60), "小时"),
            new MilestoneLine("paintings", new[] { 10, 50, 100 }, n => $"她画了 {n} 张", c => c.Paintings, "张"),
            new MilestoneLine("research", new[] { 10, 50 }, n => $"研究笔记 {n} 篇", c => c.Research, "篇"),
            new MilestoneLine("replies", new[] { 5, 20, 50 }, n => $"交换日记 {n} 次", c => c.Replies, "次"),
        };

        /// <summary>
        /// 对一遍：返回新的状态（原来那份不动，存成了再换上）和新达成的几枚。
        /// 系统时间调错过的能自己改回来：不合理的「第一天」不认；按日子算的那几枚照现在的第一天重新对一遍，还没到的收回，到了那天再算。
        /// 第一次对的时候，早就达到的一次补齐，<see cref="MilestoneState.Primed"/> 从 false 变 true：那几枚是补的，不是今天达成的。
        /// 后来新加的一样头一回数、或者换了来源（<see cref="MilestoneState.Counted"/>）：已经到了的记成「早就到了」，不算新达成。
        /// </summary>
        /// <param name="today">今天是哪天（按早上 4 点分天）。</param>
        public static (MilestoneState state, IReadOnlyList<MilestoneHit> news) Check(MilestoneState s, MilestoneCounts c, DateTime today)
        {
            var first = Earlier(Real(Day(s.FirstDay), today), Real(c.FirstDay?.Date, today));
            bool wrong = first == null && s.FirstDay != null;   // 记着的第一天不合理、眼下又没有对的：照它算出来的那几枚都不能信
            Fill(c, first, today);
            var next = new MilestoneState { FirstDay = first == null ? null : Key(first.Value), Primed = true, Told = s.Told, Counted = new Dictionary<string, string>(s.Counted ?? (s.Primed ? Old.ToDictionary(k => k, _ => "") : new Dictionary<string, string>())), Reached = s.Reached.Select(r => !ByDate(r) ? r : wrong ? null : Again(r, first, today)).OfType<MilestoneHit>().ToList() };
            var news = new List<MilestoneHit>();
            var quiet = new List<MilestoneHit>();
            foreach (var line in Lines)
            {
                if (line.Count(c) is not int n) continue;
                string from = line.Key == Company ? c.Company!.Source : "";
                bool seen = next.Counted.TryGetValue(line.Key, out var before) && before == from;
                next.Counted[line.Key] = from;
                foreach (int at in line.Upto(n).Where(at => !next.Reached.Any(r => r.Key == line.Key && r.At == at)))
                    (seen || !s.Primed ? news : quiet).Add(new MilestoneHit { Key = line.Key, At = at, Day = OnDay(line.Key, at, first) is DateTime d ? Key(d) : seen && s.Primed ? Key(today) : null });
            }
            next.Reached.AddRange(news.Concat(quiet));
            return (next, news);
        }

        /// <summary>按日子算的一枚，照现在的第一天重新算是哪天；还没到的、说不清的是 null。</summary>
        private static MilestoneHit? Again(MilestoneHit r, DateTime? first, DateTime today)
        {
            var day = OnDay(r.Key, r.At, first) ?? Day(r.Day);
            return day == null || day < Earliest || day > today ? null : Key(day.Value) == r.Day ? r : new MilestoneHit { Key = r.Key, At = r.At, Day = Key(day.Value) };
        }

        /// <summary>两份是不是一样（不一样才要存）。</summary>
        public static bool Same(MilestoneState a, MilestoneState b) =>
            a.FirstDay == b.FirstDay && a.Primed == b.Primed && a.Reached.Select(r => (r.Key, r.At, r.Day)).SequenceEqual(b.Reached.Select(r => (r.Key, r.At, r.Day)))
            && a.Counted != null && b.Counted != null && a.Counted.Count == b.Counted.Count && a.Counted.All(k => b.Counted.TryGetValue(k.Key, out var from) && from == k.Value);

        /// <summary>
        /// 这一枚事件簿里记过没有，记过是哪天记的：状态坏了、从旧的备份恢复时，靠它不再报一遍。
        /// 按日子算的要真到了那天以后记的才算（系统时间调错过，会提前记）。
        /// </summary>
        /// <param name="book">到这会儿为止的事件。</param>
        /// <param name="dayOf">某个时刻算哪一天（凌晨算前一天）。</param>
        public static DateTime? Noted(MilestoneHit hit, IEnumerable<JournalEntry> book, Func<DateTime, DateTime> dayOf)
        {
            string at = hit.At.ToString(CultureInfo.InvariantCulture);
            var e = book.FirstOrDefault(e => e.Kind == JournalKinds.Milestone && e.Data != null && e.Data.GetValueOrDefault("key") == hit.Key && e.Data.GetValueOrDefault("at") == at
                && !(ByDate(hit) && Day(hit.Day) > dayOf(e.At)));
            return e == null ? null : dayOf(e.At);
        }

        /// <summary>回忆册里画的：每样最高的那枚，加上下一枚（周年等一百天到了才出来）。</summary>
        public static IReadOnlyList<Milestone> Rows(MilestoneState s, MilestoneCounts c, DateTime today)
        {
            Fill(c, Day(s.FirstDay), today);
            var rows = new List<Milestone>();
            foreach (var line in Lines)
            {
                var top = s.Reached.Where(r => r.Key == line.Key).OrderByDescending(r => r.At).FirstOrDefault();
                if (top != null) rows.Add(new Milestone { Name = line.Name(top.At), Reached = true, Tip = Day(top.Day) is DateTime d ? $"{d:yyyy-MM-dd} 达成" : "已经达成" });
                if (line.Count(c) is not int n) continue;   // 这会儿数不出来：到过的照列，不说还差多少
                if (line.Next(Math.Max(n, top?.At ?? 0)) is not int next || line.Key == Years && Lines[0].Next(c.Days) != null) continue;
                string left = OnDay(line.Key, next, Day(s.FirstDay)) is DateTime at ? $"将在 {at:yyyy-MM-dd} 达成，还有 {(at - today).Days} 天" : $"还差 {next - n} {line.Unit}";
                rows.Add(new Milestone { Name = line.Name(next), Reached = false, Tip = left });
            }
            return rows;
        }

        /// <summary>
        /// 今天正好是第 7 / 30 / 100 天、周年：给她的一句。不是、今天提过了是 null。只看日子，补上的不提。
        /// </summary>
        public static string? TodayLine(MilestoneState s, DateTime today)
        {
            if (Day(s.FirstDay) is not DateTime first || s.Told.Contains(Key(today))) return null;
            int day = (today - first).Days + 1, year = FullYears(first, today);
            string? what = Lines[0].Steps.Contains(day) ? $"今天是你和他认识的第 {day} 天" : year > 0 && first.AddYears(year) == today ? $"今天是你和他认识{Year(year)}周年" : null;
            return what == null ? null : what + "（想提就顺口提一句，不提也行）";
        }

        /// <summary>一年里按日子到的那几枚是哪天（日历里列）；还不知道第一天就没有。</summary>
        public static IEnumerable<(DateTime day, string name)> DaysAhead(DateTime? first, DateTime today)
        {
            if (first is not DateTime f) yield break;
            foreach (int n in Lines[0].Steps)
                if (f.AddDays(n - 1) >= today.Date) yield return (f.AddDays(n - 1), Lines[0].Name(n));
            int next = FullYears(f, today) + 1;
            if (FullYears(f, today) is > 0 and int now && f.AddYears(now) == today.Date) yield return (today.Date, Lines[1].Name(now));
            yield return (f.AddYears(next), Lines[1].Name(next));
        }

        /// <summary>到一枚的奖励：爱心和心气。VPet 的钱、经验、属性不给：官方不许 mod 直接发。装上时补齐的那些没有。</summary>
        public static Reward Prize => new Reward { Morale = 10, Why = MoraleWhy.Milestone, Hearts = 18 };

        /// <summary>到了几枚，她写张小纸条留作纪念：写纸条的原因。</summary>
        public static string NoteReason(IEnumerable<string> names) => "你们到了一个里程碑：" + string.Join("、", names);

        /// <summary>这一枚叫什么；表里没有的（以后删了哪样）返回 null。</summary>
        public static string? NameOf(MilestoneHit hit) => Lines.FirstOrDefault(l => l.Key == hit.Key)?.Name(hit.At);

        /// <summary>是不是按日子算的（卡片上写「从哪天到今天」）。</summary>
        public static bool ByDate(MilestoneHit hit) => hit.Key is Days or Years;

        public static string Key(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        public static DateTime? Day(string? key) =>
            DateTime.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

        /// <summary>第一天算第 1 天。</summary>
        private static void Fill(MilestoneCounts c, DateTime? first, DateTime today)
        {
            c.Days = first is DateTime f && today >= f ? (today - f).Days + 1 : 0;
            c.Years = first is DateTime y ? FullYears(y, today) : 0;
        }

        private static int FullYears(DateTime first, DateTime today)
        {
            int n = today.Year - first.Year;
            if (n > 0 && first.AddYears(n) > today) n--;
            return Math.Max(0, n);
        }

        /// <summary>按日子算的那两样，这一档是哪天；别的是 null。</summary>
        private static DateTime? OnDay(string key, int at, DateTime? first) => first == null ? null : key == Days ? first.Value.AddDays(at - 1) : key == Years ? first.Value.AddYears(at) : null;

        private static DateTime? Real(DateTime? d, DateTime today) => d >= Earliest && d <= today ? d : null;

        private static DateTime? Earlier(DateTime? a, DateTime? b) => a == null ? b : b == null || a <= b ? a : b;

        private static string Year(int n) => n is > 0 and <= 10 ? new[] { "一", "两", "三", "四", "五", "六", "七", "八", "九", "十" }[n - 1] : " " + n.ToString(CultureInfo.InvariantCulture) + " ";
    }
}
