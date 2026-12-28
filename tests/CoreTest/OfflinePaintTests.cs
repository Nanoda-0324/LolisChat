#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using LolisChat.Features.Life;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Time;
using LolisChat.Plugin;

internal static partial class Program
{
    private static async Task OfflinePaintTests()
    {
        var now = new DateTime(2026, 1, 2, 10, 0, 0);
        var limit = TimeSpan.FromSeconds(10);
        using var temp = new PaintSandbox();
        foreach (string mode in new[] { "不产出", "仓库", "照常", "超时", "断线", "401", "429", "500", "存图失败" })
        {
            string dir = temp.Next();
            using var beat = new Heartbeat(new ManualClock(now));
            using var m = new PaintModule(dir, beat, new GateSpeaker());
            var bench = m.Crafts;
            bench.WorkStarted("学画画", 60);
            await bench.Settled();
            var job = bench.Current("画画")!;
            string sketch = Path.Combine(dir, "sketch.png");
            File.WriteAllBytes(sketch, new byte[] { 1 });
            job.Set("sketch", sketch);
            bench.WorkEnded(true, "到点");
            await m.Api.Sent.Task.WaitAsync(limit);
            Check(m.Api.Paths.Single().EndsWith("/edits", StringComparison.Ordinal)
                && File.ReadAllText(Path.Combine(dir, "crafts.json")).Contains("image-request:final"), "先登记后带图收工 " + mode);
            switch (mode)
            {
                case "不产出": m.Cfg = new PaintConfig(); break;
                case "仓库": m.Cfg = new PaintConfig { Source = PaintSource.Own }; break;
                case "超时": m.Api.Reply.SetCanceled(); break;
                case "断线": m.Api.Reply.SetException(new HttpRequestException("离线中断")); break;
                case "存图失败":
                    m.Api.Result = """{"data":[{"b64_json":"!"}]}""";
                    m.Api.Reply.SetResult(HttpStatusCode.OK);
                    break;
            }
            m.Api.Reply.TrySetResult(int.TryParse(mode, out int code) ? (HttpStatusCode)code : HttpStatusCode.NotFound);
            await bench.Settled().WaitAsync(limit);
            bool fallback = mode == "照常";
            int cost = fallback || mode == "存图失败" ? 1 : 0;
            int used = mode is "超时" or "断线" or "500" ? 1 : cost;
            Check(m.Api.Paths.Count == (fallback ? 2 : 1) && m.Charged == cost && m.Budget.Used(CostKind.Image) == used
                && m.Shown == (fallback ? 1 : 0) && m.Stocked == (mode == "仓库" ? 1 : 0)
                && (!fallback || (m.Api.Paths.Last().EndsWith("/generations", StringComparison.Ordinal) && File.Exists(job.Get("final")))),
                "带图返回后核对普通出图、预算、记账与展示 " + mode);
        }

        // 隐私防护不让往那边传图：不临摹、不分步，已经有草稿也不带过去，只按文字画；不能记成「接口不支持」
        {
            string dir = temp.Next();
            Directory.CreateDirectory(Path.Combine(dir, "refs"));
            File.WriteAllBytes(Path.Combine(dir, "refs", "a.png"), new byte[] { 1 });
            using var beat = new Heartbeat(new ManualClock(now));
            using var m = new PaintModule(dir, beat, new GateSpeaker()) { Blocked = true };
            m.Cfg = new PaintConfig { Endpoint = "https://paint.invalid", AskIdea = false, Source = "api", CopyEvery = 1, Stages = true };
            m.Api.Reply.SetResult(HttpStatusCode.OK);
            m.Crafts.WorkStarted("学画画", 60);
            await m.Crafts.Settled();
            var job = m.Crafts.Current("画画")!;
            Check(job.Get("copyRef") == null && m.Plan(job).Count == 0, "不让传图：这张不临摹、不分三步");
            string sketch = Path.Combine(dir, "sketch.png");
            File.WriteAllBytes(sketch, new byte[] { 1 });
            job.Set("sketch", sketch);
            await m.StepAsync(job, 1).WaitAsync(limit);
            Check(m.Api.Paths.Count == 0, "…半路才不让传：带草稿的那步不发");
            m.Crafts.WorkEnded(true, "到点");
            await m.Crafts.Settled().WaitAsync(limit);
            Check(m.Api.Paths.Single().EndsWith("/generations", StringComparison.Ordinal) && m.Shown == 1 && !File.ReadAllText(Path.Combine(dir, "paint_state.json")).Contains("\"EditsFailedAt\": \"2026"), "…收工只按文字画，不记成接口不支持带图");
        }

        // 默认一次画完：干到一半什么都不发，收工只画一张成品
        {
            using var beat = new Heartbeat(new ManualClock(now));
            using var m = new PaintModule(temp.Next(), beat, new GateSpeaker());
            m.Cfg = new PaintConfig { Endpoint = "https://paint.invalid", AskIdea = false, Source = "api" };
            m.Api.Reply.SetResult(HttpStatusCode.OK);
            m.Crafts.WorkStarted("学画画", 60);
            await m.Crafts.Settled();
            Check(m.Plan(m.Crafts.Current("画画")!).Count == 0 && m.Api.Paths.Count == 0, "默认不分三步");
            m.Crafts.WorkEnded(true, "到点");
            await m.Crafts.Settled().WaitAsync(limit);
            Check(m.Api.Paths.Count == 1 && m.Shown == 1, "…收工一次画完，只花一张的钱");
        }

        // 等笔时关掉开关；恢复时已有成品直接展示，只有发起记录则不能重发。
        foreach (string state in new[] { "排队", "已有成品", "结果不明" })
        {
            string dir = temp.Next();
            using var beat = new Heartbeat(new ManualClock(now));
            using var m = new PaintModule(dir, beat, new GateSpeaker());
            m.Api.Reply.SetResult(HttpStatusCode.OK);
            m.Crafts.WorkStarted("学画画", 60);
            await m.Crafts.Settled();
            var job = m.Crafts.Current("画画")!;
            if (state == "排队")
            {
                await m._brush.WaitAsync();
                var queued = m.FinishAsync(job, true, "到点");
                m.Cfg = new PaintConfig();
                m._brush.Release();
                await queued.WaitAsync(limit);
                Check(m.Api.Paths.Count == 0 && job.Get("image-request:final") == null, "等笔时关闭，未登记也未发出请求");
                continue;
            }
            job.Ended = job.Finished = true;
            job.Set("image-request:final", "1");
            if (state == "已有成品")
            {
                string output = Path.Combine(dir, "final.png");
                File.WriteAllBytes(output, new byte[] { 1 });
                job.Set("final", output);
            }
            m.Crafts.Checkpoint();
            using var reload = new PaintModule(dir, beat, new GateSpeaker());
            reload.Api.Reply.SetResult(HttpStatusCode.OK);
            reload.Crafts.NoWorkAtStartup();
            await reload.Crafts.Settled().WaitAsync(limit);
            Check(reload.Api.Paths.Count == 0 && (state == "已有成品" ? reload.Shown == 1 : reload.Notices.Any(s => s.Contains("未确认"))),
                "重启已结束的任务只收尾 " + state);
        }

        // 旧进程发出草稿请求后中断。复制当时的进度，不让原进程的收尾改动重启样本。
        string original = temp.Next();
        var clock = new ManualClock(now);
        using var firstBeat = new Heartbeat(clock);
        using var first = new PaintModule(original, firstBeat, new GateSpeaker());
        first.Crafts.WorkStarted("学画画", 60);
        await first.Crafts.Settled();
        clock.Set(now.AddMinutes(30));
        firstBeat.Tick();
        await first.Api.Sent.Task.WaitAsync(limit);
        string resumed = temp.Next();
        string path = Path.Combine(resumed, "crafts.json");
        File.Copy(Path.Combine(original, "crafts.json"), path);
        first.Api.Reply.SetResult(HttpStatusCode.OK);
        await first.Crafts.Settled().WaitAsync(limit);
        using var nextBeat = new Heartbeat(clock);
        PaintModule next;
        using (Hold(path, FileShare.None))
        {
            next = new PaintModule(resumed, nextBeat, new GateSpeaker());
            next.Api.Reply.SetResult(HttpStatusCode.OK);
            next.Crafts.WorkStarted("学画画", 60, resumed: true);
            await next.Crafts.Settled();
            Check(next.Crafts.All.Count == 0, "进度被占用时不创建替代任务");
        }
        using (next)
        {
            await CraftUntil(nextBeat, next.Crafts, clock, 11, 5);
            Check(next.Crafts.All.Count == 1 && next.Crafts.Current("画画")?.StartedAt == now
                && next.Api.Paths.Count == 0 && next.Notices.Any(s => s.Contains("未确认")), "解锁接回原任务，不再次提交草稿");
        }
    }

    private sealed class PaintSandbox : IDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lolis-paint-");
        internal string Next() => _root.CreateSubdirectory(Guid.NewGuid().ToString("N")).FullName;
        public void Dispose() => _root.Delete(true);
    }
}
