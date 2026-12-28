#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LolisChat.Kernel.Storage;

namespace LolisChat.Features.Life
{
    /// <summary>
    /// 她做出来的东西放在哪几处：新的都存进 <see cref="Home"/>（数据目录的「作品」里，或者他在设置里填的文件夹），
    /// 以前存在桌面的那份还在的话一起读，回忆册、熟练度、小报、见识才不会少东西。
    /// 记录里存的是完整路径：他把文件挪进来以后路径对不上了，<see cref="Find"/> 按文件名（带着日期时分）再找一遍。
    /// </summary>
    public sealed class OutputFolders
    {
        public const string Paintings = "画", Notes = "笔记", Travel = "游记", Recaps = "回顾";

        private OutputFolders(string home, IReadOnlyList<string> old) => (Home, Old) = (home, old);

        /// <summary>新的存这里。</summary>
        public string Home { get; }
        /// <summary>以前存的地方，只读不写。</summary>
        public IReadOnlyList<string> Old { get; }
        /// <summary>要读的几处，新的在前。</summary>
        public IEnumerable<string> All => new[] { Home }.Concat(Old);

        /// <param name="configured">他在设置里填的；填了就只认那一个。</param>
        /// <param name="data">数据目录。</param>
        /// <param name="old">以前的默认文件夹；null = 没有（测试用的数据目录）。</param>
        public static OutputFolders Of(string? configured, string data, string name, string? old) => string.IsNullOrWhiteSpace(configured)
            ? new OutputFolders(Path.Combine(data, DataLayout.Works, name), old == null ? Array.Empty<string>() : new[] { old })
            : new OutputFolders(Environment.ExpandEnvironmentVariables(configured.Trim()), Array.Empty<string>());

        /// <summary>就这一处（样例、测试）。</summary>
        public static OutputFolders Just(string dir) => new OutputFolders(dir, Array.Empty<string>());

        /// <summary>里面的一个小文件夹（游记、回顾）。</summary>
        public OutputFolders Sub(string name) => new OutputFolders(Path.Combine(Home, name), Old.Select(d => Path.Combine(d, name)).ToArray());

        /// <summary>几处的文件合起来，同名的只算新的那份。</summary>
        public IEnumerable<string> Files(string pattern) => All.Where(Directory.Exists).SelectMany(d => Directory.EnumerateFiles(d, pattern))
            .GroupBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase).Select(g => g.First());

        /// <summary>记着的那个文件现在在哪：还在原处就是它；挪了就按文件名找（连同它外面那层小文件夹）；没有是 null。</summary>
        public string? Find(string? file)
        {
            if (string.IsNullOrWhiteSpace(file)) return null;
            if (File.Exists(file)) return file;
            string name = Path.GetFileName(file), box = Path.GetFileName(Path.GetDirectoryName(file) ?? "");
            return All.SelectMany(d => new[] { Path.Combine(d, name), Path.Combine(d, box, name) }).FirstOrDefault(File.Exists);
        }

        /// <summary>同一件东西：挪过地方也算。</summary>
        public static bool Same(string? a, string? b) => a != null && b != null && string.Equals(Path.GetFileName(a), Path.GetFileName(b), StringComparison.OrdinalIgnoreCase);

        // 旧目录里的联接可能通往完全无关的文件夹，统计、搬动和清理都不能走进去。
        private static readonly EnumerationOptions Tree = new()
        {
            RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false,
        };

        private static bool Linked(string dir) => (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0;
        private IEnumerable<string> Originals => Old.Where(d => Directory.Exists(d) && !Linked(d));

        private bool LinkedTarget(string file)
        {
            for (var dir = Path.GetDirectoryName(file); !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
            {
                if (Directory.Exists(dir) && Linked(dir)) return true;
                if (dir == Home) break;
            }
            return false;
        }

        /// <summary>以前的地方还剩几个文件。</summary>
        public int Left => Originals.Sum(d => Directory.EnumerateFiles(d, "*", Tree).Count());

        /// <summary>
        /// 把以前的地方剩下的搬进 <see cref="Home"/>，里面的小文件夹照样。同名的已经在了就不动那一个；搬不动的（正开着）留在原处。
        /// 搬空了的文件夹收掉，还有东西的留着。
        /// </summary>
        public (int moved, int stayed) BringOver()
        {
            int moved = 0, stayed = 0;
            foreach (string from in Originals)
            {
                foreach (string file in Directory.EnumerateFiles(from, "*", Tree).ToList())
                {
                    string to = Path.Combine(Home, Path.GetRelativePath(from, file));
                    try
                    {
                        if (File.Exists(to) || LinkedTarget(to)) { stayed++; continue; }
                        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                        File.Move(file, to);
                        moved++;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { stayed++; }
                }
                foreach (string dir in Directory.EnumerateDirectories(from, "*", Tree).OrderByDescending(d => d.Length).Append(from).ToList())
                    try { if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            return (moved, stayed);
        }
    }
}
