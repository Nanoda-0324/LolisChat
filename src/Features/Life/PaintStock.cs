#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace LolisChat.Features.Life
{
    /// <summary>她的画从哪来（<see cref="PaintConfig.Source"/>）。</summary>
    public static class PaintSource
    {
        /// <summary>不产出：学画画只是学，也不接他点名要的。</summary>
        public const string None = "none";
        /// <summary>预设仓库：从现成的图里一张一张拿，不花钱（<see cref="PaintStock"/>）。</summary>
        public const string Own = "own";
        /// <summary>模型画：用绘画接口真的画，按张花钱。</summary>
        public const string Model = "api";

        /// <summary>不认识的（早先还有「AI 画，没画成从图库拿」「只用图库里的」）都当不产出。</summary>
        public static string Of(string? value) => value is Own or Model ? value : None;
    }

    /// <summary>仓库里的一张。</summary>
    /// <param name="Key">记「用过了」用的：哪个仓库、文件名、多大。换了内容的同名图算新的。</param>
    public sealed record StockPicture(string Key, string File)
    {
        /// <summary>这张画叫什么：旁边同名 .txt 的第一行；没有就看文件名里有没有写（「03_窗边的猫」是「窗边的猫」）；都没有是 null。</summary>
        public string? Title()
        {
            string note = Path.ChangeExtension(File, ".txt");
            try { if (System.IO.File.Exists(note) && System.IO.File.ReadLines(note, Encoding.UTF8).FirstOrDefault(l => l.Trim().Length > 0) is { } line) return line.Trim(); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            string name = Regex.Replace(Path.GetFileNameWithoutExtension(File), @"^[\d\s_\-.、（）()]+|[\d\s_\-.、（）()]+$", "");
            return Regex.IsMatch(name, @"\p{IsCJKUnifiedIdeographs}") ? name : null;
        }
    }

    /// <summary>
    /// 画的仓库：一个文件夹就是一个仓库，里面是现成的图。模组自带的在 lolischat\paintings（别人的内容包也能放），自己的在设置里定。
    /// 按文件名的先后一张一张拿，用过的不再拿；都用过了就是用尽，等放进新的，或者他点「从头再用一遍」。纯逻辑 + 读文件夹。
    /// </summary>
    public static class PaintStock
    {
        /// <summary>内容包里放画的文件夹。</summary>
        public const string PackFolder = "paintings";
        /// <summary>每个仓库里单放涂鸦的子文件夹：随手画画只从这里拿，学画画不拿这里的。</summary>
        public const string DoodleFolder = Hobbies.Doodle;
        /// <summary>用哪个仓库（<see cref="PaintConfig.Stock"/>）。</summary>
        public const string Both = "all", Mod = "mod", Mine = "mine";

        /// <summary>摆在一起的几个仓库里都有哪些：先模组自带的，再他自己放的。</summary>
        /// <param name="packs">每个内容包放画的文件夹：包的 id、文件夹。</param>
        /// <param name="doodles">只要涂鸦（<see cref="DoodleFolder"/>）；平时只要外面那层的画。</param>
        public static List<StockPicture> All(string which, IEnumerable<(string id, string dir)> packs, string mine, bool doodles = false)
        {
            var shelves = new List<(string id, string dir)>();
            if (which != Mine) shelves.AddRange(packs);
            if (which != Mod) shelves.Add((Mine, mine));
            if (doodles) shelves = shelves.Select(s => ($"{s.id}/{DoodleFolder}", Path.Combine(s.dir, DoodleFolder))).ToList();
            return shelves.SelectMany(s => PaintLogic.ImageFiles(s.dir).Select(f => new StockPicture($"{s.id}/{Path.GetFileName(f)}|{Size(f)}", f))).ToList();
        }

        /// <summary>下一张没用过的；都用过了、一张都没有是 null。</summary>
        public static StockPicture? Next(IEnumerable<StockPicture> all, IReadOnlyCollection<string> used) => all.FirstOrDefault(p => !used.Contains(p.Key));

        /// <summary>给他看的一句：还剩几张。</summary>
        public static string Status(IReadOnlyCollection<StockPicture> all, IReadOnlyCollection<string> used, string what = "仓库")
        {
            int left = all.Count(p => !used.Contains(p.Key));
            return all.Count == 0 ? what + "是空的" : left == 0 ? $"{what}用尽，{all.Count} 张都用过了" : $"{what}里 {all.Count} 张，还剩 {left} 张没用过";
        }

        private static long Size(string file)
        {
            try { return new FileInfo(file).Length; }
            catch (IOException) { return 0; }
        }
    }
}
