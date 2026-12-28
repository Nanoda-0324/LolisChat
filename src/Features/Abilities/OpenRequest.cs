#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using LolisChat.Core;

namespace LolisChat.Features.Abilities
{
    /// <summary>这次怎么办：直接开（Direct）、出卡片让他点（Choices）、不开（Why）。哪都没有这个名字时，Unknown 是可以拿去上网查的叫法。</summary>
    public sealed record OpenDecision(OpenEntry? Direct, IReadOnlyList<OpenEntry> Choices, string? Why, string? Unknown = null)
    {
        public static OpenDecision Refuse(string why) => new OpenDecision(null, Array.Empty<OpenEntry>(), why);
    }

    /// <summary>
    /// 她要打开一样东西时，由代码决定直接开还是出卡片。直接开要四条都满足：
    ///   他在这一轮的某一条消息里自己说了要打开；那条里写着名字；名字只对得上目录里的一样；没有别的话和它打架（说了不用了、又说开别的）。
    /// 这一轮读过外面的内容、或者是第一次开的游戏，一律出卡片。历史里的话不算。
    /// 网址只认他自己话里写着的那个，她猜的、别处看来的都不算。
    /// </summary>
    public static class OpenRequest
    {
        /// <summary>卡片上最多列几样。</summary>
        public const int MaxChoices = 6;

        /// <param name="name">她填的名字。</param>
        /// <param name="trusted">这个游戏他说过以后直接开。</param>
        public static OpenDecision Decide(TurnContext? turn, string? name, OpenCatalog catalog, Func<OpenEntry, bool> trusted)
        {
            if (turn == null || !turn.FromUser) return OpenDecision.Refuse("他没让你打开东西，只有他自己开口的时候才能用");
            string n = (name ?? "").Trim();
            bool plain = !LooksLikeAddress(n);
            var found = plain ? catalog.Find(n) : catalog.Exact(n);
            if (plain && found.Count == 0) found = catalog.Find(ErrandIntent.Clean(n));   // 她写成了「XX 项目」

            var own = turn.Own;
            // 他后来说不用了：不开，也不出卡片
            int lastAsk = LastIndex(own, l => ErrandIntent.OpenTargets(l).Count > 0), lastNo = LastIndex(own, ErrandIntent.SaysNo);
            if (lastNo > lastAsk || (lastAsk >= 0 && ErrandIntent.TakesBack(own[lastAsk]))) return OpenDecision.Refuse("他说不用了，没有打开");
            var targets = own.SelectMany(ErrandIntent.OpenTargets).ToList();

            if (found.Count == 0)
            {
                var site = SiteAddress.Parse(n);
                var his = site == null ? new List<Uri>() : own.SelectMany(SiteAddress.InText).Where(u => SiteAddress.SameHost(u, site)).DistinctBy(u => u.AbsoluteUri).ToList();
                if (his.Count > 0) return Site(turn, targets, his, again: lastNo >= 0);
                string? unknown = Asked(own, targets, n, plain && site == null, catalog);
                if (unknown == null && !plain) return OpenDecision.Refuse("name 只填名字，或者他自己说的网址，不能填路径、命令；你猜的域名填在 site 里");
                return OpenDecision.Refuse($"没有找到叫「{Txt.Brief(unknown ?? n, 30)}」的。能打开的有他的收藏、工作台项目、开始菜单里的程序，和他自己说出来的网址；要加就在设置 → 能力与安全 → 小助手里写一行收藏") with { Unknown = unknown };
            }

            var ask = new OpenDecision(null, found.Take(MaxChoices).ToList(), null);
            if (turn.ReadOutside || lastNo >= 0 || found.Count != 1 || targets.Count == 0) return ask;
            // 他每一处「打开……」说的都得是同一样，而且就是她要开的这样
            foreach (string t in targets)
            {
                var his = catalog.Find(t);
                if (his.Count != 1 || !his[0].IsSame(found[0])) return ask;
            }
            return found[0].Kind == OpenKind.Game && !trusted(found[0]) ? ask : new OpenDecision(found[0], Array.Empty<OpenEntry>(), null);
        }

        /// <summary>他话里写着网址：说的就是打开它、而且只有这一个，直接开；别的出卡片。</summary>
        private static OpenDecision Site(TurnContext turn, List<string> targets, List<Uri> his, bool again)
        {
            var entries = his.Select(u => new OpenEntry(OpenKind.Site, SiteAddress.Show(u), u.AbsoluteUri)).ToList();
            // 「打开……」后面第一个就是它、也只有它（网址里的问号会把那句话截断，所以只比域名）
            bool clear = targets.Count > 0 && targets.All(t => SiteAddress.InText(t) is [var u] && SiteAddress.SameHost(u, his[0])
                && (t.StartsWith("http", StringComparison.OrdinalIgnoreCase) || t.StartsWith(u.Host, StringComparison.OrdinalIgnoreCase)));
            return clear && entries.Count == 1 && !turn.ReadOutside && !again
                ? new OpenDecision(entries[0], Array.Empty<OpenEntry>(), null)
                : new OpenDecision(null, entries.Take(MaxChoices).ToList(), null);
        }

        private static readonly Regex Pointing = new Regex(@"^(?:它|他|她|这|那|刚才|刚刚|上次|上面|下面|第.{1,2}[个条])", RegexOptions.Compiled);

        /// <summary>他自己电脑上的东西（「我昨天写的报告」）：网上查不到，也不该拿去搜。《我的世界》是游戏。</summary>
        private static readonly Regex Mine = new Regex(@"^(?:我(?!的世界)|咱|自己)", RegexOptions.Compiled);

        /// <summary>拿什么去查：他自己的叫法最准；他只说了「打开它」「想刷微博」，才用她填的。他要的明明有、她填了别的，或者说的是他自己的文件，就不查。</summary>
        private static string? Asked(IReadOnlyList<string> own, List<string> targets, string name, bool plainName, OpenCatalog catalog)
        {
            var his = targets.Where(t => !Pointing.IsMatch(t)).ToList();
            string? what = his.Count == 1 ? (catalog.Find(his[0]).Count == 0 && !LooksLikeAddress(his[0]) ? his[0] : null) : plainName && name.Length > 0 ? name : null;
            if (what == null || Mine.IsMatch(what)) return null;
            var local = new Regex(Regex.Escape(what) + @"[」”""』》]?\s*(?:这个|那个|的)?\s*(?:文件|目录|项目|文档)", RegexOptions.IgnoreCase);
            return own.Any(l => local.IsMatch(l)) ? null : what;
        }

        /// <summary>
        /// 他用简称要一样东西（「打开 CS2」），哪都没有，上网查了才知道是 e：返回那个简称，好让他勾一下就记住。
        /// 只在查的那一轮、或者她问过他答应了的那一轮算；他说的本来就找得到、说的是别的，返回 null。
        /// </summary>
        public static string? Nick(TurnContext turn, SiteFound? found, OpenEntry e, OpenCatalog catalog)
        {
            if (found?.Asked is not { } nick || nick.IndexOfAny(new[] { '=', '＝', '、', '，', ',', '\n' }) >= 0 || OpenCatalog.Key(nick).Length < 2 || catalog.Find(nick).Count > 0) return null;
            if (!ReferenceEquals(found.Turn, turn) && !turn.Own.Any(ErrandIntent.SaysYes)) return null;
            return turn.Own.SelectMany(ErrandIntent.OpenTargets).Any(t => catalog.Find(t).Count > 0) ? null : nick;
        }

        /// <summary>记住简称的那一行收藏。</summary>
        public static string NickLine(string nick, OpenEntry e) => $"{nick} = {e.Target}";

        private static int LastIndex(IReadOnlyList<string> own, Func<string, bool> hit)
        {
            for (int i = own.Count - 1; i >= 0; i--) if (hit(own[i])) return i;
            return -1;
        }

        /// <summary>不带「//」也能让系统去做事的开头。</summary>
        private static readonly HashSet<string> Schemes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "file", "http", "https", "ftp", "javascript", "vbscript", "data", "about", "shell", "cmd", "powershell", "mailto", "tel", "sms", "steam", "search", "search-ms",
            "res", "mk", "hcp", "jar", "ldap", "view-source", "microsoft-edge", "help", "callto", "skype", "ssh", "telnet", "smb", "nfs", "ws", "wss", "blob", "intent",
        };

        /// <summary>
        /// 像网址、路径、命令行的，不是名字。名字里也会有冒号（「Re:Zero」「使命召唤：黑色行动」），所以冒号只认盘符、
        /// 已知的协议开头和「域名:端口」。
        /// </summary>
        public static bool LooksLikeAddress(string name)
        {
            if (name.IndexOfAny(new[] { '\\', '/', '%', '|', '<', '>', '"', '\n' }) >= 0) return true;
            int colon = name.IndexOf(':');
            if (colon <= 0 || colon + 1 >= name.Length || char.IsWhiteSpace(name[colon + 1])) return false;
            string head = name.Substring(0, colon).Trim();
            return (head.Length == 1 && char.IsAsciiLetter(head[0])) || Schemes.Contains(head) || head.StartsWith("ms-", StringComparison.OrdinalIgnoreCase)
                || (head.Contains('.') && char.IsAsciiDigit(name[colon + 1]));
        }
    }
}
