using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;

/// <summary>思考开关怎么写：连通测试时自己认，认不出也不耽误用。接口是本机假的，不花钱。</summary>
internal static partial class Program
{
    private static async Task ThinkingSwitchTests()
    {
        Console.WriteLine("[接模型] 思考开关：各家写法不一样，测一下就认出来");
        System.Net.Http.HttpClient.DefaultProxy = new WebProxy();
        var openai = new ThinkingSwitch(false, "openai");
        var glm = new ThinkingSwitch(true, "none");
        var asked = new List<JsonNode>();
        Func<JsonNode, (int code, string body)> server = null;
        const string quiet = """{"model":"m","choices":[{"message":{"role":"assistant","content":"好"},"finish_reason":"stop"}],"usage":{"prompt_tokens":5,"completion_tokens":1}}""";
        const string thinks = """{"model":"m","choices":[{"message":{"role":"assistant","content":"","reasoning_content":"用户说"},"finish_reason":"length"}],"usage":{"prompt_tokens":5,"completion_tokens":8}}""";
        const string silent = """{"model":"m","choices":[{"message":{"role":"assistant","content":""},"finish_reason":"length"}],"usage":{"prompt_tokens":5,"completion_tokens":8}}""";
        static (int, string) Bad(int code, string why) => (code, new JsonObject { ["error"] = new JsonObject { ["message"] = why } }.ToJsonString());

        HttpListener listener = null;
        int port = 0;
        for (int i = 0; listener == null; i++)
        {
            port = Random.Shared.Next(20000, 60000);
            var l = new HttpListener();
            l.Prefixes.Add($"http://127.0.0.1:{port}/");
            try { l.Start(); listener = l; } catch (HttpListenerException) when (i < 50) { }
        }
        _ = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                HttpListenerContext c;
                try { c = await listener.GetContextAsync(); } catch (Exception) { return; }
                var body = JsonNode.Parse(new StreamReader(c.Request.InputStream, Encoding.UTF8).ReadToEnd());
                lock (asked) asked.Add(body);
                var (code, text) = server(body);
                c.Response.StatusCode = code;
                c.Response.OutputStream.Write(Encoding.UTF8.GetBytes(text));
                c.Response.Close();
            }
        });
        Task<(bool ok, string text, ThinkingSwitch found)> Find(ThinkingSwitch now, Func<JsonNode, (int, string)> how)
        {
            asked.Clear();
            server = how;
            return ModelApi.FindSwitchAsync(new ModelProfile { Name = "甲", BaseUrl = $"http://127.0.0.1:{port}/v1", ApiKey = "k", Model = "m", ThinkingParam = now.Param, EffortStyle = now.Effort }, default);
        }
        static bool Off(JsonNode b) => (string)b["thinking"]?["type"] == "disabled";

        var r = await Find(openai, _ => (200, quiet));
        Check(r.ok && r.found == openai && asked.Count == 1 && r.text.Contains("回复「好」"), "记着的写法管用：只发一句，不多花");
        r = await Find(openai, b => (200, Off(b) ? quiet : thinks));
        Check(r.ok && r.found == glm && asked.Count == 2 && !r.text.Contains("无法关闭"), "叫它别想它还想（智谱那类）：换一种写法就认出来了");
        r = await Find(openai, b => (200, Off(b) ? quiet : silent));
        Check(r.found == glm, "…不说自己想了、只是字数用光一个字没答的，也看得出来");
        r = await Find(glm, b => b["thinking"] != null ? Bad(400, "Unknown parameter: 'thinking'") : (200, quiet));
        Check(r.ok && r.found == openai, "接口不认 thinking：不报错给他看，换一种");
        r = await Find(openai, b => b["reasoning_effort"] != null || b["thinking"] != null ? Bad(400, "Extra inputs are not permitted") : b["enable_thinking"] == null ? Bad(400, "parameter.enable_thinking must be set to false for non-streaming calls") : (200, quiet));
        Check(r.ok && r.found == new ThinkingSwitch(false, ThinkingSwitch.Enable), "只认 enable_thinking 的（百炼）：也认得出来");
        r = await Find(openai, b => b.AsObject().Any(x => x.Key is "thinking" or "reasoning_effort" or "enable_thinking") ? Bad(422, "不支持的参数") : (200, quiet));
        Check(r.ok && r.found == ThinkingSwitch.Plain, "多带一样都报错的：什么都不带");
        r = await Find(glm, b => b["thinking"] != null ? Bad(400, "该模型不支持关闭思考") : (200, thinks));
        Check(r.ok && !r.found.Param && asked.Count == 4 && r.text.Contains("无法关闭") && !r.text.Contains("回复「"), "天生要想的（关它会报错）：用不报错的那种，跟他说一声：" + r.text);

        r = await Find(glm, _ => Bad(400, "invalid_api_key"));
        Check(!r.ok && asked.Count == 1, "400 已明确密钥错误时不重复试");
        r = await Find(glm, _ => Bad(422, "rate_limit_exceeded"));
        Check(!r.ok && asked.Count == 1, "422 明确限流时不重复试");
        r = await Find(glm, _ => Bad(401, "无效的令牌"));
        Check(!r.ok && r.found == glm && asked.Count == 1 && r.text.Contains("401"), "密钥不对：换写法没用，只试一次，写法不动");
        r = await Find(glm, _ => Bad(429, "访问量过大"));
        Check(!r.ok && r.found == glm && asked.Count == 1, "限流：不接着撞");
        r = await Find(glm, _ => Bad(400, "模型不存在"));
        Check(!r.ok && r.found == glm && asked.Count == 4 && r.text.Contains("模型不存在"), "怎么写都不行的：说的是接口给的原因，写法不动");
        r = await Find(openai, b => b["reasoning_effort"] != null ? (200, thinks) : Bad(429, "访问量过大"));
        Check(r.ok && r.found == openai && asked.Count == 2 && !r.text.Contains("无法关闭"), "通了、再试时被限流：算通，不乱说关不掉");

        // 关不掉思考的模型：她说短话时字数全被想光，正文是空的
        async Task<ChatResult> Say(string model, Func<JsonNode, (int, string)> how, int max = 300, string level = "off")
        {
            asked.Clear();
            server = how;
            using var client = new DeepSeekClient(() => new LolisConfig { ApiBaseUrl = $"http://127.0.0.1:{port}/v1", ApiKey = "k", Model = model, MaxTokens = max, ThinkingLevel = level });
            return await client.SendAsync(new List<Msg> { Msg.User("说一句") }, null, CancellationToken.None);
        }
        static int Room(JsonNode b) => (int)b["max_tokens"];
        static string Line(string text, string end, int spent, int thoughts) => new JsonObject
        {
            ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = text }, ["finish_reason"] = end }),
            ["usage"] = new JsonObject { ["prompt_tokens"] = 100, ["completion_tokens"] = spent, ["completion_tokens_details"] = new JsonObject { ["reasoning_tokens"] = thoughts } },
        }.ToJsonString();
        (int, string) Thinker(JsonNode b) => (200, Room(b) < 1500 ? Line("", "length", Room(b), Room(b)) : Line("陪我聊几句嘛。", "stop", 900, 880));
        var said = await Say("想得多", Thinker);
        Check(said.Message.Content == "陪我聊几句嘛。" && asked.Count == 2 && Room(asked[0]) == 300 && Room(asked[1]) == ThinkRoom.Least, "字数全被想光、一个字没说：多留地方再问一次，说得出来", $"{said.Message.Content} {asked.Count}");
        Check(said.Usage.Prompt == 200 && said.Usage.Completion == 1200 && said.Usage.Reasoning == 1180, "两回花的都记账", $"{said.Usage.Prompt} {said.Usage.Completion} {said.Usage.Reasoning}");
        said = await Say("想得多", Thinker);
        Check(said.Message.Content.Length > 0 && asked.Count == 1 && Room(asked[0]) == ThinkRoom.Least, "以后直接多留，只问一次");
        await Say("想得多", Thinker, max: 8192);
        Check(asked.Count == 1 && Room(asked[0]) == 8192, "本来就给得够的不动");
        await Say("一直想", b => (200, Line("", "length", Room(b), Room(b))));
        Check(asked.Count == 2, "多给了还是想光：不再接着问");
        said = await Say("说半句", b => (200, Room(b) < 1500 ? Line("陪我聊", "length", 300, 296) : Line("陪我聊几句嘛。", "stop", 400, 390)));
        Check(said.Message.Content == "陪我聊几句嘛。" && asked.Count == 2, "想到只剩几个字、说了半句的也算");
        said = await Say("话多", b => (200, Line("说个没完", "length", 300, 0)));
        Check(said.Message.Content == "说个没完" && asked.Count == 1, "没想、只是话多：照原来的，不重问");
        said = await Say("不想说", b => (200, Line("", "stop", 1, 0)));
        Check(said.Message.Content.Length == 0 && asked.Count == 1, "她自己不想说：不追着问");
        await Say("要想", b => (200, Line("", "length", Room(b), Room(b))), level: "high");
        Check(asked.Count == 1, "本来就让它想的不归这里管");
        listener.Close();

        static JsonObject Sent(string effort, string level) => DeepSeekClient.BuildBody(new LolisConfig { Model = "m", ThinkingLevel = level, ThinkingParam = false, EffortStyle = effort }, new List<Msg> { Msg.User("x") }, null);
        Check((bool)Sent(ThinkingSwitch.Enable, "off")["enable_thinking"] == false && (bool)Sent(ThinkingSwitch.Enable, "high")["enable_thinking"] && !Sent(ThinkingSwitch.Enable, "high").ContainsKey("reasoning_effort")
            && !Sent("openai", "off").ContainsKey("enable_thinking"), "认出来以后：聊天照这种写法发");
        Check(ThinkingSwitch.ToTry(new(true, "deepseek")).SequenceEqual(new ThinkingSwitch[] { new(true, "deepseek"), openai, new(false, ThinkingSwitch.Enable), ThinkingSwitch.Plain }), "关着时发出去一样的只试一次，先试记着的");
    }
}
