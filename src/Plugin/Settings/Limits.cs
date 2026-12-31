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
    /// 加了「她自己起头」的功能，或者要模型才能做的开关，在这里补一行。整张「主动搭话」卡在「被动应答」时用不上，写在它自己的 [SettingCard] 上。
    /// </summary>
    internal static class Limits
    {
        public const string Stopped = "暂停", Partial = "部分暂停", Idle = "不生效";

        public static readonly IReadOnlyList<Limit> All = new[]
        {
            // 她不起头
            P("quests", "enabled", Stopped, "不发布新委托，进行中的照常计算"),
            P("quests", "notes", Stopped, "先留着，切换回来再写"),
            P("quests", "unlocks", Stopped, "先留着，切换回来再想"),
            P("quests", "thanksPainting", Stopped, "先留着，切换回来再画"),
            P("companion", "morale.neglect", Idle, "不理她也不扣心气"),
            P("companion", "morale.neglectDays", Idle, "不理她也不会低落"),
            P("codemate", "enabled", Partial, "她不插话，打开项目照常"),
            P("timetable", "enabled", Partial, "没套餐的工作不来问你，其他照常"),
            P("selfcare", "askToWork", Stopped, "不来问你，没套餐就只去玩"),
            P("needs", "ask", Stopped, "不来找你要吃的"),
            P("play", "invites", Stopped, "她不主动邀请，你找她玩照常"),
            P("weather", "rainAlert", Stopped, "不提醒，你问她照样知道"),
            P("days", "greet", Stopped, "不来祝贺你"),
            P("days", "newYear", Stopped, "不陪跨年，切换回「主动互动」才会陪"),
            P("morning", "herLine", Stopped, "不写这句，小报照弹"),
            P("night", "lines", Stopped, "不说这句，到点照样睡"),
            P("expression", "deskPics", Partial, "不会主动出现，聊天时照常发送"),
            P("paint", "source", Partial, "画好后不通知你，可在相册里查看"),
            P("research", "enabled", Partial, "写好后不通知你，可在回忆册里查看"),

            // 没有模型
            N("companion", "enabled", Stopped, "她无法主动搭话"),
            N("quests", "enabled", Stopped, "不发布新委托"),
            N("errand", "enabled", Stopped, "无法让她做事"),
            N("codemate", "enabled", Partial, "只能打开项目"),
            N("expression", "enabled", Partial, "卡片照常弹出，无法回复"),
            N("expression", "deskPics", Partial, "只会定时出现，不会随聊天发送"),

            // 归别的聊天 mod 管
            O("companion", "enabled", Stopped, "LolisChat 不出声"),
            O("quests", "enabled", Stopped, "不发布新委托"),
            O("expression", "enabled", Stopped, "不记没看到的话"),
            O("expression", "deskPics", Partial, "不会主动出现，在主面板聊天时照常发送"),
            O("night", "enabled", Stopped, "不安排她睡觉"),
            O("codemate", "enabled", Partial, "她不插话，打开项目照常"),
        };

        /// <summary>这一项现在停没停：没事是 null。几样情形都沾上时，先说全停的。</summary>
        public static Limit? Of(string section, string path, Setback now) =>
            All.Where(l => (l.When & now) != 0 && l.Section == section && string.Equals(l.Path, path, StringComparison.OrdinalIgnoreCase)).OrderBy(l => l.Partly).FirstOrDefault();

        /// <summary>这一项会不会有停着的时候（会的话，情形变了要重新看）。</summary>
        public static bool Any(string section, string path) => Of(section, path, (Setback)~0) != null;

        private static Limit P(string section, string path, string mark, string why) => new Limit(Setback.Passive, section, path, mark, "「被动应答」时" + why);
        private static Limit N(string section, string path, string mark, string why) => new Limit(Setback.NoModel, section, path, mark, "还没有接入模型，" + why);
        private static Limit O(string section, string path, string mark, string why) => new Limit(Setback.OtherChat, section, path, mark, "正在使用其他聊天模组，" + why);
    }
}
