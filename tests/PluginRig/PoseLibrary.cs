using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using VPet_Simulator.Core;

/// <summary>
/// 姿势台架的「真库」：真的动作包加 VPet 自带的全部动画，看动作库列得齐不齐、每一个点了是不是真的放得出来。
/// 头一回要把 VPet 的图全拼一遍（一两分钟），拼好的留在外面，下回直接用。
/// </summary>
internal static partial class Program
{
    private static bool LibraryPart => Part == "真库";

    /// <summary>VPet 自带的动画有哪几类：文件夹全要。</summary>
    private static IEnumerable<string> AllParts => Directory.GetDirectories(CoreArt).Select(Path.GetFileName);

    private static async Task WholeLibrary(object mod, Action<bool, string, string> ok)
    {
        object speech = Get(mod, "Speech");
        var all = (await Ui(() => ((IEnumerable)Get(speech, "Catalog")).Cast<object>().ToList()))
            .Select(e => (name: (string)Get(e, "Name"), graph: (string)Get(e, "Graph"), shelf: Get(e, "Shelf").ToString(), of: (string)GetOrNull(e, "Of"))).ToList();
        int Of(string shelf) => all.Count(e => e.shelf == shelf && e.of == null);
        int blue = all.Count(e => e.of != null);   // 「低落·某某」：平常也做、低落时换一套画的
        ok(Of("Ours") + Of("Low") == 55 && Of("Other") <= 3, $"动作库：动作包 {Of("Ours")} + {Of("Low")} 个，低落时另有一份的 {blue} 个，VPet 自带 {Of("Stock")} 个", "其他：" + string.Join("、", all.Where(e => e.shelf == "Other").Select(e => e.name)));
        var folders = Directory.GetDirectories(Path.Combine(Pack, "pet", "vup", "Common")).Concat(Directory.GetDirectories(Path.Combine(Pack, "pet", "vup", "IDEL"))).Select(d => Path.GetFileName(d).ToLowerInvariant()).Where(d => !d.EndsWith("hold")).ToList();
        var lost = folders.Where(f => !all.Any(e => e.graph.ToLowerInvariant() == f)).ToList();
        ok(lost.Count == 0, $"…动作包 {folders.Count} 个文件夹，一个不落", string.Join("、", lost));

        var bad = new List<string>();
        foreach (var (name, graph, _, _) in all)
        {
            await Ui(() => { _main.State = VPet_Simulator.Core.Main.WorkingState.Nomal; _main.DisplayToNomal(); });
            await Soon(() => _main.DisplayType.Type == GraphInfo.GraphType.Default, 2);
            string why = await Ui(() => (string)Call(speech, "Rehearse", name, false));
            if (why != null) bad.Add($"{name}（{why}）");
            else if (!await Soon(() => string.Equals(_main.DisplayType.Name, graph, StringComparison.OrdinalIgnoreCase), 2)) bad.Add($"{name}（没放 {graph}，在放 {_main.DisplayType.Name}）");
        }
        ok(bad.Count == 0, $"挨个点一遍：{all.Count} 个都放得出来", string.Join("、", bad));
    }
}
