#nullable enable
using System;
using System.Collections.Generic;
using LolisChat.Core;
using LolisChat.Kernel;

namespace LolisChat.Features.Life
{
    /// <summary>paint_state.json：最近抽过的题材（哪天画的）、画成的每张归哪类（查 ♥ 用）、画过的画面、仓库里用过的图，画了几张（决定哪张临摹），临摹上次失败的时间，以及首次出图失败提示状态。</summary>
    public sealed class PaintState : IMigrationReceipt
    {
        public string? ImportedSource { get; set; }
        public List<string> RecentThemes { get; set; } = new List<string>();
        public List<string> RecentIdeas { get; set; } = new List<string>();
        /// <summary>仓库里用过的（<see cref="StockPicture.Key"/>），不再拿。</summary>
        public List<string> StockUsed { get; set; } = new List<string>();
        /// <summary>画过的题材和哪天画的：一周内不重复。</summary>
        public List<PaintedTopic> Topics { get; set; } = new List<PaintedTopic>();
        /// <summary>最近 200 张成品各归哪类：他点过 ♥ 的那类多抽到一些。</summary>
        public List<PaintedWork> Works { get; set; } = new List<PaintedWork>();
        public int Count { get; set; }
        public DateTime EditsFailedAt { get; set; }
        /// <summary>最近一次出图失败的原因（成功一次后清空），供设置页「学画画」卡片显示。</summary>
        public string? LastError { get; set; }
        /// <summary>出图失败是否已经弹过一次可见提示（成功一次后复位）。</summary>
        public bool ErrorNotified { get; set; }

        /// <summary>打开 paint_state.json（读写规矩见 <see cref="StateFile{T}"/>）。</summary>
        public static StateFile<PaintState> Open(string path) => new StateFile<PaintState>(path, JsonOptions.Data, Log.Write, Fix);

        /// <summary>合并两个状态：最近列表新的在前去重截断（6 / 8），用过的图合在一起，画过的张数相加，临摹失败时间取更晚的。</summary>
        public static PaintState Merge(PaintState newer, PaintState older)
        {
            newer ??= new PaintState();
            older ??= new PaintState();
            return new PaintState
            {
                RecentThemes = PaintLogic.MergeRecent(newer.RecentThemes, older.RecentThemes, 6),
                RecentIdeas = PaintLogic.MergeRecent(newer.RecentIdeas, older.RecentIdeas, 8),
                StockUsed = PaintLogic.MergeRecent(newer.StockUsed, older.StockUsed, int.MaxValue),
                Topics = PaintTopics.Merge(newer.Topics, older.Topics),
                Works = PaintTopics.Merge(newer.Works, older.Works),
                Count = (int)Math.Min(int.MaxValue, (long)Math.Max(0, newer.Count) + Math.Max(0, older.Count)),
                // 较新状态的空值也有含义：成功一次后不再显示过去的错误。
                LastError = newer.LastError,
                ErrorNotified = newer.ErrorNotified,
                EditsFailedAt = newer.EditsFailedAt >= older.EditsFailedAt ? newer.EditsFailedAt : older.EditsFailedAt,
            };
        }

        /// <summary>一次性迁移：把写错位置的 paint_state.Value.json 合并进 targetPath，并改名留底。</summary>
        public static bool MigrateStray(string strayPath, string targetPath) =>
            StateFile<PaintState>.MergeStrayFile(strayPath, targetPath, JsonOptions.Data, Merge, Log.Write, Fix);

        private static void Fix(PaintState s)
        {
            s.RecentThemes ??= new List<string>();
            s.RecentIdeas ??= new List<string>();
            s.StockUsed ??= new List<string>();
            s.Topics ??= new List<PaintedTopic>();
            s.Works ??= new List<PaintedWork>();
        }
    }
}
