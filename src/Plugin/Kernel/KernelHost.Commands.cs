#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Storage;

namespace LolisChat.Plugin
{
    /// <summary>内核自己的调试命令：看状态、看任务、看耗时。</summary>
    internal sealed partial class KernelHost
    {
        // ---------------- 调试台：聊天里 /调试 ----------------

        private bool TryDebugCommand(string text)
        {
            string t = (text ?? "").Trim();
            if (!t.StartsWith("/调试", StringComparison.Ordinal)) return false;
            string line = t.Substring(3).Trim();
            Task.Run(async () =>
            {
                string result = await Console.RunAsync(line.Length == 0 ? "帮助" : line).ConfigureAwait(false);
                File.AppendAllText(Path.Combine(Layout.Root, "debug.out"), $"[{Clock.Now:MM-dd HH:mm:ss}] /调试 {line}\n{result}\n\n", new UTF8Encoding(false));
                string brief = result.Length <= 120 ? result : result.Substring(0, 120) + "…（全文在 debug.out）";
                _host.Speech.Notice("（调试：" + brief + "）");
            });
            return true;
        }

        /// <summary>内核自己的几条命令：看状态。各功能模块在 Start 里登记自己的（开活、快进作画……）。</summary>
        private void RegisterCommands()
        {
            Console.Register("状态", "状态：这一拍的世界快照（他在不在、她在干嘛、几个数）", _ =>
            {
                var w = World.Current;
                return $"{w.Now:HH:mm:ss}｜他：{w.Presence}{(w.Fullscreen ? "，全屏" : "")}，空闲 {w.IdleSeconds:0} 秒，看得见={w.CanSee}｜她（{LolisChat.Core.Who.Name}）：{w.Activity}{(w.ActivityName == null ? "" : " " + w.ActivityName)}"
                    + $"，心气 {w.Morale:0}，开口欲 {w.Drive:0}，心情 {w.Feeling:P0}，饱腹 {w.Food:P0}，口渴 {w.Drink:P0}，{w.Mode ?? "-"}｜安静时段={w.QuietHours}，夜间={w.NightWindow}｜场景 {w.Scene ?? "-"}，歌 {w.Song ?? "-"}";
            });
            Console.Register("搭配", "搭配：LolisChat 适配过的别家 mod，这次认出了哪些、各多了什么（换 mod 要重启 VPet 才重新认）", _ =>
                Partners.Summary() + "\n" + string.Join("\n", Partners.Lines()));
            Console.Register("安静", "安静 [分钟数 | 今晚 | 恢复]：让她安静一会儿（默认 60 分钟；今晚 = 到明早），恢复 = 提前结束", args =>
            {
                string a = args.Length == 0 ? "60" : args[0];
                if (a is "恢复" or "结束" or "停") { Hush.Stop(); return "不安静了"; }
                if (a is "今晚" or "明早") { Hush.To(NextMorning()); return $"安静到 {Hush.Until:MM-dd HH:mm}"; }
                if (!int.TryParse(a, out int minutes) || minutes <= 0) return "要写分钟数、今晚或恢复";
                Hush.For(TimeSpan.FromMinutes(minutes));
                return $"安静到 {Hush.Until:HH:mm}";
            });
            Console.Register("任务", "任务：心跳上登记的任务和下次时间", _ =>
                string.Join("\n", Heartbeat.Jobs.Select(j => $"{j.Name}：下次 {j.NextRun:HH:mm:ss}，做过 {j.Runs} 次" + (j.Running ? "（在做）" : "") + (j.LastError == null ? "" : "，上次出错：" + j.LastError))));
            Console.Register("耗时", "耗时：心跳上每件事花了多少时间和内存，最费的在前；还有整个 VPet 的内存", _ => Spent());
            Console.Register("候选", "候选：她排着想说的话、各自在等什么", _ =>
            {
                var list = Voice.Pending(World.Current);
                return list.Count == 0 ? "没有排着的" : string.Join("\n", list.Select(u => $"{u.Source}（优先级 {u.Priority}）：{u.Waiting ?? "可以说"}"));
            });
            Console.Register("工具", "工具：聊天、工作台各挂着哪些工具", _ =>
                "聊天（" + _host.Agent.Tools.Count + "）：" + string.Join("、", _host.Agent.Tools.Select(t => t.Name))
                + (_host.ChatTools.Errands ? "" : "\n小助手关着，收起来的（" + _host.ChatTools.PutAway.Count + "）：" + string.Join("、", _host.ChatTools.PutAway))
                + "\n工作台（" + _host.WorkAgent.Tools.Count + "）：" + string.Join("、", _host.WorkAgent.Tools.Select(t => t.Name)));
            Console.Register("展台", "展台：等着举给他看的作品", _ =>
            {
                var list = Showcase.Waiting;
                return list.Count == 0 ? "展台是空的" : string.Join("\n", list.Select(e => $"{e.Title}（{e.Kind}，{e.CreatedAt:HH:mm} 放上去，等到 {e.ExpiresAt:MM-dd HH:mm}）{e.File}"));
            });
            Console.Register("预算", "预算：今天各类用了多少", _ =>
                string.Join("\n", Enum.GetValues(typeof(CostKind)).Cast<CostKind>().Select(k => $"{BudgetBook.Word(k)}：{Budget.Used(k)} / {(Budget.Cap(k) <= 0 ? "不限" : Budget.Cap(k).ToString())}")));
            Console.Register("事件", "事件 [条数]：事件簿最近几条", args =>
            {
                int n = args.Length > 0 && int.TryParse(args[0], out int k) ? k : 10;
                var list = Journal.Recent(n);
                return list.Count == 0 ? "事件簿还是空的" : string.Join("\n", list.Select(e => e.ToString()));
            });
            Console.Register("迁移计划", "迁移计划：看看数据目录搬到 2.0 布局时每个文件去哪（只看不动）", _ =>
                LegacyLayout.Report(LegacyLayout.Plan(Layout.Root)));
            Console.Register("说", "说 <一句话>：让她直接说一句（不调模型、不进历史）", args =>
            {
                string text = string.Join(" ", args);
                if (text.Length == 0) return "说什么？";
                var (mood, body) = MoodTag.Parse(text);
                _host.Say(body, mood);
                return "说了";
            });
        }

        /// <summary>LolisChat 在 VPet 里花了多少力气：心跳上每件事的时间和内存，最费的在前；下面是整个进程的。</summary>
        private string Spent()
        {
            var jobs = Heartbeat.Jobs.Where(j => j.Runs > 0).OrderByDescending(j => j.TotalMs).ToList();
            double up = (Environment.TickCount64 - _since) / 1000.0;
            using var me = System.Diagnostics.Process.GetCurrentProcess();
            var gc = GC.GetGCMemoryInfo();
            var sb = new StringBuilder();
            sb.AppendLine($"开着 {up / 60:0.#} 分钟，心跳一共 {jobs.Sum(j => j.TotalMs):0} 毫秒（单核 {jobs.Sum(j => j.TotalMs) / Math.Max(1, up) / 10:0.00}%），分出去 {jobs.Sum(j => j.Allocated) / 1048576.0:0.#} MB");
            sb.AppendLine($"整个 VPet：处理器 {me.TotalProcessorTime.TotalSeconds:0} 秒，工作集 {me.WorkingSet64 >> 20} MB，托管堆 {gc.HeapSizeBytes >> 20} MB（占着 {gc.TotalCommittedBytes >> 20} MB），回收 {GC.CollectionCount(0)} / {GC.CollectionCount(1)} / {GC.CollectionCount(2)} 次，共停 {GC.GetTotalPauseDuration().TotalMilliseconds:0} 毫秒");
            foreach (var j in jobs.Take(25)) sb.AppendLine($"{j.Name}：{j.Runs} 次，平均 {j.TotalMs / j.Runs:0.00} 毫秒，最慢 {j.WorstMs:0.#}，每次分出去 {j.Allocated / j.Runs / 1024.0:0.#} KB");
            return sb.ToString().TrimEnd();
        }
    }
}
