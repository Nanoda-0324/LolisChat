#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace LolisChat.Features.Abilities
{
    /// <summary>能打开的东西是哪来的。</summary>
    public enum OpenKind { Favorite, Project, Program, Game, Site }

    /// <summary>
    /// 一样能打开的东西：叫什么、是什么、打开的是本机哪个路径（程序是它的快捷方式，带着自己的参数）、哪个网址，或者 Steam 上的哪个游戏。
    /// Site 是他在话里直接给的网址；收藏里的网址还算收藏，开始菜单里的网址算程序。
    /// Same：快捷方式背后的程序加参数，用来认出两个快捷方式其实是同一样；不写就看路径。
    /// </summary>
    public sealed record OpenEntry(OpenKind Kind, string Name, string Target, IReadOnlyList<string>? Aliases = null, string? Same = null)
    {
        public bool IsSame(OpenEntry other) => string.Equals(Id, other.Id, StringComparison.OrdinalIgnoreCase);
        internal string Id => Same ?? Target;

        public IEnumerable<string> Names => Aliases == null ? new[] { Name } : Aliases.Prepend(Name);

        /// <summary>是网址，用浏览器开。</summary>
        public bool IsSite => Target.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || Target.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

        /// <summary>交给 Steam 开的。Steam 里也有不是游戏的，所以类型只写「Steam」。</summary>
        public bool IsSteam => UrlShortcut.IsSteam(Target);

        /// <summary>卡片上写的类型；网站写明是哪个域名。</summary>
        public string KindText => IsSite ? "网站 · " + new Uri(Target).IdnHost : IsSteam ? "Steam" : Kind switch { OpenKind.Favorite => "收藏", OpenKind.Project => "工作台项目", OpenKind.Game => "游戏", _ => "程序" };
    }

    /// <summary>
    /// 她能打开的东西的目录：他的收藏、工作台登记的项目、开始菜单里的程序。只按名字找，找到的都是目录里有的；
    /// 名字对不上目录就打不开，所以谁也没法让她打开一个现编的路径。
    /// </summary>
    public sealed class OpenCatalog
    {
        private readonly List<OpenEntry> _entries;
        public OpenCatalog(IEnumerable<OpenEntry> entries) { _entries = entries.ToList(); }

        public IReadOnlyList<OpenEntry> Entries => _entries;

        /// <summary>
        /// 按名字找：收藏里完全对得上的优先（那是他自己定的叫法），再是别处完全对得上的，最后才是名字里含着这几个字的。
        /// 返回同一档里对得上的全部；其实是同一样的只算一个。
        /// </summary>
        public List<OpenEntry> Find(string? name) => Find(name, literal: false);

        /// <summary>名字一字不差的（大小写不管）：「Re:Zero」「AC/DC」这种带符号的名字，先这样对，再去怀疑它是不是网址、路径。</summary>
        public List<OpenEntry> Exact(string? name) => Find(name, literal: true);

        private List<OpenEntry> Find(string? name, bool literal)
        {
            if (literal) return _entries.Where(e => e.Names.Any(n => string.Equals(n.Trim(), name?.Trim(), StringComparison.OrdinalIgnoreCase))).GroupBy(e => e.Id, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
            string key = Key(name);
            if (key.Length == 0) return new List<OpenEntry>();
            var exact = _entries.Where(e => e.Names.Any(n => Key(n) == key)).ToList();
            var best = exact.Where(e => e.Kind == OpenKind.Favorite).ToList();
            if (best.Count == 0) best = exact;
            // 一个字太容易碰上，只认完全一样的
            if (best.Count == 0 && key.Length >= 2)
            {
                best = _entries.Where(e => e.Names.Any(n => Key(n).Contains(key, StringComparison.Ordinal))).ToList();
                // 开始菜单里的网址多是「官网」「帮助」，跟着程序一起装上的：名字只是沾边时让着别的
                var rest = best.Where(e => !(e.IsSite && e.Kind == OpenKind.Program)).ToList();
                if (rest.Count > 0) best = rest;
            }
            return best.GroupBy(e => e.Id, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        }

        /// <summary>比名字用的样子：全角变半角、不分大小写，空格和标点都不算。</summary>
        public static string Key(string? name)
        {
            var sb = new StringBuilder();
            foreach (char c in (name ?? "").Normalize(NormalizationForm.FormKC))
                if (char.IsLetterOrDigit(c) || c is '+' or '#') sb.Append(char.ToLowerInvariant(c));
            return sb.ToString();
        }

        // ---------------- 收藏：「名字、别名 = 路径或网址」一行一个 ----------------

        /// <summary>
        /// 收藏的一行。读不懂的返回原因（设置页上告诉他）。路径是他自己写的，什么文件都行；只有 VPet 不行。
        /// </summary>
        public static (OpenEntry? entry, string? why) ParseFavorite(string line)
        {
            int eq = line.IndexOfAny(new[] { '=', '＝' });
            if (eq <= 0) return (null, "缺少等号，请写成「名字 = 路径」");
            var names = line.Substring(0, eq).Split(new[] { '、', '，', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(n => n.Trim()).Where(n => Key(n).Length > 0).ToList();
            string raw = line.Substring(eq + 1).Trim().Trim('"', '“', '”').Trim(), target = Environment.ExpandEnvironmentVariables(raw);
            if (names.Count == 0) return (null, "等号前面没有写名字");
            if (target.Length == 0) return (null, "等号后面没有写路径或网址");
            if (SiteAddress.Parse(raw) is { } site) return (new OpenEntry(OpenKind.Favorite, names[0], site.AbsoluteUri, names.Skip(1).ToList()), null);
            if (UrlShortcut.Steam(raw) is { } game)
                return UrlShortcut.StartsVPet(game) ? (null, "不能用来打开 VPet 本身") : (new OpenEntry(OpenKind.Favorite, names[0], game, names.Skip(1).ToList()), null);
            if (raw.Contains("://") || raw.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return (null, "网址只支持以 http、https 和 steam://rungameid/ 开头的，而且不能带账号密码");
            if (!Path.IsPathFullyQualified(target)) return (null, "路径要从盘符开始写全，网址要写成 https://… 或者 bilibili.com 这样");
            if (IsVPet(target)) return (null, "不能用来打开 VPet 本身");
            return (new OpenEntry(OpenKind.Favorite, names[0], target, names.Skip(1).ToList()), null);
        }

        // ---------------- 开始菜单的快捷方式：哪些收 ----------------

        private static readonly Regex Uninstall = new Regex(@"卸载|移除|uninstall|\bunins\d*\b|\bremove\b|\bunload\b|reset settings", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        internal static bool IsUninstall(string name) => Uninstall.IsMatch(name);
        /// <summary>命令行、脚本宿主、系统管理：不收。</summary>
        private static readonly HashSet<string> Denied = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "cmd", "powershell", "powershell_ise", "pwsh", "wt", "windowsterminal", "conhost", "bash", "wsl", "ubuntu", "git-bash", "git-cmd", "mintty", "python", "pythonw", "py", "node",
            "wscript", "cscript", "mshta", "rundll32", "regsvr32", "regedit", "mmc", "msconfig", "msiexec", "taskmgr", "control", "explorer", "perfmon", "resmon", "psr", "runas", "schtasks",
        };
        /// <summary>Windows 目录里只收这几个日常用的，别的都是系统工具。</summary>
        private static readonly HashSet<string> WindowsTools = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "notepad", "mspaint", "calc", "snippingtool", "charmap", "magnify", "osk", "write" };

        /// <summary>开始菜单里的一个快捷方式收不收：name 是显示的名字，target 是它指向的文件，args 是带的参数。收就返回它是程序还是游戏。</summary>
        public static OpenKind? Accept(string? name, string? target, string? args, string windowsDir)
        {
            if (Key(name).Length == 0 || string.IsNullOrWhiteSpace(target)) return null;   // 指向的不是文件（应用商店、控制面板）
            string t = target.Trim().Trim('"');
            if (t.StartsWith(@"\\", StringComparison.Ordinal) || !Path.IsPathFullyQualified(t)) return null;
            if (!t.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;       // 脚本、文档、帮助
            string exe = Path.GetFileNameWithoutExtension(t);
            if (Uninstall.IsMatch(name!) || Uninstall.IsMatch(exe) || Denied.Contains(exe) || IsVPet(t)) return null;
            if (exe.Equals("steam", StringComparison.OrdinalIgnoreCase) && UrlShortcut.StartsVPet(args)) return null;
            // 参数里再叫一个命令行的也不收
            if (Regex.IsMatch(args ?? "", @"\b(cmd|powershell|pwsh|wscript|cscript|mshta)(\.exe)?\b", RegexOptions.IgnoreCase)) return null;
            if (t.StartsWith(windowsDir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) && !WindowsTools.Contains(exe)) return null;
            return IsGamePath(t) ? OpenKind.Game : OpenKind.Program;
        }

        /// <summary>装在 Steam 库里的当游戏：第一次要他点一下。</summary>
        private static bool IsGamePath(string path) => path.Contains(@"\steamapps\common\", StringComparison.OrdinalIgnoreCase);

        /// <summary>VPet 自己：不替他启动。</summary>
        public static bool IsVPet(string path) =>
            Path.GetFileName(path.TrimEnd('\\')) is var file && (file.StartsWith("VPet-Simulator", StringComparison.OrdinalIgnoreCase) || file.StartsWith("VPet.Solution", StringComparison.OrdinalIgnoreCase))
            || (path.TrimEnd('\\') + "\\").Contains(@"\steamapps\common\VPet\", StringComparison.OrdinalIgnoreCase) && Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase)
            || path.TrimEnd('\\').EndsWith(@"\steamapps\common\VPet", StringComparison.OrdinalIgnoreCase);
    }
}
