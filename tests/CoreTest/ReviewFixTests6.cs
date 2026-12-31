using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Companion;
using LolisChat.Features.Dialogue;
using LolisChat.Kernel;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.World;

/// <summary>12-23 复审（Astra，大项一、二）挑出来的：多半是「两件事赶在一起」。</summary>
internal static partial class Program
{
    private static async Task ReviewFix6Tests()
    {
        string dir = Path.Combine(Path.GetTempPath(), "lolis-fix6-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            PairTests();
            await WorkStopTests();
            FixFiles(dir);
            FixAsk();
            await FixNudges();
            await FixLines();
            await FixFloor();
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    private static void PairTests()
    {
        Console.WriteLine("[复审6·密钥] 地址和密钥一起看，没试过的一对不悄悄存");
        var preset = ModelPresets.All.First(p => p.Name == "阿里云百炼");
        const string a = "https://a.test/v1", b = "https://b.test/v1";
        string saved = ModelPresets.PairOf(a, "k1");
        bool Quiet(string address, string key, bool typed = false, ModelPresets.Preset p = null, string tried = null) => ModelPresets.MayKeepQuietly(address, key, typed, p, saved, tried);
        Check(Quiet(a, "k1") && Quiet(a + "/", " k1 "), "地址、密钥都没动：别的改动照样悄悄存");
        Check(!Quiet(b, "k1") && !Quiet(a, "k2", typed: true), "只换地址、只换密钥：先问");
        Check(Quiet(b, "k1", tried: ModelPresets.PairOf(b, "k1")) && !Quiet(b, "k2", true, tried: ModelPresets.PairOf(b, "k1")), "亲手用这一对试过：可以；试过以后又换了密钥：还得问");
        Check(Quiet(preset.BaseUrl, "k2", true, preset) && !Quiet(b, "k2", true, preset), "刚选的预设配刚填的密钥：可以；预设的地址又改了：先问");
    }

    private static async Task WorkStopTests()
    {
        Console.WriteLine("[复审6·工作台] 她带来的草稿删了又撤销；叫停时没动手的和说不准的分开说；没发出去的不算次数");
        var c = new WorkConsent();
        c.Bring("把日志整理一下"); c.Typed("把日志整理一下，快点"); c.Typed("");
        Check(!c.FromChat, "全删掉：是他自己的活了");
        c.Typed("把日志", undo: true); Check(c.FromChat, "撤销回来（哪怕只回来一截）：还是她带来的那件");
        c.Typed(""); c.Typed("我自己写的一件"); Check(!c.FromChat, "删掉以后自己另写：照平常");
        c.Typed(""); c.Typed("把日志整理一下"); Check(c.FromChat, "剪切以后原话贴回来：还是那件");
        c.Normal(); c.Typed(""); c.Typed("把日志整理一下", undo: true); Check(!c.FromChat, "点过「以后照平常」：撤销也不再算");

        // 一个会等的外来工具：起服务要等、排队写也要等
        var starting = new TaskCompletionSource<McpClient>();
        var info = new McpToolInfo { Name = "t", Description = "", InputSchema = "{}" };
        async Task<(string text, TurnEnd end)> StopWhile(ITool tool, Action<CancellationTokenSource> arrange)
        {
            var api = new FakeApi();
            api.Script.Enqueue(FakeApi.Call("c1", tool.Name, "{}"));
            var hist = new HistoryStore(null);
            var cfg = new LolisConfig { ApiKey = "k" };
            var loop = new AgentLoop(new DeepSeekClient(() => cfg, api), new ToolRegistry().Add(tool), hist, new PromptAssembler(() => "sys"), null, () => cfg) { KeepPartialOnCancel = true };
            using var stop = new CancellationTokenSource();
            loop.ToolCallStarted += _ => arrange(stop);
            await loop.RunTurnAsync("干活", null, stop.Token, "work").WaitAsync(TimeSpan.FromSeconds(20));
            return (hist.Messages.First(m => m.Role == "tool").Content, loop.LastEnd);
        }
        var r = await StopWhile(new McpTool("s", info, _ => starting.Task, TimeSpan.FromSeconds(30)), s => s.CancelAfter(100));
        Check(r == ("（被叫停，没执行）", TurnEnd.Stopped), "外来工具的服务还没起来就叫停：马上停，确定没做");
        var gate = new WorkGate((_, _, _) => new TaskCompletionSource<WorkAnswer>().Task);
        gate.Consent.Bring("x"); gate.Consent.Send();
        var asking = new AskFirstTool(new HookTool("moving", _ => Task.FromResult("做了")), gate.Ask, _ => new WorkAct { Kind = WorkActKind.Outside });
        r = await StopWhile(asking, s => s.CancelAfter(100));
        Check(r.text == "（被叫停，没执行）", "等他点头的时候叫停：没执行");
        r = await StopWhile(new HookTool("running", ct => Task.Delay(Timeout.Infinite, ct).ContinueWith<string>(_ => throw new OperationCanceledException(ct))), s => s.CancelAfter(100));
        Check(r.text == AgentLoop.HalfwayText, "已经动手了才叫停：说不知道做没做成");

        string js = Path.Combine(Path.GetTempPath(), "lolis_mcp6_" + Guid.NewGuid().ToString("N") + ".js");
        File.WriteAllText(js, FakeMcpJs);
        using (var client = new McpClient("fake", new McpServerConfig { Command = "node", Args = new List<string> { js } }))
        {
            await client.StartAsync(TimeSpan.FromSeconds(30), default);
            var slow = new McpToolInfo { Name = "slow", Description = "", InputSchema = "{}" };
            r = await StopWhile(new McpTool("fake", slow, _ => Task.FromResult(client), TimeSpan.FromSeconds(30)), s => s.CancelAfter(300));
            Check(r.text == AgentLoop.HalfwayText, "请求已经写给它了才叫停：说不知道做没做成");
            bool wrote = false;
            using var gone = new CancellationTokenSource();
            gone.Cancel();
            try { await client.CallToolAsync("echo", null, TimeSpan.FromSeconds(5), gone.Token, () => wrote = true); Check(false, "叫停过还发"); }
            catch (OperationCanceledException) { Check(!wrote, "要写之前已经叫停：一个字都不写"); }
            string late = await new McpTool("fake", slow, _ => Task.FromResult(client), TimeSpan.FromSeconds(1)).ExecuteAsync(Args("{}"), default);
            Check(late.Contains("超时") && late.Contains("做没做成不知道"), "超时：也说清楚已经交给它了");
        }
        try { File.Delete(js); } catch { }

        // 主动搭话里搜索：先记一次，压根没发出去就退
        var clock = new ManualClock(new DateTime(2026, 12, 23, 10, 0, 0));
        var budget = new BudgetBook(null, clock, () => new BudgetSettings { SearchPerDay = 9 });
        var wire = new Wire();
        async Task<int> Search(string args, Func<string, HttpResponseMessage> on)
        {
            wire.On = on;
            int before = budget.Used(CostKind.Search);
            var api = new FakeApi();
            api.Script.Enqueue(FakeApi.Call("c1", "search_web", args)); api.Script.Enqueue(FakeApi.Text("好"));
            var cfg = new LolisConfig { ApiKey = "k" };
            using var http = new HttpClient(wire, disposeHandler: false);
            var loop = new AgentLoop(new DeepSeekClient(() => cfg, api), new ToolRegistry().Add(new SearchWebTool(http, () => new SearchTarget())), new HistoryStore(null), new PromptAssembler(() => "sys"), null, () => cfg)
            {
                ToolGuard = (_, _) => budget.TryUse(CostKind.Search, "x", out string why, out string day) ? new ToolPass(null, () => budget.Refund(CostKind.Search, day)) : new ToolPass(why),
            };
            await loop.RunTurnAsync("（主动搭话）", null, default, "proactive-idle");
            return budget.Used(CostKind.Search) - before;
        }
        Check(await Search("{}", _ => throw new InvalidOperationException()) == 0, "没给搜索词：没发，次数退回");
        Check(await Search("{\"query\":\"猫\"}", _ => throw Refused()) == 0, "没连上：没发，次数退回");
        Check(await Search("{\"query\":\"猫\"}", _ => throw Cut()) == 1, "连上以后断的：算用过");
        Check(await Search("{\"query\":\"猫\"}", _ => new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("<html></html>") }) == 1, "搜成了：算一次");

        // 步数用完：不是干完了
        {
            var api = new FakeApi();
            api.Script.Enqueue(FakeApi.Call("c1", "ok", "{}"));
            var cfg = new LolisConfig { ApiKey = "k", MaxSteps = 1 };
            var events = new LolisEvents();
            TurnInfo told = null;
            events.TurnCompleted += t => told = t;
            var loop = new AgentLoop(new DeepSeekClient(() => cfg, api), new ToolRegistry().Add(new HookTool("ok", _ => Task.FromResult("好"))), new HistoryStore(null), new PromptAssembler(() => "sys"), null, () => cfg, events);
            await loop.RunTurnAsync("干活", null, default, "work");
            Check(told is { Failed: false, End: TurnEnd.OutOfSteps }, "步数用完：收尾时说得出没干完");
        }
    }

    private static void FixFiles(string dir)
    {
        Console.WriteLine("[复审6·文件] 旁边恰好同名的文件不碰；主文件坏了、备份被占着时一个字都不写");
        string p = Path.Combine(dir, "a.json");
        foreach (string near in new[] { ".tmp", ".bak.tmp" }) File.WriteAllText(p + near, "他的" + near);
        AtomicFile.Write(p, "1"); AtomicFile.Write(p, "2", keepBackup: true);
        bool Mine() => File.ReadAllText(p + ".tmp") == "他的.tmp" && File.ReadAllText(p + ".bak.tmp") == "他的.bak.tmp" && Directory.GetFiles(dir, "*.tmp").Length == 2;
        Check(File.ReadAllText(p) == "2" && File.ReadAllText(p + ".bak") == "1" && Mine(), "写成了：他的 .tmp、.bak.tmp 原样，自己的收干净");
        using (new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.Read)) Check(!AtomicFile.TryWrite(p, "3", true, out _) && Mine(), "没写成：也一样");
        string his = Path.Combine(dir, "b.txt");
        File.WriteAllText(his, "旧"); File.WriteAllText(his + ".tmp", "他的");
        TextFile.Save(his, System.Text.Encoding.UTF8.GetBytes("新"));
        using (new FileStream(his, FileMode.Open, FileAccess.Read, FileShare.Read)) { try { TextFile.Save(his, new byte[] { 1 }); Check(false, "占着还写进去了"); } catch (Exception ex) when (AtomicFile.IsTransient(ex)) { } }
        Check(File.ReadAllText(his) == "新" && File.ReadAllText(his + ".tmp") == "他的" && Directory.GetFiles(dir, "b.txt*").Length == 2, "工作台改他的文件：旁边的 .tmp 也不碰");

        string path = Path.Combine(dir, "settings.json");
        File.WriteAllText(path, "{坏"); File.WriteAllText(path + ".bak", "{\"kdemo\":{\"maxPerDay\":5}}");
        var clock = new ManualClock(new DateTime(2026, 12, 23, 5, 0, 0));
        string key = SettingsCatalog.Describe(typeof(KDemoSettings)).Key;
        File.WriteAllText(path + ".bak", $"{{\"{key}\":{{\"maxPerDay\":5}}}}");
        SettingsStore store;
        SettingsSection<KDemoSettings> demo;
        using (new FileStream(path + ".bak", FileMode.Open, FileAccess.Read, FileShare.None))
        {
            store = new SettingsStore(path, clock);
            demo = store.Section<KDemoSettings>();
            int failed = 0;
            for (int i = 1; i <= 2; i++) try { demo.Update(x => x.MaxPerDay = 7 + i); } catch (IOException) { failed++; }
            Check(failed == 2 && File.ReadAllText(path) == "{坏", "主文件坏了、备份被占着：连存两次都不写");
        }
        clock.Advance(TimeSpan.FromSeconds(3));
        Check(demo.Value.MaxPerDay == 5, "备份能读了：接上原来的设置");
        demo.Update(x => x.Chance = 0.7); demo.Update(x => x.Chance = 0.8);
        Check(new SettingsStore(path, clock).Section<KDemoSettings>().Value.MaxPerDay == 5, "再连存两次，原来的设置都在");
    }

    private static void FixAsk()
    {
        Console.WriteLine("[复审6·没存的改动] 问着的时候又改了别的框");
        var w = new UnsavedWork();
        bool a = true, b = false;
        int went = 0;
        var first = w.Add("人设", () => a, () => { a = false; w.Recheck(); return null; });
        w.Add("记忆", () => b, () => { b = false; w.Recheck(); return null; });
        w.Leave(() => went++);
        b = true; w.Recheck();
        Check(w.Question == "「人设」「记忆」有修改还没有保存。", "问的那句跟着变");
        w.Save();
        Check(went == 1 && !a && !b, "点保存：后来改的那处也存上才走");
        a = true; w.Leave(() => went++); b = true; a = false; w.Recheck();
        Check(w.Asking && went == 1, "开始问的那处存好了、别处又没存：还不能走");
        w.Discard();
        Check(w.Has(first), "还在页上"); w.Clear(); Check(!w.Has(first), "换页拆掉以后就不在了");
        bool sure = false;
        int kept = 0;
        w.Add("模型档案", () => kept == 0, () => { kept++; return null; }, quiet: () => sure);
        w.Leave(() => went++);
        Check(w.Asking && kept == 0, "这次不该悄悄存的：先问");
        w.Stay(); sure = true; w.Leave(() => went++);
        Check(!w.Asking && kept == 1, "能悄悄存了：替他存上就走");
    }

    private static async Task FixNudges()
    {
        Console.WriteLine("[复审6·提醒] 话备好了、还没画出来时关掉小助手：只响现成的，只响一次");
        using (var rig = new NudgeRig())
        {
            bool on = true;
            int asked = 0;
            Func<CancellationToken, Task<(string, string)?>> hers = _ => { asked++; return Task.FromResult<(string, string)?>(("她写的，提到了备注", null)); };
            var due = NudgeRig.T0.AddSeconds(5);
            on = false;
            rig.Desk.Prepare("timer:1", due, hers, () => on);
            Check(asked == 0, "拿到写法以后、登记之前关的：不发请求");
            rig.Desk.Due(new NudgeCall { Key = "timer:1", Source = "提醒", Tag = "timer", At = due, Text = "到点了", HistoryStub = "［备注］", Line = hers, Still = () => on });
            await Until(rig, () => rig.Bubbles.Count > 0);
            Check(asked == 0 && rig.Bubbles.Single().text == "到点了" && rig.Stubs.All(s => s == null), "交过来之前关的：说现成的，备注不进记录");
        }
        using (var rig = new NudgeRig { Drawing = NudgeRig.Draw.Hold })
        {
            var due = NudgeRig.T0.AddSeconds(5);
            rig.Desk.Prepare("timer:2", due, _ => Task.FromResult<(string, string)?>(("她写的，提到了备注", null)));
            rig.Desk.Due(new NudgeCall { Key = "timer:2", Source = "提醒", Tag = "timer", At = due, Text = "到点了", HistoryStub = "［备注］" });
            await Until(rig, () => rig.Held.Count > 0);
            rig.TurnOff();
            var (text, receipt) = rig.Held[0];
            rig.Held.Clear();
            Check(text == "她写的，提到了备注" && !receipt.Before(last: false), "已经交给 VPet、还没画：她写的那句不画了");
            rig.Drawing = NudgeRig.Draw.Now;
            await Until(rig, () => rig.Bubbles.Count > 0);
            rig.Run(40);
            Check(rig.Bubbles.Single().text == "到点了" && rig.Cards.Count == 0, "换成现成的冒一次，没有多余的卡片");
        }

        static async Task Until(NudgeRig rig, Func<bool> ok) { for (int i = 0; i < 60 && !ok(); i++) { rig.Run(1); await Task.Delay(5); } }
    }

    private static async Task FixLines()
    {
        Console.WriteLine("[复审6·线路] 旧请求失败得晚，盖不掉刚证实的「通了」");
        var a = new LolisConfig { ApiBaseUrl = "https://a.test", ApiKey = "k", Model = "m", Profile = "甲" };
        var b = new LolisConfig { ApiBaseUrl = "https://b.test", ApiKey = "k", Model = "m", Profile = "乙" };
        var line = new LineGuard { Wait = (_, __) => Task.CompletedTask, Main = () => a, Backup = _ => b };
        var slow = new TaskCompletionSource<int>();
        var old = LineGuard.RunAsync(line, a, c => c.Profile == "甲" ? Task.FromException<int>(Cut()) : slow.Task, default);
        await LineGuard.RunAsync(line, a, _ => Task.FromResult(1), default);
        slow.SetResult(2);
        Check(await old == 2 && line.Current == LineGuard.Line.Ok, "旧请求在等备用时，新请求走主线路成了：线路算通的");
        await LineGuard.RunAsync(line, a, c => c.Profile == "甲" ? Task.FromException<int>(Cut()) : Task.FromResult(2), default);
        Check(line.Current == LineGuard.Line.Backup, "之后真的不通：照样换到备用");
    }

    private static async Task FixFloor()
    {
        Console.WriteLine("[复审6·让位] 他先开口作废了闲话，闲话却不理取消：后面的提醒照样插得进来");
        var clock = new ManualClock(new DateTime(2026, 12, 23, 10, 0, 0));
        var speaker = new KSpeaker();
        var voice = new VoiceArbiter(speaker, clock, () => new VoiceRules(), new MemoryLog());
        var stuck = new TaskCompletionSource<SpokenLine>(TaskCreationOptions.RunContinuationsAsynchronously);
        string dropped = null;
        using var started = new ManualResetEventSlim(false);
        WorldSnapshot W(bool speaking) => new WorldSnapshot { Now = clock.Now, Speaking = speaking };
        voice.Offer(new Utterance("主动搭话", _ => { started.Set(); return stuck.Task; }) { Yields = true, DropWhenUserSpeaks = true, Dropped = r => dropped = r });
        var talk = voice.Tick(W(false));
        started.Wait(TimeSpan.FromSeconds(10));
        voice.UserSpoke();
        voice.Offer(KSay("到点提醒", "该喝水啦", VoicePriority.Urgent, quiet: true));
        await talk.WaitAsync(TimeSpan.FromSeconds(5));
        Check(dropped == "他开口了" && voice.Composing == null, "最多再等 2 秒就让出位置");
        for (int i = 0; i < 200 && speaker.Lines.Count == 0; i++) { if (voice.Tick(W(true)) is { } t) await t; else await Task.Delay(10); }
        Check(speaker.Lines.Count == 1 && speaker.Lines[0].Text == "该喝水啦", "提醒说出来了");
        stuck.SetResult(new SpokenLine("迟到的"));
        await Task.Delay(50);
        Check(speaker.Lines.Count == 1, "迟到的那句不说");
    }
}
