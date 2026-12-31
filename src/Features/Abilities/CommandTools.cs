using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Abilities
{
    /// <summary>
    /// 跑命令前问不问。平常的命令直接跑；危险的、看不懂的都问（怎么分见 <see cref="CommandCheck"/>）。
    /// 「需要确认的命令片段」是子串匹配、不分大小写：默认那几条只看真正会执行的部分（rg "rm -rf" 只是在搜字），他自己加的按原文找。
    /// exceptions 只抵消它自己那几个字（dotnet format 里的 format 不算，后面跟着的别的命令照查）。尾随空格是有意的（"format " 不误伤 platform）。
    /// </summary>
    [SettingsSection("confirm", "能力与安全", "危险命令确认", Summary = "危险命令会先询问你，60 秒内没有确认就不执行。有些写法识别不出来。", Order = 3)]
    public sealed class ConfirmConfig
    {
        [Setting("普通命令直接执行", Keywords = "黑名单 弹窗 询问 平常的命令直接跑", Hint = "删除文件等危险命令仍会先询问你")]
        public bool Enabled { get; set; } = true;
        public string Note { get; set; } = "默认放行；命令含 blockPatterns 任一条（子串、不分大小写）就弹窗问；exceptions 只抵消它自己那几个字。尾随空格是有意的，别删。enabled=false 时所有命令都问。";
        private static readonly string[] Defaults =
        {
            "format ", "diskpart", "mkfs", "bcdedit", "vssadmin", "cipher /w",
            "rmdir /s", "rd /s", "del /s", "del /f /s", "remove-item -recurse",
            "rm -rf", "rm -fr", "shutdown", "stop-computer", "restart-computer",
            "clear-disk", "initialize-disk", "git push --force", "git reset --hard",
        };
        [Setting("需要确认的命令片段", Hint = "一行一个，保留首尾空格，命令包含这些内容时会先询问你", Rows = 6, Level = SettingLevel.Tune, Format = SettingFormat.VerbatimLines, Keywords = "要问的命令片段")]
        public List<string> BlockPatterns { get; set; } = new List<string>(Defaults);
        [Setting("无需确认的命令片段", Hint = "一行一个", Rows = 3, Level = SettingLevel.Tune, Keywords = "不算危险的片段")]
        public List<string> Exceptions { get; set; } = new List<string> { "dotnet format", "npm run format", "prettier", "--format", "-format", "format /?", "echo /rd" };

        public static ConfirmConfig LoadOrCreate(string path) => ConfigFile.LoadOrCreate<ConfirmConfig>(path, Normalize);

        /// <summary>读进来以后的修正（越界的拉回来、空的补上）。从 settings.json 读也走这一步，所以要能反复调。</summary>
        public static void Normalize(ConfirmConfig c)
        {
            c.BlockPatterns ??= new List<string>();
            c.Exceptions ??= new List<string>();
        }

        /// <summary>看一条命令是平常的、危险的，还是看不懂。和 <see cref="Enabled"/>（每条都问）无关。</summary>
        public CommandLook Look(string command, CommandShell shell)
        {
            bool Mine(string p) => !Defaults.Contains(p, StringComparer.OrdinalIgnoreCase);
            return Find(BlockPatterns.Where(Mine), command) is string hit
                ? new CommandLook(CommandKind.Danger, hit)
                : CommandCheck.Look(command, shell, plain => Find(BlockPatterns.Where(p => !Mine(p)), plain));
        }

        private string Find(IEnumerable<string> patterns, string text)
        {
            string rest = (text ?? "").ToLowerInvariant();
            foreach (var e in Exceptions.Where(e => !string.IsNullOrWhiteSpace(e)).OrderByDescending(e => e.Length)) rest = rest.Replace(e.ToLowerInvariant(), "\u0001");
            return patterns.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p) && rest.Contains(p.ToLowerInvariant()));
        }

        /// <summary>要不要问、为什么：危险的是哪一种，或者他选了每条都问；不用问返回 null。</summary>
        public string Match(string command, CommandShell shell = CommandShell.Any) =>
            !Enabled ? AskEvery : Look(command, shell) is { Kind: CommandKind.Danger } look ? look.What : null;
        public const string AskEvery = "设置里选了每条都问";
    }

    /// <summary>
    /// run_command：在工作目录里跑一条命令（默认 cmd，可选 powershell），超时杀整棵进程树。
    /// 该不该问由 ask 决定（<see cref="WorkGate"/>）：弹窗由插件层做，没人点按超时拒绝，不会卡死对话。
    /// </summary>
    public sealed class RunCommandTool : ITool
    {
        public const int MaxOutput = 10000;
        private readonly Func<string> _workDir;
        private readonly Func<ConfirmConfig> _cfg;
        private readonly Func<WorkAct, CancellationToken, Task<bool>> _ask;
        private readonly int _timeoutSeconds;

        /// <param name="ask">要跑这条命令，行不行（不用问的直接返回 true）。</param>
        public RunCommandTool(Func<string> workDir, Func<ConfirmConfig> cfg, Func<WorkAct, CancellationToken, Task<bool>> ask, int timeoutSeconds = 120)
        { _workDir = workDir; _cfg = cfg; _ask = ask; _timeoutSeconds = timeoutSeconds; }

        public string Name => "run_command";
        public string Description => "在他电脑上真实执行一条命令（默认 cmd，shell=powershell 用 PowerShell），返回输出和退出码，超时 " + _timeoutSeconds + " 秒。编译、测试、git、跑脚本用它；读、写、改文本文件用文件工具。危险命令由系统弹窗问他，你照常调。";
        public string ParametersSchema =>
@"{""type"":""object"",""properties"":{
""command"":{""type"":""string""},
""description"":{""type"":""string"",""description"":""为什么要跑（弹窗时给他看）""},
""shell"":{""type"":""string"",""enum"":[""cmd"",""powershell""]},
""cwd"":{""type"":""string"",""description"":""在哪个目录跑，默认工作目录""}},""required"":[""command""]}";

        public async Task<string> ExecuteAsync(JsonElement args, CancellationToken ct)
        {
            string cmd = (ToolRegistry.Str(args, "command") ?? "").Trim();
            if (cmd.Length == 0) return "缺少 command。";
            string why = ToolRegistry.Str(args, "description");
            bool ps = string.Equals(ToolRegistry.Str(args, "shell"), "powershell", StringComparison.OrdinalIgnoreCase);
            string cwd = PathUtil.Resolve(_workDir, ToolRegistry.Str(args, "cwd"));
            if (!Directory.Exists(cwd)) return "目录不存在：" + cwd;

            var cfg = _cfg();
            var look = cfg.Look(cmd, ps ? CommandShell.PowerShell : CommandShell.Cmd);
            // 显示给他看的就是这条命令、这个目录，点了允许跑的也是它们
            if (!await _ask(new WorkAct { Kind = WorkActKind.Command, Target = cwd, Detail = cmd, Purpose = why, Look = look, MustAsk = cfg.Enabled ? null : ConfirmConfig.AskEvery }, ct).ConfigureAwait(false))
                return Who.T("他没同意执行这条命令" + (look.Kind == CommandKind.Plain ? "" : "（" + look + "）") + "。别换个写法绕过去，问他怎么办。");

            var (output, code, timedOut) = await RunAsync(cmd, ps, cwd, TimeSpan.FromSeconds(_timeoutSeconds), ct).ConfigureAwait(false);
            if (output.Length > MaxOutput) output = output.Substring(0, MaxOutput / 2) + $"\n…（中间省略 {output.Length - MaxOutput} 字）…\n" + output.Substring(output.Length - MaxOutput / 2);
            Log.Write($"run_command：{(timedOut ? "超时" : "退出码 " + code)}");
            var sb = new StringBuilder("$ ").AppendLine(cmd);
            if (output.Length > 0) sb.AppendLine(output);
            sb.Append(timedOut ? $"[超时 {_timeoutSeconds} 秒，已结束进程。别原样再跑：看看是不是在等输入、或者本来就不会退出]" : $"[退出码 {code}]");
            return sb.ToString();
        }

        public static async Task<(string output, int code, bool timedOut)> RunAsync(string cmd, bool powershell, string cwd, TimeSpan timeout, CancellationToken ct)
        {
            var psi = new ProcessStartInfo
            {
                FileName = powershell ? "powershell.exe" : "cmd.exe",
                WorkingDirectory = cwd,
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
            if (powershell)
            {
                psi.ArgumentList.Add("-NoProfile"); psi.ArgumentList.Add("-NonInteractive");
                psi.ArgumentList.Add("-ExecutionPolicy"); psi.ArgumentList.Add("Bypass");
                psi.ArgumentList.Add("-Command");
                psi.ArgumentList.Add("[Console]::OutputEncoding=[Text.Encoding]::UTF8; " + cmd);
            }
            else
            {
                // chcp 65001：让 cmd 内建命令也按 UTF-8 输出，中文不乱码
                psi.Arguments = "/d /s /c \"chcp 65001 >nul & " + cmd + "\"";
            }

            var sb = new StringBuilder();
            using var p = new Process { StartInfo = psi };
            p.OutputDataReceived += (_, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
            p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (sb) sb.Append("[stderr] ").AppendLine(e.Data); };
            p.Start();
            p.StandardInput.Close();   // 等输入的命令直接拿到 EOF，不会挂住
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            bool timedOut = false;
            try { await p.WaitForExitAsync(cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException)
            {
                try { p.Kill(entireProcessTree: true); } catch { }
                if (ct.IsCancellationRequested) throw;
                timedOut = true;
            }
            if (!timedOut) p.WaitForExit();   // 把重定向的输出读完
            string output; lock (sb) output = sb.ToString().TrimEnd();
            return (output, timedOut ? -1 : p.ExitCode, timedOut);
        }
    }
}
