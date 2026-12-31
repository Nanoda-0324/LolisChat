#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Time;

namespace LolisChat.Kernel.Storage
{
    /// <summary>旧布局里一个文件（或文件夹）要怎么处理。</summary>
    public enum LegacyAction
    {
        /// <summary>原样搬到新位置。</summary>
        Move,
        /// <summary>是某个功能的旧配置：由那个功能登记的转换器写进 settings.json；还没登记转换器的先原样收进备份区，留到功能搬家时再转。</summary>
        Settings,
        /// <summary>聊天记录小标签（timeline.json）：转成事件簿。</summary>
        Journal,
        /// <summary>旧备份、用过的补丁：收进 backups\legacy-v1\。</summary>
        Archive,
        /// <summary>调试残留（.flag、预览图、临时文件）：删掉。</summary>
        Drop,
        /// <summary>不认识：留在原地，报告里列出来。</summary>
        Unknown,
    }

    /// <summary>迁移计划里的一项。路径都是相对数据目录的。</summary>
    public sealed class LegacyItem
    {
        public string Source { get; init; } = "";
        public LegacyAction Action { get; init; }
        /// <summary>搬到哪（Move / Archive）；Settings 是节名；Journal、Drop、Unknown 为空。</summary>
        public string? Target { get; init; }
        public bool IsDirectory { get; init; }
        public long Bytes { get; init; }

        public override string ToString() => $"{Source} → {Action}{(Target == null ? "" : " " + Target)}";
    }

    /// <summary>
    /// 1.x 的数据目录（所有文件平铺在根目录）搬到 2.0 布局（见 <see cref="DataLayout"/>）。
    ///
    /// 这是最要小心的一步——聊天历史、记忆、心愿簿、密钥丢了就找不回来——所以分三步，每步都能停：
    /// 1. <see cref="Plan"/>：只看不动，列出每个文件要怎么处理（<see cref="Report"/> 写成给人看的报告）。
    /// 2. <see cref="Apply"/>：先整份备份，再按计划搬；搬完写 layout.json（版本 2）。任何一步出错就停下，已经搬的照样在新位置，原文件还在备份里。
    /// 3. 核对（宿主做）：历史条数、记忆条数、心愿簿、密钥能不能解开……对不上就从备份恢复。
    ///
    /// 「哪个文件去哪」写死在下面的表里：认不出的文件一律不动、列进报告，绝不猜。
    /// </summary>
    public static class LegacyLayout
    {
        /// <summary>旧配置文件 → 新设置里的节名（转换器由各功能在搬家时登记）。</summary>
        public static readonly IReadOnlyDictionary<string, string> SettingsFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["proactive.json"] = "companion", ["night_sleep.json"] = "night", ["bubble.json"] = "expression", ["selfcare.json"] = "selfcare",
            ["senses.json"] = "senses", ["privacy.json"] = "privacy", ["vision.json"] = "vision", ["confirm.json"] = "confirm",
            ["paint.json"] = "paint", ["work_settle.json"] = "worksettle", ["quests.json"] = "quests", ["outputs.json"] = "research",
            ["slash.json"] = "slash", ["feedback.json"] = "feedback",
        };

        /// <summary>原样搬家的文件和文件夹：旧名 → 新的相对路径。</summary>
        public static readonly IReadOnlyDictionary<string, string> Moves = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // 人设和提示词
            ["persona.txt"] = @"persona\persona.txt",
            ["core_memory.md"] = @"persona\core_memory.md",
            ["proactive_prompt.txt"] = @"persona\prompts\proactive.txt",
            ["paint_prompt.txt"] = @"persona\prompts\paint.txt",
            ["holidays.txt"] = @"persona\holidays.txt",
            // 连接和密钥
            ["config.json"] = @"connections\config.json",
            ["models.json"] = @"connections\models.json",
            ["mcp.json"] = @"connections\mcp.json",
            ["paint.key"] = @"connections\keys\paint.key",
            ["tavily.key"] = @"connections\keys\tavily.key",
            ["cny_rate.txt"] = @"connections\cny_rate.txt",
            // 运行状态
            ["proactive_state.json"] = @"state\proactive_state.json",
            ["quest_state.json"] = @"state\quest_state.json",
            ["paint_state.json"] = @"state\paint_state.json",
            ["research_state.json"] = @"state\research_state.json",
            ["recent_openings.json"] = @"state\recent_openings.json",
            ["activity_events.json"] = @"state\activity_events.json",
            ["wishlist.json"] = @"state\wishlist.json",
            ["open_loops.json"] = @"state\open_loops.json",
            ["bookshelf.json"] = @"state\bookshelf.json",
            ["mcp_tools_cache.json"] = @"state\mcp_tools_cache.json",
            ["save_owner.txt"] = @"state\save_owner.txt",
            ["reply_mode.txt"] = @"state\reply_mode.txt",
            ["foreground.txt"] = @"state\foreground.txt",
            // 聊天
            ["history.json"] = @"chats\history.json",
            ["work_history.json"] = @"chats\work_history.json",
            ["chat_archive"] = @"chats\archive",
            // 记忆
            ["memory.json"] = @"memory\memory.json",
            ["memory_proposal.json"] = @"memory\memory_proposal.json",
            // 日志
            ["log.txt"] = @"logs\log.txt",
            ["speak_log.txt"] = @"logs\speak_log.txt",
            ["usage"] = @"logs\usage",
        };

        /// <summary>收进备份区的旧备份、用过的补丁（按名字认）。</summary>
        private static readonly Regex ArchivePattern = new Regex(
            @"(\.bak[\w-]*$)|(\.bak\d*$)|(\.before[-.])|(\.applied$)|(\.archived$)|(\.imported$)|(-\d{8}-\d{6}\.json$)|(^resources_keys\.txt$)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex DropPattern = new Regex(@"(\.flag$)|(\.tmp$)|(^settings_preview$)|(^restart\.request$)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>2.0 布局自己的东西（迁移时不当成旧文件）。</summary>
        private static readonly HashSet<string> Own = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "settings.json", "layout.json", "persona", "connections", "state", "journal", "chats", "memory", "logs", "backups", DataLayout.Works,
            "debug.cmd", "debug.out",
            "away.txt",   // 熄屏标记：外部脚本写、删，固定在数据目录根上
            "save_swap.txt", "save_swap_result.txt", "save_swap_ready.txt", "save_guard_state.txt",   // 换档通道：外部脚本 vpet_save_guard.ps1 用
        };

        public const string ArchiveDir = @"backups\legacy-v1";

        /// <summary>只看不动：列出根目录下每个文件和文件夹要怎么处理（按名字排序）。</summary>
        public static IReadOnlyList<LegacyItem> Plan(string root)
        {
            var items = new List<LegacyItem>();
            if (!Directory.Exists(root)) return items;
            foreach (var path in Directory.EnumerateFileSystemEntries(root).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                string name = Path.GetFileName(path);
                bool dir = Directory.Exists(path);
                if (Own.Contains(name)) continue;
                long bytes = dir ? DirBytes(path) : new FileInfo(path).Length;
                LegacyItem Item(LegacyAction a, string? target) => new LegacyItem { Source = name, Action = a, Target = target, IsDirectory = dir, Bytes = bytes };

                if (DropPattern.IsMatch(name)) items.Add(Item(LegacyAction.Drop, null));
                else if (!dir && ArchivePattern.IsMatch(name)) items.Add(Item(LegacyAction.Archive, Path.Combine(ArchiveDir, name)));
                else if (!dir && SettingsFiles.TryGetValue(name, out var section)) items.Add(Item(LegacyAction.Settings, section));
                else if (!dir && name.Equals("timeline.json", StringComparison.OrdinalIgnoreCase)) items.Add(Item(LegacyAction.Journal, null));
                else if (Moves.TryGetValue(name, out var to)) items.Add(Item(LegacyAction.Move, to));
                else items.Add(Item(LegacyAction.Unknown, null));
            }
            return items;
        }

        /// <summary>给人看的报告：每类几项、多大，不认识的逐个列出。</summary>
        public static string Report(IReadOnlyList<LegacyItem> plan)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"旧数据目录共 {plan.Count} 项，{plan.Sum(i => i.Bytes) / 1024} KB：");
            foreach (var g in plan.GroupBy(i => i.Action).OrderBy(g => g.Key))
                sb.AppendLine($"· {Word(g.Key)}：{g.Count()} 项（{g.Sum(i => i.Bytes) / 1024} KB）");
            foreach (var i in plan)
                sb.AppendLine($"  {i.Source}{(i.IsDirectory ? "\\" : "")} → {Word(i.Action)}{(i.Target == null ? "" : "：" + i.Target)}");
            return sb.ToString().TrimEnd();
        }

        public static string Word(LegacyAction a) => a switch
        {
            LegacyAction.Move => "迁移",
            LegacyAction.Settings => "转成设置",
            LegacyAction.Journal => "转成事件簿",
            LegacyAction.Archive => "收进备份区",
            LegacyAction.Drop => "删除（调试残留）",
            LegacyAction.Unknown => "不认识，留在原处",
            _ => a.ToString(),
        };

        /// <summary>
        /// 照计划搬。先整份备份（返回值里有备份位置）。settingsConverters：节名 → 转换器（读旧文件文本，写进新设置）；
        /// 某个节还没有转换器，就把旧文件原样收进备份区的 settings\ 里，等那个功能搬家时再转。
        /// 出错就停，异常往外抛（已经备份过，宿主可以恢复）。
        /// </summary>
        public static string Apply(string root, IReadOnlyList<LegacyItem> plan, DataLayout layout, BackupKeeper backups, IClock clock, ILog log,
            IReadOnlyDictionary<string, Action<string>>? settingsConverters = null)
        {
            string backup = backups.Snapshot(root, "迁移到2.0前", pin: true);   // 钉住：回退期内不会被轮换掉
            layout.EnsureDirectories();
            foreach (var item in plan)
            {
                string src = Path.Combine(root, item.Source);
                switch (item.Action)
                {
                    case LegacyAction.Move:
                        MoveEntry(src, Path.Combine(root, item.Target!), item.IsDirectory);
                        break;
                    case LegacyAction.Archive:
                        MoveEntry(src, Path.Combine(root, item.Target!), item.IsDirectory);
                        break;
                    case LegacyAction.Settings:
                        if (settingsConverters != null && settingsConverters.TryGetValue(item.Target!, out var convert))
                        {
                            convert(File.ReadAllText(src, Encoding.UTF8));
                            MoveEntry(src, Path.Combine(root, ArchiveDir, "settings", item.Source), false);
                        }
                        else MoveEntry(src, Path.Combine(root, ArchiveDir, "settings", item.Source), false);
                        break;
                    case LegacyAction.Journal:
                        int n = ImportTimeline(src, new JournalBook(layout.JournalDir, clock, log));
                        log.Write("迁移", $"timeline.json 转成事件簿 {n} 条");
                        MoveEntry(src, Path.Combine(root, ArchiveDir, item.Source), false);
                        break;
                    case LegacyAction.Drop:
                        if (item.IsDirectory) Directory.Delete(src, recursive: true); else File.Delete(src);
                        break;
                    case LegacyAction.Unknown:
                        log.Write("迁移", $"不认识「{item.Source}」，留在原地");
                        break;
                }
            }
            layout.MarkVersion(DataLayout.CurrentVersion, clock.Now, "从 1.x 平铺布局迁移");
            log.Write("迁移", $"迁移完成，备份在 {backup}");
            return backup;
        }

        /// <summary>
        /// 旧的聊天记录小标签（timeline.json：[{at, kind, text, image}]）→ 事件簿，种类写成「note.样式」（聊天记录据此显示，见 Features/Expression/ChatNotes）。
        /// 返回转了几条。
        /// </summary>
        public static int ImportTimeline(string path, JournalBook journal)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
            var list = new List<JournalEntry>();
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                if (!e.TryGetProperty("at", out var at) || !at.TryGetDateTime(out var when)) continue;
                string kind = e.TryGetProperty("kind", out var k) ? k.GetString() ?? "" : "";
                string text = e.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "";
                Dictionary<string, string>? data = null;
                if (e.TryGetProperty("image", out var img) && img.ValueKind == JsonValueKind.String) data = new Dictionary<string, string> { ["image"] = img.GetString()! };
                list.Add(new JournalEntry { At = when, Kind = "note." + (string.IsNullOrWhiteSpace(kind) ? "life" : kind), Text = text.Trim(), Data = data });
            }
            // 走批量导入：导两次不重；写失败直接抛出去，迁移那边就不会把原文件收进归档（下次再试）
            return journal.Import(list);
        }

        /// <summary>
        /// 搬家前给要搬的每一项记个指纹（文件：大小 + SHA-256；文件夹：文件数 + 总大小），搬完用 <see cref="Verify"/> 逐个对。
        /// 搬家只是改名，内容一个字节都不该变。
        /// </summary>
        public static Dictionary<string, string> Fingerprint(string root, IReadOnlyList<LegacyItem> plan)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var i in plan.Where(i => i.Action == LegacyAction.Move))
                map[i.Source] = Print(Path.Combine(root, i.Source), i.IsDirectory);
            return map;
        }

        /// <summary>搬完核对：每一项在新位置的指纹和搬之前一样、旧位置没有了。返回对不上的（空 = 全对）。</summary>
        public static List<string> Verify(string root, IReadOnlyList<LegacyItem> plan, IReadOnlyDictionary<string, string> before)
        {
            var bad = new List<string>();
            foreach (var i in plan.Where(i => i.Action == LegacyAction.Move))
            {
                string target = Path.Combine(root, i.Target!);
                bool there = i.IsDirectory ? Directory.Exists(target) : File.Exists(target);
                if (!there) { bad.Add($"{i.Source} 没有迁移到 {i.Target}"); continue; }
                if (before.TryGetValue(i.Source, out var print) && Print(target, i.IsDirectory) != print) bad.Add($"{i.Source} 迁移后内容不一致");
                if (i.IsDirectory ? Directory.Exists(Path.Combine(root, i.Source)) : File.Exists(Path.Combine(root, i.Source))) bad.Add($"{i.Source} 在旧位置仍然存在");
            }
            return bad;
        }

        /// <summary>
        /// 退回 1.x 布局：照 <see cref="Moves"/> 把新位置的东西搬回根目录（搬完以后新写的内容也一起带回去，不会丢），删掉 layout.json。
        /// 根目录已经有同名的（不该有）就不覆盖、记一笔。收进备份区的旧备份不搬回来。返回搬回了几项。
        /// </summary>
        public static int Rollback(string root, DataLayout layout, ILog log)
        {
            int n = 0;
            foreach (var kv in Moves)
            {
                string from = Path.Combine(root, kv.Value), to = Path.Combine(root, kv.Key);
                bool dir = Directory.Exists(from);
                if (!dir && !File.Exists(from)) continue;
                if (File.Exists(to) || Directory.Exists(to)) { log.Write("迁移", $"退回：根目录已经有「{kv.Key}」，{kv.Value} 留在原地"); continue; }
                MoveEntry(from, to, dir);
                n++;
            }
            if (File.Exists(layout.VersionFile)) File.Delete(layout.VersionFile);
            layout.ForgetVersion();
            log.Write("迁移", $"退回 1.x 布局：搬回 {n} 项");
            return n;
        }

        private static string Print(string path, bool dir)
        {
            if (dir)
            {
                if (!Directory.Exists(path)) return "无";
                var files = Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).ToList();
                return $"文件夹 {files.Count} 个文件 {files.Sum(f => new FileInfo(f).Length)} 字节";
            }
            if (!File.Exists(path)) return "无";
            using var s = File.OpenRead(path);
            using var sha = System.Security.Cryptography.SHA256.Create();
            return $"{s.Length}:{Convert.ToHexString(sha.ComputeHash(s))}";
        }

        private static void MoveEntry(string from, string to, bool dir)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            if (dir)
            {
                if (Directory.Exists(to)) { CopyInto(from, to); Directory.Delete(from, recursive: true); }
                else Directory.Move(from, to);
            }
            else File.Move(from, to, overwrite: false);
        }

        private static void CopyInto(string from, string to)
        {
            foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                string dest = Path.Combine(to, Path.GetRelativePath(from, f));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(f, dest, overwrite: false);
            }
        }

        private static long DirBytes(string dir)
        {
            try { return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length); }
            catch { return 0; }
        }
    }
}
