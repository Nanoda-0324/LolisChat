#nullable enable
using System;

namespace LolisChat.Kernel.Budget
{
    /// <summary>今天这一类的额度用完了（<see cref="BudgetBook.Use"/> 抛的）。接住它的地方按「降级」处理：不画了、不查了、改用现成的，而不是当成接口出错。</summary>
    public sealed class OverBudgetException : Exception
    {
        public OverBudgetException(CostKind kind, string? why) : base(why ?? $"今天的{BudgetBook.Word(kind)}用完了") { Kind = kind; }

        public CostKind Kind { get; }
    }
}
