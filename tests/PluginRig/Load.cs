using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

/// <summary>
/// LolisChat 自己要花多少力气：设置照默认，VPet 的动画换成很小的图（画动画的花费不算在内）。
/// 他在用电脑、他全屏打游戏、LolisChat 收工以后（只剩 VPet，拿来比）各看一段：整个进程占单核多少、心跳上哪几件事最费。
///   PluginRig load &lt;dll 文件夹&gt; &lt;工作文件夹&gt;        设 LOAD_SECONDS=每段几秒（默认 25）
/// </summary>
internal static partial class Program
{
    private static async Task Load(object mod)
    {
        int seconds = int.Parse(Env("LOAD_SECONDS", "25"));
        var beat = Get(Get(mod, "Kernel"), "Heartbeat");
        _idle = 1;
        await Task.Delay(TimeSpan.FromSeconds(20));   // 刚起来那一阵不算
        foreach (var (name, full) in new[] { ("他在用电脑", false), ("他全屏打游戏", true), ("LolisChat 收工了，只剩 VPet", true) })
        {
            _full = full;
            if (name.StartsWith("LolisChat")) await Ui(() => ((VPet_Simulator.Windows.Interface.MainPlugin)mod).EndGame());
            await Task.Delay(TimeSpan.FromSeconds(8));   // 让路要等它稳住
            using var me = Process.GetCurrentProcess();
            var before = Jobs(); var cpu = me.TotalProcessorTime; long bytes = GC.GetTotalAllocatedBytes(); int gcs = GC.CollectionCount(0); var clock = Stopwatch.StartNew();
            await Task.Delay(TimeSpan.FromSeconds(seconds));
            double took = clock.Elapsed.TotalSeconds; me.Refresh();
            var after = Jobs();
            Console.WriteLine($"== {name}（{took:0} 秒，优先级 {me.PriorityClass}）：整个进程单核 {(me.TotalProcessorTime - cpu).TotalSeconds / took * 100:0.00}%，每秒分出去 {(GC.GetTotalAllocatedBytes() - bytes) / took / 1024:0} KB，回收 {GC.CollectionCount(0) - gcs} 次");
            var rows = after.Select(j => (j.Key, runs: j.Value.runs - before.GetValueOrDefault(j.Key).runs, ms: j.Value.ms - before.GetValueOrDefault(j.Key).ms, bytes: j.Value.bytes - before.GetValueOrDefault(j.Key).bytes)).Where(r => r.runs > 0).OrderByDescending(r => r.ms).ToList();
            if (rows.Count == 0) continue;
            Console.WriteLine($"   心跳：{rows.Sum(r => r.runs)} 次，一共 {rows.Sum(r => r.ms):0.0} 毫秒，单核 {rows.Sum(r => r.ms) / took / 10:0.000}%，每秒分出去 {rows.Sum(r => r.bytes) / took / 1024:0} KB");
            foreach (var r in rows.Take(14)) Console.WriteLine($"   {r.Key}：{r.runs} 次，平均 {r.ms / r.runs:0.000} 毫秒，每次 {r.bytes / r.runs / 1024.0:0.0} KB");
        }

        Dictionary<string, (long runs, double ms, long bytes)> Jobs() => ((IEnumerable)Get(beat, "Jobs")).Cast<object>().GroupBy(j => (string)Get(j, "Name"))
            .ToDictionary(g => g.Key, g => (g.Sum(j => (long)Get(j, "Runs")), g.Sum(j => (double)Get(j, "TotalMs")), g.Sum(j => (long)Get(j, "Allocated"))));
    }
}
