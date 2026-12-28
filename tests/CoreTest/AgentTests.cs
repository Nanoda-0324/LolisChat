using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Dialogue;

/// <summary>对话循环：缓存前缀、工具、回滚、裁剪、流式、叫停。</summary>
internal static partial class Program
{
    private static async Task CachePrefix()
    {
        Console.WriteLine("[缓存前缀] 两轮对话之间，前一轮发出去的 messages 必须原样是后一轮的前缀");
        var e = new Env();
        e.Api.Script.Enqueue(FakeApi.Text("嗯。"));
        e.Api.Script.Enqueue(FakeApi.Text("……又来了。"));
        await e.Agent.RunTurnAsync("在吗", "［实况 11-30 周一 17:20｜桌宠：空闲］", CancellationToken.None);
        await e.Agent.RunTurnAsync("在吗在吗", "［实况 11-30 周一 17:21｜桌宠：空闲］", CancellationToken.None);
        var m1 = e.Api.Requests[0]["messages"].AsArray();
        var m2 = e.Api.Requests[1]["messages"].AsArray();
        Check(IsPrefix(m1, m2), "第一轮请求的 messages 是第二轮的前缀");
        Check(e.Api.Requests[0]["tools"].ToJsonString() == e.Api.Requests[1]["tools"].ToJsonString(), "tools 数组逐字节不变");
        string sys = m1[0]["content"].GetValue<string>();
        Check(!sys.Contains("17:20") && !sys.Contains("实况 11"), "system 里没有会变的实况");
        Check(m2[^1]["content"].GetValue<string>().StartsWith("［实况 11-30 周一 17:21"), "实况在最新一条 user 开头");
        Check(sys.Contains("他喜欢短句") && !sys.Contains("ProxyApp"), "常驻记忆只有 preference，project 不进 system");
        Check(e.Api.Requests[0]["thinking"]["type"].GetValue<string>() == "disabled", "默认关闭 thinking");
    }

    private static async Task ToolLoop()
    {
        Console.WriteLine("[工具循环] 调 recall → 截断结果 → 给出回复；思考内容当轮回传、轮后清掉");
        var e = new Env();
        e.Api.Script.Enqueue(FakeApi.Call("c1", "recall", "{\"query\":\"ProxyApp 入口\"}", reasoning: "我得查一下"));
        e.Api.Script.Enqueue(FakeApi.Text("查到了，入口别动。"));
        string reply = await e.Agent.RunTurnAsync("ProxyApp 入口在哪", null, CancellationToken.None);
        Check(reply == "查到了，入口别动。", "拿到最终回复");
        var req2 = e.Api.Requests[1]["messages"].AsArray();
        var toolMsg = req2.First(m => m["role"].GetValue<string>() == "tool");
        Check(toolMsg["tool_call_id"].GetValue<string>() == "c1", "tool 消息带 tool_call_id");
        Check(toolMsg["content"].GetValue<string>().Contains("截断"), "工具结果按 ToolResultLimit 截断");
        var asst = req2.First(m => m["role"].GetValue<string>() == "assistant");
        Check(asst["reasoning_content"]?.GetValue<string>() == "我得查一下", "同一轮内回传 reasoning_content");
        Check(e.History.Messages.All(m => m.Reasoning == null), "轮结束后历史里不留思考内容");
        Check(e.History.Messages.Select(m => m.Role).SequenceEqual(new[] { "user", "assistant", "tool", "assistant" }), "历史顺序 user/assistant/tool/assistant");
        string ledger = File.ReadAllText(Directory.GetFiles(Path.Combine(e.Dir, "usage"))[0]);
        Check(ledger.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length == 2 && ledger.Contains("\"h\":900") && ledger.Contains("\"rt\":20"), "每次请求记一行账（t/m/p/c/h/mi/rt）");
    }

    private static async Task Rollback()
    {
        Console.WriteLine("[出错回滚] 工具调用后接口报错：保留他那句，丢掉半截的 assistant/tool");
        var e = new Env();
        e.Api.Script.Enqueue(FakeApi.Call("c1", "recall", "{\"query\":\"x\"}"));
        e.Api.Script.Enqueue(FakeApi.Error500());
        bool threw = false;
        try { await e.Agent.RunTurnAsync("查个东西", null, CancellationToken.None); } catch (HttpRequestException) { threw = true; }
        Check(threw, "错误抛给调用方");
        Check(e.History.Messages.Count == 1 && e.History.Messages[0].Role == "user", "历史只剩 user 那句");
        Check(!e.Agent.Busy, "锁已释放");
    }

    private static void Trim()
    {
        Console.WriteLine("[历史裁剪] 超预算才裁，一次裁到 KeepRatio，开头必须是 user");
        var h = new HistoryStore(null);
        for (int i = 0; i < 20; i++)
        {
            h.Add(Msg.User(new string('问', 100)));
            h.Add(new Msg { Role = "assistant", ToolCalls = new List<ToolCall> { new ToolCall { Id = "t" + i, Name = "recall", Arguments = "{}" } } });
            h.Add(Msg.Tool("t" + i, new string('果', 300)));
            h.Add(Msg.Assistant(new string('答', 100)));
        }
        int before = h.TotalChars;
        Check(!h.TrimIfNeeded(before + 1, 0.6), "没超预算不动");
        Check(h.TrimIfNeeded(5000, 0.6), "超预算会裁");
        Check(h.TotalChars <= 5000 * 0.6 && h.Messages[0].Role == "user", $"裁到 {h.TotalChars} 字，开头是 user");
        Check(!h.TrimIfNeeded(5000, 0.6), "刚裁完不会每轮再裁（缓存只失效一次）");
    }

    private static void Lean()
    {
        Console.WriteLine("[精简上下文] 旧实况只留时间、旧工具结果截短；最新一轮原样；存的历史不动");
        var longOut = new string('x', 1000);
        var h = new List<Msg>
        {
            Msg.User("［实况 12-02 周三 21:55｜桌宠：在干活｜前台：somegame｜心气：挺高兴］\n你就没写点什么有用的文案吗喵"),
            new Msg { Role = "assistant", ToolCalls = new List<ToolCall> { new ToolCall { Id = "a", Name = "recall", Arguments = "{}" } } },
            Msg.Tool("a", longOut),
            Msg.Assistant("哪有什么真稿子呀"),
            Msg.User("［实况 12-02 周三 22:43｜桌宠：在干活］\n［系统·主动搭话｜静默 46 分钟，你自己开了口］"),
            new Msg { Role = "assistant", ToolCalls = new List<ToolCall> { new ToolCall { Id = "b", Name = "recall", Arguments = "{}" } } },
            Msg.Tool("b", longOut),
        };
        var lean = PromptAssembler.Lean(h, 300);
        Check(lean[0].Content == "［12-02 21:55］\n你就没写点什么有用的文案吗喵", "旧实况缩成时间");
        Check(lean[2].Content.Length < 340 && lean[2].Content.Contains("原文 1000 字") && lean[2].ToolCallId == "a", "旧工具结果截短、配对不变");
        Check(lean[4].Content.StartsWith("［实况 12-02 周三 22:43") && lean[6].Content.Length == 1000, "最新一轮原样");
        Check(h[0].Content.StartsWith("［实况") && h[2].Content.Length == 1000, "存的历史不动");
        Check(ReferenceEquals(lean[3], h[3]), "没变的消息不复制");
        var pa = new PromptAssembler(() => "S");
        Check(pa.Build(h).Count == 8 && ReferenceEquals(pa.Build(h)[1], h[0]) && pa.Build(h, true)[1].Content.StartsWith("［12-02"), "Build 按开关走");
    }

    private static async Task EventsTest()
    {
        Console.WriteLine("[事件中心] 一轮结束必发 TurnCompleted（成功/失败都发、带标签）；订阅者出错互不影响");
        var e = new Env();
        var got = new List<TurnInfo>();
        bool afterBadOne = false;
        e.Events.TurnCompleted += _ => throw new Exception("坏订阅者");
        e.Events.TurnCompleted += t => { got.Add(t); afterBadOne = true; };
        e.Events.TurnCompleted += t => Check(!e.Agent.Busy, "发事件时锁已释放（订阅者可以马上再跑一轮）");
        e.Api.Script.Enqueue(FakeApi.Text("嗯。"));
        await e.Agent.RunTurnAsync("在吗", null, CancellationToken.None);
        Check(afterBadOne && got.Count == 1 && got[0].IsUser && got[0].Reply == "嗯。" && !got[0].Failed, "成功轮：他发起、带回复");
        e.Api.Script.Enqueue(FakeApi.Error500());
        try { await e.Agent.RunTurnAsync("［系统·主动搭话］", null, CancellationToken.None, "proactive-proactive"); } catch (HttpRequestException) { }
        Check(got.Count == 2 && got[1].Failed && got[1].Tag == "proactive-proactive" && !got[1].IsUser, "失败轮也发，带标签");

        string said = null;
        e.Events.PetSaid += _ => throw new Exception("坏");
        e.Events.PetSaid += s => said = s;
        e.Events.RaisePetSaid("学书法完成啦");
        Check(said == "学书法完成啦", "PetSaid 转发，前一个订阅者抛异常不挡后一个");
    }

    /// <summary>测试用工具：执行时调用回调（比如中途叫停）。</summary>
    private sealed class HookTool : ITool
    {
        private readonly Func<CancellationToken, Task<string>> _run;
        public HookTool(string name, Func<CancellationToken, Task<string>> run) { Name = name; _run = run; }
        public string Name { get; }
        public string Description => "测试";
        public string ParametersSchema => "{\"type\":\"object\",\"properties\":{}}";
        public Task<string> ExecuteAsync(JsonElement args, CancellationToken ct) => _run(ct);
    }

    private static async Task ProgressAndStopTests()
    {
        Console.WriteLine("[工作台循环] 进度事件、叫停保留已做的步骤");
        var api = new FakeApi();
        var cfg = new LolisConfig { ApiKey = "k", ToolResultLimit = 1000 };
        var cts = new CancellationTokenSource();
        var tools = new ToolRegistry()
            .Add(new HookTool("ok", _ => Task.FromResult("做完了")))
            .Add(new HookTool("stopper", ct => { cts.Cancel(); ct.ThrowIfCancellationRequested(); return Task.FromResult("不会到这"); }));
        var hist = new HistoryStore(null);
        var agent = new AgentLoop(new DeepSeekClient(() => cfg, api), tools, hist, new PromptAssembler(() => "sys"), null, () => cfg) { KeepPartialOnCancel = true };
        var log = new List<string>();
        agent.StepStarted += s => log.Add("step" + s);
        agent.ToolCallStarted += c => log.Add("start:" + c.Name);
        agent.ToolCallFinished += (c, o, t) => log.Add("done:" + c.Name + "=" + o);
        agent.RequestCompleted += r => log.Add("req");
        agent.AssistantMessage += m => log.Add("say:" + (m.Content ?? "(tools)"));

        api.Script.Enqueue(FakeApi.Call("c1", "ok", "{}"));
        api.Script.Enqueue(FakeApi.Text("好了。"));
        string r = await agent.RunTurnAsync("干活", null, CancellationToken.None, "work");
        Check(r == "好了。" && log.SequenceEqual(new[] { "step1", "req", "say:(tools)", "start:ok", "done:ok=做完了", "step2", "req", "say:好了。" }), "事件顺序：想→回来→说/调工具→开始→完成→再想");

        api.Script.Enqueue(FakeApi.Call("c2", "ok", "{}"));
        api.Script.Enqueue(() =>
        {
            // 一次调两个工具：ok 跑完，stopper 中途叫停
            var body = new JsonObject
            {
                ["model"] = "m",
                ["choices"] = new JsonArray(new JsonObject
                {
                    ["finish_reason"] = "tool_calls",
                    ["message"] = new JsonObject
                    {
                        ["role"] = "assistant", ["content"] = "我来改",
                        ["tool_calls"] = new JsonArray(
                            new JsonObject { ["id"] = "c3", ["type"] = "function", ["function"] = new JsonObject { ["name"] = "stopper", ["arguments"] = "{}" } },
                            new JsonObject { ["id"] = "c4", ["type"] = "function", ["function"] = new JsonObject { ["name"] = "ok", ["arguments"] = "{}" } }),
                    },
                }),
                ["usage"] = new JsonObject { ["prompt_tokens"] = 1, ["completion_tokens"] = 1 },
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        });
        int before = hist.Messages.Count;
        string r2 = await agent.RunTurnAsync("再干", null, cts.Token, "work");
        var tail = hist.Messages.Skip(before).ToList();
        Check(r2 == AgentLoop.StoppedText && !agent.Busy, "叫停：返回「他叫停了」，锁已释放");
        Check(tail.Select(m => m.Role).SequenceEqual(new[] { "user", "assistant", "tool", "assistant", "tool", "tool", "assistant" }), "已做的步骤保留（第一次 ok 的结果在）");
        Check(tail[4].ToolCallId == "c3" && tail[4].Content == AgentLoop.HalfwayText && tail[5].ToolCallId == "c4" && tail[5].Content == "（被叫停，没执行）", "正在跑的那步写「不知道做没做成」，没跑到的写「没执行」，配对完整");
    }

    private static async Task StreamTests()
    {
        Console.WriteLine("[流式] SSE 拼回完整消息（正文、思考、分片的工具调用、用量）；对话循环边生成边回调");
        var acc = new StreamAccumulator();
        string[] sse =
        {
            "data: {\"model\":\"deepseek-flash\",\"choices\":[{\"delta\":{\"role\":\"assistant\",\"reasoning_content\":\"想\"}}]}",
            "",
            "data: {\"choices\":[{\"delta\":{\"reasoning_content\":\"一下\"}}]}",
            "data: {\"choices\":[{\"delta\":{\"content\":\"我先\"}}]}",
            "data: {\"choices\":[{\"delta\":{\"content\":\"看看。\"}}]}",
            "data: {\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"c1\",\"type\":\"function\",\"function\":{\"name\":\"read_file\",\"arguments\":\"{\\\"pa\"}}]}}]}",
            "data: {\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"function\":{\"arguments\":\"th\\\":\\\"a.txt\\\"}\"}}]}}]}",
            "data: {\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":1,\"id\":\"c2\",\"function\":{\"name\":\"list_directory\",\"arguments\":\"{}\"}}]},\"finish_reason\":\"tool_calls\"}]}",
            "data: {\"choices\":[],\"usage\":{\"prompt_tokens\":100,\"completion_tokens\":20,\"prompt_cache_hit_tokens\":80,\"prompt_cache_miss_tokens\":20}}",
            "data: [DONE]",
        };
        var deltas = new List<string>();
        bool ended = false;
        foreach (var l in sse) { var (c, r, e) = acc.Feed(l); if (c != null) deltas.Add("C" + c); if (r != null) deltas.Add("R" + r); ended |= e; }
        var res = acc.Result();
        Check(ended && deltas.SequenceEqual(new[] { "R想", "R一下", "C我先", "C看看。" }), "增量按顺序回调，[DONE] 结束");
        Check(res.Message.Content == "我先看看。" && res.Message.Reasoning == "想一下" && res.FinishReason == "tool_calls" && res.Model == "deepseek-flash", "正文、思考、结束原因、模型");
        Check(res.Message.ToolCalls.Count == 2 && res.Message.ToolCalls[0].Id == "c1" && res.Message.ToolCalls[0].Arguments == "{\"path\":\"a.txt\"}" && res.Message.ToolCalls[1].Name == "list_directory", "分片的工具参数拼好，多个调用按 index");
        Check(res.Usage.Prompt == 100 && res.Usage.CacheHit == 80, "用量在最后一块");
        var only = new StreamAccumulator();
        only.Feed("data: {\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"x\",\"function\":{\"name\":\"a\",\"arguments\":\"\"}}]}}]}");
        Check(only.Result().Message.Content == null && only.Result().Message.ToolCalls[0].Arguments == "{}", "只调工具时 content 为 null，空参数补 {}");

        // 对话循环走流式
        string Sse(params string[] lines) => string.Join("\n", lines) + "\n";
        var queue = new Queue<string>(new[]
        {
            Sse("data: {\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"t1\",\"function\":{\"name\":\"ok\",\"arguments\":\"{}\"}}]}}]}", "data: [DONE]"),
            Sse("data: {\"choices\":[{\"delta\":{\"content\":\"好\"}}]}", "data: {\"choices\":[{\"delta\":{\"content\":\"了\"}}]}", "data: [DONE]"),
        });
        var bodies = new List<string>();
        var h = new LambdaHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(queue.Dequeue(), Encoding.UTF8, "text/event-stream") });
        var cfg = new LolisConfig { ApiKey = "k" };
        var agent = new AgentLoop(new DeepSeekClient(() => cfg, h), new ToolRegistry().Add(new HookTool("ok", _ => Task.FromResult("done"))), new HistoryStore(null),
            new PromptAssembler(() => "sys"), null, () => cfg) { Stream = true };
        var got = new List<string>();
        agent.ContentDelta += d => got.Add(d);
        string reply = await agent.RunTurnAsync("干", null, CancellationToken.None);
        var sent = JsonNode.Parse(h.Bodies[0]);
        Check(reply == "好了" && got.SequenceEqual(new[] { "好", "了" }), "循环：工具后继续，正文逐块回调");
        Check(sent["stream"]?.GetValue<bool>() == true && sent["stream_options"]["include_usage"].GetValue<bool>(), "请求带 stream 和 include_usage");
    }

    private static async Task HistoryStubTest()
    {
        Console.WriteLine("[历史短版] 系统发起的轮结束后，历史里只留短版");
        var e = new Env();
        e.Api.Script.Enqueue(FakeApi.Text("嗯。"));
        await e.Agent.RunTurnAsync("很长很长的系统提示……", "［实况 12-01 周二 10:00］", CancellationToken.None, "proactive-proactive", "［系统·主动搭话｜短版］");
        Check(e.Api.Requests[0]["messages"].AsArray().Last()["content"].GetValue<string>().Contains("很长很长的系统提示"), "当次请求看到的是完整提示");
        Check(e.History.Messages[0].Content == "［实况 12-01 周二 10:00］\n［系统·主动搭话｜短版］", "历史里换成短版（实况行保留）");
    }
}
