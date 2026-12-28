#nullable enable
using System;
using System.Collections.Generic;

namespace LolisChat.Features.Senses
{
    /// <summary>
    /// 常见程序归哪一类：进程名（不带 .exe，不分大小写）和安装路径。认得的程序越多，她越清楚他在干什么；要加新的，往下面的名单里添一个就行。
    /// 判断的先后在 <see cref="Scene.Classify"/>。
    /// </summary>
    internal static class AppKinds
    {
        private static readonly Dictionary<string, string> Names = Build();

        /// <summary>这个进程名归哪一类；名单里没有是 null。</summary>
        public static string? Of(string process) =>
            Names.TryGetValue(process, out var kind) ? kind
            : process.StartsWith("Godot_v", StringComparison.OrdinalIgnoreCase) ? Scene.Code                    // Godot 的文件名带版本号
            : process.EndsWith("-Win64-Shipping", StringComparison.OrdinalIgnoreCase) ? Scene.Game               // 虚幻引擎打包出来的游戏都叫这个
            : null;

        // 装在这些文件夹里的多半是游戏
        private static readonly string[] GameFolders = { @"\steamapps\common\", @"\Epic Games\", @"\WeGameApps\", @"\XboxGames\", @"\Riot Games\" };
        // 同一个文件夹里的平台自己不是游戏；VPet 也装在 Steam 里
        private static readonly string[] NotGames = { @"\VPet\", @"\Launcher\", @"\Riot Client\", @"\wallpaper_engine\" };

        public static bool InGameFolder(string path) => Any(GameFolders, path) && !Any(NotGames, path);

        private static bool Any(string[] parts, string path) => Array.Exists(parts, p => path.Contains(p, StringComparison.OrdinalIgnoreCase));

        private static Dictionary<string, string> Build()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            void Add(string kind, params string[] names) { foreach (var n in names) map[n] = kind; }

            Add(Scene.Code,
                // 编辑器、IDE
                "code", "Code - Insiders", "VSCodium", "cursor", "Windsurf", "Trae", "Trae CN", "Antigravity", "Kiro", "Zed", "claude", "devenv",
                "rider64", "idea64", "pycharm64", "clion64", "webstorm64", "goland64", "phpstorm64", "datagrip64", "rubymine64", "rustrover64", "studio64",
                "eclipse", "netbeans64", "qtcreator", "HBuilderX", "wechatdevtools", "devcpp", "codeblocks", "UV4", "Arduino IDE", "MATLAB", "LabVIEW",
                "notepad++", "sublime_text", "gvim", "nvim-qt", "emacs", "uedit64", "Notepad--",
                // 终端、连服务器
                "windowsterminal", "wt", "powershell", "pwsh", "cmd", "mintty", "wezterm-gui", "alacritty", "Tabby", "Xshell", "putty", "SecureCRT", "MobaXterm", "finalshell",
                // 数据库、接口、版本管理
                "navicat", "dbeaver", "Ssms", "MySQLWorkbench", "heidisql", "Postman", "Apifox", "Insomnia", "Wireshark", "Fiddler", "GitHubDesktop", "Fork", "SourceTree", "Docker Desktop",
                // 做游戏的引擎
                "Unity", "UnrealEditor", "CocosCreator");
            Add(Scene.Video,
                "potplayermini64", "potplayermini", "potplayer", "vlc", "mpv", "mpvnet", "mpc-hc64", "mpc-be64", "KMPlayer64", "smplayer", "QQPlayer", "StormPlayer", "XMP",
                "QyClient", "QQLive", "YoukuDesktop", "哔哩哔哩", "bilibili", "douyin", "Video.UI", "Microsoft.Media.Player", "wmplayer", "kodi", "Plex", "JellyfinMediaPlayer", "dandanplay", "PowerDVD", "stremio");
            Add(Scene.Chat,
                "qq", "qqnt", "TIM", "wechat", "weixin", "WXWork", "discord", "telegram", "dingtalk", "feishu", "lark", "WhatsApp", "slack", "ms-teams", "Zoom", "wemeetapp",
                "YY", "KOOK", "AliIM", "Signal", "Element", "LINE", "Viber");
            Add(Scene.Office,
                // 文档、笔记、邮件
                "winword", "excel", "powerpnt", "wps", "et", "wpp", "OUTLOOK", "VISIO", "MSACCESS", "obsidian", "notion", "onenote", "acrobat", "sumatrapdf", "FoxitPDFEditor", "FoxitPDFReader",
                "thunderbird", "Typora", "Logseq", "Joplin", "SiYuan", "Evernote", "Xmind", "MindManager", "draw.io", "AxureRP10",
                // 画图、剪辑、做音乐
                "Figma", "Photoshop", "Illustrator", "InDesign", "inkscape", "krita", "CLIPStudioPaint", "sai2", "Aseprite", "mspaint",
                "Adobe Premiere Pro", "AfterFX", "Adobe Audition", "Resolve", "JianyingPro", "FL64", "audacity",
                // 建模、制图、电路
                "blender", "acad", "SLDWORKS", "3dsmax", "maya", "Cinema 4D", "Rhino", "kicad", "X2", "PDS", "multisim");
            Add(Scene.Web,
                "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "Arc", "zen", "waterfox", "librewolf", "360se", "360chrome", "QQBrowser", "SogouExplorer", "Maxthon");
            Add(Scene.Game,
                "GenshinImpact", "YuanShen", "StarRail", "ZenlessZoneZero", "BH3", "DNF", "Wow", "Overwatch", "League of Legends", "Minecraft.Windows");
            return map;
        }
    }
}
