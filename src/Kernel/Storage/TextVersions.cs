#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using LolisChat.Kernel.Time;

namespace LolisChat.Kernel.Storage
{
    /// <summary>一份旧版本。</summary>
    public sealed class TextVersion
    {
        public string Path { get; init; } = "";
        public DateTime When { get; init; }
        /// <summary>1.x 时代留下的（迁移时收进 backups\legacy-v1）。</summary>
        public bool Legacy { get; init; }
        /// <summary>1.x 旧备份文件名里的说明（「v4-20261202」）；新留的是空。</summary>
        public string Note { get; init; } = "";

        public string Read() => File.ReadAllText(Path).Replace("\r\n", "\n");
    }

    /// <summary>
    /// 大段文字（人设、提示词、手写核心记忆）的旧版本：每次保存前把文件里的留一份到 backups\texts（「名字-时间.扩展名」，
    /// 同一个文件最多 <see cref="KeepCount"/> 份）；1.x 时代散在根目录、迁移时收进 backups\legacy-v1 的（「文件名.bak-…」）也列进来。
    /// 设置页的「旧版本」从这里拿来对比、放回编辑框。版本按文件的 1.x 名字归类（persona.txt、proactive_prompt.txt……）。
    /// </summary>
    public sealed class TextVersions
    {
        public const int KeepCount = 20;

        private readonly string _texts, _legacy;
        private readonly IClock _clock;

        public TextVersions(string backupsDir, IClock clock)
        {
            _texts = Path.Combine(backupsDir, "texts");
            _legacy = Path.Combine(backupsDir, "legacy-v1");
            _clock = clock;
        }

        /// <summary>保存前留一份：path 是这个文件现在在哪，file 是它的名字。文件不在就不留。返回留下的那份。</summary>
        public string? Keep(string path, string file)
        {
            if (!File.Exists(path)) return null;
            Directory.CreateDirectory(_texts);
            // 同一秒里存了两次：后一份接序号（-2、-3……），不覆盖前一份
            string stem = $"{Path.GetFileNameWithoutExtension(file)}-{_clock.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}", ext = Path.GetExtension(file);
            string to = Path.Combine(_texts, stem + ext);
            for (int n = 2; ; n++)
            {
                try { File.Copy(path, to, overwrite: false); break; }
                catch (IOException) when (File.Exists(to) && n < 1000) { to = Path.Combine(_texts, $"{stem}-{n}{ext}"); }
            }
            foreach (var old in Own(file).Where(p => p != to).Skip(KeepCount - 1))   // 刚留的这份不算进去：时钟往回拨过时它排在最后
                try { File.Delete(old); } catch { /* 删不掉下次再删 */ }
            return to;
        }

        /// <summary>这个文件的旧版本，新的在前：先是 backups\texts 里的，再是 1.x 的。</summary>
        public IReadOnlyList<TextVersion> List(string file)
        {
            var res = new List<TextVersion>();
            string name = Path.GetFileNameWithoutExtension(file);
            foreach (var p in Own(file))
            {
                string stamp = Path.GetFileNameWithoutExtension(p).Substring(name.Length + 1, 15);   // yyyyMMdd-HHmmss，后面可能还有序号
                res.Add(new TextVersion
                {
                    Path = p,
                    When = DateTime.TryParseExact(stamp, "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : File.GetLastWriteTime(p),
                });
            }
            if (Directory.Exists(_legacy))
                foreach (var p in Directory.GetFiles(_legacy, file + ".*").OrderByDescending(File.GetLastWriteTime))
                    res.Add(new TextVersion { Path = p, When = File.GetLastWriteTime(p), Legacy = true, Note = Path.GetFileName(p).Substring(file.Length + 1).Replace("bak-", "") });
            return res;
        }

        /// <summary>backups\texts 里这个文件的版本，新的在前（同一秒的按序号）。</summary>
        private IEnumerable<string> Own(string file)
        {
            if (!Directory.Exists(_texts)) return Enumerable.Empty<string>();
            string name = Path.GetFileNameWithoutExtension(file), ext = Path.GetExtension(file);
            var rx = new Regex("^" + Regex.Escape(name) + @"-(\d{8}-\d{6})(?:-(\d+))?" + Regex.Escape(ext) + "$");
            return Directory.GetFiles(_texts, name + "-*" + ext)
                .Select(p => (p, m: rx.Match(Path.GetFileName(p)))).Where(x => x.m.Success)
                .OrderByDescending(x => x.m.Groups[1].Value, StringComparer.Ordinal)
                .ThenByDescending(x => x.m.Groups[2].Success ? int.Parse(x.m.Groups[2].Value, CultureInfo.InvariantCulture) : 1)
                .Select(x => x.p).ToList();
        }
    }
}
