#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Expression;
using VPet_Simulator.Core;
using Parts = System.Collections.Generic.Dictionary<VPet_Simulator.Core.GraphInfo.AnimatType, System.Collections.Generic.List<VPet_Simulator.Core.IGraph>>;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 把 <see cref="OfficialCuts"/> 里写的那几段插进形象里：图还在 VPet 自己的文件夹，这里只指明放哪几张，之后和别的动画一样按名字放。
    /// 只取她现在真在用的那份画：换了别的形象、VPet 改过画的，那一段就不插，动作照旧用后备的动画名。UI 线程。
    /// </summary>
    internal sealed partial class PetSpeech
    {
        /// <summary>插成了的那几段的动画名：动作库里单列一排。</summary>
        private HashSet<string> _cuts = new HashSet<string>();

        private void InstallCuts()
        {
            try
            {
                if (MW.Core.Graph is not { } graphs || MW.MODPath is not { } mods) return;
                var cuts = OfficialCuts.Always.Concat(graphs.GraphsList.ContainsKey(OfficialCuts.PackMark) ? OfficialCuts.WithPack : Array.Empty<Cut>()).ToList();
                // VPet 拼好的大图按「清晰度_文件夹路径_张数」起名：对得上的才是她现在用的画（它等图全载好了才装插件，名字这时都有了）
                var now = graphs.GraphsList.Values.SelectMany(p => p.Values).SelectMany(g => g).OfType<PNGAnimation>().Select(g => Path.GetFileName(g.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var pets = mods.Select(m => new DirectoryInfo(Path.Combine(m.FullName, "pet"))).Where(d => d.Exists).SelectMany(d => d.GetDirectories()).ToList();
                var folders = new Dictionary<string, FileInfo[]>();
                FileInfo[] Files(string folder)
                {
                    if (folders.TryGetValue(folder, out var known)) return known;
                    foreach (var dir in pets.Select(p => new DirectoryInfo(Path.Combine(p.FullName, folder))).Where(d => d.Exists))
                    {
                        var files = dir.GetFiles("*.png").OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToArray();
                        if (now.Contains($"{graphs.Resolution}_{Mark(dir.FullName)}_{files.Length}.png")) return folders[folder] = files;
                    }
                    return folders[folder] = Array.Empty<FileInfo>();
                }

                var list = new Dictionary<string, Parts>(graphs.GraphsList, StringComparer.OrdinalIgnoreCase);
                var made = new List<IGraph>();
                var missed = new List<string>();
                foreach (var cut in cuts.GroupBy(c => c.Graph))
                {
                    var art = cut.Select(c => (c, files: c.Parts.Select(p => p.Pick(Files(p.Folder))).ToList())).ToList();
                    if (art.Any(x => x.files.Any(f => f == null))) { missed.Add(cut.Key); continue; }   // 少一段都不要，免得接不上
                    var parts = OfficialCuts.Blends(cut.Key) && list.TryGetValue(cut.Key, out var was) ? was.ToDictionary(p => p.Key, p => p.Value.ToList()) : new Parts();
                    foreach (var (step, mood) in cut.Select(c => (Step(c), Mood(c))).Distinct())
                        if (parts.TryGetValue(step, out var old)) old.RemoveAll(g => g.GraphInfo.ModeType == mood);
                    foreach (var (c, files) in art)
                    {
                        var all = files.SelectMany(f => f!).ToArray();
                        // 整个文件夹照搬的，和 VPet 自己拼的是同一张大图，不另拼
                        string id = c.Parts is [{ Order.Length: 0 }] ? all[0].DirectoryName! : string.Join("|", all.Select(f => f.FullName));
                        var graph = new PNGAnimation(graphs, id, all, new GraphInfo(c.Graph, GraphInfo.GraphType.Common, Step(c), Mood(c)));
                        if (!parts.TryGetValue(Step(c), out var same)) parts[Step(c)] = same = new List<IGraph>();
                        same.Add(graph);
                        made.Add(graph);
                    }
                    list[cut.Key] = parts;
                }
                _cuts = cuts.Select(c => c.Graph).Except(missed).ToHashSet(StringComparer.OrdinalIgnoreCase);
                graphs.GraphsList = list;   // 换一份新的，不改原来那份：VPet 可能正在别的线程上翻
                lock (graphs.GraphsALL) graphs.GraphsALL.AddRange(made);   // 放完了由 VPet 一起收内存
                Log.Write($"官方画面：插了 {_cuts.Count} 个动作" + (missed.Count > 0 ? "；没找到原画的：" + string.Join("、", missed) : ""));
            }
            catch (Exception ex) { Log.Write("官方画面：没插成，照旧用原来的动画 " + ex.Message); }
        }

        private static GraphInfo.AnimatType Step(Cut c) => Enum.Parse<GraphInfo.AnimatType>(c.Step);
        private static IGameSave.ModeType Mood(Cut c) => Enum.Parse<IGameSave.ModeType>(c.Mood);
    }
}
