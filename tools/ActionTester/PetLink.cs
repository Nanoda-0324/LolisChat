using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LolisChat.ActionTester
{
    /// <summary>让正开着的 VPet 里的她做动作：往数据目录写 debug.cmd，LolisChat 两秒内执行，回话在 debug.out 里。</summary>
    internal static class PetLink
    {
        private static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LolisChat");
        private static readonly string Cmd = Path.Combine(Dir, "debug.cmd"), Out = Path.Combine(Dir, "debug.out");
        private static readonly SemaphoreSlim OneAtATime = new SemaphoreSlim(1, 1);

        /// <summary>做一个动作，返回她那边的回话（「做了……」「没做：……」）。</summary>
        public static async Task<string> ActAsync(string tag, CancellationToken cancel)
        {
            var pets = Process.GetProcessesByName("VPet-Simulator.Windows");
            foreach (var p in pets) p.Dispose();
            if (pets.Length == 0) return "没做：VPet 没开，只能看预览";
            await OneAtATime.WaitAsync(cancel);
            try
            {
                long from = File.Exists(Out) ? new FileInfo(Out).Length : 0;
                string line = "动作 " + tag, temp = Cmd + ".tmp";
                await File.WriteAllTextAsync(temp, line + "\n", new UTF8Encoding(false), cancel);
                File.Move(temp, Cmd, overwrite: true);
                var clock = Stopwatch.StartNew();
                while (clock.Elapsed < TimeSpan.FromSeconds(8))
                {
                    await Task.Delay(60, cancel);
                    if (Reply(from, line) is string reply) return reply;
                }
                return "没做：LolisChat 没回话（没启用，或者设置里关了「认 debug.cmd」）";
            }
            finally
            {
                try { File.Delete(Cmd); } catch { }   // 没被取走的别留着，免得她下次启动突然做一个
                OneAtATime.Release();
            }
        }

        /// <summary>debug.out 里 from 之后有没有这条命令的回话（第一行是「[时间] 命令」，第二行起是回话）。</summary>
        private static string Reply(long from, string line)
        {
            try
            {
                using var file = new FileStream(Out, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                file.Position = file.Length < from ? 0 : from;   // 超过 1MB 时那边会换新文件
                string[] lines = new StreamReader(file, Encoding.UTF8).ReadToEnd().Split('\n');
                int at = Array.FindLastIndex(lines, l => l.TrimEnd().EndsWith("] " + line, StringComparison.Ordinal));
                return at >= 0 && at + 1 < lines.Length - 1 ? lines[at + 1].Trim() : null;
            }
            catch (IOException) { return null; }
        }
    }
}
