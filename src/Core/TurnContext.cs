#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace LolisChat.Core
{
    /// <summary>这句话是怎么来的。</summary>
    public enum LineSource
    {
        /// <summary>他打的字（输入框、聊天页、从卡片上回的）。</summary>
        Typed,
        /// <summary>他打的斜杠指令里的话（「/看 这个报错什么意思」、自己写的「替我说一句」）。</summary>
        Slash,
        /// <summary>系统替他凑的话（只框了一块屏幕、什么都没说时的「看这个」）：不是他说的。</summary>
        System,
        /// <summary>他从表情栏里点的一张图（<see cref="HisPic"/>）：不是他打的字，不拿来认意思、当点头。</summary>
        Pic,
    }

    /// <summary>
    /// 他发来的一条：原话和附注分开记。发给模型时附注接在原话后面、几条合成一段；
    /// 要判断「是不是他让做的」时只看 <see cref="Own"/>，一条一条看，不看拼起来的字。
    /// </summary>
    public sealed record UserLine(string Text, DateTime At, string? Note = null, LineSource Source = LineSource.Typed)
    {
        /// <summary>他自己打的字；系统凑的、发来的图是空的。</summary>
        public string Own => Source is LineSource.System or LineSource.Pic ? "" : Text;

        /// <summary>发给模型的样子。</summary>
        public string ForModel => Note == null ? Text : Text + "\n" + Note;

        /// <summary>等着的几条合成一段一起发。</summary>
        public static string Join(IEnumerable<UserLine> lines) => string.Join("\n", lines.Select(l => l.ForModel));
    }

    /// <summary>
    /// 正在跑的这一轮：谁发起的、他说了哪几句、读没读过外面的内容。能动他电脑的工具靠它判断，不靠提示词。
    /// </summary>
    public sealed class TurnContext
    {
        /// <summary>
        /// 只碰她自己的东西、结果里不会夹带外面文字的工具。不在这里的（搜索、网页、文件、看图、别的 mod 登记的）都算读过外面的内容，
        /// 新加的工具默认也算。recall 和工作日志也不在：里面可能有从文档、网页记下来的原文。
        /// </summary>
        public static readonly IReadOnlySet<string> Inside = new HashSet<string>
        {
            "remember", "control_pet", "start_activity", "stop_activity", "draw_picture", "get_token_usage",
            "note_takeaway", "quest_done", "open_workbench", "open_thing", "set_timer", "add_favorite",
        };

        private readonly HashSet<string> _called = new HashSet<string>();
        private readonly object _sync = new object();

        public TurnContext(string? tag, IReadOnlyList<UserLine>? lines)
        {
            Tag = tag;
            Lines = lines ?? Array.Empty<UserLine>();
        }

        /// <summary>null = 他发起的；否则是系统发起的那种（主动搭话、定点……）。</summary>
        public string? Tag { get; }
        /// <summary>这一轮开始时的实况。工具确认当时展示的候选用，不随执行进度改写。</summary>
        internal string? PresentedState { get; init; }
        public IReadOnlyList<UserLine> Lines { get; }

        /// <summary>他自己说的那几句，一条一句，按先后。</summary>
        public IReadOnlyList<string> Own => Lines.Select(l => l.Own.Trim()).Where(t => t.Length > 0).ToList();

        /// <summary>他自己开口的一轮。</summary>
        public bool FromUser => Tag == null && Own.Count > 0;

        /// <summary>这一轮读过外面的内容：调过读网页、搜索、看文件这类工具，或者他的话后面带着画面说明。</summary>
        public bool ReadOutside
        {
            get { lock (_sync) return _called.Any(t => !Inside.Contains(t)) || Lines.Any(l => l.Note != null); }
        }

        /// <summary>要调一个工具了（对话循环记）。</summary>
        public void Calling(string tool) { lock (_sync) _called.Add(tool ?? ""); }
    }
}
