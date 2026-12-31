using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Kernel;

namespace LolisChat.Features.Abilities
{
    internal static class WriteGuard
    {
        /// <summary>系统目录不让写（误写代价太大）。返回 null 表示可以写，否则是拒绝的原因。</summary>
        public static string Check(string full)
        {
            string[] protectedRoots =
            {
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            };
            foreach (string r in protectedRoots.Where(r => !string.IsNullOrEmpty(r)))
                if (full.StartsWith(r.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                    return "系统目录不写：" + full;
            return null;
        }

        /// <summary>现有内容超过这么大就不逐行比了，只说会整个换掉。</summary>
        public const int MaxCompareBytes = 4 << 20;
        public const string Refused = "他没同意动这个文件，什么都没改。别换个办法绕过去，问他怎么办。";
        public static string Moved(string full) => "没写：给他看的时候文件是一个样，现在变了（别的程序刚动过）。重新读一遍再来：" + full;
    }

    /// <summary>write_file：整份写入（新建或覆盖）。UTF-8 无 BOM，先写临时文件再替换。</summary>
    public sealed class WriteFileTool : ITool
    {
        public const int MaxChars = 200_000;
        private readonly Func<string> _workDir;
        private readonly Func<WorkAct, CancellationToken, Task<bool>> _ask;
        /// <param name="ask">要写这个文件，行不行；不给就直接写。</param>
        public WriteFileTool(Func<string> workDir, Func<WorkAct, CancellationToken, Task<bool>> ask = null) { _workDir = workDir; _ask = ask; }

        public string Name => "write_file";
        public string Description => "写文本文件（新建或整份覆盖），目录不存在会建。只改一小段用 edit_file。路径可相对工作目录。";
        public string ParametersSchema =>
@"{""type"":""object"",""properties"":{""path"":{""type"":""string""},""content"":{""type"":""string""}},""required"":[""path"",""content""]}";

        public async Task<string> ExecuteAsync(JsonElement args, CancellationToken ct)
        {
            string raw = ToolRegistry.Str(args, "path");
            if (string.IsNullOrWhiteSpace(raw)) return "缺少 path。";
            string full = PathUtil.Resolve(_workDir, raw);
            string content = ToolRegistry.Str(args, "content");
            if (content == null) return "缺少 content。";
            if (content.Length > MaxChars) return $"内容太长（{content.Length} 字，上限 {MaxChars}）。";
            string deny = WriteGuard.Check(full);
            if (deny != null) return deny;
            if (Directory.Exists(full)) return "这是个目录：" + full;

            if (_ask != null)
            {
                var shown = FileShot.Take(full);
                if (!await _ask(new WorkAct { Kind = WorkActKind.Write, Target = full, IsNew = !shown.Exists, Lines = () => Compare(full, content) }, ct).ConfigureAwait(false)) return Who.T(WriteGuard.Refused);
                if (!shown.Same(FileShot.Take(full))) return WriteGuard.Moved(full);
            }
            bool existed = File.Exists(full);
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            TextFile.Save(full, new UTF8Encoding(false).GetBytes(content));
            int lines = content.Length == 0 ? 0 : content.Split('\n').Length;
            Log.Write($"write_file：{(existed ? "覆盖" : "新建")} {full}（{lines} 行）");
            return $"{(existed ? "已覆盖" : "已新建")}：{full}（{lines} 行，{content.Length} 字）";
        }

        /// <summary>和现有内容逐行比；原来的不是文本、或者太大，就说清楚会整个换掉。</summary>
        private static IReadOnlyList<DiffLine> Compare(string full, string content)
        {
            string old = "";
            if (File.Exists(full))
            {
                long size = new FileInfo(full).Length;
                var file = size > WriteGuard.MaxCompareBytes ? null : TextFile.Decode(File.ReadAllBytes(full));
                old = file?.Name == null ? $"（原来的内容{(file == null ? "太大" : "不是文本")}，无法逐行比较，共 {size:N0} 字节，会被全部替换）" : file.Text;
            }
            return TextDiff.Lines(old, content);
        }
    }

    /// <summary>edit_file：把 old_text 换成 new_text；old_text 必须在文件里恰好出现一次（replace_all 时可多次）。</summary>
    public sealed class EditFileTool : ITool
    {
        private readonly Func<string> _workDir;
        private readonly Func<WorkAct, CancellationToken, Task<bool>> _ask;
        /// <param name="ask">要改这个文件，行不行；不给就直接改。</param>
        public EditFileTool(Func<string> workDir, Func<WorkAct, CancellationToken, Task<bool>> ask = null) { _workDir = workDir; _ask = ask; }

        public string Name => "edit_file";
        public string Description => "改文件里的一段：old_text 原样（含缩进）换成 new_text。old_text 必须唯一，不唯一就多带几行上下文；replace_all=true 则全部替换。先 read_file 看准再改。";
        public string ParametersSchema =>
@"{""type"":""object"",""properties"":{""path"":{""type"":""string""},""old_text"":{""type"":""string""},""new_text"":{""type"":""string""},""replace_all"":{""type"":""boolean""}},""required"":[""path"",""old_text"",""new_text""]}";

        public async Task<string> ExecuteAsync(JsonElement args, CancellationToken ct)
        {
            string full = PathUtil.Resolve(_workDir, ToolRegistry.Str(args, "path"));
            string oldText = ToolRegistry.Str(args, "old_text"), newText = ToolRegistry.Str(args, "new_text");
            bool all = ToolRegistry.Flag(args, "replace_all");
            if (string.IsNullOrEmpty(oldText) || newText == null) return "缺少 old_text 或 new_text。";
            if (oldText == newText) return "old_text 和 new_text 一样，不用改。";
            string deny = WriteGuard.Check(full);
            if (deny != null) return deny;
            if (!File.Exists(full)) return "找不到文件：" + full;

            byte[] before = await File.ReadAllBytesAsync(full, ct).ConfigureAwait(false);
            var file = TextFile.Decode(before);
            if (file.Name == null) return "没改：这个文件认不出编码（不是文本，或者混着几种编码），硬改会弄坏别处的字。也别用 write_file 整份盖掉，先问他。";
            string text = file.Text;
            // 文件是 CRLF 而她给的是 LF：按文件的换行风格对齐
            if (text.Contains("\r\n") && !oldText.Contains("\r\n"))
            {
                oldText = oldText.Replace("\n", "\r\n");
                newText = newText.Replace("\r\n", "\n").Replace("\n", "\r\n");
            }
            int count = Count(text, oldText);
            if (count == 0) return "文件里找不到 old_text（缩进和空格要一字不差）。先 read_file 看清那一段，再原样填。";
            if (count > 1 && !all) return $"old_text 出现了 {count} 次，不唯一：多带几行上下文，或 replace_all=true。";

            string result = all ? text.Replace(oldText, newText, StringComparison.Ordinal) : ReplaceFirst(text, oldText, newText);
            byte[] bytes = file.Encode(result);
            if (bytes == null) return $"没改：这个文件是 {file.Name} 编码，新内容里有它存不下的字（比如 emoji）。换掉那些字，或者先问他要不要把文件转成 UTF-8。";
            if (_ask != null)
            {
                if (!await _ask(new WorkAct { Kind = WorkActKind.Edit, Target = full, Lines = () => TextDiff.Lines(text, result) }, ct).ConfigureAwait(false)) return Who.T(WriteGuard.Refused);
                if (!FileShot.Of(before).Same(FileShot.Take(full))) return WriteGuard.Moved(full);
            }
            TextFile.Save(full, bytes);
            Log.Write($"edit_file：{full}（{file.Name}，替换 {(all ? count : 1)} 处）");
            return $"已改：{full}（替换 {(all ? count : 1)} 处{(file.Name.StartsWith("UTF-8") ? "" : "，保持 " + file.Name + " 编码")}）";
        }

        public static int Count(string text, string part)
        {
            int n = 0, i = 0;
            while ((i = text.IndexOf(part, i, StringComparison.Ordinal)) >= 0) { n++; i += part.Length; }
            return n;
        }

        private static string ReplaceFirst(string text, string oldText, string newText)
        {
            int i = text.IndexOf(oldText, StringComparison.Ordinal);
            return text.Substring(0, i) + newText + text.Substring(i + oldText.Length);
        }
    }
}
