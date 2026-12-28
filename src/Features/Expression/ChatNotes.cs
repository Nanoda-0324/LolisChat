#nullable enable
using System;
using System.Collections.Generic;
using LolisChat.Core;
using LolisChat.Kernel.Journal;

namespace LolisChat.Features.Expression
{
    /// <summary>
    /// 聊天记录里插的小事（心气变化、她开活收工、画好了、委托完成、VPet 自己的提示……）。
    /// 不另存一份：记在事件簿里，种类写成「note.样式」，聊天记录窗口从事件簿里挑出来按时间插进对话。
    /// 不进对话历史、不发给模型，只给他看：当时没留意到的事，回头一翻也知道发生过。
    /// </summary>
    public static class ChatNotes
    {
        public const string Prefix = "note.";

        /// <summary>
        /// 样式（决定小标签前面那个记号的颜色）：up 心气加（粉 ♥）/ down 心气减（灰蓝 ↓）/ life 她的日常（浅蓝）/
        /// ok 办成了一件事（绿 ✓）/ paint 带图的（画）/ sys VPet 自己冒的话（灰）。
        /// 选项对话里他挑的、她回的（<see cref="ChatNote.His"/>、<see cref="ChatNote.Hers"/>）也记在这里，聊天记录里画成话框，不算小标签。
        /// </summary>
        public static readonly IReadOnlyList<string> Styles = new[] { "up", "down", "life", "ok", "paint", "sys" };

        /// <summary>样式 → 事件簿里的种类（「note.up」）。</summary>
        public static string KindOf(string style) => Prefix + (string.IsNullOrWhiteSpace(style) ? "life" : style.Trim());

        public static bool IsNote(JournalEntry e) => e.Kind.StartsWith(Prefix, StringComparison.Ordinal);

        /// <summary>带图的小事要存的数据（没图返回 null）。</summary>
        public static IReadOnlyDictionary<string, string>? Data(string? image) =>
            string.IsNullOrWhiteSpace(image) ? null : new Dictionary<string, string> { ["image"] = image! };

        /// <summary>事件簿里的一条 → 聊天记录里的一条小事；不是小事返回 null。</summary>
        public static ChatNote? ToChatNote(JournalEntry e) => IsNote(e)
            ? new ChatNote { At = e.At, Kind = e.Kind.Substring(Prefix.Length), Text = e.Text, Image = e.Get("image") }
            : null;

        /// <summary>心气变化写成一句（飘字和小标签共用）：「摸摸头 · 心气 +2」；变化取整为 0 的只写事由。</summary>
        /// <summary>是不是心气飘字记的那种小标签（「委托完成 · 心气 +11」）：数委托、数活的时候别把它也算进去。</summary>
        public static bool IsMoraleText(string text) =>
            System.Text.RegularExpressions.Regex.IsMatch(text ?? "", @" · 心气 [+−]\d+$");

        public static string MoraleText(double delta, string what)
        {
            int n = (int)Math.Round(delta, MidpointRounding.AwayFromZero);
            if (n == 0) return what;
            return $"{what} · 心气 {(n > 0 ? "+" : "−")}{Math.Abs(n)}";
        }
    }
}
