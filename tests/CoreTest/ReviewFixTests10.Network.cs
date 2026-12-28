#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Net;
using System.Net.Http;
using LolisChat.Plugin;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Budget;
using System.Threading;
using LolisChat.Features.Dialogue;
using LolisChat.Kernel.Settings;
using LolisChat.Features.Bond;
using LolisChat.Kernel.Journal;
using LolisChat.Features.Expression;
using LolisChat.Features.Life;
using LolisChat.Features.Calendar;
using LolisChat.Features.Companion;
using LolisChat.Core;
using LolisChat.Kernel;

internal static partial class Program
{
    private static async Task FixImageBudget()
    {
        using var temp = new PaintSandbox();
        foreach (string mode in new[] { "断流", "空包", "未连接", "拒绝", "超时响应" })
        {
            using var beat = new Heartbeat(new ManualClock(new DateTime(2026, 1, 2, 10, 0, 0)));
            using var m = new PaintModule(temp.Next(), beat, new GateSpeaker());
            for (int i = 0; i < 4; i++) m.Budget.Use(CostKind.Image, "已用");
            var first = m.DrawForTest();
            await m.Api.Sent.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (mode == "断流") m.Api.Reply.SetException(new IOException("接收后断开"));
            if (mode == "未连接") m.Api.Reply.SetException(new HttpRequestException(HttpRequestError.NameResolutionError));
            m.Api.Result = "{}";
            m.Api.Reply.TrySetResult(mode == "拒绝" ? HttpStatusCode.Unauthorized :
                mode == "超时响应" ? HttpStatusCode.RequestTimeout : HttpStatusCode.OK);
            bool failed = false;
            try { await first; } catch (Exception) { failed = true; }
            bool blocked = false;
            try { await m.DrawForTest(); } catch (OverBudgetException) { blocked = true; } catch (InvalidOperationException) { }
            bool keep = mode is not ("未连接" or "拒绝");
            Check(failed && blocked == keep && m.Api.Paths.Count == (keep ? 1 : 2) && m.Charged == 0,
                "出图最后一次额度只在没发出或明确拒绝时归还 " + mode);
        }
    }

    private static async Task FixStreamStart()
    {
        const string part = """data: {"choices":[{"delta":{"tool_calls":[{"index":0,"id":"a","function":{"name":"one","arguments":{"x":1}}}]}}]}""";
        var old = DeepSeekClient.Line;
        try
        {
            DeepSeekClient.Line = new LineGuard { Backup = _ => new LolisConfig { ApiKey = "backup" }, Wait = (_, _) => Task.CompletedTask };
            var handler = new LambdaHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(part) });
            using var client = new DeepSeekClient(() => new LolisConfig { ApiKey = "test" }, handler);
            bool failed = false;
            try { await client.SendStreamAsync(Array.Empty<Msg>(), null, CancellationToken.None, null); }
            catch (Exception ex) when (ex is IOException or HttpRequestException) { failed = true; }
            Check(failed && handler.Seen.Count == 1, "工具片段后断流，不重试也不切到备用线路");
        }
        finally { DeepSeekClient.Line = old; }

        var acc = new StreamAccumulator();
        acc.Feed(part);
        Check(acc.Result().Message.ToolCalls.Single().Arguments == """{"x":1}""", "流式工具参数是对象时保留原样");
        bool rejected = false;
        try { acc.Feed("""data: {"choices":[{"delta":{"tool_calls":[{"index":0,"function":{"arguments":"}"}}]}}]}"""); }
        catch (JsonException) { rejected = true; }
        Check(rejected, "拒绝混合完整对象和残缺参数");
    }

    private static async Task FixTurnRoute()
    {
        var old = DeepSeekClient.Line;
        try
        {
            foreach (bool stream in new[] { false, true })
            foreach (bool backup in new[] { false, true })
            {
                var cfg = new LolisConfig { ApiKey = "test", ApiBaseUrl = "https://a.invalid", Profile = "甲" };
                var alt = new LolisConfig { ApiKey = "other", ApiBaseUrl = "https://alt.invalid", Profile = "备" };
                DeepSeekClient.Line = new LineGuard { Backup = _ => alt, Wait = (_, _) => Task.CompletedTask };
                int ok = 0;
                var h = new LambdaHandler(req =>
                {
                    if (backup && req.RequestUri!.Host == "a.invalid") return FakeApi.Error500()();
                    bool first = ok++ == 0;
                    if (!stream) return (first ? FakeApi.Call("1", "ok", "{}") : FakeApi.Text("好"))();
                    string delta = first ? """{"tool_calls":[{"id":"1","function":{"name":"ok","arguments":"{}"}}]}""" : """{"content":"好"}""";
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("data: {\"choices\":[{\"delta\":" + delta + "}]}\ndata: [DONE]\n") };
                });
                using var client = new DeepSeekClient(() => cfg, h);
                var tools = new ToolRegistry().Add(new HookTool("ok", _ =>
                {
                    cfg = new LolisConfig { ApiKey = "new", ApiBaseUrl = "https://b.invalid", Profile = "乙" };
                    alt.ApiBaseUrl = "https://changed.invalid";
                    DeepSeekClient.Line.Reset();
                    return Task.FromResult("测试工具回执");
                }));
                var loop = new AgentLoop(client, tools, new HistoryStore(null), new PromptAssembler(() => "sys"), null, () => cfg) { Stream = stream };
                await loop.RunTurnAsync("试一试", null, CancellationToken.None);
                await loop.RunTurnAsync("再来", null, CancellationToken.None);
                string chosen = backup ? "alt.invalid" : "a.invalid";
                Check(h.Seen.TakeLast(3).Select(r => r.RequestUri!.Host).SequenceEqual(new[] { chosen, chosen, "b.invalid" })
                    && JsonNode.Parse(h.Bodies[^2])!["messages"]!.AsArray().Last()!["content"]!.GetValue<string>().Contains("测试工具回执"), $"工具执行期间换档只影响下一轮 流式={stream} 备用={backup}");
            }
        }
        finally { DeepSeekClient.Line = old; }
    }

    private static async Task FixOutboundText()
    {
        var previous = DeepSeekClient.Privacy;
        var line = DeepSeekClient.Line;
        try
        {
            const string raw = "projectword one@example.test";
            var policy = new PrivacyConfig { RelayOnly = true, Words = { "projectword" } };
            DeepSeekClient.Privacy = new PrivacyGuard(() => policy);
            bool Safe(string s) => !s.Contains("projectword") && !s.Contains("one@example.test");
            using var temp = new PaintSandbox();
            using var beat = new Heartbeat(new ManualClock(new DateTime(2026, 1, 2, 10, 0, 0)));
            string file = Path.Combine(temp.Next(), "ref.png");
            File.WriteAllBytes(file, new byte[] { 1 });
            using var paint = new PaintModule(temp.Next(), beat, new GateSpeaker());
            paint.Api.Reply.SetResult(HttpStatusCode.OK);
            string local = await paint.DrawForTest(raw);
            await paint.DrawForTest(raw, file);
            Check(paint.Api.Prompts.Count == 2 && paint.Api.Prompts.All(s => s.Length > 0 && Safe(s))
                && File.ReadAllText(Path.ChangeExtension(local, ".txt")).Contains(raw), "普通出图与带图表单只清理发送副本");
            policy.BlockImages = true;
            try { await paint.DrawForTest(raw, file); } catch (InvalidOperationException) { }
            Check(paint.Api.Prompts.Count == 2, "禁止传图时表单没有发出");

            var tools = JsonNode.Parse("""[{"type":"function","function":{"name":"projectword","description":"projectword one@example.test","parameters":{"properties":{"properties":{"description":"projectword"},"projectword":{"description":"projectword","examples":["one@example.test"],"enum":["projectword"]}}}}}]""")!.AsArray();
            string before = tools.ToJsonString();
            DeepSeekClient.Line = new LineGuard { Backup = _ => new LolisConfig { ApiKey = "k", ApiBaseUrl = "https://relay.invalid" }, Wait = (_, _) => Task.CompletedTask };
            var h = new LambdaHandler(req => req.RequestUri!.Host == "relay.invalid" ? FakeApi.Text("好")() : FakeApi.Error500()());
            using var client = new DeepSeekClient(() => new LolisConfig { ApiKey = "k" }, h);
            await client.SendAsync(new[] { Msg.User(raw) }, tools, CancellationToken.None);
            var fn = JsonNode.Parse(h.Bodies.Last())!["tools"]![0]!["function"]!;
            var field = fn["parameters"]!["properties"]!["projectword"]!;
            Check(Safe(fn["parameters"]!["properties"]!["properties"]!["description"]!.ToString())
                && Safe(fn["description"]!.ToString()) && Safe(field["description"]!.ToString()) && Safe(field["examples"]!.ToString())
                && fn["name"]!.ToString() == "projectword" && field["enum"]![0]!.ToString() == "projectword"
                && h.Bodies[0].Contains("one@example.test") && before == tools.ToJsonString(), "切备用中转只清理工具说明和示例，原定义、字段与枚举不变");
        }
        finally { DeepSeekClient.Privacy = previous; DeepSeekClient.Line = line; }
    }
}
