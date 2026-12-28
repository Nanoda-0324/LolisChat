#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace LolisChat.Features.Play
{
    /// <summary>这一回合 / 这一局归谁。</summary>
    public enum Side { Tie, His, Hers }

    /// <summary>能出的一样东西：给人看的名字、卡片上的图标、动作包里她出这个时的动画（没有就只看卡片）。</summary>
    public sealed record GameFace(string Name, string Icon, string? Graph = null);

    /// <summary>
    /// 一种小游戏的规矩：能出什么、怎么判、赢几回合算赢。只有数据和一个判输赢的函数。
    /// 加一种：在 <see cref="Games.All"/> 里加一项，菜单、卡片、记账、实况、她来叫、认他说的「来……」就都有了。
    /// 另外两处看要不要：单独一条斜杠指令（SlashConfig.Default 里加一条）；图标要画成图形（PlayFace）。设置页和使用说明里的介绍也提一句。
    /// </summary>
    public sealed class Game
    {
        /// <summary>存盘、斜杠指令、菜单认的编号；定了就别改。</summary>
        public string Key { get; init; } = "";
        /// <summary>「猜拳」：量词都用「局」。</summary>
        public string Name { get; init; } = "";
        /// <summary>按钮、菜单上写的：「猜拳」「掷骰子」。</summary>
        public string Title { get; init; } = "";
        /// <summary>他怎么叫它（正则的一段）：整句就是这个、前后顶多带上「来」「陪我」「吧」这些，就算叫她玩（<see cref="PlayInvite"/>）。</summary>
        public string Heard { get; init; } = "";
        /// <summary>长句子里提到它的样子（正则）：比 <see cref="Heard"/> 宽，光有这个不算叫她玩，还要看整句的口气。</summary>
        public string Mentioned { get; init; } = "";
        /// <summary>规矩一句话：「三局两胜」。</summary>
        public string Rule { get; init; } = "";
        /// <summary>先赢几回合算赢。</summary>
        public int Wins { get; init; } = 1;
        public IReadOnlyList<GameFace> Faces { get; init; } = Array.Empty<GameFace>();
        /// <summary>null：他从 <see cref="Faces"/> 里挑一样。不是 null：他也靠运气，按钮只有这一个（「掷」）。</summary>
        public string? Throw { get; init; }
        /// <summary>他出手以后、亮出来之前她做的动画（晃拳头、摇骰子）；动作包里没有就等一小会儿直接亮。</summary>
        public string? Graph { get; init; }
        /// <summary>（她出的，他出的）→ 归谁。</summary>
        public Func<int, int, Side> Judge { get; init; } = (_, __) => Side.Tie;
    }

    public static class Games
    {
        public static readonly Game Rps = new Game
        {
            Key = "rps", Name = "猜拳", Title = "猜拳", Rule = "三局两胜", Wins = 2, Graph = "rpsready",
            Heard = "猜拳|猜猜拳|猜个拳|猜丁壳|石头剪刀布|石头剪子布|石头布剪刀|剪刀石头布|剪子石头布|剪刀石头|包剪锤|锤子剪刀布|剪[子刀]包[袱裹]锤|包[袱裹]剪[子刀]锤",
            Mentioned = "猜.{0,3}拳(?!头)|猜丁壳|石头.{0,3}剪[刀子]|剪[刀子].{0,3}石头|石头布|剪[子刀]包[袱裹]|包[袱裹]剪|包剪锤|锤子剪刀|(?i:rps|rock ?paper)",
            Faces = new[] { new GameFace("石头", "✊", "rpsrock"), new GameFace("剪刀", "✌", "rpsscissors"), new GameFace("布", "✋", "rpspaper") },
            // 石头 0 赢剪刀 1，剪刀 1 赢布 2，布 2 赢石头 0
            Judge = (hers, his) => hers == his ? Side.Tie : (his + 1) % 3 == hers ? Side.His : Side.Hers,
        };

        public static readonly Game Dice = new Game
        {
            Key = "dice", Name = "骰子", Title = "掷骰子", Rule = "比大小，一局定输赢", Wins = 1, Graph = "dice", Throw = "掷",
            Heard = "(?:掷|扔|丢|摇|投|玩|比|来)(?:个|一个|一下|一把|一次|下|把)?(?:骰子|色子|筛子)(?:比大小|比点数)?|比点数",
            Mentioned = "骰子|色子|[掷摇扔丢]个?筛子|比点数|(?i:roll ?点|roll ?dice)",
            Faces = "⚀⚁⚂⚃⚄⚅".Select((c, i) => new GameFace($"{i + 1} 点", c.ToString())).ToArray(),
            Judge = (hers, his) => hers == his ? Side.Tie : his > hers ? Side.His : Side.Hers,
        };

        public static readonly IReadOnlyList<Game> All = new[] { Rps, Dice };

        public static Game? Find(string? key) => All.FirstOrDefault(g => string.Equals(g.Key, key?.Trim(), StringComparison.OrdinalIgnoreCase));

        /// <summary>他写的名字（「猜拳」「掷骰子」「dice」）是哪种；空的算第一种，认不出是 null。</summary>
        public static Game? Named(string? text)
        {
            string t = (text ?? "").Trim();
            return t.Length == 0 ? All[0] : Find(t) ?? All.FirstOrDefault(g => t == g.Name || t == g.Title);
        }
    }
}
