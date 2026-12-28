using System;
using System.Globalization;
using System.IO;

namespace LolisChat.Core
{
    /// <summary>
    /// 总日志 log.txt。写之前把像密钥的东西遮掉（<see cref="Redact"/>）；写不进去就算了，不连累正事。
    /// 超过 <see cref="MaxBytes"/> 就把旧的改名成 log.old.txt（只留一份）重新开始，和开口日志一个规矩。
    /// </summary>
    public static class Log
    {
        private static readonly object _lock = new object();
        public static string Path;
        public const long MaxBytes = 4 * 1024 * 1024;

        public static void Write(string line)
        {
            try
            {
                if (Path == null) return;
                string text = Redact(line);
                lock (_lock)
                {
                    Roll(Path, MaxBytes);
                    File.AppendAllText(Path, "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "] " + text + Environment.NewLine);
                }
            }
            catch { }
        }

        /// <summary>文件超过 maxBytes 就改名成「名字.old.后缀」（原来那份旧的覆盖掉），下一行写进新文件。</summary>
        public static void Roll(string path, long maxBytes)
        {
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists || fi.Length <= maxBytes) return;
                File.Move(path, System.IO.Path.ChangeExtension(path, null) + ".old" + System.IO.Path.GetExtension(path), overwrite: true);
            }
            catch { /* 挪不动就接着往原来的写 */ }
        }

        /// <summary>把一行里像密钥的东西换成「…」，只留开头的标记（sk-、Bearer、key=），看得出那里原来有个密钥。</summary>
        public static string Redact(string line) => PrivacyGuard.ScrubSecrets(line, logStyle: true);
    }
}
