using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using LolisChat.Features.Life;
using LolisChat.Kernel;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.Time;

/// <summary>手艺台：开工、到点做过程、收工；中途停、开工说不做；存盘、重启接着做；调试快进。</summary>
internal static partial class Program
{
    private sealed class FakeCraft : ICraft
    {
        public FakeCraft(string name) { Name = name; }
        public string Name { get; }
        public bool Want = true, BeginOk = true;
        public Matter Matter { get; set; } = Matter.Paint;
        public List<double> StepAt = new List<double> { 10, 20 };
        public TaskCompletionSource<bool> Hold;   // 卡住某一步或收工
        public string HoldAt;                     // "step0" / "finish"
        private readonly List<string> _calls = new List<string>();

        private void Add(string s) { lock (_calls) _calls.Add(s); }
        public int Count { get { lock (_calls) return _calls.Count; } }
        public string Since(int n = 0) { lock (_calls) return string.Join(" ", _calls.Skip(n)); }

        public bool Wants(string work) => Want && work.Contains("画");
        public IReadOnlyList<double> Plan(CraftJob job) { Add("计划"); job.Set("theme", "窗外"); return StepAt; }
        public async Task<bool> BeginAsync(CraftJob job) { await Task.Yield(); Add("开工"); job.Set("idea", "雪夜"); return BeginOk; }

        public async Task StepAsync(CraftJob job, int step)
        {
            Add("第" + step + "步" + (job.Ended ? "(活已结束)" : ""));
            if (HoldAt == "step" + step && Hold != null) await Hold.Task;
            job.Set("s" + step, "图" + step);
        }

        public async Task FinishAsync(CraftJob job, bool finished, string reason)
        {
            if (HoldAt == "finish" && Hold != null) await Hold.Task;
            Add($"收工:{(finished ? "干完" : "停了")}:{reason}:{job.Get("idea")}:{job.Get("s0")}/{job.Get("s1")}");
        }
    }

    /// <summary>心跳每 30 秒一拍走到今天 h:m，每拍后等手艺台排着的事做完。</summary>
    private static async Task CraftUntil(Heartbeat beat, CraftBench bench, ManualClock clock, int h, int m)
    {
        var until = clock.Now.Date.AddHours(h).AddMinutes(m);
        while (clock.Now < until)
        {
            var next = clock.Now.AddSeconds(30);
            clock.Set(next > until ? until : next);
            beat.Tick();
            await bench.Settled();
        }
    }

    private static async Task CraftWaitFor(Func<bool> done)
    {
        for (int i = 0; i < 300 && !done(); i++) await Task.Delay(10);
    }

    private static async Task CraftTests()
    {
        Console.WriteLine("[生活·手艺台] 开工 → 到点做过程 → 收工；中途停、开工说不做；存盘、重启接着做；调试快进");
        string dir = KTemp("craft");
        string path = Path.Combine(dir, "crafts.json");
        var clock = new ManualClock(new DateTime(2026, 12, 15, 10, 0, 0));
        var log = new MemoryLog();
        var beat = new Heartbeat(clock, log);
        var bench = new CraftBench(beat, path, log);
        var paint = new FakeCraft("画画");
        bench.Add(paint);

        // 正常走完
        bench.WorkStarted("学画画", 30);
        await bench.Settled();
        Check(paint.Since() == "计划 开工" && bench.Current("画画")?.Get("theme") == "窗外", "开工：先定计划，再在后台开工");
        await CraftUntil(beat, bench, clock, 10, 9);
        Check(paint.Since() == "计划 开工", "没到点不做过程");
        await CraftUntil(beat, bench, clock, 10, 10);
        Check(paint.Since() == "计划 开工 第0步", "开工后第 10 分钟做第一步");
        await CraftUntil(beat, bench, clock, 10, 20);
        bench.WorkEnded(true, "TimeFinish");
        await bench.Settled();
        Check(paint.Since() == "计划 开工 第0步 第1步 收工:干完:TimeFinish:雪夜:图0/图1" && bench.Current("画画") == null, "两步都做了；收工时手艺记的东西都在");
        Check(File.ReadAllText(path).Trim() == "[]", "收完工，存盘里就空了");

        // 中途停
        int n = paint.Count;
        clock.Set(new DateTime(2026, 12, 15, 11, 0, 0));
        bench.WorkStarted("学画画", 30);
        await CraftUntil(beat, bench, clock, 11, 12);
        bench.WorkEnded(false, "MenualStop");
        await CraftUntil(beat, bench, clock, 11, 25);
        Check(paint.Since(n) == "计划 开工 第0步 收工:停了:MenualStop:雪夜:图0/", "中途停：没到点的那步不做，收工知道是停了、拿得到画好的那步");

        // 开工说不做、别的活不做
        n = paint.Count;
        paint.BeginOk = false;
        clock.Set(new DateTime(2026, 12, 15, 12, 0, 0));
        bench.WorkStarted("学画画", 30);
        await CraftUntil(beat, bench, clock, 12, 30);
        bench.WorkEnded(true, "TimeFinish");
        await bench.Settled();
        Check(paint.Since(n) == "计划 开工" && bench.Current("画画") == null, "开工说这次不做：过程、收工都跳过");
        paint.BeginOk = true;
        n = paint.Count;
        bench.WorkStarted("学书法", 20);
        bench.WorkEnded(true, "TimeFinish");
        await bench.Settled();
        Check(paint.Since(n) == "", "别的活：这门手艺不跟");

        // 收工时那步还在做：先等它
        n = paint.Count;
        paint.Hold = new TaskCompletionSource<bool>();
        paint.HoldAt = "step0";
        clock.Set(new DateTime(2026, 12, 15, 13, 0, 0));
        bench.WorkStarted("学画画", 30);
        await bench.Settled();
        clock.Set(new DateTime(2026, 12, 15, 13, 10, 0));
        beat.Tick();
        await CraftWaitFor(() => paint.Since(n).EndsWith("第0步"));
        bench.WorkEnded(true, "TimeFinish");
        await Task.Delay(50);
        Check(paint.Since(n) == "计划 开工 第0步", "收工时那步还在画：先不收");
        paint.Hold.SetResult(true);
        await bench.Settled();
        Check(paint.Since(n) == "计划 开工 第0步 收工:干完:TimeFinish:雪夜:图0/", "那步画完再收工，收工用得上它");
        paint.Hold = null;
        paint.HoldAt = null;

        // 新活顶掉没收工的
        bench.WorkStarted("学画画", 30);
        bench.WorkStarted("学画画", 30);
        Check(log.Contains("没等到收工就开了新活"), "没等到收工就开了新活：旧的放下");
        bench.WorkEnded(false, "MenualStop");
        await bench.Settled();

        // 重启接着做：不再开工、不重做做过的那步
        clock.Set(new DateTime(2026, 12, 15, 14, 0, 0));
        bench.WorkStarted("学画画", 30);
        await CraftUntil(beat, bench, clock, 14, 10);
        beat.Dispose();
        var beat2 = new Heartbeat(clock, log);
        var bench2 = new CraftBench(beat2, path, log);
        var paint2 = new FakeCraft("画画");
        bench2.Add(paint2);
        clock.Set(new DateTime(2026, 12, 15, 14, 15, 0));
        bench2.WorkStarted("学画画", 30, resumed: true);
        await bench2.Settled();
        Check(paint2.Since() == "" && bench2.Current("画画")?.Get("s0") == "图0" && log.Contains("接着做重启前的「学画画」"), "重启后接着做：不再开工、不重做第一步，记的东西都在");
        await CraftUntil(beat2, bench2, clock, 14, 20);
        bench2.WorkEnded(true, "TimeFinish");
        await bench2.Settled();
        Check(paint2.Since() == "第1步 收工:干完:TimeFinish:雪夜:图0/图1", "到点接着做第二步，收工照常");

        // 重启后 VPet 恢复的是别的活：那份放下
        clock.Set(new DateTime(2026, 12, 15, 15, 0, 0));
        bench2.WorkStarted("学画画", 30);
        await bench2.Settled();
        beat2.Dispose();
        var beat3 = new Heartbeat(clock, log);
        var bench3 = new CraftBench(beat3, path, log);
        var paint3 = new FakeCraft("画画");
        bench3.Add(paint3);
        bench3.WorkStarted("学书法", 20, resumed: true);
        await bench3.Settled();
        Check(paint3.Since() == "" && bench3.Current("画画") == null && log.Contains("没接上") && File.ReadAllText(path).Trim() == "[]", "活已经不在了：那份放下，不收工");

        // 收工收到一半断了：重启后接着收（记得是干完的）
        clock.Set(new DateTime(2026, 12, 15, 16, 0, 0));
        var paint3b = new FakeCraft("画画") { Hold = new TaskCompletionSource<bool>(), HoldAt = "finish" };
        beat3.Dispose();
        var beat4 = new Heartbeat(clock, log);
        var bench4 = new CraftBench(beat4, path, log);
        bench4.Add(paint3b);
        bench4.WorkStarted("学画画", 30);
        await bench4.Settled();
        bench4.WorkEnded(true, "TimeFinish");
        await Task.Delay(50);
        beat4.Dispose();
        var beat5 = new Heartbeat(clock, log);
        var bench5 = new CraftBench(beat5, path, log);
        var paint5 = new FakeCraft("画画");
        bench5.Add(paint5);
        bench5.NoWorkAtStartup();
        await bench5.Settled();
        Check(paint5.Since() == "收工:干完:TimeFinish:雪夜:/" && log.Contains("上次收工没收完"), "收工收到一半断了：重启后接着收，还记得是干完的");
        paint3b.Hold.SetResult(true);
        await bench4.Settled();

        // 调试快进
        n = paint5.Count;
        clock.Set(new DateTime(2026, 12, 15, 17, 0, 0));
        bench5.WorkStarted("学画画", 30);
        await bench5.Settled();
        string ff = bench5.FastForward("画画", startIfIdle: false);
        await bench5.Settled();
        Check(paint5.Since(n) == "计划 开工 第0步 第1步 收工:干完:调试快进:雪夜:图0/图1" && ff.Contains("马上做完"), "快进：剩下的过程马上做完，按干完了收工");
        bench5.WorkEnded(true, "TimeFinish");
        await CraftUntil(beat5, bench5, clock, 17, 40);
        Check(paint5.Since(n).Split(' ').Count(s => s.StartsWith("收工")) == 1, "快进收过工：那件活到点结束不再收第二次");
        Check(bench5.FastForward("画画", startIfIdle: false) == "她没在做画画", "没在做、也不让新开：说一声");
        var research = new FakeCraft("研究") { Want = false, StepAt = new List<double> { 5 } };
        bench5.Add(research);
        bench5.FastForward("研究", startIfIdle: true, idleWork: "研究（调试）");
        await bench5.Settled();
        Check(research.Since() == "计划 开工 第0步 收工:干完:调试快进:雪夜:图0/", "没在做：不看开关，马上走一遍");
        beat5.Dispose();
        Directory.Delete(dir, true);

        // 搬家前后逐字对比：研究、挑活、构思改走灵感服务的办事请求，拼出来的和原来一样
        var ctx = new MuseContext { Persona = "  人设全文\n" };
        var muse = new MuseService(new KModel(), new BudgetBook(null, clock, () => new BudgetSettings()), _ => ctx);
        var rq = muse.Build(MuseRequest.Errand(Research.TurnTag, Research.Task, "选个题", 200, withPersona: true), ctx);
        Check(rq[0].Content == "人设全文" + Research.Task && rq[1].Content == "选个题", "研究：人设（去首尾空白）+ 做功课的规矩，指令原样");
        var opts = new List<ActOption> { new ActOption { Kind = ActKind.Study, Name = "学书法", LevelLimit = 0, Minutes = 20 } };
        var pick = muse.Build(MuseRequest.Errand("selfcare", SelfCareLogic.SilentSystem(opts, 10), SelfCareLogic.ModelPrompt(clock.Now, 0.5), 200), ctx);
        Check(pick[0].Content == SelfCareLogic.SilentSystem(opts, 10) && pick[1].Content == SelfCareLogic.ModelPrompt(clock.Now, 0.5), "挑活：不带人设，规矩和指令原样");
        var idea = muse.Build(MuseRequest.Errand("paint", PaintLogic.IdeaSystem("窗外"), PaintLogic.IdeaUser(clock.Now, null, new List<string> { "雪夜" }), 400), ctx);
        Check(idea[0].Content == PaintLogic.IdeaSystem("窗外") && idea[1].Content == PaintLogic.IdeaUser(clock.Now, null, new List<string> { "雪夜" }), "构思：不带人设，规矩和指令原样");
    }
}
