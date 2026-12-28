#nullable enable
using System;
using System.Text.RegularExpressions;

namespace LolisChat.Features.Abilities
{
    /// <summary>
    /// 网址类快捷方式（.url）。Steam 给游戏建的就是这种，里面不是文件路径，是 steam://rungameid/编号。
    /// 只收两种：Steam 的开游戏地址、普通网址；file:、别的 steam 命令、别的协议都不收。
    /// 打开时用这里重新拼好的地址，不碰快捷方式文件里的别的内容。
    /// </summary>
    public static class UrlShortcut
    {
        private const string SteamPrefix = "steam://rungameid/";
        /// <summary>VPet 在 Steam 上的编号：不替他启动。</summary>
        private const string VPetId = "1920960";

        private static readonly Regex Section = new Regex(@"^\s*\[InternetShortcut\]\s*$(?<body>(?:\r?\n(?!\s*\[).*$)*)", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Compiled);
        private static readonly Regex Url = new Regex(@"^[ \t]*URL[ \t]*=[ \t]*(?<url>\S[^\r\n]*?)[ \t]*\r?$", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Compiled);
        private static readonly Regex SteamGame = new Regex(@"^steam://rungameid/(?<id>[0-9]{1,20})/?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
        private static readonly Regex VPet = new Regex($"(?<![0-9])0*{VPetId}(?![0-9])", RegexOptions.Compiled);

        /// <summary>.url 文件里写的地址；没有返回 null。</summary>
        public static string? Read(string? text)
        {
            var body = Section.Match(text ?? "");
            var m = body.Success ? Url.Match(body.Groups["body"].Value) : Match.Empty;
            return m.Success ? m.Groups["url"].Value : null;
        }

        /// <summary>开 Steam 游戏的地址，写成统一的样子（编号前面多写的 0 去掉，Steam 是按数字读的）；不是就返回 null。</summary>
        public static string? Steam(string? url) =>
            SteamGame.Match((url ?? "").Trim()) is { Success: true } m && m.Groups["id"].Value.TrimStart('0') is { Length: > 0 } id ? SteamPrefix + id : null;

        public static bool IsSteam(string target) => target.StartsWith(SteamPrefix, StringComparison.Ordinal);

        /// <summary>地址或者给 Steam 的参数是在开 VPet。</summary>
        public static bool StartsVPet(string? addressOrArgs) => VPet.IsMatch(addressOrArgs ?? "");

        /// <summary>开始菜单里的一个 .url 收不收。shown 是显示的名字，file 是文件名，url 是里面写的地址。</summary>
        public static OpenEntry? Entry(string shown, string file, string? url)
        {
            if (OpenCatalog.Key(shown).Length == 0 || OpenCatalog.IsUninstall(shown) || OpenCatalog.IsUninstall(file)) return null;
            var other = shown == file ? null : new[] { file };
            if (Steam(url) is { } game)
                // 当「非 Steam 游戏」加进去的 VPet 编号是另一串，只能看名字
                return StartsVPet(game) || OpenCatalog.Key(shown + file).Contains("vpet", StringComparison.Ordinal) ? null : new OpenEntry(OpenKind.Game, shown, game, other);
            // 不是平常编码的文件读出来会有 U+FFFD，那个地址已经不对了
            if (url == null || !url.Contains("://", StringComparison.Ordinal) || url.Contains('\uFFFD')) return null;
            return SiteAddress.Parse(url) is { } site ? new OpenEntry(OpenKind.Program, shown, site.AbsoluteUri, other) : null;
        }
    }
}
