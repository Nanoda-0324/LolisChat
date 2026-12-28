#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace LolisChat.Core
{
    /// <summary>VPet 自带动作的图鉴：分几类，每类 VPet 什么时候会放。只看不管，开关、规矩都不在这儿。</summary>
    public static class ActAtlas
    {
        /// <summary>一类：叫什么，什么时候放，哪些算。照先后认，认到就停。</summary>
        private static readonly (string name, string when, Func<ActEntry, bool> has)[] Groups =
        {
            ("旅行", "装了旅行 DLC，出门旅行时", e => e.Graph.Contains("travel", StringComparison.OrdinalIgnoreCase)),
            ("待着", "没事时站着。VPet 每 15 秒抽一次签，抽中就坐下发呆，久了躺下", e => e.Kind is "Default" or "StateONE" or "StateTWO"),
            ("闲时小动作", "也看那支签，抽中就从里面随机做一个", e => e.Kind == "Idel"),
            ("走动", "也看那支签，抽中就走走爬爬。贴着屏幕边才往上爬", e => e.Kind == "Move"),
            ("说话", "她开口时，用哪个看那句话的心情", e => e.Kind == "Say"),
            ("碰她", "摸头、摸身体、捏脸、拎起来时", e => e.Kind is "Touch_Head" or "Touch_Body" || e.Kind.StartsWith("Raised", StringComparison.Ordinal) || Is(e, "pinch")),
            ("吃喝和礼物", "喂她、送她东西时", e => Is(e, "eat", "drink", "gift")),
            ("听歌和思考", "听到声音时跳舞，等回复时思考", e => Is(e, "music", "think")),
            ("干活、学习、玩", "从菜单派活，或者她自己挑活时", e => e.Kind == "Work"),
            ("睡觉", "你让她睡、到点睡，或者抽中那支签打个盹", e => e.Kind == "Sleep"),
            ("躲在屏幕边", "把她拖到屏幕左右两边时", e => e.Kind.StartsWith("SideHide", StringComparison.Ordinal)),
            ("状态变化", "心情好转、变差，饿了、渴了，升级，过生日时", e => e.Kind.StartsWith("Switch", StringComparison.Ordinal) || Is(e, "levelup", "bday")),
            ("出场和退场", "VPet 启动、退出时", e => e.Kind is "StartUP" or "Shutdown"),
        };

        private static bool Is(ActEntry e, params string[] graphs) => graphs.Contains(e.Graph, StringComparer.OrdinalIgnoreCase);

        /// <summary>照上面的先后排好；一样都没有的类不列，哪类都不算的归到最后的「别的」。</summary>
        public static IReadOnlyList<(string Name, string When, IReadOnlyList<ActEntry> Acts)> Of(IEnumerable<ActEntry> stock)
        {
            var at = stock.ToLookup(e => Array.FindIndex(Groups, g => g.has(e)));
            return Groups.Select((g, i) => (g.name, g.when, (IReadOnlyList<ActEntry>)at[i].ToList())).OrderBy(g => g.name == "旅行").Append(("别的", "", at[-1].ToList())).Where(g => g.Item3.Count > 0).ToList();
        }
    }
}
