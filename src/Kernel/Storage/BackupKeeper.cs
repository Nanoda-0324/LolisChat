#nullable enable
using System;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LolisChat.Kernel.Time;

namespace LolisChat.Kernel.Storage
{
    /// <summary>
    /// 自动备份：迁移、大改之前把数据目录整份拷一份到 backups\yyyyMMdd-HHmmss-原因\，最多留 keep 份（旧的自动删）。
    /// 不拷 backups 自己，也不拷日志（日志大、丢了无所谓）。
    /// pin = true 的备份（比如迁移前那一份）名字带「-keep」，轮换时不删，要手动清。
    /// backups 下面别的东西（比如迁移收起来的 legacy-v1）不算备份，不参与轮换。
    /// </summary>
    public sealed class BackupKeeper
    {
        private readonly string _backupsDir;
        private readonly IClock _clock;
        private readonly ILog _log;
        private readonly int _keep;

        public BackupKeeper(string backupsDir, IClock clock, ILog? log = null, int keep = 10)
        {
            _backupsDir = backupsDir;
            _clock = clock;
            _log = log ?? NullLog.Instance;
            _keep = Math.Max(1, keep);
        }

        /// <summary>备份 sourceRoot（返回备份目录）。日志、工作区、她的作品不拷；skip 返回 true 的相对路径也不拷。</summary>
        public string Snapshot(string sourceRoot, string reason, Func<string, bool>? skip = null, bool pin = false)
        {
            string name = _clock.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Safe(reason) + (pin ? PinSuffix : "");
            string dest = Path.Combine(_backupsDir, name);
            for (int i = 2; Directory.Exists(dest); i++) dest = Path.Combine(_backupsDir, name + "-" + i);
            string backupsFull = Path.GetFullPath(_backupsDir).TrimEnd('\\', '/');
            int files = 0;
            long bytes = 0;
            foreach (var file in Directory.EnumerateFiles(sourceRoot, "*", SearchOption.AllDirectories))
            {
                string full = Path.GetFullPath(file);
                if (full.StartsWith(backupsFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                string rel = Path.GetRelativePath(sourceRoot, full);
                if (IsLog(rel) || IsWorkspace(rel) || (skip != null && skip(rel))) continue;
                string to = Path.Combine(dest, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(full, to, overwrite: false);
                files++;
                bytes += new FileInfo(full).Length;
            }
            Directory.CreateDirectory(dest);
            _log.Write("备份", $"备份了 {files} 个文件（{bytes / 1024} KB）到 {name}（原因：{reason}）");
            Rotate();
            return dest;
        }

        public const string PinSuffix = "-keep";
        private static readonly System.Text.RegularExpressions.Regex Stamp = new System.Text.RegularExpressions.Regex(@"^\d{8}-\d{6}-");

        // 同秒撞名会在 -keep 后再接序号，旧备份也沿用这个命名。
        private static readonly System.Text.RegularExpressions.Regex Pinned = new System.Text.RegularExpressions.Regex(PinSuffix + @"(?:-(?:[2-9]|[1-9][0-9]+))?\z");

        /// <summary>备份目录列表（新的在前；只算按时间命名的那些）。</summary>
        public IReadOnlyList<string> List() =>
            Directory.Exists(_backupsDir)
                ? Directory.GetDirectories(_backupsDir).Where(d => Stamp.IsMatch(Path.GetFileName(d))).OrderByDescending(d => Path.GetFileName(d), StringComparer.Ordinal).ToList()
                : new List<string>();

        /// <summary>
        /// 钉住的备份里，名字对得上 which、又超过 age 的（比如迁移前那份，留够退回期了）删掉。返回删了几份。
        /// </summary>
        public int Expire(TimeSpan age, Func<string, bool> which)
        {
            int n = 0;
            foreach (var dir in List().Where(d => Pinned.IsMatch(Path.GetFileName(d))))
            {
                string name = Path.GetFileName(dir);
                if (!which(name) || StampOf(name) is not DateTime at || _clock.Now - at < age) continue;
                try { Directory.Delete(dir, recursive: true); n++; _log.Write("备份", $"{name} 留满 {age.TotalDays:0} 天，清掉了"); }
                catch (Exception ex) { _log.Write("备份", $"清 {name} 失败：{ex.Message}"); }
            }
            return n;
        }

        /// <summary>备份目录名开头的时间（yyyyMMdd-HHmmss）。</summary>
        public static DateTime? StampOf(string name) =>
            name.Length >= 15 && DateTime.TryParseExact(name.Substring(0, 15), "yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var t) ? t : null;

        /// <summary>只留最新的 keep 份（钉住的不算、不删）。</summary>
        public void Rotate()
        {
            foreach (var old in List().Where(d => !Pinned.IsMatch(Path.GetFileName(d))).Skip(_keep))
            {
                try { Directory.Delete(old, recursive: true); _log.Write("备份", "删掉旧备份 " + Path.GetFileName(old)); }
                catch (Exception ex) { _log.Write("备份", $"删旧备份 {Path.GetFileName(old)} 失败：{ex.Message}"); }
            }
        }

        /// <summary>工作区里是他自己放的文件（书、参考图、截图），作品是她画好、写好的，mod 都不再改，用不着备份，也免得一份备份几百兆。</summary>
        private static bool IsWorkspace(string rel) =>
            rel.StartsWith("workspace" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || rel.StartsWith(DataLayout.Works + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

        private static bool IsLog(string rel)
        {
            string name = Path.GetFileName(rel).ToLowerInvariant();
            return rel.StartsWith("logs" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || name == "log.txt" || name == "speak_log.txt" || name.EndsWith(".log");
        }

        private static string Safe(string s)
        {
            var bad = Path.GetInvalidFileNameChars();
            var clean = new string((s ?? "").Where(c => !bad.Contains(c) && !char.IsWhiteSpace(c)).ToArray());
            return clean.Length == 0 ? "手动" : clean.Length > 20 ? clean.Substring(0, 20) : clean;
        }
    }
}
