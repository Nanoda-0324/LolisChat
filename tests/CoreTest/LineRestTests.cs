using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Features.Dialogue;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.Time;

/// <summary>线路断了的时候：什么算「发出去了」、两条都不通时歇着、换档案不串味、歇着时不占她的次数。</summary>
internal static partial class Program
{
    /// <summary>一按就回的假接口：On 里抛错、返回都行。</summary>
    private sealed class Wire : HttpMessageHandler
    {
        public Func<string, HttpResponseMessage> On;
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult(On(r.RequestUri.Host));
        }
        public static HttpResponseMessage Say(string text, string usage = "{\"prompt_tokens\":10}") => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"model\":\"m\",\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"" + text + "\"}}],\"usage\":" + usage + "}", Encoding.UTF8, "application/json"),
        };
    }

    private static HttpRequestException Refused() => new HttpRequestException("拒绝", new SocketException((int)SocketError.ConnectionRefused));
    private static HttpRequestException Cut() => new HttpRequestException("断了", new SocketException((int)SocketError.ConnectionReset));

    private static async Task LineSentTests()
    {
        Console.WriteLine("[线路·发没发出去] 只有认得出「压根没连上」的才算没发");
        Check(DeepSeekClient.NeverSent(Refused()) && DeepSeekClient.NeverSent(new HttpRequestException(HttpRequestError.NameResolutionError))
            && DeepSeekClient.NeverSent(new HttpRequestException(HttpRequestError.SecureConnectionError)) && DeepSeekClient.NeverSent(new TaskCanceledException("连接超时", new TimeoutException())),
            "找不到域名、拒绝连接、加密没建起来、连接阶段超时：没发出去");
        Check(!DeepSeekClient.NeverSent(Cut()) && !DeepSeekClient.NeverSent(new HttpRequestException("说不清")) && !DeepSeekClient.NeverSent(new TaskCanceledException())
            && !DeepSeekClient.NeverSent(new HttpRequestException(HttpRequestError.ResponseEnded)), "连上后断的、说不清的、等回复超时：都算发出去了");

        var old = DeepSeekClient.Line;
        var wire = new Wire();
        var cfg = new LolisConfig { ApiBaseUrl = "https://a.test", ApiKey = "k", Model = "m", Profile = "甲" };
        using var client = new DeepSeekClient(() => cfg, wire);
        async Task<(int sent, Exception ex, ChatResult r)> Go(CancellationToken ct = default, bool stream = false)
        {
            int n = 0;
            var ask = new List<Msg> { Msg.User("在吗") };
            try
            {
                var r = stream ? await client.SendStreamAsync(ask, null, ct, _ => { }, onSent: () => n++) : await client.SendAsync(ask, null, ct, () => n++);
                return (n, null, r);
            }
            catch (Exception ex) { return (n, ex, null); }
        }
        try
        {
            DeepSeekClient.Line = null;
            wire.On = _ => throw Refused();
            Check((await Go()).sent == 0 && (await Go(stream: true)).sent == 0, "拒绝连接：没发出去（流式也一样）");
            wire.On = _ => throw Cut();
            Check((await Go()).sent == 1, "连上后断了：算发出去");
            wire.On = _ => new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("no") };
            var e500 = await Go();
            Check(e500.sent == 1 && e500.ex != null, "接口报 500：发出去了");
            wire.Calls = 0;
            Check((await Go(new CancellationToken(true))).sent == 0 && wire.Calls == 0, "发之前就叫停：没发出去");
            cfg.ApiKey = "";
            Check((await Go()).sent == 0, "没填密钥：没发出去");
            cfg.ApiKey = "k";
            DeepSeekClient.Line = new LineGuard { Wait = (_, __) => Task.CompletedTask };
            int left = 1;
            wire.On = _ => left-- > 0 ? throw Refused() : Wire.Say("好");
            Check((await Go()).sent == 1, "第一次没连上、重试成了：整轮算发出去");
            wire.On = _ => Wire.Say("好", "{\"prompt_tokens\":1000,\"completion_tokens\":5,\"prompt_tokens_details\":{\"cached_tokens\":400}}");
            var u = (await Go()).r.Usage;
            Check(u.CacheHit == 400 && u.CacheMiss == 600, "命中数按 OpenAI 的写法报（cached_tokens）也认");
            wire.On = _ => Wire.Say("好", "{\"prompt_tokens\":1000,\"prompt_cache_hit_tokens\":900,\"prompt_cache_miss_tokens\":100,\"prompt_tokens_details\":{\"cached_tokens\":1}}");
            u = (await Go()).r.Usage;
            Check(u.CacheHit == 900 && u.CacheMiss == 100, "两种都报时以原来那种为准");
        }
        finally { DeepSeekClient.Line = old; }

        // 一整轮对话：主动搭话靠它决定退不退「主动开口」的次数
        foreach (var (make, want) in new (Func<Exception>, bool)[] { (Refused, false), (Cut, true) })
        {
            var env = new Env();
            env.Api.Script.Enqueue(() => throw make());
            var receipt = new TurnReceipt();
            try { await env.Agent.RunTurnAsync("（主动搭话）", "［实况］", default, "主动搭话", "［系统］", receipt: receipt); } catch { }
            Check(receipt.Sent == want, want ? "这一轮发出去过：不退次数" : "这一轮压根没连上：退次数");
        }
    }

    private static async Task LineRestTests()
    {
        Console.WriteLine("[线路·歇着] 两条都不通时歇一会儿，她自己的事先不做；他来说话照试一次");
        var now = new DateTime(2026, 12, 23, 14, 0, 0);
        var a = new LolisConfig { ApiBaseUrl = "https://a.test", ApiKey = "k", Model = "m", Profile = "甲" };
        var b = new LolisConfig { ApiBaseUrl = "https://b.test", ApiKey = "k", Model = "m", Profile = "乙" };
        var current = a;
        var changed = new List<LineGuard.Line>();
        var line = new LineGuard { Clock = () => now, Wait = (_, __) => Task.CompletedTask, Main = () => current };
        line.Changed += changed.Add;
        int calls = 0;
        async Task<bool> Go(LolisConfig cfg, Func<Task<int>> send) { try { await LineGuard.RunAsync(line, cfg, _ => { calls++; return send(); }, default); return true; } catch { return false; } }
        Func<Task<int>> down = () => throw Cut(), up = () => Task.FromResult(1);

        Check(line.Resting(a) == null, "一开始不歇");
        await Go(a, down);
        Check(calls == 3 && line.Current == LineGuard.Line.Down && line.Resting(a) == "线路不通，14:05 再试", "三次都不通：歇 5 分钟（" + line.Resting(a) + "）");
        Check(line.Resting(b) == null, "别的档案不受连累");
        calls = 0; now = now.AddMinutes(2);
        await Go(a, down);
        Check(calls == 1 && line.Resting(a) == "线路不通，14:05 再试" && changed.Count == 1, "歇着时他来说话：只试一次、不让他等三遍，也不把歇的时间往后推");
        now = now.AddMinutes(4);
        Check(line.Resting(a) == null, "到点了：可以再试");
        calls = 0; await Go(a, down);
        Check(calls == 3 && line.Resting(a) == "线路不通，14:16 再试", "还不通：这回歇 10 分钟（" + line.Resting(a) + "）");
        await Go(a, up);
        Check(line.Resting(a) == null && line.Current == LineGuard.Line.Ok && changed.SequenceEqual(new[] { LineGuard.Line.Down, LineGuard.Line.Ok }), "他一试通了：马上不歇");

        changed.Clear();
        await Go(b, down);   // 比如看图走单独的接口
        Check(changed.Count == 0 && line.Current == LineGuard.Line.Ok && line.Text() == null && line.Resting(b) != null, "不是聊天用的那条不通：不提示他，只有那条自己歇");
        current = b;
        Check(line.Current == LineGuard.Line.Down && line.Text().StartsWith("「乙」"), "换过去用它时，看得到它不通");
        current = a;

        // 旧请求回来得晚：改不了重来之后的状态
        var gate = new TaskCompletionSource<int>();
        int round = 0;
        var late = Go(a, () => round++ == 0 ? gate.Task : Task.FromException<int>(Cut()));
        line.Reset();
        gate.SetException(Cut());
        await late;
        Check(line.Current == LineGuard.Line.Ok && line.Resting(a) == null, "测通、换接口之后，还在路上的旧请求失败了也不算到新线路头上");
        await Go(a, down);
        gate = new TaskCompletionSource<int>();
        now = now.AddMinutes(6);
        late = Go(a, () => gate.Task);
        line.Reset();
        await Go(a, down);
        gate.SetResult(1);
        await late;
        Check(line.Current == LineGuard.Line.Down, "反过来：旧请求成了，也不把新线路说成通了");
    }

    private static async Task MuseRestTests()
    {
        Console.WriteLine("[灵感·退次数] 歇着不占次数、不拼实况；发出去了就算用过");
        var clock = new ManualClock(new DateTime(2026, 12, 23, 10, 0, 0));
        var budget = new BudgetBook(null, clock, () => new BudgetSettings { SidePerDay = 50 });
        var model = new KModel();
        int contexts = 0;
        var muse = new MuseService(model, budget, _ => { contexts++; return new MuseContext(); });
        int Used() => budget.Used(CostKind.Side);

        model.Rest = "线路不通，10:05 再试";
        var r = await muse.AskAsync(new MuseRequest("dream", "做个梦"));
        Check(!r.Ok && r.Skipped && r.Error == model.Rest && Used() == 0 && contexts == 0 && model.Calls.Count == 0 && muse.Resting == model.Rest, "线路歇着：不发、不占次数、一次性的实况也不动");
        r = await muse.AskAsync(new MuseRequest("slash", "写个指令") { ByUser = true });
        Check(r.Ok && Used() == 1, "他点的、正等着的：照发");
        model.Rest = null;

        model.Sent = false; model.Next = () => ModelReply.Fail("拒绝连接");
        r = await muse.AskAsync(new MuseRequest("quest", "说一句"));
        Check(!r.Ok && r.Skipped && Used() == 1, "没连上：退回次数，算没试成");
        model.Next = () => throw new OperationCanceledException();
        r = await muse.AskAsync(new MuseRequest("quest", "说一句"));
        Check(r.Skipped && Used() == 1, "连接阶段超时：一样退");
        model.Sent = true; model.Next = () => ModelReply.Fail("接口 500");
        r = await muse.AskAsync(new MuseRequest("quest", "说一句"));
        Check(!r.Ok && !r.Skipped && Used() == 2, "发出去了才出错：算用过一次，也算一次失败");
        using (var cts = new CancellationTokenSource())
        {
            model.Next = () => { cts.Cancel(); throw new OperationCanceledException(cts.Token); };
            r = await muse.AskAsync(new MuseRequest("quest", "说一句"), cts.Token);
            Check(r.Skipped && r.Error == "取消了" && Used() == 3, "发出去之后被取消：钱可能已经花了，算用过");
        }
        model.Next = () => { muse.Stop(); throw new OperationCanceledException(); };
        await muse.AskAsync(new MuseRequest("quest", "说一句"));
        Check(Used() == 3, "退出收尾时取消的：不扣");
    }

    private static void LineRestSchedulerTests()
    {
        Console.WriteLine("[主动搭话·线路歇着] 先不挑话头，定点那句欠着");
        var t = new DateTime(2026, 12, 23, 23, 0, 0);
        var cfg = new ProactiveConfig { ScheduledTime = "23:00", ProactiveMinGapMinutes = 0, QuietFrom = 0, QuietTo = 0, JitterMinutes = 0, IdleMinutes = 30, Drive = { Mode = "off" } };
        var s = new ProactiveScheduler(new ProactiveState(), t.AddHours(-3));
        var rest = new ProactiveEnv { IsActiveApi = true, PetState = "Nomal", LineResting = "线路不通，23:05 再试" };
        var d = s.Check(cfg, t, rest);
        Check(!d.Speak && d.Reason.Contains("23:05 再试") && s.State.TodayCount == 0 && s.State.LastScheduledKey != "2026-12-23 23:00", "到点时线路歇着：先不说，今天那次没用掉（" + d.Reason + "）");
        var ok = rest; ok.LineResting = null;
        d = s.Check(cfg, t.AddMinutes(6), ok);
        Check(d.Kind == ProactiveKind.Scheduled, "线路通了：补上");
        var idle = new ProactiveScheduler(new ProactiveState(), t.AddHours(-3));
        cfg.ScheduledTime = "";
        d = idle.Check(cfg, t.AddMinutes(-10), rest);
        Check(!d.Speak && d.Reason.Contains("线路不通") && idle.State.TodayCount == 0, "平常的搭话也不挑");
        Check(idle.Check(cfg, t.AddMinutes(-5), ok).Speak, "通了就照常");
    }
}
