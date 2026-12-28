#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace LolisChat.Plugin
{
    /// <summary>会让一部分功能歇着的情形，能同时有几样。现在有哪几样见 LolisChatPlugin.Setbacks。</summary>
    [Flags]
    internal enum Setback
    {
        None = 0,
        /// <summary>对话模式是「被动应答」：他不找她，她不开口。</summary>
        Passive = 1,
        /// <summary>还没接模型（桌面上用 VPet 原版选项对话的人，可以一直不接）。</summary>
        NoModel = 2,
        /// <summary>桌面上是别的聊天 mod 在管，我们不出声。</summary>
        OtherChat = 4,
    }

    /// <summary>某种情形下，一项设置管的事停着，或者只剩一部分。</summary>
    /// <param name="Section">设置的哪一节、哪一项（settings.json 里的名字）。</param>
    /// <param name="Mark">菜单里跟在名字后面的两三个字，见 <see cref="Limits"/> 里那三种。</param>
    /// <param name="Why">一句话：为什么，还剩什么。空着就只变灰。</param>
    internal sealed record Limit(Setback When, string Section, string Path, string Mark, string Why)
    {
        /// <summary>还有一部分照常。</summary>
        public bool Partly => Mark == Limits.Partial;
        /// <summary>拨了也没有用：变灰、拨不动。没接模型、别的 mod 在管时不锁，他可以先设好。</summary>
        public bool Locks => When == Setback.Passive && !Partly;
    }

    /// <summary>
    /// 哪一项在什么情形下停着：菜单「快捷设置」、设置页、新手引导都照这一张表标，不各写各的。
    /// 加了「她自己起头」的功能，或者要模型才能做的开关，在这里补一行。整张「找你说话」卡在「被动应答」时用不上，写在它自己的 [SettingCard] 上。
    /// </summary>
    internal static class Limits
    {
        public const string Stopped = "暂停", Partial = "部分暂停", Idle = "用不上";

        public static readonly IReadOnlyList<Limit> All = new[]
        {
            // 她不起头
            P("quests", "enabled", Stopped, "不出新委托，手上的照算"),
            P("quests", "notes", Stopped, "先攒着，换回来再写"),
            P("quests", "unlocks", Stopped, "先攒着，换回来再想"),
            P("quests", "thanksPainting", Stopped, "先攒着，换回来再画"),
            P("companion", "quietEnabled", Idle, "她本来就不来找你"),
            new Limit(Setback.Passive, "companion", "quietFrom", Idle, ""),   // 上面那个开关说过了，这两行只变灰
            new Limit(Setback.Passive, "companion", "quietTo", Idle, ""),
            P("companion", "morale.neglect", Idle, "不理她也不掉心气"),
            P("companion", "morale.neglectDays", Idle, "不理她也不会低落"),
            P("codemate", "enabled", Partial, "她不插话，打开项目照常"),
            P("timetable", "enabled", Partial, "没套餐的活不来问你，别的照常"),
            P("selfcare", "askToWork", Stopped, "不来问你，没套餐就只去玩"),
            P("needs", "ask", Stopped, "不来找你要吃的"),
            P("play", "invites", Stopped, "她不来邀你，你找她照玩"),
            P("weather", "rainAlert", Stopped, "不提醒，你问她照样知道"),
            P("days", "greet", Stopped, "不来祝贺你"),
            P("days", "newYear", Stopped, "不陪跨年，换回来才有"),
            P("morning", "herLine", Stopped, "不写这句，小报照弹"),
            P("night", "lines", Stopped, "不说这句，到点照样睡"),
            P("paint", "source", Partial, "画好了不来叫你，在相册里"),
            P("research", "enabled", Partial, "写好了不来叫你，在回忆册里"),

            // 没有模型
            N("companion", "enabled", Stopped, "她没法来找你说话"),
            N("quests", "enabled", Stopped, "不出新委托"),
            N("errand", "enabled", Stopped, "没法叫她做事"),
            N("codemate", "enabled", Partial, "只能打开项目"),
            N("expression", "enabled", Partial, "卡片照弹，回不了话"),

            // 归别的聊天 mod 管
            O("companion", "enabled", Stopped, "LolisChat 不出声"),
            O("quests", "enabled", Stopped, "不出新委托"),
            O("expression", "enabled", Stopped, "不记没看到的话"),
            O("night", "enabled", Stopped, "不管她睡觉"),
            O("codemate", "enabled", Partial, "她不插话，打开项目照常"),
        };

        /// <summary>这一项现在停没停：没事是 null。几样情形都沾上时，先说全停的。</summary>
        public static Limit? Of(string section, string path, Setback now) =>
            All.Where(l => (l.When & now) != 0 && l.Section == section && string.Equals(l.Path, path, StringComparison.OrdinalIgnoreCase)).OrderBy(l => l.Partly).FirstOrDefault();

        /// <summary>这一项会不会有停着的时候（会的话，情形变了要重新看）。</summary>
        public static bool Any(string section, string path) => Of(section, path, (Setback)~0) != null;

        private static Limit P(string section, string path, string mark, string why) => new Limit(Setback.Passive, section, path, mark, "「被动应答」时" + why);
        private static Limit N(string section, string path, string mark, string why) => new Limit(Setback.NoModel, section, path, mark, "还没接模型，" + why);
        private static Limit O(string section, string path, string mark, string why) => new Limit(Setback.OtherChat, section, path, mark, "别的聊天 mod 在用，" + why);
    }
}
