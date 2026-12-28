using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Bond;
using LolisChat.Features.Life;
using LolisChat.Kernel;
using LolisChat.Kernel.Showcase;
using LolisChat.Kernel.Time;

/// <summary>模块的小状态文件都走 StateFile：暂时读不到不当成空的存回去。</summary>
internal static partial class Program
{
    private sealed class Counter
    {
        public int N { get; set; }
        public List<string> Tags { get; set; } = new List<string>();
    }

    private static void StateFileTests()
    {
        Console.WriteLine("[状态文件] 没有、读好了、坏了、暂时读不到，各自怎么存");
        string dir = Path.Combine(Path.GetTempPath(), "lolis-statefile-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var log = new List<string>();
            var clock0 = new DateTime(2026, 12, 17, 10, 0, 0);
            string p = Path.Combine(dir, "counter.json");

            var a = new StateFile<Counter>(p, JsonOptions.Data, log.Add);
            Check(a.State == ReadState.Missing && a.Ready && a.Value.N == 0, "没有文件：从空的开始，可以存");
            a.Value.N = 3;
            Check(a.Save() && new StateFile<Counter>(p, JsonOptions.Data).Value.N == 3, "存上、读回");

            File.WriteAllText(p, "{\"N\":5,\"Tags\":null}");
            var fixedUp = new StateFile<Counter>(p, JsonOptions.Data, fix: c => c.Tags ??= new List<string>());
            Check(fixedUp.Value.N == 5 && fixedUp.Value.Tags != null, "读出来之后补齐（旧文件里是 null 的列表）");

            // 暂时读不到：先拿空的顶着、不存；解开后 Save 改成再读一次（这次的改动作废），之后照常存
            File.WriteAllText(p, "{\"N\":7}");
            StateFile<Counter> held;
            using (Hold(p, FileShare.None))
            {
                held = new StateFile<Counter>(p, JsonOptions.Data, log.Add);
                Check(held.State == ReadState.Unavailable && !held.Ready && held.Value.N == 0, "被占着：暂时读不到，Ready 为 false");
                held.Value.N = 1;
                Check(!held.Save() && !held.TryReload(), "还占着：不存，再读也读不到");
            }
            Check(File.ReadAllText(p).Contains("7"), "被占着的时候原文件没被盖掉");
            Check(!held.Save() && held.Ready && held.Value.N == 7, "解开后第一次 Save：改成再读，换成文件里的（空底子上的改动作废）");
            held.Value.N = 8;
            Check(held.Save() && new StateFile<Counter>(p, JsonOptions.Data).Value.N == 8, "之后照常存");
            Check(log.Count(l => l.Contains("counter.json") && l.Contains("暂时读不到")) == 1 && log.Any(l => l.Contains("这次读到了")), "日志：带文件名；一直读不到只记一次");

            // 坏了：坏的另存一份，从空的开始，可以存；开了备份的从上一版恢复
            File.WriteAllText(p, "{坏");
            var bad = new StateFile<Counter>(p, JsonOptions.Data);
            Check(bad.State == ReadState.Damaged && bad.Ready && Directory.GetFiles(dir, "counter.json.bad-*").Length == 1, "坏了：另存一份，从空的开始");
            string kp = Path.Combine(dir, "kept.json");
            var kept = new StateFile<Counter>(kp, JsonOptions.Data, keepBackup: true);
            kept.Value.N = 1; kept.Save();
            kept.Value.N = 2; kept.Save();
            File.WriteAllText(kp, "{坏");
            var back = new StateFile<Counter>(kp, JsonOptions.Data, keepBackup: true);
            Check(back.State == ReadState.FromBackup && back.Value.N == 1, "开了备份：主文件坏了用上一版");

            var mem = new StateFile<Counter>(null);
            mem.Value.N = 9;
            Check(mem.Save() && mem.Ready, "没给路径：只在内存里，Save 什么都不做");

            // 用它的模块：心愿单被占着时不会把原来的心愿盖成空的
            string wp = Path.Combine(dir, "wish.json");
            File.WriteAllText(wp, "{\"Name\":\"草莓蛋糕\",\"Type\":\"Snack\",\"Since\":\"2026-12-16T10:00:00\"}");
            Wishlist wl;
            var cakes = new[] { new Wishlist.Item { Name = "烤鸡", Type = "Meal", Price = 50 } };
            using (Hold(wp, FileShare.None))
            {
                wl = new Wishlist(wp);
                Check(!wl.Refresh(cakes, clock0, new Random(1)), "心愿单：原来的暂时读不到，先不换（不然拿空的当底子会换一件新的）");
            }
            Check(!wl.Refresh(cakes, clock0, new Random(1)) && wl.Now.Name == "草莓蛋糕" && File.ReadAllText(wp).Contains("草莓蛋糕"), "心愿单：读到以后接着惦记原来那件");

            // 展台：启动时队列被占着，之后加的作品和文件里等着的合在一起
            var clock = new ManualClock(new DateTime(2026, 12, 17, 10, 0, 0));
            string sp = Path.Combine(dir, "showcase.json");
            new ShowcaseQueue(sp, clock).Add(new Exhibit { Title = "雪夜" });
            ShowcaseQueue q;
            using (Hold(sp, FileShare.None))
            {
                q = new ShowcaseQueue(sp, clock);
                q.Add(new Exhibit { Title = "晚霞" });
            }
            Check(File.ReadAllText(sp).Contains("雪夜") && !File.ReadAllText(sp).Contains("晚霞"), "展台：被占着时不存（等着举的雪夜还在）");
            q.Add(new Exhibit { Title = "星空" });
            var titles = new ShowcaseQueue(sp, clock).Waiting.Select(e => e.Title).ToList();
            Check(titles.Contains("雪夜") && titles.Contains("晚霞") && titles.Contains("星空"), "展台：读到以后合进来，一件不少");

            // 手艺：启动时进度被占着，上次没做完的画不被盖掉，读到以后原样留着等下次启动再接
            string cp = Path.Combine(dir, "crafts.json");
            File.WriteAllText(cp, "[{\"craft\":\"画画\",\"work\":\"画画\",\"startedAt\":\"2026-12-17T09:00:00\",\"minutes\":30}]");
            var klog = new MemoryLog();
            CraftBench bench;
            using (Hold(cp, FileShare.None))
            {
                bench = new CraftBench(new Heartbeat(clock, klog), cp, klog);
                bench.Checkpoint();
            }
            Check(File.ReadAllText(cp).Contains("画画") && klog.Contains("先不存"), "手艺：被占着时不存，上次没画完的还在");
            bench.Checkpoint();
            Check(File.ReadAllText(cp).Contains("画画") && klog.Contains("这次读到了"), "手艺：读到以后，上次的活原样跟着存");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
