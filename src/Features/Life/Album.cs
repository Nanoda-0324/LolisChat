#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace LolisChat.Features.Life
{
    /// <summary>回忆册里一件东西的种类。</summary>
    public enum AlbumKind
    {
        Painting,
        Research,
        /// <summary>她写给你的小纸条。</summary>
        Note,
        /// <summary>一起完成的委托贴纸。</summary>
        Sticker,
        /// <summary>攒贴纸解锁的小约定。</summary>
        Unlock,
        /// <summary>她旅行回来写的游记。</summary>
        Travel,
        /// <summary>月度、年终回顾（<see cref="Recap"/>）。</summary>
        Recap,
    }

    public sealed class AlbumItem
    {
        public DateTime At { get; init; }
        public AlbumKind Kind { get; init; }
        public string Title { get; init; } = "";
        /// <summary>正文（纸条的内容、贴纸的评语……）。</summary>
        public string? Text { get; init; }
        /// <summary>对应的文件（画、笔记、游记）。</summary>
        public string? File { get; init; }
        /// <summary>随手做的：随手画画的涂鸦、翻资料的小记。和学画画的画作、研究笔记放在一处，标出来。</summary>
        public bool Light { get; init; }
        /// <summary>旁注（游记的「几点回来 · 去哪 · 走了多久」）。</summary>
        public string? Meta { get; init; }
    }

    /// <summary>
    /// 回忆册的底子：她的画、研究笔记从各自的文件夹里认出来（文件名带时间），按月分组，「那天」随机翻一个有记录的旧日子。
    /// 纸条、贴纸、小约定在「我们之间」那边，界面层换成 <see cref="AlbumItem"/> 一起放进来。纯逻辑 + 读文件夹，不碰界面。
    /// </summary>
    public static class Album
    {
        private static readonly Regex Stamp = new Regex(@"(\d{8})_(\d{4})", RegexOptions.Compiled);

        /// <summary>文件名里的时间：「画_20261213_2228.png」→ 2026-12-13 22:28；认不出返回 null。</summary>
        public static DateTime? StampOf(string fileName)
        {
            var m = Stamp.Match(Path.GetFileNameWithoutExtension(fileName) ?? "");
            if (!m.Success) return null;
            return DateTime.TryParseExact(m.Groups[1].Value + m.Groups[2].Value, "yyyyMMddHHmm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;
        }

        /// <summary>看文件名认是不是随手做的：「涂鸦_…」「小记_…」。</summary>
        public static bool IsLight(string? file) =>
            Path.GetFileName(file) is { } n && (n.StartsWith(Hobbies.Doodle + "_", StringComparison.Ordinal) || n.StartsWith(Hobbies.Jot + "_", StringComparison.Ordinal));

        /// <summary>
        /// 画：画的文件夹里直接放着的图（过程图在「过程」子文件夹里，不算；试画的「试画_…」也不算）。
        /// 标题取同名 .txt 的第一行（画的时候写的「她想画什么」）；没有就叫「画」。
        /// </summary>
        public static List<AlbumItem> Paintings(OutputFolders where) => Whole(where, Paintings);
        public static List<AlbumItem> ResearchNotes(OutputFolders where) => Whole(where, ResearchNotes);
        public static List<AlbumItem> TravelNotes(OutputFolders where) => Whole(where, TravelNotes);
        public static List<AlbumItem> Recaps(OutputFolders where) => Whole(where, Recaps);

        /// <summary>新旧几处合起来，同名的只算一份，新的在前。</summary>
        private static List<AlbumItem> Whole(OutputFolders where, Func<string?, List<AlbumItem>> read) =>
            where.All.SelectMany(read).GroupBy(i => Path.GetFileName(i.File), StringComparer.OrdinalIgnoreCase).Select(g => g.First()).OrderByDescending(i => i.At).ToList();

        public static List<AlbumItem> Paintings(string? dir)
        {
            var list = new List<AlbumItem>();
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return list;
            foreach (var f in Directory.EnumerateFiles(dir))
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext != ".png" && ext != ".jpg" && ext != ".jpeg" && ext != ".webp") continue;
                string name = Path.GetFileName(f);
                if (name.StartsWith("试画", StringComparison.Ordinal)) continue;
                string title = FirstLine(Path.ChangeExtension(f, ".txt")) ?? "画";
                list.Add(new AlbumItem { At = StampOf(name) ?? SafeTime(f), Kind = AlbumKind.Painting, Title = title, File = f, Light = IsLight(f) });
            }
            return list.OrderByDescending(i => i.At).ToList();
        }

        /// <summary>研究笔记：笔记文件夹里的 .md。标题取第一行的「# …」，没有就用文件名里的题目。</summary>
        public static List<AlbumItem> ResearchNotes(string? dir)
        {
            var list = new List<AlbumItem>();
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return list;
            foreach (var f in Directory.EnumerateFiles(dir, "*.md"))
            {
                string name = Path.GetFileNameWithoutExtension(f);
                string? head = FirstLine(f);
                string title = head != null && head.StartsWith("#") ? head.TrimStart('#').Trim() : TopicOf(name);
                list.Add(new AlbumItem { At = StampOf(name) ?? SafeTime(f), Kind = AlbumKind.Research, Title = title, File = f, Light = IsLight(f) });
            }
            return list.OrderByDescending(i => i.At).ToList();
        }

        /// <summary>
        /// 游记：游记文件夹里的 .md（<see cref="TravelNote.Markdown"/> 写的）。第一行「# 标题」，空行后一行旁注，再往后是正文；
        /// 格式对不上的也收：第一行当标题、剩下的当正文。
        /// </summary>
        public static List<AlbumItem> TravelNotes(string? dir)
        {
            var list = new List<AlbumItem>();
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return list;
            foreach (var f in Directory.EnumerateFiles(dir, "*.md"))
            {
                List<string> lines;
                try { lines = System.IO.File.ReadAllLines(f).Select(l => l.Trim()).Where(l => l.Length > 0).ToList(); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                if (lines.Count == 0) continue;
                string name = Path.GetFileNameWithoutExtension(f);
                bool head = lines[0].StartsWith("#", StringComparison.Ordinal);
                string title = head ? lines[0].TrimStart('#').Trim() : TopicOf(name);
                var rest = head ? lines.Skip(1).ToList() : lines;
                string? meta = rest.Count > 1 && rest[0].Contains(" · ") ? rest[0] : null;
                if (meta != null) rest = rest.Skip(1).ToList();
                list.Add(new AlbumItem { At = StampOf(name) ?? SafeTime(f), Kind = AlbumKind.Travel, Title = title, Meta = meta, Text = string.Join("\n", rest), File = f });
            }
            return list.OrderByDescending(i => i.At).ToList();
        }

        /// <summary>
        /// 回顾：回顾文件夹里的「回顾_2026-11.md」「回顾_2026.md」（<see cref="Recap.Markdown"/> 写的）。时间记成那段的最后一刻（排序、按月分都按它）；
        /// Meta 是旁注，Text 是旁注之后的全部（「- 」开头的数字行和她写的话）。文件名认不出的不收。
        /// </summary>
        public static List<AlbumItem> Recaps(string? dir)
        {
            var list = new List<AlbumItem>();
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return list;
            foreach (var f in Directory.EnumerateFiles(dir, "回顾_*.md"))
            {
                var p = Recap.PeriodOf(f);
                if (p == null) continue;
                List<string> lines;
                try { lines = System.IO.File.ReadAllLines(f).Select(l => l.Trim()).Where(l => l.Length > 0).ToList(); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                if (lines.Count == 0) continue;
                bool head = lines[0].StartsWith("#", StringComparison.Ordinal);
                string title = head ? lines[0].TrimStart('#').Trim() : p.Name + "回顾";
                var rest = head ? lines.Skip(1).ToList() : lines;
                string? meta = rest.Count > 0 && rest[0].Contains(" · ") ? rest[0] : null;
                if (meta != null) rest = rest.Skip(1).ToList();
                list.Add(new AlbumItem { At = p.To.AddSeconds(p.IsYear ? -1 : -2), Kind = AlbumKind.Recap, Title = title, Meta = meta, Text = string.Join("\n", rest), File = f });
            }
            return list.OrderByDescending(i => i.At).ToList();
        }

        /// <summary>按月分组，新的月份在前，月里新的在前。</summary>
        public static IReadOnlyList<(DateTime month, List<AlbumItem> items)> ByMonth(IEnumerable<AlbumItem> items) =>
            items.GroupBy(i => new DateTime(i.At.Year, i.At.Month, 1))
                .OrderByDescending(g => g.Key)
                .Select(g => (g.Key, g.OrderByDescending(i => i.At).ToList()))
                .ToList();

        /// <summary>
        /// 回忆册里的东西落在哪些日子（「那天」能翻的）。小约定和回顾不算：小约定一直在用，回顾讲的是一整个月，都不是某一天的事。
        /// dayOf：某个时刻算哪一天（界面层传「她的一天」的算法，一天从早上 4 点算起）。
        /// </summary>
        public static IEnumerable<DateTime> Days(IEnumerable<AlbumItem> items, Func<DateTime, DateTime> dayOf) =>
            OfDays(items).Select(i => dayOf(i.At).Date);

        /// <summary>某一天的东西（画、笔记、纸条、贴纸、游记），按先后排。</summary>
        public static List<AlbumItem> OnDay(IEnumerable<AlbumItem> items, DateTime day, Func<DateTime, DateTime> dayOf) =>
            OfDays(items).Where(i => dayOf(i.At).Date == day.Date).OrderBy(i => i.At).ToList();

        private static IEnumerable<AlbumItem> OfDays(IEnumerable<AlbumItem> items) =>
            items.Where(i => i.Kind != AlbumKind.Unlock && i.Kind != AlbumKind.Recap);

        /// <summary>
        /// 「那天」：从有记录、至少 minDaysAgo 天前的日子里随机翻一天（太近的不算回忆）；没有那么旧的就从今天和以前的里翻；一天都没有返回 null。
        /// not：刚翻过的那天，还有别的可翻时不再翻到它（「再翻一天」不会原地不动）。
        /// </summary>
        public static DateTime? PickDay(IEnumerable<DateTime> days, DateTime today, Random rng, DateTime? not = null, int minDaysAgo = 3)
        {
            var pool = days.Select(d => d.Date).Where(d => d <= today.Date).Distinct().OrderBy(d => d).ToList();
            if (pool.Count == 0) return null;
            var old = pool.Where(d => d <= today.Date.AddDays(-minDaysAgo)).ToList();
            var from = old.Count > 0 ? old : pool;
            if (not != null && from.Count > 1) from = from.Where(d => d != not.Value.Date).ToList();
            return from[rng.Next(from.Count)];
        }

        /// <summary>「研究_20261215_0155_为什么企鹅站在冰上脚不会冻僵」→「为什么企鹅站在冰上脚不会冻僵」。</summary>
        private static string TopicOf(string name)
        {
            var m = Stamp.Match(name);
            string rest = m.Success ? name.Substring(m.Index + m.Length).TrimStart('_', ' ') : name;
            return rest.Length > 0 ? rest : name;
        }

        private static string? FirstLine(string path)
        {
            try
            {
                if (!System.IO.File.Exists(path)) return null;
                using var r = new StreamReader(path);
                string? line;
                while ((line = r.ReadLine()) != null)
                    if (line.Trim().Length > 0) return line.Trim();
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }

        private static DateTime SafeTime(string f)
        {
            try { return System.IO.File.GetLastWriteTime(f); } catch { return DateTime.MinValue; }
        }
    }
}
