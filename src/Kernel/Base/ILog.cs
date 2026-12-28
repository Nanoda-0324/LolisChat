#nullable enable
using System;

namespace LolisChat.Kernel
{
    /// <summary>
    /// 内核和领域写日志的口子。宿主（VPet 插件）接到自己的日志文件上；测试里用 <see cref="MemoryLog"/> 或 <see cref="NullLog"/>。
    /// category 是一个短的中文词（「心跳」「开口」「账房」），方便按类别筛日志。
    /// </summary>
    public interface ILog
    {
        void Write(string category, string message);
    }

    /// <summary>什么都不记。</summary>
    public sealed class NullLog : ILog
    {
        public static readonly NullLog Instance = new NullLog();
        public void Write(string category, string message) { }
    }

    /// <summary>记在内存里（测试用）。</summary>
    public sealed class MemoryLog : ILog
    {
        private readonly object _sync = new object();
        private readonly System.Collections.Generic.List<string> _lines = new System.Collections.Generic.List<string>();

        public void Write(string category, string message) { lock (_sync) _lines.Add(category + "：" + message); }

        public string[] Lines { get { lock (_sync) return _lines.ToArray(); } }

        public bool Contains(string text) { lock (_sync) return _lines.Exists(l => l.Contains(text, StringComparison.Ordinal)); }
    }
}
