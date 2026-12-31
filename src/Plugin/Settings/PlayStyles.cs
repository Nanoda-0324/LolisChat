#nullable enable
using LolisChat.Features.Bond;
using LolisChat.Features.Companion;
using LolisChat.Features.Life;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Settings;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 三套玩法，一键改好几节的设置（设置「概览 · 快捷」、新手引导「她自己的生活」）。
    /// 想加一套：下面多写一个 <see cref="PlayStyle"/>，每一行多给一个值；想让它们多管一项：加一行。
    /// </summary>
    public static class PlayStyles
    {
        private const string Thrifty = "省钱";

        public static readonly PlayStyleTable All = new PlayStyleTable(
                new PlayStyle(Thrifty, "减少主动搭话，关闭模型画画和研究，每天产生的费用较少"),
                new PlayStyle("陪伴", "间隔一段时间主动搭话，偶尔自言自语"),
                new PlayStyle("热闹", "更常主动搭话、自言自语，小委托也更多，费用更高"))
            //                                             省钱                 陪伴   热闹
            .Value<BudgetSettings>("level", BudgetLevel.Thrifty, null, null)
            .Level<ProactiveConfig>("黏人程度", 2, 3, 4)
            // 省钱不降嘀咕：嘀咕和搭话二选一，嘀咕便宜得多，降了反而更贵
            .Group<ProactiveConfig>("自言自语的概率（心气低 / 平常 / 高）", new[] { "monologue.chanceLow", "monologue.chanceMid", "monologue.chanceHigh" }, null, null, new object[] { 0.25, 0.55, 0.8 })
            .Level<QuestConfig>("委托频率", 2, 3, 4)
            .Level<NeedsConfig>("自理程度", 2, 3, 4)
            // 会花钱的几样只关不开
            .OffIn<SelfCareConfig>(Thrifty, "modelPickChance")
            .OffIn<PaintConfig>(Thrifty, "source", PaintSource.Model)
            .OffIn<PaintConfig>(Thrifty, "onRequest")
            .OffIn<OutputsConfig>(Thrifty, "enabled");
    }
}
