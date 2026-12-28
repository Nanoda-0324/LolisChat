using System;
using System.IO;
using LolisChat.Core;

namespace LolisChat.Features.Companion
{
    /// <summary>
    /// 开口日志（speak_log.txt）：开口欲涨落、心气变化、每次"开不开口"的判断和结果，单独记一份方便对照着看节奏。
    /// 同一行也写进总日志 log.txt。超过 1MB 就把旧的改名成 speak_log.old.txt 重新开始。
    /// </summary>
    public static class SpeakLog
    {
        private static readonly object _sync = new object();
        /// <summary>插件启动时设（数据目录下的 speak_log.txt）；没设就只写总日志。</summary>
        public static string Path { get; set; }
        public const long MaxBytes = 1024 * 1024;

        public static void Write(string line)
        {
            Log.Write(line);
            line = Log.Redact(line);   // 接口报错里可能带着密钥片段
            string p = Path;
            if (string.IsNullOrEmpty(p)) return;
            try
            {
                lock (_sync)
                {
                    Log.Roll(p, MaxBytes);
                    File.AppendAllText(p, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {line}\n");
                }
            }
            catch { }
        }
    }
}
