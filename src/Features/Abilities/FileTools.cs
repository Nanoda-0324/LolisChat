using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;

namespace LolisChat.Features.Abilities
{
    internal static class PathUtil
    {
        public static string Resolve(Func<string> workDir, string p)
        {
            if (string.IsNullOrWhiteSpace(p)) return workDir();
            p = Environment.ExpandEnvironmentVariables(p.Trim().Trim('"'));
            return Path.IsPathRooted(p) ? Path.GetFullPath(p) : Path.GetFullPath(Path.Combine(workDir(), p));
        }

        /// <summary>检查 full 是否落在允许的根目录列表内；allowed 为 null 表示不限制（工作台模式）。</summary>
        public static string CheckAllowed(string full, Func<IEnumerable<string>> allowed)
        {
            if (allowed == null) return null;
            var roots = (allowed() ?? Array.Empty<string>())
                .Where(r => !string.IsNullOrWhiteSpace(r))
                .Select(NormalizeDir)
                .Where(r => r != null)
                .ToList();
            if (roots.Count == 0) return "聊天模式下没有允许读取的目录，已拒绝：" + full;
            string target = NormalizeDir(full);
            if (target == null) return "这个路径没法核实是否在允许的目录内，已拒绝：" + full;
            if (roots.Any(r => IsUnder(target, r))) return null;
            return Who.T("聊天模式下只能读工作目录和她自己的画、笔记、书架、截图这些目录，这个路径在范围外，没读：") + full
                + Who.T("\n要看别处的文件，用 open_workbench 转到工作台，或者让他在设置里改工作目录。");
        }

        private static bool IsUnder(string target, string root)
        {
            var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            string sep = Path.DirectorySeparatorChar.ToString();
            string prefix = root.EndsWith(sep, StringComparison.Ordinal) ? root : root + sep;
            return string.Equals(target, root, cmp) || target.StartsWith(prefix, cmp);
        }

        private static string NormalizeDir(string path)
        {
            try
            {
                string full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(path.Trim().Trim('"')));
                string resolved = ResolveLinks(full);
                if (resolved == null) return null;
                string trimmed = resolved.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                return trimmed.Length > 0 && !(trimmed.Length == 2 && trimmed[1] == ':') ? trimmed : Path.GetPathRoot(resolved) ?? resolved;
            }
            catch { return null; }
        }

        /// <summary>逐级向上解析父目录及自身的符号链接/联接点（防止目录联接逃逸）；异常或成环返回 null（按拒绝处理）。</summary>
        private static string ResolveLinks(string full)
        {
            var tail = new Stack<string>();
            string cur = full;
            int hops = 16;
            while (!string.IsNullOrEmpty(cur))
            {
                FileSystemInfo final = null;
                try
                {
                    FileAttributes attr = File.GetAttributes(cur);
                    FileSystemInfo info = (attr & FileAttributes.Directory) != 0 ? new DirectoryInfo(cur) : new FileInfo(cur);
                    final = info.ResolveLinkTarget(returnFinalTarget: true);
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
                catch { return null; }
                if (final != null)
                {
                    if (--hops < 0) return null;
                    cur = Path.GetFullPath(final.FullName);
                    continue;
                }
                string parent = Path.GetDirectoryName(cur);
                if (string.IsNullOrEmpty(parent) || parent == cur)
                {
                    string result = cur;
                    while (tail.Count > 0) result = Path.Combine(result, tail.Pop());
                    return result;
                }
                tail.Push(Path.GetFileName(cur));
                cur = parent;
            }
            return null;
        }
    }

    public sealed class ReadFileTool : ITool
    {
        public const long MaxBytes = 20L * 1024 * 1024;
        private readonly Func<string> _workDir;
        private readonly Func<IEnumerable<string>> _allowed;
        public ReadFileTool(Func<string> workDir, Func<IEnumerable<string>> allowed = null) { _workDir = workDir; _allowed = allowed; }

        public string Name => "read_file";
        public string Description => "读文本文件。可给 offset（从第几行起，1 开始）和 limit（读几行）只读一段。路径可相对工作目录。";
        public string ParametersSchema =>
@"{""type"":""object"",""properties"":{
""path"":{""type"":""string"",""description"":""文件路径""},
""offset"":{""type"":""integer"",""description"":""起始行，默认 1""},
""limit"":{""type"":""integer"",""description"":""最多读几行，默认 400""}},
""required"":[""path""]}";

        public async Task<string> ExecuteAsync(JsonElement args, CancellationToken ct)
        {
            string path = PathUtil.Resolve(_workDir, ToolRegistry.Str(args, "path"));
            string denied = PathUtil.CheckAllowed(path, _allowed);
            if (denied != null) return denied;
            if (!File.Exists(path)) return "找不到文件：" + path;
            int offset = Math.Max(1, ToolRegistry.Int(args, "offset", 1));
            int limit = Math.Clamp(ToolRegistry.Int(args, "limit", 400), 1, 5000);

            long size = new FileInfo(path).Length;
            if (size > MaxBytes) return $"文件太大（{size / 1048576.0:0.#} MB，上限 {MaxBytes / 1048576} MB），没读：{path}。调小 limit 也一样，只看一段要在工作台用命令";
            var file = TextFile.Decode(await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false));
            var lines = file.Text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            if (lines[^1].Length == 0) lines = lines[..^1];   // 末尾的换行不算一行
            var sb = new StringBuilder();
            sb.Append(path).Append("（共 ").Append(lines.Length).Append(" 行")
                .Append(file.Name == null ? "，编码认不出，可能有乱码" : file.Name.StartsWith("UTF-8") ? "" : "，" + file.Name + " 编码").AppendLine("）");
            int end = Math.Min(lines.Length, offset - 1 + limit);
            for (int i = offset - 1; i < end; i++)
                sb.Append(i + 1).Append('\t').AppendLine(lines[i]);
            if (end < lines.Length) sb.Append("…还有 ").Append(lines.Length - end).Append(" 行，用 offset=").Append(end + 1).Append(" 接着读");
            return sb.ToString();
        }
    }

    public sealed class ListDirectoryTool : ITool
    {
        private readonly Func<string> _workDir;
        private readonly Func<IEnumerable<string>> _allowed;
        public ListDirectoryTool(Func<string> workDir, Func<IEnumerable<string>> allowed = null) { _workDir = workDir; _allowed = allowed; }

        public string Name => "list_directory";
        public string Description => "列目录下的文件和子目录（不递归）。不给 path 就列工作目录。";
        public string ParametersSchema =>
@"{""type"":""object"",""properties"":{""path"":{""type"":""string"",""description"":""目录路径""}}}";

        public Task<string> ExecuteAsync(JsonElement args, CancellationToken ct)
        {
            string path = PathUtil.Resolve(_workDir, ToolRegistry.Str(args, "path"));
            string denied = PathUtil.CheckAllowed(path, _allowed);
            if (denied != null) return Task.FromResult(denied);
            if (!Directory.Exists(path)) return Task.FromResult("找不到目录：" + path);
            var di = new DirectoryInfo(path);
            var sb = new StringBuilder(path).AppendLine();
            const int cap = 300;
            int n = 0;
            foreach (var d in di.EnumerateDirectories().OrderBy(d => d.Name))
            {
                if (n++ >= cap) break;
                sb.Append("[目录] ").AppendLine(d.Name);
            }
            foreach (var f in di.EnumerateFiles().OrderBy(f => f.Name))
            {
                if (n++ >= cap) break;
                sb.Append(f.Name).Append("  ").Append(FormatSize(f.Length)).Append("  ").AppendLine(f.LastWriteTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
            }
            if (n > cap) sb.Append("…条目太多，只列了前 ").Append(cap).Append(" 个");
            return Task.FromResult(sb.ToString());
        }

        private static string FormatSize(long b) =>
            b < 1024 ? b + "B" : b < 1024 * 1024 ? (b / 1024.0).ToString("0.#") + "KB" : (b / 1048576.0).ToString("0.#") + "MB";
    }
}
