#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Bond
{
    /// <summary>设置的「looks」节：样子动不动、带不带上 VPet。选着哪一件不在这里（state\looks.json）。</summary>
    [SettingsSection("looks", "表现", "皮肤", Summary = "皮肤在「小铺」里换。")]
    public sealed class LooksConfig
    {
        [Setting("VPet 界面跟着皮肤", Level = SettingLevel.Tune,
            Hint = "VPet 的设置、商店也换成皮肤的颜色")]
        public bool SyncVPet { get; set; } = true;

        [Setting("动态皮肤", Level = SettingLevel.Tune, Hint = "花瓣会落、小猫会走、海浪会动")]
        public bool Falling { get; set; } = true;
    }

    /// <summary>
    /// 从皮肤的强调色配出 VPet 主题要的那一套颜色（名字照 VPet 的 theme\*.lps）。纯算，不碰界面。
    /// 浅的几种当底、上面写黑字，深的几种当按钮和字、上面写白字，明暗差和 VPet 自带的主题差不多。
    /// 主题里的字色（PrimaryText、SecondaryText、DARKPrimaryText）不给：黑字白字照原来的。
    /// </summary>
    public static class PetPalette
    {
        /// <summary>写进 VPet 主题列表的那一份叫什么（mod\theme\lolischat.lps 第一行）。选它就是「跟着主面板皮肤」。</summary>
        public const string ThemeId = "lolischat";
        /// <summary>只有我们那份主题带的一行。VPet 换主题时会把每一行都写进全局资源，看它变没变就知道刚选的是不是我们的。</summary>
        public const string Marker = "LolisChatTheme";
        public const string Shadow = "ShadowColor";

        /// <summary>离白多远：0 是白，1 是强调色。</summary>
        private static readonly (string name, double share)[] Pale =
        {
            ("Primary", 0.34), ("PrimaryLight", 0.22), ("PrimaryLighter", 0.12), ("PrimaryDark", 0.5), ("PrimaryDarker", 0.66),
            ("Secondary", 0.38), ("SecondaryLight", 0.26), ("SecondaryLighter", 0.15), ("SecondaryDark", 0.54), ("SecondaryDarker", 0.7),
        };

        /// <summary>比强调色浅（往白）或者深（往黑）多少。</summary>
        private static readonly (string name, double white, double black)[] Deep =
        {
            ("DARKPrimary", 0, 0), ("DARKPrimaryLight", 0.14, 0), ("DARKPrimaryLighter", 0.28, 0), ("DARKPrimaryDark", 0, 0.08), ("DARKPrimaryDarker", 0, 0.16),
        };

        /// <summary>VPet 换主题时另外配的透明的几种：名字后面接什么、多不透明。</summary>
        public static readonly (string suffix, byte alpha)[] Sheer = { ("Trans", 204), ("Trans4", 44), ("TransA", 170), ("TransE", 238) };
        public static readonly string[] SheerOf = { "Primary", "Secondary", "DARKPrimary" };

        public static IReadOnlyDictionary<string, LookColor> From(LookColor accent)
        {
            var all = new Dictionary<string, LookColor>();
            foreach (var (name, share) in Pale) all[name] = LookColor.White.Toward(accent, share);
            foreach (var (name, white, black) in Deep) all[name] = accent.Toward(LookColor.White, white).Toward(LookColor.Black, black);
            all[Shadow] = all["PrimaryDark"];
            return all;
        }

        /// <summary>我们那份主题文件该是什么样（测试拿它对着 mod\theme\lolischat.lps 看）。</summary>
        public static string ThemeFile(string name, LookColor accent)
        {
            var c = From(accent);
            string Line(string key, string hex) => $"{key}#FF{hex.TrimStart('#')}:|\n";
            return $"{ThemeId}#{name}:|image#default:|\n" + string.Concat(c.Where(p => p.Key != Shadow).Select(p => Line(p.Key, p.Value.ToString())))
                + Line("PrimaryText", "000000") + Line("SecondaryText", "000000") + Line("DARKPrimaryText", "FFFFFF") + Line(Marker, accent.ToString())
                + $"{Shadow}#{c[Shadow].ToString().TrimStart('#')}:|\n";
        }
    }
}
