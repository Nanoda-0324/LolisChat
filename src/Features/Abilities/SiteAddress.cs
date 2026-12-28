#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace LolisChat.Features.Abilities
{
    /// <summary>
    /// 认网址：只认 http、https 和「bilibili.com」这样的域名。没写 https:// 的要结尾是常见的后缀才算，
    /// 「readme.txt」「setup.exe」是文件，不是网站。
    /// </summary>
    public static class SiteAddress
    {
        private const string Tlds = "com|cn|net|org|edu|gov|info|biz|io|ai|app|dev|me|tv|cc|co|xyz|top|site|online|live|link|art|one|pro|tech|cloud|fun|world|games|video|social|blog|shop|store|space|icu|club|vip|wiki|moe|gg|fm|im|jp|kr|hk|tw|sg|uk|us|ca|au|de|fr|ru|eu";
        private const string Stop = @"\s，。！？；、（）「」『』《》【】“”""<>［］";
        private static readonly Regex Url = new Regex(
            @"https?://[^" + Stop + @"]+|(?<![a-z0-9@./:_-])(?:[a-z0-9](?:[a-z0-9-]*[a-z0-9])?\.)+(?:" + Tlds + @")(?![a-z0-9_-]|\.[a-z0-9])(?:/[^" + Stop + "]*)?",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>一句话里的网址，按先后；没写协议的当 https。</summary>
        public static List<Uri> InText(string? text) => Spots(text).Select(s => s.Url).ToList();

        /// <summary>同上，带着在这句话里的位置（从第几个字到第几个字）。</summary>
        public static List<(Uri Url, int From, int To)> Spots(string? text)
        {
            var list = new List<(Uri, int, int)>();
            foreach (Match m in Url.Matches(text ?? ""))
            {
                string s = m.Value.TrimEnd('.', ',', '!', '?', ';', ':', ')');
                if (Make(s) is { } u) list.Add((u, m.Index, m.Index + s.Length));
            }
            return list;
        }

        /// <summary>整个就是一个网址才算，否则 null。</summary>
        public static Uri? Parse(string? text)
        {
            string t = (text ?? "").Trim();
            var m = Url.Match(t);
            return m.Success && m.Index == 0 && m.Length == t.Length ? Make(t) : null;
        }

        private static Uri? Make(string s) =>
            Uri.TryCreate(s.Contains("://", StringComparison.Ordinal) ? s : "https://" + s, UriKind.Absolute, out var u)
            && u.Scheme is "http" or "https" && u.Host.Length > 0 && !u.Host.EndsWith('.') && u.UserInfo.Length == 0 ? u : null;   // 「a.com.」和 a.com 是同一个站，写法不同会躲过比对

        /// <summary>给人看的域名：去掉 www.。</summary>
        public static string Show(Uri u) => Bare(u.Host);

        private static string Bare(string host) => host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host.Substring(4) : host;

        public static bool SameHost(Uri a, Uri b) => string.Equals(Bare(a.Host), Bare(b.Host), StringComparison.OrdinalIgnoreCase);

        /// <summary>网站首页：后面的路径、参数都不要。</summary>
        public static Uri Home(Uri u) => new Uri(u.GetLeftPart(UriPartial.Authority) + "/");

        /// <summary>写进收藏的样子：首页不带最后那个斜杠。</summary>
        public static string Write(Uri u) => u.PathAndQuery == "/" && u.Fragment.Length == 0 ? u.AbsoluteUri.TrimEnd('/') : u.AbsoluteUri;

        /// <summary>
        /// 从网上查来的网址为什么不能记进收藏；能记返回 null。只收平常的网站：直接写 IP 的、局域网的、带端口的都不要，
        /// xn-- 开头的（用长得像的别国字母拼的域名常是这种）也不要。他自己说的、自己写的不走这里。
        /// </summary>
        public static string? WhyNotKeep(Uri u)
        {
            string host = u.IdnHost.TrimEnd('.');
            if (LocalAddress.ByName(host) is { } local) return local;
            if (IPAddress.TryParse(host.Trim('[', ']'), out _)) return "一串数字的地址";
            if (!u.IsDefaultPort) return "带端口的地址";
            return host.Contains("xn--", StringComparison.OrdinalIgnoreCase) ? "用特殊字符拼的域名" : null;
        }

        /// <summary>两个域名的主名只差一两个字（bilibili 和 blbili）：多半有一个是仿的。</summary>
        public static bool LooksAlike(Uri a, Uri b)
        {
            string x = Label(a), y = Label(b);
            return x != y && Math.Min(x.Length, y.Length) >= 5 && Distance(x, y) <= 2;
        }

        /// <summary>主名：后缀前面那一段（app.bilibili.com、bilibili.com.cn 都是 bilibili）。</summary>
        public static string Label(Uri u)
        {
            var p = u.IdnHost.ToLowerInvariant().Split('.');
            int i = p.Length - 2;
            if (i > 0 && p[^1].Length == 2 && p[i] is "com" or "net" or "org" or "gov" or "edu" or "co" or "ac") i--;
            return p[Math.Max(0, i)];
        }

        private static int Distance(string a, string b)
        {
            var row = Enumerable.Range(0, b.Length + 1).ToArray();
            for (int i = 1; i <= a.Length; i++)
            {
                int diag = row[0];
                row[0] = i;
                for (int j = 1; j <= b.Length; j++)
                    (diag, row[j]) = (row[j], Math.Min(Math.Min(row[j], row[j - 1]) + 1, diag + (a[i - 1] == b[j - 1] ? 0 : 1)));
            }
            return row[b.Length];
        }
    }
}
