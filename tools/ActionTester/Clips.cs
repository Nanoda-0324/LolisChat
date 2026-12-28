using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using LinePutScript;
using VPet_Simulator.Core;

namespace LolisChat.ActionTester
{
    /// <summary>一帧：哪张图、停多少毫秒。</summary>
    internal sealed record Frame(string File, int Ms);

    /// <summary>一个动画：VPet 认成什么名字、什么类型，来自哪个 mod，从头到尾有哪些帧。</summary>
    internal sealed record Clip(string Name, string Type, string Source, string Folder, IReadOnlyList<Frame> Frames)
    {
        public int TotalMs => Frames.Sum(f => f.Ms);
    }

    /// <summary>从 VPet 和动作包的文件夹里找动画。名字用 VPet 自己的 GraphInfo 算，和它加载时认的一样。</summary>
    internal static class Clips
    {
        public const string Official = "VPet 自带";

        /// <summary>装好的：VPet\mod 和创意工坊里带形象的 mod（启没启用这里看不出来，让她做一下就知道）。</summary>
        public static List<Clip> Installed(string vpetDir)
        {
            var mods = new List<string>();
            foreach (string dir in new[] { Path.Combine(vpetDir, "mod"), Path.Combine(vpetDir, "..", "..", "workshop", "content", "1920960") })
                if (Directory.Exists(dir)) mods.AddRange(Directory.GetDirectories(dir));
            return mods.SelectMany(m => Scan(m, Path.GetFileName(m) == "0000_core" ? Official : null)).ToList();
        }

        /// <summary>一个动作包：给 mod 文件夹（里面有 pet\vup），或者直接给放动画的文件夹。source 不给就用 info.lps 里的名字。</summary>
        public static List<Clip> Scan(string folder, string source = null)
        {
            string root = Path.Combine(folder, "pet", "vup");
            if (!Directory.Exists(root))
            {
                if (File.Exists(Path.Combine(folder, "info.lps"))) return new List<Clip>();   // 不带形象的 mod
                root = folder;
            }
            root = Path.GetFullPath(root);
            source ??= ModName(folder);
            var info = new Line("pnganimation", "", "", new Sub("startuppath", root));
            return new DirectoryInfo(root).EnumerateDirectories("*", SearchOption.AllDirectories)
                .Select(d => (dir: d, frames: Frames(d)))
                .Where(x => x.frames.Count > 0)
                .Select(x => (x.dir, x.frames, graph: new GraphInfo(x.dir, info)))
                .GroupBy(x => x.graph.Name)
                .Select(g => Join(g.Key, source, g.Select(x => (x.dir.FullName, x.frames, x.graph)).ToList()))
                .ToList();
        }

        /// <summary>同名的几个文件夹是不同样子（开心、平常……）和不同段（起手、循环、收尾）：挑一种样子，按段接起来，每段取第一套。</summary>
        private static Clip Join(string name, string source, List<(string dir, List<Frame> frames, GraphInfo graph)> parts)
        {
            var mode = new[] { IGameSave.ModeType.Nomal, IGameSave.ModeType.Happy, IGameSave.ModeType.PoorCondition, IGameSave.ModeType.Ill }
                .First(m => parts.Any(p => p.graph.ModeType == m));
            var mine = parts.Where(p => p.graph.ModeType == mode).OrderBy(p => p.dir, StringComparer.OrdinalIgnoreCase).ToList();
            var order = new[] { GraphInfo.AnimatType.A_Start, GraphInfo.AnimatType.B_Loop, GraphInfo.AnimatType.C_End };
            var chosen = mine.Any(p => p.graph.Animat == GraphInfo.AnimatType.Single)
                ? mine.Where(p => p.graph.Animat == GraphInfo.AnimatType.Single).Take(1).ToList()
                : order.SelectMany(a => mine.Where(p => p.graph.Animat == a).Take(1)).ToList();
            return new Clip(name, chosen[0].graph.Type.ToString(), source, chosen[0].dir, chosen.SelectMany(p => p.frames).ToList());
        }

        /// <summary>文件名最后一截是停多少毫秒：tea_000_240.png。</summary>
        private static List<Frame> Frames(DirectoryInfo dir) => dir.EnumerateFiles("*.png")
            .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .Select(f => new Frame(f.FullName, int.TryParse(Path.GetFileNameWithoutExtension(f.Name).Split('_').Last(), NumberStyles.None, CultureInfo.InvariantCulture, out int ms) && ms > 0 ? ms : 125))
            .ToList();

        private static string ModName(string folder)
        {
            string info = Path.Combine(folder, "info.lps");
            string name = File.Exists(info) ? new LpsDocument(File.ReadAllText(info)).FindLine("vupmod")?.Info : null;
            return string.IsNullOrWhiteSpace(name) ? Path.GetFileName(folder.TrimEnd('\\', '/')) : name;
        }
    }
}
