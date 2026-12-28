#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LolisChat.Kernel.Journal;

namespace LolisChat.Features.Life
{
    /// <summary>她做完的一回活：哪天（凌晨算前一天）、什么活。</summary>
    /// <param name="Key">认是不是同一样活用的（VPet 里的内部名，换语言不变）。</param>
    /// <param name="Name">给人看的名字。</param>
    public sealed record PracticeRound(DateTime Day, string Key, string Name);

    /// <summary>她常做的一样活，做到哪一档了。</summary>
    public sealed class Practice
    {
        public string Key { get; init; } = "";
        public string Name { get; init; } = "";
        /// <summary>做了几回。</summary>
        public int Times { get; init; }
        /// <summary>前后有几天做过。</summary>
        public int Days { get; init; }
        public DateTime First { get; init; }
        public DateTime Last { get; init; }
        /// <summary>每一档是哪天到的，从低到高；还一档都没到是空的。</summary>
        public IReadOnlyList<DateTime> Reached { get; init; } = Array.Empty<DateTime>();

        /// <summary>第几档（1 起），0 = 还不算会。</summary>
        public int Level => Reached.Count;
        /// <summary>这一档怎么叫；还不算会是空的。</summary>
        public string Word => Level == 0 ? "" : Practices.Levels[Level - 1].Word;
        /// <summary>下一档；到顶了是 null。</summary>
        public PracticeLevel? Next => Level < Practices.Levels.Count ? Practices.Levels[Level] : null;
    }

    /// <summary>一档：怎么叫、要做满几回、前后要有几天。</summary>
    public sealed record PracticeLevel(string Word, int Times, int Days);

    /// <summary>
    /// 做熟了的事：VPet 的活（写代码、学书法、烧烤……）做得多了就从「会一点」慢慢到「看家本领」。
    /// 全从事件簿里的收工记录现算，不另存数：没做过的不会有，做过的不会倒退。纯逻辑。
    /// 画画、研究有作品可数，走 <see cref="Proficiency"/>，不在这里算（插件层先滤掉）。
    /// </summary>
    public static class Practices
    {
        /// <summary>回数和天数两样都够才升：天数这条让它快不了，挂一整天刷不出来。</summary>
        public static readonly IReadOnlyList<PracticeLevel> Levels = new[]
        {
            new PracticeLevel("会一点", 5, 3), new PracticeLevel("熟手", 30, 10), new PracticeLevel("拿手", 80, 25), new PracticeLevel("看家本领", 200, 60),
        };

        /// <summary>从这一档起，她在聊天里才提。</summary>
        public const int Known = 2;
        /// <summary>半路停下的，至少做了这么多分钟才算一回。</summary>
        private const double LeastMinutes = 10;

        /// <summary>一条收工记录算不算一回；不算（开了就关、没有名字）是 null。</summary>
        /// <param name="dayOf">某个时刻算哪一天（凌晨算前一天）。</param>
        public static PracticeRound? Round(JournalEntry e, Func<DateTime, DateTime> dayOf)
        {
            if (e.Kind != JournalKinds.ActivityEnded || Clean(e.Get("name")) is not { Length: > 0 } name) return null;
            bool full = e.Get("reason") == "TimeFinish";
            bool enough = double.TryParse(e.Get("spend"), NumberStyles.Float, CultureInfo.InvariantCulture, out double m) && m >= LeastMinutes;
            return full || enough ? new PracticeRound(dayOf(e.At).Date, Clean(e.Get("inner")) is { Length: > 0 } key ? key : name, name) : null;
        }

        /// <summary>活的名字去掉等级和装饰：「写代码LV10」「写代码LV20」都是写代码，「\应援/」是应援，「卷!!」是卷。别的不动：「C#」「画画（水彩）」就是它的名字。</summary>
        public static string Clean(string? name)
        {
            string raw = (name ?? "").Trim(), s = raw;
            if (s.Length > 2 && s[0] == '\\' && s[^1] == '/') s = s[1..^1];
            s = s.TrimEnd('!', '！', ' ');
            int lv = s.LastIndexOf("lv", StringComparison.OrdinalIgnoreCase);
            if (lv > 0 && s[(lv + 2)..].TrimStart('.', ' ') is { Length: > 0 } n && n.All(char.IsDigit)) s = s[..lv].TrimEnd();
            return s.Length > 0 ? s : raw;
        }

        /// <summary>数一遍：熟的在前，一样熟的做得多的在前。</summary>
        /// <param name="today">今天是哪天；往后的不算（系统时间调错过）。</param>
        public static IReadOnlyList<Practice> From(IEnumerable<PracticeRound> rounds, DateTime today) =>
            rounds.Where(r => r.Day <= today).GroupBy(r => r.Key).Select(g => One(g.OrderBy(r => r.Day).ToList()))
                .OrderByDescending(p => p.Level).ThenByDescending(p => p.Times).ThenBy(p => p.Name, StringComparer.Ordinal).ToList();

        private static Practice One(List<PracticeRound> rounds)
        {
            var days = rounds.Select(r => r.Day).ToList();
            var reached = new List<DateTime>();
            int seen = 0;
            for (int i = 0; i < days.Count; i++)
            {
                if (i == 0 || days[i] != days[i - 1]) seen++;
                while (reached.Count < Levels.Count && i + 1 >= Levels[reached.Count].Times && seen >= Levels[reached.Count].Days) reached.Add(days[i]);
            }
            return new Practice { Key = rounds[0].Key, Name = rounds[^1].Name, Times = days.Count, Days = seen, First = days[0], Last = days[^1], Reached = reached };
        }
    }
}
