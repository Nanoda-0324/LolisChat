#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace LolisChat.Kernel
{
    public enum DiffKind { Same, Added, Removed, Folded }

    /// <summary>对比里的一行。Folded = 折起来的一段相同的（<see cref="Count"/> 行）。</summary>
    public sealed class DiffLine
    {
        public DiffKind Kind { get; init; }
        public string Text { get; init; } = "";
        public int Count { get; init; } = 1;

        public override string ToString() => Kind switch
        {
            DiffKind.Added => "+ " + Text,
            DiffKind.Removed => "- " + Text,
            DiffKind.Folded => $"（相同 {Count} 行）",
            _ => "  " + Text,
        };
    }

    /// <summary>按行对比两段文字（最长公共子序列）。设置页「旧版本」用来看人设、提示词改了哪里。纯函数。</summary>
    public static class TextDiff
    {
        /// <summary>两边不同的部分行数相乘超过这个数就不逐行比了，当整段换掉（防止很大的文件卡住界面）。</summary>
        public const long MaxCells = 4_000_000;

        /// <summary>before → after 逐行比：Same = 两边都有，Removed = 只有 before 有，Added = 只有 after 有。</summary>
        public static List<DiffLine> Lines(string before, string after)
        {
            var a = Split(before);
            var b = Split(after);
            int pre = 0;
            while (pre < a.Length && pre < b.Length && a[pre] == b[pre]) pre++;
            int suf = 0;
            while (suf < a.Length - pre && suf < b.Length - pre && a[a.Length - 1 - suf] == b[b.Length - 1 - suf]) suf++;

            var res = new List<DiffLine>();
            for (int i = 0; i < pre; i++) res.Add(Line(DiffKind.Same, a[i]));
            int n = a.Length - pre - suf, m = b.Length - pre - suf;
            if ((long)n * m > MaxCells)
            {
                for (int i = 0; i < n; i++) res.Add(Line(DiffKind.Removed, a[pre + i]));
                for (int j = 0; j < m; j++) res.Add(Line(DiffKind.Added, b[pre + j]));
            }
            else
            {
                var lcs = new int[n + 1, m + 1];   // lcs[i, j] = a[pre+i..] 和 b[pre+j..] 的最长公共行数
                for (int i = n - 1; i >= 0; i--)
                    for (int j = m - 1; j >= 0; j--)
                        lcs[i, j] = a[pre + i] == b[pre + j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
                int x = 0, y = 0;
                while (x < n && y < m)
                {
                    if (a[pre + x] == b[pre + y]) { res.Add(Line(DiffKind.Same, a[pre + x])); x++; y++; }
                    else if (lcs[x + 1, y] >= lcs[x, y + 1]) { res.Add(Line(DiffKind.Removed, a[pre + x])); x++; }
                    else { res.Add(Line(DiffKind.Added, b[pre + y])); y++; }
                }
                while (x < n) res.Add(Line(DiffKind.Removed, a[pre + x++]));
                while (y < m) res.Add(Line(DiffKind.Added, b[pre + y++]));
            }
            for (int i = a.Length - suf; i < a.Length; i++) res.Add(Line(DiffKind.Same, a[i]));
            return res;
        }

        /// <summary>大段相同的折起来：每处改动前后各留 context 行，其余相同的换成一行 Folded。</summary>
        public static List<DiffLine> Fold(IReadOnlyList<DiffLine> diff, int context = 2)
        {
            var keep = new bool[diff.Count];
            for (int i = 0; i < diff.Count; i++)
                if (diff[i].Kind != DiffKind.Same)
                    for (int j = Math.Max(0, i - context); j <= Math.Min(diff.Count - 1, i + context); j++) keep[j] = true;
            var res = new List<DiffLine>();
            for (int i = 0; i < diff.Count;)
            {
                if (keep[i]) { res.Add(diff[i]); i++; continue; }
                int start = i;
                while (i < diff.Count && !keep[i]) i++;
                res.Add(new DiffLine { Kind = DiffKind.Folded, Count = i - start });
            }
            return res;
        }

        /// <summary>多了几行、少了几行。</summary>
        public static (int added, int removed) Count(IEnumerable<DiffLine> diff)
        {
            var list = diff as IReadOnlyCollection<DiffLine> ?? diff.ToList();
            return (list.Count(d => d.Kind == DiffKind.Added), list.Count(d => d.Kind == DiffKind.Removed));
        }

        private static DiffLine Line(DiffKind kind, string text) => new DiffLine { Kind = kind, Text = text };

        private static string[] Split(string? s)
        {
            string t = (s ?? "").Replace("\r\n", "\n").TrimEnd('\n');
            return t.Length == 0 ? Array.Empty<string>() : t.Split('\n');
        }
    }
}
