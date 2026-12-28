#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using LolisChat.Core;

namespace LolisChat.Features.Abilities
{
    /// <summary>
    /// 她把一个网站记进他的收藏。记不记、记成什么由代码定，规矩是：
    ///   网址只能是这三种：他这一轮自己说出来的（要打开、要记、或者在答「是哪个网站」）；她想到、系统核对过的；她把域名说给他听、他点了头的。后两种只存首页。
    ///   只是搜来的不能直接记：排在前面、标题写着官网的也常是假的。和排在前面的只差一两个字的当仿冒；
    ///   叫法不能顶掉原来就能打开的东西；他说不用了就不记。
    /// 收藏在设置里还是一行一个的字，他随时能改。
    /// </summary>
    public static class FavoriteBook
    {
        private const int MaxNames = 4, MaxNameChars = 20, MaxAskedChars = 12;
        private static readonly char[] Between = { '、', '，', ',', '/', ';', '；' };
        private static readonly Regex WantsKeep = new Regex(@"收藏|书签|记(?:下|住|一下|上|到|进|着)|加(?:上|进|到|入)|存(?:下|一下|起来|着|好|个)|收(?:下|好|进)|留(?:着|个)|码住|备忘|以后|mark|save|\bfav", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <param name="names">她填的叫法，顿号隔开。</param>
        /// <param name="found">刚替他查到的（十分钟内）；没有是 null。</param>
        /// <param name="correcting">刚记的那条他说不对，这次是改它。</param>
        public static (OpenEntry? entry, string? why) Decide(TurnContext? turn, string? names, string? site, SiteFound? found, OpenCatalog catalog, bool correcting = false)
        {
            if (turn == null || !turn.FromUser) return (null, "只有他自己开口的时候才能记");
            var own = turn.Own;
            if (!correcting && own.Any(ErrandIntent.SaysNo)) return (null, "他说不用了");
            var want = SiteAddress.Parse(site);
            if (want == null) return (null, "site 要填网址的域名");

            bool asks = correcting || Wanted(turn), says = asks || own.Any(l => ErrandIntent.OpenTargets(l).Count > 0);
            var his = says || found?.Asked != null ? own.SelectMany(l => Meant(l, answering: !says)).FirstOrDefault(u => SiteAddress.SameHost(u, want)) : null;
            // 没说打开也没说记，光报了个网址：是在答刚才那句「是哪个网站」，他原来的叫法接着用
            var (target, asked) = (his, says ? null : found?.Asked);
            if (target == null)
            {
                bool agreed = found != null && own.Any(l => PointsAt(l, found.Told, want));
                if (!agreed && !asks && found?.Asked == null) return (null, "他没说要记这个网址");
                if (SiteAddress.WhyNotKeep(want) is { } odd) return (null, $"这是{odd}，只有他自己说出来的才记");
                var hit = found?.Hits.FirstOrDefault(h => SiteAddress.SameHost(h.Home, want));
                var real = found?.Hits.TakeWhile(h => h != hit).FirstOrDefault(h => SiteAddress.LooksAlike(h.Home, want));
                if (real != null) return (null, $"它和排在前面的 {SiteAddress.Show(real.Home)} 只差一两个字，像是仿的。别再试了，只把 {SiteAddress.Show(real.Home)} 说给他听，问是不是它，他点头了再记");
                if (!agreed && hit is not { Vouched: true }) return (null, $"{SiteAddress.Show(want)} 没核对过，不能直接记。先把这个域名说给他听，只说这一个，问是不是它，他点头了再记");
                (target, asked) = (hit?.Home ?? SiteAddress.Home(want), found?.Asked);
            }

            var all = (names ?? "").Split(Between).ToList();
            if (asked is { Length: <= MaxAskedChars }) all.Insert(0, asked);   // 他就是这么叫的：排最前
            var kept = all.Select(Clean).Where(n => OpenCatalog.Key(n).Length >= 2).DistinctBy(OpenCatalog.Key)
                .Where(n => catalog.Find(n).All(e => IsSame(e, target))).Take(MaxNames).ToList();
            if (kept.Count == 0) return (null, "这几个叫法都没法用（太短，或者已经是别的东西的名字），换一个");
            return (new OpenEntry(OpenKind.Favorite, kept[0], target.AbsoluteUri, kept.Skip(1).ToList()), null);
        }

        private const int MaxAround = 6;
        private static readonly Regex Refused = new Regex(@"不是|不要|不用|不对|别(?!忘)|甭|假|骗|钓鱼|仿", RegexOptions.Compiled);
        private static readonly Regex RefusedAfter = new Regex(@"^\s*(?:这个|那个|这|那)?\s*(?:是|就是)?\s*(?:假|骗|钓鱼|仿|不对|不是|不行|错)", RegexOptions.Compiled);

        /// <summary>他这句话里要用的网址：「不是 a.com」「b.com 是假的」这样否掉的不算。answering：他没说打开、没说记，要整句差不多就是个网址才算在答「是哪个网站」。</summary>
        private static IEnumerable<Uri> Meant(string line, bool answering)
        {
            var spots = SiteAddress.Spots(line);
            if (answering && line.Where(char.IsLetterOrDigit).Count() - spots.Sum(s => line[s.From..s.To].Count(char.IsLetterOrDigit)) > MaxAround) yield break;
            int from = 0;
            foreach (var s in spots)
            {
                string before = line[from..s.From];
                int cut = before.LastIndexOfAny(new[] { '，', ',', '。', '！', '!', '？', '?', '；', ';', '\n' });
                if (!Refused.IsMatch(before[(cut + 1)..]) && !RefusedAfter.IsMatch(line[s.To..])) yield return s.Url;
                from = s.To;
            }
        }

        private static readonly Regex Nth = new Regex(@"第([一二三四五六1-6])[个条]", RegexOptions.Compiled);

        /// <summary>她说过这几个域名以后，他这句话指的是不是 want。只说过一个：点头就是它；说过几个：要说出第几个、或者叫得出名字。</summary>
        private static bool PointsAt(string line, IReadOnlyList<Uri> told, Uri want)
        {
            var list = told.DistinctBy(SiteAddress.Show).ToList();
            if (!list.Any(t => SiteAddress.SameHost(t, want)) || !ErrandIntent.Agrees(line, SiteAddress.Label(want))) return false;
            if (Nth.Match(line) is { Success: true } m)
            {
                int n = "一二三四五六".IndexOf(m.Groups[1].Value[0]) is >= 0 and var i ? i : m.Groups[1].Value[0] - '1';
                return n < list.Count && SiteAddress.SameHost(list[n], want);
            }
            return list.Count == 1 || line.Contains(SiteAddress.Label(want), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>他这一轮说了要记（「加到收藏」「记一下」）。</summary>
        public static bool Wanted(TurnContext turn) => turn.Own.Any(l => WantsKeep.IsMatch(l));

        /// <summary>两边有一样的叫法：说的是同一样东西。</summary>
        public static bool SharesName(OpenEntry e, string? names) =>
            (names ?? "").Split(Between).Select(OpenCatalog.Key).Any(k => k.Length > 0 && e.Names.Any(n => OpenCatalog.Key(n) == k));

        private static string Clean(string name) => Txt.Brief(Regex.Replace(name, @"[=＝""“”\r\n]", "").Trim(), MaxNameChars);

        private static bool IsSame(OpenEntry e, Uri target) =>
            e.IsSite && Uri.TryCreate(e.Target, UriKind.Absolute, out var u) && SiteAddress.SameHost(u, target) && u.PathAndQuery == target.PathAndQuery;

        /// <summary>写进收藏：这个网站已经有一行就把新叫法加进那一行，没有就在最后添一行。返回新的全部行。</summary>
        public static List<string> Add(IReadOnlyList<string> lines, OpenEntry entry)
        {
            var target = new Uri(entry.Target);
            var list = lines.ToList();
            for (int i = 0; i < list.Count; i++)
            {
                if (OpenCatalog.ParseFavorite(list[i]).entry is not { } old || !IsSame(old, target)) continue;
                list[i] = Line(old.Names.Concat(entry.Names).DistinctBy(OpenCatalog.Key), new Uri(old.Target));
                return list;
            }
            list.Add(Line(entry.Names, target));
            return list;
        }

        private static string Line(IEnumerable<string> names, Uri target) => string.Join("、", names) + " = " + SiteAddress.Write(target);

        /// <summary>不要了：把刚才动过的那一行放回去；这中间他自己改的别处不动，那一行他改过也不动。</summary>
        public static List<string> Undo(IReadOnlyList<string> now, IReadOnlyList<string> before, IReadOnlyList<string> after)
        {
            var list = now.ToList();
            int at = Enumerable.Range(0, after.Count).FirstOrDefault(n => n >= before.Count || before[n] != after[n], -1);
            if (at < 0) return list;
            int i = list.IndexOf(after[at]);
            if (i < 0) return list;
            if (at < before.Count) list[i] = before[at]; else list.RemoveAt(i);
            return list;
        }
    }
}
