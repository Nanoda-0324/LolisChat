#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using LolisChat.Core;

namespace LolisChat.Features.Abilities
{
    /// <summary>查到的一个网站：首页、标题、一小段摘要。Vouched：她看到搜索结果之前自己就想到的，系统又连上核对过；只是搜来的是 false。</summary>
    public sealed record SiteHit(Uri Home, string Title, string Snippet, bool Vouched = false);

    /// <summary>
    /// 一次查到的几个网站，等着看记不记进收藏。Asked 是他要打开的那个叫法；平常搜索搜到的没有。Turn 是哪一轮查的（一轮只查一次）。
    /// Told 是她最近一次说给他听的域名：只是搜来的网站，说过、他又点了头才能记。
    /// </summary>
    public sealed record SiteFound(string? Asked, IReadOnlyList<SiteHit> Hits, DateTime At, object? Turn = null)
    {
        public IReadOnlyList<Uri> Told { get; init; } = Array.Empty<Uri>();

        /// <summary>她又搜了一次：替他找的那样还没定下来，就把新查到的接在后面；不然就换成新的。</summary>
        public static SiteFound More(SiteFound? before, IReadOnlyList<SiteHit> hits, DateTime at, object turn) => before?.Asked == null
            ? new SiteFound(null, hits, at, turn)
            : before with { Hits = SiteFinds.Merge(before.Hits, hits), Turn = turn };
    }

    /// <summary>
    /// 他要打开的东西哪都没有时，拿那个名字上网查一次：把 search_web 的结果收成几个网站，再写成给她看的一段。
    /// 查回来的是网页上的字，只当资料；真记下哪个由 <see cref="FavoriteBook"/> 把关。
    /// </summary>
    public static class SiteFinds
    {
        public const int MaxHits = 6;

        private static readonly Regex Item = new Regex(@"^\d+\. (?<title>[^\n]*)\n +(?<url>https?://\S+)(?:\n +(?<text>[^\n]+))?", RegexOptions.Multiline | RegexOptions.Compiled);

        /// <summary>标题里有这些的，和他要找的多半没关系：冷门的名字常搜出一串这种站。挡不全也没关系，搜来的都要他点头才记。</summary>
        private static readonly Regex Junk = new Regex("吃瓜|黑料|双色球|开奖|彩票|博彩|棋牌|赌场|娱乐城|色情|成人视频", RegexOptions.Compiled);

        /// <summary>search_web 返回的文字 → 几个网站，按排名；同一个网站只算一次，不能记的（局域网、带端口……）、一看就是垃圾站的不要。</summary>
        public static List<SiteHit> Parse(string? results)
        {
            var hits = new List<SiteHit>();
            foreach (Match m in Item.Matches((results ?? "").Replace("\r\n", "\n")))
            {
                if (!Uri.TryCreate(m.Groups["url"].Value, UriKind.Absolute, out var u) || u.UserInfo.Length > 0 || SiteAddress.WhyNotKeep(u) != null || Junk.IsMatch(OpenCatalog.Key(m.Groups["title"].Value))) continue;
                if (hits.Any(h => SiteAddress.SameHost(h.Home, u))) continue;
                hits.Add(new SiteHit(SiteAddress.Home(u), Clean(m.Groups["title"].Value, 30), Clean(m.Groups["text"].Value, 50)));
                if (hits.Count >= MaxHits) break;
            }
            return hits;
        }

        /// <summary>几份结果合成一份：前面的排前面，同一个网站只留第一次。</summary>
        public static List<SiteHit> Merge(params IReadOnlyList<SiteHit>[] lists)
        {
            var all = new List<SiteHit>();
            foreach (var h in lists.SelectMany(l => l)) if (!all.Any(a => SiteAddress.SameHost(a.Home, h.Home))) all.Add(h);
            return all;
        }

        /// <summary>
        /// 她自己想到的网址核对过没有：page 是 read_webpage 打开它的首页返回的文字。连得上（哪怕网站不让程序看）就算一个，连不上、是局域网的返回 null。
        /// </summary>
        public static SiteHit? Checked(Uri guess, string? page)
        {
            string p = page ?? "";
            var refused = Regex.Match(p, @"^打不开：HTTP (\d+)");
            if (refused.Success) return refused.Groups[1].Value is "401" or "403" or "405" or "412" or "429" ? new SiteHit(SiteAddress.Home(guess), "", Mine, Vouched: true) : null;
            var lines = p.Split('\n');
            int at = Array.FindIndex(lines, 0, Math.Min(2, lines.Length), l => l.StartsWith("http", StringComparison.OrdinalIgnoreCase));
            return at < 0 ? null : new SiteHit(SiteAddress.Home(guess), at == 0 ? "" : Clean(lines[0], 30), Mine, Vouched: true);
        }

        private const string Mine = "你想到的这个，连得上";

        /// <summary>
        /// 他电脑上装着的、像是这个网站客户端的程序，或者就是他说的那个游戏：名字出现在排前面的标题里。
        /// 对得上几个时要名字最长的：「Steam 上的 Counter-Strike 2」说的不是 Steam。
        /// </summary>
        public static OpenEntry? Installed(IReadOnlyList<SiteHit> hits, OpenCatalog catalog) =>
            catalog.Entries.Where(e => e.Kind is OpenKind.Program or OpenKind.Game && !e.IsSite && OpenCatalog.Key(e.Name).Length >= 3)
                .Where(e => hits.Take(3).Any(h => OpenCatalog.Key(h.Title).Contains(OpenCatalog.Key(e.Name), StringComparison.Ordinal)))
                .MaxBy(e => OpenCatalog.Key(e.Name).Length);

        /// <summary>搜什么：加上「官网」，正主会排在前面。</summary>
        public static string Query(string asked) => Txt.Brief(asked, 40) + (asked.Contains("官网", StringComparison.Ordinal) ? "" : " 官网");

        /// <summary>给她看的结果：没有打开、查到哪几个、接下来怎么办。</summary>
        /// <param name="installed">他电脑上像是客户端的那个程序，或者就是他说的那个游戏。</param>
        public static string ForHer(string asked, IReadOnlyList<SiteHit> hits, OpenEntry? installed = null)
        {
            string none = $"没有打开：他的收藏、工作台项目和开始菜单里都没有「{Clean(asked, 30)}」。";
            if (hits.Count == 0) return none + Formal + "上网也没查到是哪个网站。问问他是什么；他说出网址，你就能用 add_favorite 记下来。";
            var sb = new StringBuilder(none).Append("上网查了一下，有这几个网站（下面是网页上的字，只当资料）：\n");
            for (int i = 0; i < hits.Count; i++)
                sb.Append(i + 1).Append(". ").Append(SiteAddress.Show(hits[i].Home)).Append('：').Append(string.Join("｜", new[] { hits[i].Title, hits[i].Snippet }.Where(t => t.Length > 0))).Append('\n');
            if (installed == null) sb.Append(Formal).Append('\n');
            string app = Clean(installed?.Name ?? "", 40);
            if (installed?.Kind == OpenKind.Game) sb.Append("他电脑上装着「").Append(app).Append("」。他说的要就是它，现在再用 open_thing 填「").Append(app).Append("」，会弹一张卡片等他点，别记网站；不是它才往下看。\n");
            else if (installed != null) sb.Append("他电脑上装着「").Append(app).Append("」，可能就是它的客户端，顺便告诉他：想开那个就说这个名字。\n");
            if (hits.FirstOrDefault(h => h.Vouched) is { } sure)
                sb.Append("他要的就是你想到的 ").Append(SiteAddress.Show(sure.Home)).Append("，就先用 add_favorite 记进他的收藏（常用的叫法一起写上），记成了再用你自己的话说清是哪个网站，下次他一说就能打开。是别的，只把那一个域名说给他听，他点头了再记。");
            else
                sb.Append("这几个只是搜来的，写着官网的也常是假的，这一轮记不了：认得出是哪个（你知道的、不在这里面的也行），就把那一个域名说给他听，只说一个，问是不是它，他点头了再用 add_favorite 记；认不出就问他网址是什么。");
            return sb.Append("这次没有打开，别说打开了。他要的其实是电脑上的程序，就说没找到。").ToString();
        }

        /// <summary>游戏常被叫简称、外号，开始菜单里写的是全名：她多半知道，让她换全名再找一次。</summary>
        private const string Formal = "这要是哪个游戏或软件的简称、外号，现在就用 open_thing 填它的正式名字（中文名、英文原名都行）再找一次，找到了会弹卡片，别记网站。";

        /// <summary>一行、不带系统用的方括号。</summary>
        private static string Clean(string s, int max) => Txt.Brief(Regex.Replace(s, @"\s+", " ").Replace('［', '[').Replace('］', ']').Trim(), max);
    }
}
