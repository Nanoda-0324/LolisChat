#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using LolisChat.Kernel.Time;

namespace LolisChat.Kernel.Journal
{
    /// <summary>
    /// 事件簿：她身上发生的每件事，按月一个文件（journal\yyyy-MM.jsonl，一行一条）只往后追加。
    /// 聊天记录里的小标签、回忆册、日记、工作日志、「她的一天」都是它的不同视图，不再各存一份。
    ///
    /// · 写：<see cref="Add"/> 马上落盘（追加一行，坏了也只坏一行），再通知 <see cref="Added"/> 的订阅者。
    /// · 读：最近的几百条留在内存里（<see cref="Recent"/>）；更早的按时间段从文件读（<see cref="Read"/>），读不懂的行跳过。
    /// · 线程安全。
    /// </summary>
    public sealed class JournalBook
    {
        public const int MemoryKeep = 500;
        private readonly object _sync = new object();
        private readonly string _dir;
        private readonly IClock _clock;
        private readonly ILog _log;
        private readonly LinkedList<JournalEntry> _tail = new LinkedList<JournalEntry>();

        public JournalBook(string dir, IClock clock, ILog? log = null)
        {
            _dir = dir;
            _clock = clock;
            _log = log ?? NullLog.Instance;
            LoadTail();
        }

        /// <summary>新记了一条（在写它的那个线程上触发；订阅者别做慢活）。</summary>
        public event Action<JournalEntry>? Added;

        public string Directory => _dir;

        /// <summary>
        /// 往月份文件末尾追加几行（调用方拿着 _sync）。上次写到一半断了（文件末尾没换行）就先补一个换行：
        /// 不然半截的那行和这次的第一行会粘成一行，读的时候整行当坏行跳过，好记录跟着丢。
        /// </summary>
        private static void AppendLines(string path, string lines)
        {
            using var fs = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
            if (fs.Length > 0)
            {
                fs.Seek(-1, SeekOrigin.End);
                if (fs.ReadByte() != '\n') { fs.Seek(0, SeekOrigin.End); fs.WriteByte((byte)'\n'); }
            }
            fs.Seek(0, SeekOrigin.End);
            byte[] bytes = new UTF8Encoding(false).GetBytes(lines);
            fs.Write(bytes, 0, bytes.Length);
        }

        /// <summary>记一条。data 里的值都转成字符串存。写不进文件时只留在内存里（日志里有）。</summary>
        public JournalEntry Add(string kind, string text, IReadOnlyDictionary<string, string>? data = null, DateTime? at = null)
        {
            var e = Entry(kind, text, data, at);
            Put(e, orElseDrop: false);
            return e;
        }

        /// <summary>同上，写进文件了才算数：写不进去返回 false、哪儿都不留，过会儿整条再来。给「记过没有」要拿它当准的用。</summary>
        public bool TryAdd(string kind, string text, IReadOnlyDictionary<string, string>? data = null, DateTime? at = null) => Put(Entry(kind, text, data, at), orElseDrop: true);

        private JournalEntry Entry(string kind, string text, IReadOnlyDictionary<string, string>? data, DateTime? at) => new JournalEntry
        {
            At = at ?? _clock.Now,
            Kind = kind,
            Text = (text ?? "").Trim(),
            Data = data == null || data.Count == 0 ? null : new Dictionary<string, string>(data),
        };

        private bool Put(JournalEntry e, bool orElseDrop)
        {
            bool saved = false;
            lock (_sync)
            {
                try
                {
                    System.IO.Directory.CreateDirectory(_dir);
                    AppendLines(FileFor(e.At), JsonSerializer.Serialize(e, KernelJson.Line) + "\n");
                    saved = true;
                }
                catch (Exception ex) { _log.Write("事件簿", "写入失败：" + ex.Message); }
                if (!saved && orElseDrop) return false;
                _tail.AddLast(e);
                while (_tail.Count > MemoryKeep) _tail.RemoveFirst();
            }
            try { Added?.Invoke(e); }
            catch (Exception ex) { _log.Write("事件簿", "通知订阅者出错：" + ex.Message); }
            return saved;
        }

        /// <summary>
        /// 导入以前的记录（比如 1.x 散在别处的日志）：按各自的月份追加进文件，已经有的（同一时刻、同种、同一句话）跳过，所以导两次也不会重。
        /// 不通知 <see cref="Added"/>（订阅者只关心新发生的事），导完按时间重排内存里的最近几条。返回实际导入了几条。
        /// </summary>
        public int Import(IEnumerable<JournalEntry> entries)
        {
            int n = 0;
            lock (_sync)
            {
                System.IO.Directory.CreateDirectory(_dir);
                foreach (var month in entries.Where(e => e != null && e.Kind.Length > 0).GroupBy(e => new DateTime(e.At.Year, e.At.Month, 1)))
                {
                    string path = FileFor(month.Key);
                    var had = !File.Exists(path) ? new List<JournalEntry>() : ReadFile(path) ?? throw new IOException($"{Path.GetFileName(path)} 暂时无法读取，不能确认哪些记录已经有了，先不导入");
                    var seen = new HashSet<string>(had.Select(Key));
                    var sb = new StringBuilder();
                    foreach (var e in month.OrderBy(e => e.At))
                    {
                        if (!seen.Add(Key(e))) continue;
                        sb.Append(JsonSerializer.Serialize(e, KernelJson.Line)).Append('\n');
                        n++;
                    }
                    if (sb.Length > 0) AppendLines(path, sb.ToString());
                }
                if (n > 0) { _tail.Clear(); LoadTail(); }
            }
            return n;
        }

        private static string Key(JournalEntry e) => e.At.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + "|" + e.Kind + "|" + e.Text;

        /// <summary>内存里最近的几条（新的在后）。kinds 为空 = 不筛。</summary>
        public IReadOnlyList<JournalEntry> Recent(int max, params string[] kinds)
        {
            lock (_sync)
            {
                IEnumerable<JournalEntry> q = _tail;
                if (kinds != null && kinds.Length > 0) q = q.Where(e => kinds.Contains(e.Kind));
                var list = q.ToList();
                return list.Count > max ? list.GetRange(list.Count - max, max) : list;
            }
        }

        /// <summary>内存里最近的、符合条件的几条（新的在后）。</summary>
        public IReadOnlyList<JournalEntry> Recent(int max, Func<JournalEntry, bool> filter)
        {
            lock (_sync)
            {
                var list = _tail.Where(filter).ToList();
                return list.Count > max ? list.GetRange(list.Count - max, max) : list;
            }
        }

        /// <summary>从文件读一段时间里的（含 from、不含 to），按时间排。filter 为空 = 全要。</summary>
        public IReadOnlyList<JournalEntry> Read(DateTime from, DateTime to, Func<JournalEntry, bool>? filter = null)
        {
            TryRead(from, to, filter, out var found);
            return found;
        }

        /// <summary>同上；有哪个月的文件在、但这会儿读不到，返回 false（found 是读到的那些）：要靠「没记过」下结论的，这时别下。</summary>
        public bool TryRead(DateTime from, DateTime to, Func<JournalEntry, bool>? filter, out IReadOnlyList<JournalEntry> found)
        {
            var res = new List<JournalEntry>();
            bool all = true;
            lock (_sync)
            {
                for (var month = new DateTime(from.Year, from.Month, 1); month < to; month = month.AddMonths(1))
                {
                    string path = FileFor(month);
                    if (!File.Exists(path)) continue;
                    if (ReadFile(path) is not { } entries) { all = false; continue; }
                    res.AddRange(entries.Where(e => e.At >= from && e.At < to && (filter == null || filter(e))));
                }
            }
            found = res.OrderBy(e => e.At).ToList();
            return all;
        }

        /// <summary>最早的一条是什么时候（从最早的月份文件里找，不看内存里最近的几百条）；一条都没有是 null。更早的月份这会儿读不到，返回 false。</summary>
        /// <param name="from">比这更早的不算（开机时系统时间不对，会记出 2000 年来）。</param>
        public bool TryFirstAt(DateTime from, out DateTime? first)
        {
            first = null;
            lock (_sync)
            {
                if (!System.IO.Directory.Exists(_dir)) return true;
                foreach (string path in System.IO.Directory.GetFiles(_dir, "????-??.jsonl").OrderBy(p => p, StringComparer.Ordinal))
                {
                    if (ReadFile(path) is not { } entries) return false;
                    var days = entries.Select(e => e.At).Where(at => at >= from).ToList();
                    if (days.Count == 0) continue;
                    first = days.Min();
                    break;
                }
                return true;
            }
        }

        private string FileFor(DateTime t) => Path.Combine(_dir, t.ToString("yyyy-MM", CultureInfo.InvariantCulture) + ".jsonl");

        /// <summary>一个月的；读不到（被占着、没权限）是 null，和「里面没有」分开。</summary>
        private List<JournalEntry>? ReadFile(string path)
        {
            string[] lines;
            try { lines = File.ReadAllLines(path, Encoding.UTF8); }
            catch (Exception ex) { _log.Write("事件簿", $"读 {Path.GetFileName(path)} 失败：{ex.Message}"); return null; }
            var res = new List<JournalEntry>();
            foreach (var line in lines)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                JournalEntry? e = null;
                try { e = JsonSerializer.Deserialize<JournalEntry>(line, KernelJson.Line); }
                catch { /* 坏行跳过：追加写的文件最多坏最后一行 */ }
                if (string.IsNullOrEmpty(e?.Kind)) continue;
                e.Text ??= "";
                res.Add(e);
            }
            return res;
        }

        /// <summary>启动时把这个月和上个月的最后几百条读进内存。</summary>
        private void LoadTail()
        {
            try
            {
                var now = _clock.Now;
                var from = new DateTime(now.Year, now.Month, 1).AddMonths(-1);
                var all = new List<JournalEntry>();
                for (var m = from; m <= now; m = m.AddMonths(1))
                {
                    string path = FileFor(m);
                    if (File.Exists(path) && ReadFile(path) is { } entries) all.AddRange(entries);
                }
                foreach (var e in all.OrderBy(e => e.At).Skip(Math.Max(0, all.Count - MemoryKeep))) _tail.AddLast(e);
            }
            catch (Exception ex) { _log.Write("事件簿", "启动时读取失败：" + ex.Message); }
        }
    }
}
