#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.Time;

namespace LolisChat.Kernel.Diagnostics
{
    /// <summary>
    /// 调试台：一行命令做一件调试的事（让她说一句、开一件活、作画快进、出一个委托……）。
    /// 各功能在启动时登记自己的命令；入口有三个，都走 <see cref="RunAsync"/>：
    /// · 聊天里打 <c>/调试 命令 参数</c>（不过模型、不进历史）；
    /// · 设置「实验室」页的命令框；
    /// · 数据目录里写一个 debug.cmd（一行一条），几秒内执行，结果追加到 debug.out——给脚本和外部工具用，
    ///   设置里打开了才认（<see cref="DebugSettings.FileChannel"/>，默认关：别的程序也能往这个文件里写）。
    ///
    /// 以前每个调试功能一个 .flag 文件，十个文件各有各的写法，没人记得住。
    /// </summary>
    public sealed class DebugConsole
    {
        private sealed class Command
        {
            public Command(string name, string usage, Func<string[], Task<string>> run) { Name = name; Usage = usage; Run = run; }
            public string Name { get; }
            public string Usage { get; }
            public Func<string[], Task<string>> Run { get; }
        }

        private readonly object _sync = new object();
        private readonly Dictionary<string, Command> _commands = new Dictionary<string, Command>(StringComparer.OrdinalIgnoreCase);
        private readonly ILog _log;

        public DebugConsole(ILog? log = null)
        {
            _log = log ?? NullLog.Instance;
            Register("帮助", "帮助：列出所有命令", _ => Help());
        }

        /// <summary>登记一条命令。usage 写成「命令 参数：做什么」。同名的后登记覆盖先登记的。</summary>
        public void Register(string name, string usage, Func<string[], string> run) =>
            RegisterAsync(name, usage, args => Task.FromResult(run(args)));

        public void RegisterAsync(string name, string usage, Func<string[], Task<string>> run)
        {
            lock (_sync) _commands[name] = new Command(name, usage, run);
        }

        public IReadOnlyList<(string name, string usage)> Commands
        {
            get { lock (_sync) return _commands.Values.OrderBy(c => c.Name, StringComparer.Ordinal).Select(c => (c.Name, c.Usage)).ToList(); }
        }

        /// <summary>执行一行。不抛异常：出错写进返回的文字。</summary>
        public async Task<string> RunAsync(string line)
        {
            var parts = Split(line);
            if (parts.Count == 0) return Help();
            Command? cmd;
            lock (_sync) _commands.TryGetValue(parts[0], out cmd);
            if (cmd == null) return $"没有「{parts[0]}」这条命令。\n{Help()}";
            try
            {
                string result = await cmd.Run(parts.Skip(1).ToArray()).ConfigureAwait(false);
                _log.Write("调试", $"{line.Trim()} → {Brief(result)}");
                return result;
            }
            catch (Exception ex)
            {
                _log.Write("调试", $"{line.Trim()} 出错：{ex.Message}");
                return $"「{cmd.Name}」出错：{ex.Message}";
            }
        }

        /// <summary>
        /// 挂到心跳上：每隔 interval 看一眼 debug.cmd，有就一行行执行，结果追加到 debug.out。
        /// enabled 返回 false 时文件不读也不删（设置里关着）；不给就一直认。
        /// </summary>
        public IDisposable AttachFile(Heartbeat heartbeat, string cmdPath, string outPath, TimeSpan? interval = null, Func<bool>? enabled = null) =>
            heartbeat.EveryAsync("调试命令文件", interval ?? TimeSpan.FromSeconds(2), async beat =>
            {
                if (enabled != null && !enabled()) return;
                if (!File.Exists(cmdPath)) return;
                string[] lines;
                try { lines = File.ReadAllLines(cmdPath, Encoding.UTF8); File.Delete(cmdPath); }
                catch { return; }   // 正在被写：下一次再读
                var sb = new StringBuilder();
                foreach (var l in lines.Select(x => x.Trim()).Where(x => x.Length > 0 && !x.StartsWith("#")))
                    sb.AppendLine($"[{beat.Now:MM-dd HH:mm:ss}] {l}").AppendLine(await RunAsync(l).ConfigureAwait(false)).AppendLine();
                try   // debug.out 超过 1MB：旧的改名 debug.old.out，重新开始
                {
                    var fi = new FileInfo(outPath);
                    if (fi.Exists && fi.Length > 1024 * 1024) File.Move(outPath, Path.ChangeExtension(outPath, null) + ".old" + Path.GetExtension(outPath), overwrite: true);
                }
                catch { }
                File.AppendAllText(outPath, sb.ToString(), new UTF8Encoding(false));
            });

        private string Help()
        {
            var sb = new StringBuilder("调试命令：");
            foreach (var (_, usage) in Commands) sb.Append('\n').Append("· ").Append(usage);
            return sb.ToString();
        }

        /// <summary>按空格切，双引号括起来的算一个（「说 "你好 呀"」）。</summary>
        public static List<string> Split(string line)
        {
            var res = new List<string>();
            var cur = new StringBuilder();
            bool quoted = false;
            foreach (char ch in (line ?? "").Trim())
            {
                if (ch == '"') { quoted = !quoted; continue; }
                if (char.IsWhiteSpace(ch) && !quoted) { if (cur.Length > 0) { res.Add(cur.ToString()); cur.Clear(); } continue; }
                cur.Append(ch);
            }
            if (cur.Length > 0) res.Add(cur.ToString());
            return res;
        }

        private static string Brief(string s)
        {
            string one = (s ?? "").Replace("\r", " ").Replace("\n", " ");
            return one.Length <= 60 ? one : one.Substring(0, 60) + "…";
        }
    }

    /// <summary>调试台的设置（实验室 · 调试命令）。</summary>
    [SettingsSection("debug", "实验室", "调试命令", Order = 2)]
    public sealed class DebugSettings
    {
        [Setting("认 debug.cmd", Level = SettingLevel.Tune, Keywords = "debug.cmd debug.out 脚本 文件通道 启用",
            Hint = "给脚本用，用不着就关着")]
        public bool FileChannel { get; set; }
    }
}
