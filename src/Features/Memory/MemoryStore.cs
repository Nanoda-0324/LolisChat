using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LolisChat.Core;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel;

namespace LolisChat.Features.Memory
{
    /// <summary>三层：core 全文常驻 / common 摘要常驻（要细节按编号取）/ archive 只在目录里露个主题。</summary>
    public static class MemoryTier
    {
        public const string Core = "core", Common = "common", Archive = "archive";
        public static bool Valid(string t) => t == Core || t == Common || t == Archive;
        public static string Name(string t) => t switch { Core => "核心", Common => "常用", _ => "档案" };
    }

    /// <summary>一条记忆。字段名（Type/Content/Timestamp/Deleted）沿用最早的格式，旧的 memory.json 能直接读。</summary>
    public sealed class MemoryEntry
    {
        public int Id { get; set; }
        /// <summary>user_info / preference / project / fact / diary / schedule（旧分类，保留做参考）。</summary>
        public string Type { get; set; }
        public string Tier { get; set; }
        public string Content { get; set; }
        /// <summary>一行摘要（≤40 字左右），常用层每轮只带这个。</summary>
        public string Summary { get; set; }
        /// <summary>主题（档案目录按它分组），如「网络配置」「桌宠开发」。</summary>
        public string Topic { get; set; }
        public DateTime Timestamp { get; set; }
        public bool Deleted { get; set; }
        /// <summary>被 recall 取到的次数（升层用；升降层后清零）。</summary>
        public int Hits { get; set; }
        public DateTime? LastUsed { get; set; }
        /// <summary>最近三次被用到的时间（旧的在前）。升到常用层看的是「两周内用了三次」，只看累计次数会把两个月里零散的三次也算上。</summary>
        public List<DateTime> RecentUses { get; set; }
        /// <summary>什么时候挪到现在这一层的（手动改层或自动升降层）；从那天起重新算「一个月没用到」。</summary>
        public DateTime? TierSince { get; set; }
        /// <summary>钉住：不参与自动升降层。</summary>
        public bool Pinned { get; set; }
    }

    /// <summary>每层的预算（字 / 条）。超了只记日志、按优先级截，不会让 system 无限长。</summary>
    [SettingsSection("memory", "记忆与记录", "三层记忆", Summary = "核心记忆始终附带，常用记忆只带摘要，档案需要时再查阅。", Order = 1)]
    public sealed class MemoryBudget
    {
        [Setting("核心层最多", Unit = "字", Hint = "每句话都会附带核心记忆，字数越多费用越高", Min = 200, Max = 20000, Level = SettingLevel.Tune)]
        public int CoreChars { get; set; } = 2000;
        [Setting("常用层最多", Unit = "条", Hint = "只带摘要，她想看时再翻全文", Min = 5, Max = 500, Level = SettingLevel.Tune)]
        public int CommonItems { get; set; } = 50;
        [Setting("常用层每条摘要", Unit = "字", Min = 10, Max = 200, Level = SettingLevel.Tune)]
        public int SummaryChars { get; set; } = 48;
        [Setting("常驻几篇日记", Unit = "篇", Min = 0, Max = 30, Level = SettingLevel.Tune)]
        public int DiaryKeep { get; set; } = 3;
    }

    public sealed class MemoryStore
    {
        private readonly string _path;
        private readonly object _lock = new object();
        public List<MemoryEntry> Entries { get; private set; } = new List<MemoryEntry>();

        public MemoryStore(string path) { _path = path; }

        public void Load()
        {
            if (_path == null) return;
            _unread = true;
            // 记忆丢不起：坏了（备份也用不了）、暂时读不到都抛出去，不从空的开始（不然下次存盘就盖掉了）
            var r = AtomicFile.ReadChecked(_path, text =>
            {
                var list = AtomicFile.Parse<List<MemoryEntry>>(text, JsonOptions.Data);
                if (list.Any(e => e == null)) throw new JsonException("记忆里有空条目");
                return list;
            });
            if (r.State is ReadState.Unavailable or ReadState.Damaged) Log.Write("记忆失败：memory.json 读取失败");
            if (r.State == ReadState.Unavailable) throw new IOException("memory.json 暂时无法读取：" + r.Error);
            if (r.State == ReadState.Damaged) throw new JsonException("memory.json 已损坏，备份也无法使用（损坏的文件已另存一份）：" + r.Error);
            if (r.State == ReadState.FromBackup) Log.Write("记忆失败：memory.json 坏了，改用上一版备份（.bak）：" + r.Error);
            _unread = false;
            if (r.Value == null) return;
            Entries = r.Value;
            if (Migrate()) Save();
        }

        /// <summary>旧条目补上编号 / 层 / 摘要。返回是否改过。</summary>
        public bool Migrate()
        {
            bool changed = false;
            lock (_lock)
            {
                int next = Entries.Count == 0 ? 1 : Entries.Max(e => e.Id) + 1;
                foreach (var e in Entries)
                {
                    if (e.Id <= 0) { e.Id = next++; changed = true; }
                    if (!MemoryTier.Valid(e.Tier)) { e.Tier = DefaultTier(e.Type); changed = true; }
                    if (string.IsNullOrWhiteSpace(e.Summary) && !string.IsNullOrWhiteSpace(e.Content)) { e.Summary = AutoSummary(e.Content); changed = true; }
                }
            }
            return changed;
        }

        /// <summary>没整理过的条目按旧分类先放一层：喜好/他本人 → 常用，其余 → 档案。</summary>
        public static string DefaultTier(string type) => type switch
        {
            "preference" or "user_info" or "diary" => MemoryTier.Common,
            _ => MemoryTier.Archive,
        };

        public static string AutoSummary(string content, int max = 40) => Txt.Brief(content, max);

        private bool _unread;   // 没读出来：内存里是空的，这时存盘会把他的记忆盖掉

        public void Save()
        {
            if (_path == null) return;
            if (_unread) throw new IOException("这次没能读取记忆文件，暂不保存（保存会覆盖原来的内容）。请重启 VPet 后再试");
            lock (_lock)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(_path));
                    AtomicFile.Write(_path, JsonSerializer.Serialize(Entries, JsonOptions.Data), keepBackup: true);
                }
                catch
                {
                    Log.Write("记忆失败：memory.json 写入失败");
                    throw;
                }
            }
        }

        /// <summary>没删的条目：当时的一份快照，别的线程同时在记也不会出错。</summary>
        public IReadOnlyList<MemoryEntry> Live
        {
            get { lock (_lock) return Entries.Where(e => !e.Deleted && !string.IsNullOrWhiteSpace(e.Content) && e.Type != "schedule").ToList(); }
        }

        public MemoryEntry Get(int id) { lock (_lock) return Live.FirstOrDefault(e => e.Id == id); }

        /// <summary>
        /// 记一条。replacesId：这条是对旧条目的更正，旧的软删掉；那条不在（没有、删了、彻底清掉了）就抛 ArgumentException，什么都不记。
        /// at：记在哪个时间（补写某天的日记用）；默认现在。
        /// </summary>
        public MemoryEntry Add(string tier, string type, string content, string summary = null, string topic = null, int replacesId = 0, DateTime? at = null)
            => Append(tier, type, content, summary, topic, replacesId, at);

        internal MemoryEntry AddFromPanel(string tier, string content, string summary, string topic, bool pinned)
            => Append(tier, "fact", content, summary, topic, 0, null, pinned);

        private MemoryEntry Append(string tier, string type, string content, string summary, string topic, int replacesId, DateTime? at, bool? pinned = null)
        {
            lock (_lock)
            {
                var old = replacesId > 0 ? Entries.FirstOrDefault(x => x.Id == replacesId && !x.Deleted && !string.IsNullOrWhiteSpace(x.Content)) : null;
                if (replacesId > 0 && old == null) throw new ArgumentException($"没有 #{replacesId} 这条（或者已经删了），不能替换");
                var e = new MemoryEntry
                {
                    Id = Entries.Count == 0 ? 1 : Entries.Max(x => x.Id) + 1,
                    Type = string.IsNullOrWhiteSpace(type) ? old?.Type ?? "fact" : type,
                    Tier = MemoryTier.Valid(tier) ? tier : old?.Tier ?? DefaultTier(type),
                    Content = content.Trim(),
                    Summary = string.IsNullOrWhiteSpace(summary) ? AutoSummary(content) : summary.Trim(),
                    Topic = string.IsNullOrWhiteSpace(topic) ? old?.Topic : topic.Trim(),
                    Timestamp = at ?? DateTime.Now,
                    Pinned = pinned ?? old?.Pinned ?? false,
                };
                if (old != null) old.Deleted = true;
                Entries.Add(e);
                try { Save(); }
                catch
                {
                    // 自动生成的日记和奖励保留在内存中，避免重复花费或丢掉一次性事件。失败的更正不能带进下一次保存。
                    if (old != null) old.Deleted = false;
                    if (old != null || e.Type is not ("diary" or "event")) Entries.Remove(e);
                    throw;
                }
                return e;
            }
        }

        /// <summary>兼容旧调用：按类型放默认层。</summary>
        public MemoryEntry Add(string type, string content) => Add(null, type, content);

        /// <summary>设置页改一条（null 的字段不动）。返回是否找到。</summary>
        public bool Update(int id, string tier = null, string topic = null, string summary = null, string content = null, bool? pinned = null)
        {
            lock (_lock)
            {
                var e = Entries.FirstOrDefault(x => x.Id == id && !x.Deleted);
                if (e == null) return false;
                var before = (e.Tier, e.Hits, e.RecentUses, e.TierSince, e.Topic, e.Content, e.Summary, e.Pinned);
                if (MemoryTier.Valid(tier) && tier != e.Tier) { e.Tier = tier; e.Hits = 0; e.RecentUses = null; e.TierSince = DateTime.Now; }
                if (topic != null) e.Topic = topic.Trim();
                if (!string.IsNullOrWhiteSpace(content)) e.Content = content.Trim();
                // 摘要清空了：跟新记一条一样自动补（常用层只放摘要，空着就只剩编号；重启时旧数据修复也会补上，前后要一样）
                if (summary != null) e.Summary = string.IsNullOrWhiteSpace(summary) ? AutoSummary(e.Content) : summary.Trim();
                if (pinned != null) e.Pinned = pinned.Value;
                try { Save(); }
                catch
                {
                    (e.Tier, e.Hits, e.RecentUses, e.TierSince, e.Topic, e.Content, e.Summary, e.Pinned) = before;
                    throw;
                }
            }
            return true;
        }

        /// <summary>记一条某天的日记（时间戳落在那天，排序按日子来）。</summary>
        public MemoryEntry AddDiary(DateTime day, string content, string summary) =>
            Add(MemoryTier.Common, "diary", content, summary, "日记", at: day.Date.AddHours(23).AddMinutes(59));   // 一次写完整条：备份里留的是上一个完整版本

        /// <summary>那天写过日记没有（自动补写看这个）。他删掉的也算写过：删是不想要这篇，不是要她重写一篇。</summary>
        public bool HasDiary(DateTime day)
        {
            lock (_lock) return Entries.Any(e => e.Type == "diary" && e.Timestamp.Date == day.Date);
        }

        public bool ForgetId(int id)
        {
            lock (_lock)
            {
                var e = Entries.FirstOrDefault(x => x.Id == id && !x.Deleted);
                if (e == null) return false;
                e.Deleted = true;
                try { Save(); }
                catch { e.Deleted = false; throw; }
                return true;
            }
        }

        /// <summary>
        /// 应用一份补丁（memory_patch.json 的内容）：[{"id":3,"delete":true}, {"id":5,"purge":true}, {"id":4,"tier":"core","content":"…","summary":"…","topic":"…","pinned":true}]。
        /// 改的走 Update（保留原时间戳），删的走 ForgetId（软删）；purge = 连文件里的原文一起抹掉（已软删的也行，清密码之类用）。返回（改了几条，删了几条）。JSON 坏了抛异常，不动任何条目。
        /// </summary>
        public (int updated, int deleted) ApplyPatch(string json)
        {
            var items = new List<(int id, bool del, bool purge, string tier, string topic, string summary, string content, bool? pinned)>();
            using (var doc = System.Text.Json.JsonDocument.Parse(json))
                foreach (var it in doc.RootElement.EnumerateArray())
                {
                    string Get(string k) => it.TryGetProperty(k, out var x) && x.ValueKind == System.Text.Json.JsonValueKind.String ? x.GetString() : null;
                    bool? Bool(string k) => it.TryGetProperty(k, out var x) && (x.ValueKind == System.Text.Json.JsonValueKind.True || x.ValueKind == System.Text.Json.JsonValueKind.False) ? x.GetBoolean() : (bool?)null;
                    int id = it.TryGetProperty("id", out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Number ? v.GetInt32() : 0;
                    if (id <= 0) continue;
                    items.Add((id, Bool("delete") == true, Bool("purge") == true, Get("tier"), Get("topic"), Get("summary"), Get("content"), Bool("pinned")));
                }
            int up = 0, del = 0;
            foreach (var i in items)
            {
                if (i.purge) { if (Purge(i.id)) del++; }
                else if (i.del) { if (ForgetId(i.id)) del++; }
                else if (Update(i.id, i.tier, i.topic, i.summary, i.content, i.pinned)) up++;
            }
            return (up, del);
        }

        /// <summary>
        /// 从文件里彻底去掉这一条（含已软删的），不留原文。编号留一个空壳（只有编号和「已删」）：新记忆的编号是最大编号加一，
        /// 删掉最大的那条再加新的，新的会拿到同一个编号，旧补丁（按编号删）重放时就会删错。空壳谁都看不见（不在 Live 里）。
        /// </summary>
        public bool Purge(int id)
        {
            lock (_lock)
            {
                var before = Entries.ToList();
                if (Entries.RemoveAll(x => x.Id == id && x.Type != "purged") == 0)
                {
                    if (Entries.Any(x => x.Id == id && x.Type == "purged")) Save();   // 重试清理上次没换掉的备份
                    return false;
                }
                if (!Entries.Any(x => x.Id == id))
                    Entries.Add(new MemoryEntry { Id = id, Type = "purged", Tier = MemoryTier.Archive, Content = "", Summary = "", Topic = "", Deleted = true, Timestamp = DateTime.Now });
                try { Save(); }
                catch { Entries.Clear(); Entries.AddRange(before); throw; }
                Save();   // 主文件已更新，接着清掉备份里的原文。这里失败也不能把旧内容写回主文件。
                return true;
            }
        }

        /// <summary>
        /// 软删除包含全部关键词的条目，返回命中的。命中超过 max 条就一条都不删、deleted = false：
        /// 关键词太泛（比如「他」）会把记忆删光。
        /// </summary>
        public List<MemoryEntry> Forget(string keywords, int max, out bool deleted)
        {
            deleted = false;
            var keys = SplitKeys(keywords);
            if (keys.Length == 0) return new List<MemoryEntry>();
            List<MemoryEntry> hit;
            lock (_lock)
            {
                hit = Live.Where(e => keys.All(k => Text(e).IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
                if (hit.Count == 0 || hit.Count > max) return hit;
                foreach (var e in hit) e.Deleted = true;
                try { Save(); }
                catch { foreach (var e in hit) e.Deleted = false; throw; }
                deleted = true;
                return hit;
            }
        }

        private static string Text(MemoryEntry e) => e.Content + " " + e.Summary + " " + e.Topic;

        /// <summary>关键词（可加主题）检索：命中词越多越靠前，主题完全匹配加分，同分按时间新的在前。取到的记一次使用。</summary>
        public List<MemoryEntry> Search(string query, int max, string topic = null, DateTime? now = null)
        {
            var keys = SplitKeys(query);
            if (keys.Length == 0 && string.IsNullOrWhiteSpace(topic)) return new List<MemoryEntry>();
            List<MemoryEntry> list;
            lock (_lock)
            {
                list = Live
                    .Select(e => (e, score: keys.Count(k => Text(e).IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)
                        + (!string.IsNullOrWhiteSpace(topic) && string.Equals(e.Topic, topic.Trim(), StringComparison.OrdinalIgnoreCase) ? 3 : 0)))
                    .Where(x => x.score > 0)
                    .OrderByDescending(x => x.score).ThenByDescending(x => x.e.Timestamp)
                    .Take(Math.Max(1, max))
                    .Select(x => x.e)
                    .ToList();
            }
            MarkUsed(list, now ?? DateTime.Now);
            return list;
        }

        public void MarkUsed(IEnumerable<MemoryEntry> list, DateTime now)
        {
            bool any = false;
            lock (_lock)
                foreach (var e in list)
                {
                    e.Hits++; e.LastUsed = now; any = true;
                    (e.RecentUses ??= new List<DateTime>()).Add(now);
                    if (e.RecentUses.Count > 3) e.RecentUses.RemoveRange(0, e.RecentUses.Count - 3);
                }
            if (any) try { Save(); } catch { }
        }

        /// <summary>档案目录：主题 → 条数（没主题的归「其他」）。</summary>
        public List<(string topic, int count)> ArchiveTopics()
        {
            lock (_lock)
                return Live.Where(e => e.Tier == MemoryTier.Archive)
                    .GroupBy(e => string.IsNullOrWhiteSpace(e.Topic) ? "其他" : e.Topic.Trim())
                    .Select(g => (g.Key, g.Count())).OrderByDescending(x => x.Item2).ThenBy(x => x.Key).ToList();
        }

        /// <summary>
        /// 自动升降层（只在重建 system 时调，对话中途不动，保缓存）：
        ///   日记：最新 DiaryKeep 篇在常用，更早的进档案；
        ///   档案 → 常用：两周内被取用 ≥3 次；
        ///   常用 → 档案：记下、挪进来、上次取用都超过 30 天（日记、钉住的除外）；
        ///   核心层永远不自动动。返回变动说明（写日志用）。
        /// </summary>
        public List<string> Rebalance(DateTime now, MemoryBudget budget)
        {
            var log = new List<string>();
            lock (_lock)
            {
                var diaries = Live.Where(e => e.Type == "diary").OrderByDescending(e => e.Timestamp).ToList();
                for (int i = 0; i < diaries.Count; i++)
                {
                    var want = i < budget.DiaryKeep ? MemoryTier.Common : MemoryTier.Archive;
                    if (diaries[i].Tier != want && diaries[i].Tier != MemoryTier.Core && !diaries[i].Pinned) { log.Add($"#{diaries[i].Id} 日记 → {MemoryTier.Name(want)}"); diaries[i].Tier = want; }
                }
                foreach (var e in Live.Where(e => !e.Pinned && e.Type != "diary"))
                {
                    if (e.Tier == MemoryTier.Archive && e.RecentUses != null && e.RecentUses.Count >= 3 && (now - e.RecentUses[e.RecentUses.Count - 3]).TotalDays <= 14)
                    { e.Tier = MemoryTier.Common; e.Hits = 0; e.RecentUses = null; e.TierSince = now; log.Add($"#{e.Id} 常被查到 → 常用"); }
                    else if (e.Tier == MemoryTier.Common && new[] { e.Timestamp, e.LastUsed, e.TierSince }.All(t => t == null || (now - t.Value).TotalDays > 30))
                    { e.Tier = MemoryTier.Archive; e.Hits = 0; e.RecentUses = null; e.TierSince = now; log.Add($"#{e.Id} 一个月没用到 → 档案"); }
                }
            }
            if (log.Count > 0) Save();
            return log;
        }

        /// <summary>
        /// 常驻 system 的记忆块（三层）。只在会话开始 / 历史裁剪时取一次，对话中途不重建。
        /// handwritten：core_memory.md 的手写内容（可空），放在核心层最前面。
        /// </summary>
        public string BuildBlock(MemoryBudget budget, string handwritten, Action<string> warn = null)
        {
            var sb = new StringBuilder();
            List<MemoryEntry> core, common;
            List<(string topic, int count)> topics;
            lock (_lock)
            {
                core = Live.Where(e => e.Tier == MemoryTier.Core).OrderBy(e => e.Timestamp).ToList();
                common = Live.Where(e => e.Tier == MemoryTier.Common)
                    .OrderByDescending(e => e.Pinned).ThenByDescending(e => e.Type == "diary").ThenByDescending(e => e.Timestamp).ToList();
            }
            topics = ArchiveTopics();

            var coreText = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(handwritten)) coreText.AppendLine(handwritten.Trim());
            foreach (var e in core) coreText.Append("- ").AppendLine(OneLine(e.Content));
            if (coreText.Length > 0)
            {
                if (coreText.Length > budget.CoreChars) warn?.Invoke($"核心记忆 {coreText.Length} 字，超过预算 {budget.CoreChars}（照样全带，建议精简或降层）");
                sb.AppendLine("【核心记忆】").Append(coreText.ToString().TrimEnd()).AppendLine();
            }

            if (common.Count > 0)
            {
                if (common.Count > budget.CommonItems) warn?.Invoke($"常用记忆 {common.Count} 条，只带最新 {budget.CommonItems} 条（其余仍可 recall）");
                if (sb.Length > 0) sb.AppendLine();
                sb.AppendLine("【常用记忆】（只是摘要；要细节用 recall 带编号，如 recall id=12）");
                foreach (var e in common.Take(budget.CommonItems))
                    sb.Append('#').Append(e.Id).Append(' ').Append(e.Type == "diary" ? "日记 " : "").AppendLine(Txt.Cut(OneLine(e.Summary), budget.SummaryChars));
            }

            if (topics.Count > 0)
            {
                if (sb.Length > 0) sb.AppendLine();
                sb.AppendLine("【档案目录】（用 recall 按主题或关键词查全文，别凭印象说）");
                sb.AppendLine(string.Join("、", topics.Select(t => $"{t.topic} {t.count} 条")));
            }
            return sb.ToString().TrimEnd();
        }

        private static string OneLine(string s) => Regex.Replace(s ?? "", @"\s*[\r\n]+\s*", " ").Trim();

        private static string[] SplitKeys(string s) =>
            (s ?? "").Split(new[] { ' ', '　', ',', '，', '、' }, StringSplitOptions.RemoveEmptyEntries);
    }
}
