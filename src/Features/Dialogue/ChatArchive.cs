using System;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using LolisChat.Core;

namespace LolisChat.Features.Dialogue
{
    /// <summary>
    /// 聊天归档：历史被裁剪或清空前，把要丢掉的消息追加到归档里，永不覆盖。
    /// 按月分文件：{prefix}_yyyy-MM.jsonl（原样，一条消息一行，不含思考）+ {prefix}_yyyy-MM.txt（给人看的，同聊天记录窗口的过滤）。
    /// 没记时间的消息（At = MinValue）算进归档当时的月份。
    /// </summary>
    public sealed class ChatArchive
    {
        private static readonly JsonSerializerOptions Json = new JsonSerializerOptions
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };
        private static readonly object FileLock = new object();

        public string Dir { get; }
        private readonly string _prefix;

        /// <param name="prefix">文件名前缀：chat（聊天）/ work（工作台）。</param>
        public ChatArchive(string dir, string prefix = "chat")
        {
            Dir = dir;
            _prefix = string.IsNullOrWhiteSpace(prefix) ? "chat" : prefix;
        }

        /// <summary>
        /// 追加一批消息，返回写进 jsonl 的条数。空的或 null 不写。
        /// jsonl 是原样记录（回顾、日记都读它），写不进去就抛（调用方不裁历史）；给人看的 .txt 写不进去只记日志，不算失败。
        /// 同一批再归档一次（上次写到一半、裁剪重试）不会记两遍：按行首对齐，只追加本批还没写到的部分。
        /// </summary>
        public int Append(IEnumerable<Msg> messages, DateTime? now = null)
        {
            var list = (messages ?? Enumerable.Empty<Msg>()).Where(m => m != null).ToList();
            if (list.Count == 0) return 0;
            DateTime fallback = now ?? DateTime.Now;
            lock (FileLock)
            {
                Directory.CreateDirectory(Dir);
                foreach (var g in list.GroupBy(m => (m.At == DateTime.MinValue ? fallback : m.At).ToString("yyyy-MM", CultureInfo.InvariantCulture)))
                {
                    var sbJ = new StringBuilder();
                    foreach (var m in g)
                    {
                        var copy = new Msg { Role = m.Role, Content = m.Content, ToolCalls = m.ToolCalls, ToolCallId = m.ToolCallId, At = m.At, Pic = m.Pic, Cuts = m.Cuts };
                        sbJ.Append(JsonSerializer.Serialize(copy, Json)).Append('\n');
                    }
                    bool retry = AppendOnce(Path.Combine(Dir, $"{_prefix}_{g.Key}.jsonl"), sbJ.ToString());

                    var sbT = new StringBuilder();
                    foreach (var line in ChatLog.Visible(g, int.MaxValue))
                    {
                        string t = line.At == DateTime.MinValue ? "" : line.At.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture) + " ";
                        string who = line.IsNote ? "（" : line.IsUser ? "你：" : line.IsMonologue ? Who.Name + "（自言自语）：" : Who.Name + "：";
                        sbT.Append(t).Append(who).Append(line.Text.Replace("\r", "").Replace("\n", "\n    ")).Append(line.IsNote ? "）" : line.Pic != null ? "［表情图：" + line.Pic + "］" : "").Append('\n');
                    }
                    if (sbT.Length > 0)
                    {
                        try { AppendOnce(Path.Combine(Dir, $"{_prefix}_{g.Key}.txt"), sbT.ToString(), retry); }
                        catch (Exception ex) { Log.Write($"聊天归档：给人看的 {_prefix}_{g.Key}.txt 没写上（原样记录已经存好）：{ex.Message}"); }
                    }
                }
            }
            return list.Count;
        }

        /// <summary>从最长吻合的行首续写，返回是否命中旧内容。可读版只精确到分钟，原样记录没重叠就不按半批去重。</summary>
        private static bool AppendOnce(string path, string text, bool partial = true)
        {
            byte[] bytes = new UTF8Encoding(false).GetBytes(text);
            using var fs = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
            if (fs.Length > 0)
            {
                var tail = new byte[Math.Min(fs.Length, bytes.LongLength + 1)];
                long start = fs.Seek(-tail.Length, SeekOrigin.End);
                fs.ReadExactly(tail);
                // 多看前一个换行，不能从旧消息中间接。断在 UTF-8 字符中间也能按字节续上。
                for (int i = start == 0 ? 0 : 1; i < tail.Length; i++)
                {
                    if (i > 0 && tail[i - 1] != '\n') continue;
                    int done = tail.Length - i;
                    if (done > bytes.Length || (!partial && done != bytes.Length)) continue;
                    if (!tail.AsSpan(i).SequenceEqual(bytes.AsSpan(0, done))) continue;
                    fs.Write(bytes, done, bytes.Length - done);
                    return true;
                }
            }
            // 上次写到一半断了电：末尾那半行先收住，不然这一批的第一条会接在它后面，两条都读不出来
            if (fs.Length > 0)
            {
                fs.Seek(-1, SeekOrigin.End);
                if (fs.ReadByte() != '\n') fs.WriteByte((byte)'\n');
            }
            fs.Seek(0, SeekOrigin.End);
            fs.Write(bytes, 0, bytes.Length);
            return false;
        }

        /// <summary>
        /// 一段时间的聊天：归档里的（历史太长时裁下去的）加上现在历史里的，同一条只留一份，按时间排。只看现在的历史，裁掉的那天就数少了。
        /// </summary>
        /// <param name="now">现在的历史，要先取好再调：取之前正好裁了一批，那批会两头都没有。</param>
        /// <param name="whole">归档都读到了；有一个月读不出来是 false，会偏少。</param>
        public List<Msg> Between(IReadOnlyList<Msg> now, DateTime from, DateTime to, out bool whole)
        {
            whole = true;
            var all = new List<Msg>();
            var kept = now.FirstOrDefault(m => m != null && m.At > DateTime.MinValue);
            if (kept == null || kept.At >= from)   // 裁总是从最早的裁起：历史里还留着更早的，这一段就没裁过，不用翻归档
                for (var m = new DateTime(from.Year, from.Month, 1); m < to; m = m.AddMonths(1))
                    try { all.AddRange(ReadMonth(m.ToString("yyyy-MM", CultureInfo.InvariantCulture))); }
                    catch (Exception ex) { whole = false; Log.Write($"聊天归档：{m:yyyy-MM} 这会儿读不出来：" + ex.Message); }
            all.AddRange(now.Where(m => m != null));
            return all.Where(m => m.At >= from && m.At < to).GroupBy(m => (m.At, m.Role, m.Content)).Select(g => g.First()).OrderBy(m => m.At).ToList();
        }

        /// <summary>读回某个月的原样归档（测试和以后查用）。</summary>
        public List<Msg> ReadMonth(string yyyyMM)
        {
            string p = Path.Combine(Dir, $"{_prefix}_{yyyyMM}.jsonl");
            var res = new List<Msg>();
            if (!File.Exists(p)) return res;
            int bad = 0;
            string[] lines;
            lock (FileLock) lines = File.ReadAllLines(p, Encoding.UTF8);   // 正在往里追加时去读会读不出来，日记和回顾就少一个月
            foreach (var line in lines)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                // 一行坏了（写到一半、手改坏了）只跳过这一行，同月别的照读
                try { var m = JsonSerializer.Deserialize<Msg>(line, Json); if (m != null) res.Add(m); }
                catch (JsonException) { bad++; }
            }
            if (bad > 0) Log.Write($"聊天归档 {Path.GetFileName(p)}：{bad} 行读不懂，跳过了");
            return res;
        }
    }
}
