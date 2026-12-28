#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace LolisChat.Core
{
    /// <summary>
    /// 动作库里关掉了哪些。只有我们自己的动作（<see cref="ActEntry.Ours"/>）有开关；同一个动作平常的画、低落时的画各有各的，互不牵连。
    /// 换设置就整份换新的，哪个线程都能读。
    /// </summary>
    public sealed class ActSwitches
    {
        /// <summary>都开着。</summary>
        public static readonly ActSwitches None = new ActSwitches(Array.Empty<ActEntry>(), Array.Empty<string>());

        private readonly HashSet<string> _usual, _low;

        /// <param name="off">关着的，动作库里的名字。</param>
        public ActSwitches(IEnumerable<ActEntry> all, IReadOnlyCollection<string> off)
        {
            var shut = all.Where(e => e.Ours && off.Contains(e.Name)).ToList();
            _usual = shut.Where(e => e.Shelf == ActShelf.Ours).Select(e => e.Graph).ToHashSet(StringComparer.OrdinalIgnoreCase);
            _low = shut.Where(e => e.Shelf == ActShelf.Low).Select(e => e.Graph).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>这段动画关着没有。low：问的是低落时的那一份。</summary>
        public bool Off(string? graph, bool low) => graph != null && (low ? _low : _usual).Contains(graph);

        /// <summary>平常那份关着的动画。</summary>
        public IReadOnlyCollection<string> Usual => _usual;
    }
}
