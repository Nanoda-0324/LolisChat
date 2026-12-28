#nullable enable
using System;

namespace LolisChat.Features.Expression
{
    /// <summary>她睡着时有人要她起来玩、去干活：怎么回绝、多久提醒一次怎么办。这是系统提示，不是她说的话。</summary>
    public static class SleepRefusal
    {
        /// <summary>那行小字多久才再出一次。</summary>
        public const double HintHours = 6;

        /// <param name="what">等她醒了再做什么（「玩」「去」）。</param>
        public static string Line(string what) => $"（她睡着了，等她醒了再{what}）";

        /// <param name="night">是夜间睡眠让她睡的：光叫醒，过一阵又睡回去。</param>
        public static string Hint(bool night) => night ? "提示 · 如需执行此操作，请关闭夜间睡眠" : "提示 · 如需执行此操作，请先叫醒她";

        public static bool Due(DateTime last, DateTime now) => now < last || (now - last).TotalHours >= HintHours;
    }
}
