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
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.Time;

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
            return ModelApi.FindSwitchAsync(new ModelProfile { Name = "甲", BaseUrl = $"http://127.0.0.1:{port}/v1", ApiKey = "k", Model = "m", ThinkingParam = now.Param, EffortStyle = now.Effort, AlwaysThinks = now.Always }, default);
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
        Check(r.ok && r.found == new ThinkingSwitch(false, "openai", Always: true) && asked.Count == 5 && r.text.Contains("无法关闭") && !r.text.Contains("回复「")
            && (string)asked[4]["reasoning_effort"] == "low" && asked[4]["thinking"] == null, "天生要想的（关它会报错）：用不报错的那种，记成关不掉、改发最低一档，跟他说一声：" + r.text);
        r = await Find(r.found, b => b["thinking"] != null ? Bad(400, "该模型不支持关闭思考") : (200, thinks));
        Check(r.found.Always && asked.Count == 5, "记着关不掉的再测一次：还是关不掉");
        r = await Find(r.found, b => (200, Off(b) ? quiet : thinks));
        Check(r.found == glm, "…服务商改了、关得掉了：不再记着");
        r = await Find(new(true, "openai", true), b => b["reasoning_effort"] == null ? Bad(429, "访问量过大") : (200, thinks));
        Check(r.ok && r.found == new ThinkingSwitch(true, "openai", true), "…没试完就被限流：以前记着的照旧");
        r = await Find(glm, b => (string)b["reasoning_effort"] == "low" ? Bad(400, "unknown reasoning_effort") : (200, thinks));
        Check(r.ok && !r.found.Always && r.text.Contains("无法关闭") && !r.text.Contains("最低档"), "关不掉、也不认最低一档：照原来的发，不说改了");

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
        async Task<ChatResult> Say(string model, Func<JsonNode, (int, string)> how, int max = 300, string level = "off", bool always = false)
        {
            asked.Clear();
            server = how;
            using var client = new DeepSeekClient(() => new LolisConfig { ApiBaseUrl = $"http://127.0.0.1:{port}/v1", ApiKey = "k", Model = model, MaxTokens = max, ThinkingLevel = level, ThinkingParam = true, EffortStyle = "openai", AlwaysThinks = always });
            return await client.SendAsync(new List<Msg> { Msg.User("说一句") }, null, CancellationToken.None);
        }
        static int Room(JsonNode b) => (int)b["max_tokens"];
        static bool Low(JsonNode b) => (string)b["reasoning_effort"] == "low" && (string)b["thinking"]?["type"] == "enabled";
        var watch = DeepSeekClient.Answers = new AnswerWatch { Main = () => new LolisConfig { ApiBaseUrl = $"http://127.0.0.1:{port}/v1", Model = "一直想" } };
        static string Line(string text, string end, int spent, int thoughts) => new JsonObject
        {
            ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = text }, ["finish_reason"] = end }),
            ["usage"] = new JsonObject { ["prompt_tokens"] = 100, ["completion_tokens"] = spent, ["completion_tokens_details"] = new JsonObject { ["reasoning_tokens"] = thoughts } },
        }.ToJsonString();
        (int, string) Thinker(JsonNode b) => (200, Room(b) < 1500 ? Line("", "length", Room(b), Room(b)) : Line("陪我聊几句嘛。", "stop", 900, 880));
        var said = await Say("想得多", Thinker);
        Check(said.Message.Content == "陪我聊几句嘛。" && asked.Count == 2 && Room(asked[0]) == 300 && Off(asked[0]) && Room(asked[1]) == ThinkRoom.Most && Low(asked[1]), "字数全被想光、一个字没说：多留地方再问一次，说得出来", $"{said.Message.Content} {asked.Count}");
        Check(said.Usage.Prompt == 200 && said.Usage.Completion == 1200 && said.Usage.Reasoning == 1180, "两回花的都记账", $"{said.Usage.Prompt} {said.Usage.Completion} {said.Usage.Reasoning}");
        said = await Say("想得多", Thinker);
        Check(said.Message.Content.Length > 0 && asked.Count == 1 && Room(asked[0]) == ThinkRoom.Most && Low(asked[0]), "以后头一次就给够、发最低一档，只问一次");
        await Say("档案里记着的", Thinker, always: true);
        Check(asked.Count == 1 && Room(asked[0]) == ThinkRoom.Most && Low(asked[0]), "档案里记着关不掉的：头一句就这样发，不用先白花一回");
        await Say("档案里记着的", Thinker, level: "high", always: true, max: 8192);
        Check(asked.Count == 1 && (string)asked[0]["reasoning_effort"] == "high", "…他自己选了思考档位的照他选的");
        await Say("想得多", Thinker, max: 9000);
        Check(asked.Count == 1 && Room(asked[0]) == 9000, "本来就给得够的不动");
        (int, string) Endless(JsonNode b) => (200, Line("", "length", Room(b), Room(b)));
        int struck = 0;
        watch.Struck += () => struck++;
        said = await Say("一直想", Endless);
        Check(asked.Count == 2 && said.ThoughtOut && said.Shortfall.Contains("思考"), "放宽了还是想光：不再接着问，说得出是没写完");
        await Say("一直想", Endless);
        Check(asked.Count == 1 && Room(asked[0]) == ThinkRoom.Most && struck == 0 && watch.Text() == null, "认得它以后：一次给够，还是想光也不再问");
        var small = ThinkRoom.For(new LolisConfig { ApiBaseUrl = "https://a.test", Model = "m", MaxTokens = 400, AlwaysThinks = true });
        var chat = ThinkRoom.For(new LolisConfig { ApiBaseUrl = "https://a.test", Model = "m", AlwaysThinks = true });
        Check(small.RequestTimeoutSeconds == ThinkRoom.Patience && chat.RequestTimeoutSeconds == 120 && chat.MaxTokens == 8192, "放宽了的多等一会儿；聊天本来就给得够，等多久照旧");
        await Say("别的模型", _ => (200, Line("好", "stop", 5, 0)));
        await Say("一直想", Endless);
        Check(struck == 1 && watch.Text() == "模型今天 3 次没写完回答：字数都用在思考上，建议换一个模型", "一天里连着三次（别的模型写成了不打断）：该告诉他了", watch.Text());
        await Say("一直想", _ => Bad(500, "忙"), always: true).ContinueWith(_ => { });
        Check(watch.Text().Contains(" 3 次"), "接口报错的不算没写完");

        await Say("不认低", b => (string)b["reasoning_effort"] == "low" ? Bad(400, "unknown reasoning_effort") : Thinker(b));
        Check(asked.Count == 3 && Low(asked[1]) && Off(asked[2]) && Room(asked[2]) == ThinkRoom.Most, "接口不认最低一档：照原来的写法重发，不报错", string.Join("\n", asked));
        said = await Say("不认低", b => (string)b["reasoning_effort"] == "low" ? Bad(400, "unknown reasoning_effort") : Thinker(b));
        Check(said.Message.Content.Length > 0 && asked.Count == 1 && Off(asked[0]) && Room(asked[0]) == ThinkRoom.Most, "…以后不带了，地方照样多留");
        said = await Say("放宽后断了", b => Room(b) < 1500 ? (200, Line("", "length", 300, 300)) : Bad(500, "忙"));
        Check(said.ThoughtOut && said.Usage.Completion == 300, "放宽那次没连上：前一次是通的，按没写完算、花的照记，不算线路断了");
        said = await Say("说半句", b => (200, Room(b) < 1500 ? Line("陪我聊", "length", 300, 296) : Line("陪我聊几句嘛。", "stop", 400, 390)));
        Check(said.Message.Content == "陪我聊几句嘛。" && asked.Count == 2, "想到只剩几个字、说了半句的也算");
        said = await Say("话多", b => (200, Line("说个没完", "length", 300, 0)));
        Check(asked.Count == 2 && Room(asked[1]) == ThinkRoom.Most && (string)asked[1]["thinking"]["type"] == "disabled" && said.Shortfall.Contains("半句"), "没想、写长了断在半句：也放宽再问一次，还是断的说得出来");
        await Say("话多", b => (200, Line("好", "stop", 5, 0)));
        Check(Room(asked[0]) == 300 && Off(asked[0]), "…它没多想，以后照平常发");
        said = await Say("不想说", b => (200, Line("", "stop", 1, 0)));
        Check(said.Message.Content.Length == 0 && asked.Count == 1 && !said.Unfinished, "她自己不想说：不追着问，也不算没写完");
        said = await Say("要想", Endless, level: "high");
        Check(asked.Count == 1 && said.ThoughtOut, "本来就让它想的不重问，照样认得出是想光了");
        var oldLine = DeepSeekClient.Line;
        try
        {
            DeepSeekClient.Line = new LineGuard { Wait = (_, _) => Task.CompletedTask };
            foreach (int error in new[] { 429, 500 })
            {
                DeepSeekClient.Line.Reset();
                try { await Say("重问失败" + error, b => Room(b) == 300 ? Thinker(b) : Bad(error, "模拟失败")); }
                catch (System.Net.Http.HttpRequestException) { }
                Check(asked.Count == 2, $"重问报 {error} 不触发线路层再次付费", asked.Count.ToString());
            }
        }
        finally { DeepSeekClient.Line = oldLine; }

        LolisConfig Short(string model) => new LolisConfig { ApiBaseUrl = $"http://127.0.0.1:{port}/v1", ApiKey = "k", Model = model, Profile = "模拟", MaxTokens = 300, ThinkingLevel = "off" };
        var words = new[] { Msg.User("短话") };
        {
            asked.Clear();
            var root = KTemp("首笔后取消");
            using var stop = new CancellationTokenSource();
            var ledger = new UsageLedger(root);
            using var client = new DeepSeekClient(() => Short("停止记账")) { Ledger = ledger, RetryTag = "probe" };
            server = Thinker;
            bool stopped = false;
            try { await client.SendAsync(words, null, stop.Token, stop.Cancel); }
            catch (OperationCanceledException) { stopped = true; }
            var rows = Directory.GetFiles(root, "*.jsonl").SelectMany(File.ReadLines).Select(s => JsonNode.Parse(s)).ToList();
            Check(stopped && asked.Count == 1 && rows.Count == 1 && (int)rows[0]["c"] == 300 && (string)rows[0]["tag"] == "probe",
                "首笔到达就叫停，已收到的用量和标签不丢", $"取消 {stopped}，请求 {asked.Count}，账 {rows.Count}");
        }

        foreach (bool fails in new[] { true, false })
        {
            asked.Clear();
            var cfg = Short("分笔" + fails);
            var root = KTemp("模拟用量" + fails);
            var price = new ModelProfile { BaseUrl = cfg.ApiBaseUrl, PriceOut = 3, Currency = "CNY" };
            var ledger = new UsageLedger(root) { Prices = _ => price };
            using var client = new DeepSeekClient(() => cfg) { Ledger = ledger };
            server = b =>
            {
                price.PriceOut = 8;
                return fails && Room(b) > 300 ? Bad(401, "拒绝") : Thinker(b);
            };
            try
            {
                var result = await client.SendAsync(words, null, CancellationToken.None);
                ledger.Record(result);
                Check(fails ? result.Unfinished && result.Usage.Completion == 300 : result.Usage.Completion == 1200, fails ? "重问被拒：按没写完算，不算线路断了" : "回给调用方的仍是合计用量");
            }
            catch (System.Net.Http.HttpRequestException) when (fails) { Check(false, "重问被拒：不该当成请求失败"); }
            var rows = Directory.GetFiles(root, "*.jsonl").SelectMany(File.ReadLines).Select(s => JsonNode.Parse(s)).ToList();
            Check(rows.Count == (fails ? 1 : 2) && (int)rows[0]["c"] == 300 && (double)rows[0]["pr"][2] == 3
                && (fails || (int)rows[1]["c"] == 900 && (double)rows[1]["pr"][2] == 8),
                fails ? "重问被拒仍记首笔，外层再记也不重复" : "各笔按发送价记录，不把合计重复入账", rows.Count.ToString());
        }

        try
        {
            asked.Clear();
            DeepSeekClient.Line = new LineGuard { Wait = (_, _) => Task.CompletedTask, Backup = _ => Short("模拟备用") };
            using var client = new DeepSeekClient(() => Short("模拟主线"));
            server = b => (string)b["model"] == "模拟主线" ? Bad(500, "模拟主线不可用") : Thinker(b);
            await client.SendAsync(words, null, CancellationToken.None);
            Check(asked.Count(b => (string)b["model"] == "模拟备用") == 1 && !asked.Any(b => Room(b) == ThinkRoom.Most), "已换备用不再扩容重问");
        }
        finally { DeepSeekClient.Line = oldLine; }

        foreach (var change in new[] { "换模型", "清空密钥", "重置线路", "停下" })
        {
            asked.Clear();
            var live = Short(change);
            var guard = new LineGuard { Wait = (_, _) => Task.CompletedTask };
            using var stop = new CancellationTokenSource();
            try
            {
                DeepSeekClient.Line = guard;
                using var client = new DeepSeekClient(() => live);
                server = b =>
                {
                    if (change == "重置线路") guard.Reset();
                    if (change == "换模型") { live = live.Copy(); live.Model = "另一份"; }
                    if (change == "清空密钥") { live = live.Copy(); live.ApiKey = ""; }
                    return Thinker(b);
                };
                try { await client.SendAsync(words, null, stop.Token, () => { if (change == "停下") stop.Cancel(); }); }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
                Check(asked.Count == 1, change + "后不再向旧模型重问", asked.Count.ToString());
            }
            finally { DeepSeekClient.Line = oldLine; }
        }

        foreach (var scene in new[] { "只剩一次", "够两次", "中途离线" })
        {
            asked.Clear();
            var model = new KModel();
            var config = Short(scene);
            var budget = new BudgetBook(null, new ManualClock(DateTime.Today.AddHours(10)), () => new BudgetSettings { SidePerDay = scene == "只剩一次" ? 1 : 2 });
            var muse = new MuseService(model, budget, _ => new MuseContext());
            server = b => { if (scene == "中途离线") model.Rest = "歇着"; return Thinker(b); };
            model.Next = () =>
            {
                var opt = model.Options.Last();
                using var client = new DeepSeekClient(() => config) { ReserveRetry = opt.ReserveRetry };
                var reply = client.SendAsync(words, null, CancellationToken.None, opt.OnSent).GetAwaiter().GetResult();
                return new ModelReply { Ok = true, Text = reply.Message.Content };
            };
            await muse.AskAsync(new MuseRequest("probe", "短句"));
            int count = scene == "够两次" ? 2 : 1;
            Check(asked.Count == count && budget.Used(CostKind.Side) == count, "重问预算与实际发送一致 " + scene,
                $"请求 {asked.Count} 次，预算占 {budget.Used(CostKind.Side)} 次");
        }

        {
            int refunds = 0;
            asked.Clear();
            using var stop = new CancellationTokenSource();
            using var client = new DeepSeekClient(() => Short("重问未发出")) { ReserveRetry = () => { stop.Cancel(); return () => refunds++; } };
            server = Thinker;
            try { await client.SendAsync(words, null, stop.Token); }
            catch (OperationCanceledException) { }
            Check(asked.Count == 1 && refunds == 1, "扩容占位后、发出前取消，退回且只退一次");
        }

        DeepSeekClient.Answers = null;
        listener.Close();

        static JsonObject Sent(string effort, string level) => DeepSeekClient.BuildBody(new LolisConfig { Model = "m", ThinkingLevel = level, ThinkingParam = false, EffortStyle = effort }, new List<Msg> { Msg.User("x") }, null);
        Check((bool)Sent(ThinkingSwitch.Enable, "off")["enable_thinking"] == false && (bool)Sent(ThinkingSwitch.Enable, "high")["enable_thinking"] && !Sent(ThinkingSwitch.Enable, "high").ContainsKey("reasoning_effort")
            && !Sent("openai", "off").ContainsKey("enable_thinking"), "认出来以后：聊天照这种写法发");
        var back = new LolisConfig().With(new ModelProfile { Name = "甲", BaseUrl = "https://a.test", Model = "m", AlwaysThinks = true });
        Check(back.AlwaysThinks && (bool)ModelProfiles.ConfigPatch(new ModelProfile { AlwaysThinks = true })["AlwaysThinks"] && !new ModelProfile().SameAs(new ModelProfile { AlwaysThinks = true }), "关不掉思考跟着档案走：切档、备用、存盘都带上");
        Check(ThinkingSwitch.ToTry(new(true, "deepseek")).SequenceEqual(new ThinkingSwitch[] { new(true, "deepseek"), openai, new(false, ThinkingSwitch.Enable), ThinkingSwitch.Plain }), "关着时发出去一样的只试一次，先试记着的");
    }

    /// <summary>没写完（到了输出上限）和她没话说要分得开：一轮对话、旁路请求、一天里连着几次。</summary>
    private static async Task UnfinishedTests()
    {
        Console.WriteLine("[没写完] 想光了、断在半句、真的没话说：三样分开");
        static Func<System.Net.Http.HttpResponseMessage> End(string text, string end) => () => new System.Net.Http.HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new System.Net.Http.StringContent(new JsonObject
            {
                ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = text }, ["finish_reason"] = end }),
                ["usage"] = new JsonObject { ["prompt_tokens"] = 100, ["completion_tokens"] = 8192 },
            }.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        async Task<(string reply, LolisChat.Core.TurnEnd end, TurnInfo told)> Turn(string text, string how)
        {
            var e = new Env();
            TurnInfo told = null;
            e.Events.TurnCompleted += t => told = t;
            e.Api.Script.Enqueue(End(text, how));
            string reply = await e.Agent.RunTurnAsync("在吗", null, CancellationToken.None);
            return (reply, e.Agent.LastEnd, told);
        }
        var r = await Turn("", "length");
        Check(r.reply.Length == 0 && r.end == TurnEnd.Unfinished && r.told.End == TurnEnd.Unfinished, "聊天想光了：说得出是没写完，不当成她不想说");
        r = await Turn("今天呀，我想和", "length");
        Check(r.reply == "今天呀，我想和" && r.end == TurnEnd.Unfinished, "断在半句：字留着，记成没写完");
        r = await Turn("", "stop");
        Check(r.reply.Length == 0 && r.end == TurnEnd.Done, "她真的没话说：照旧");
        r = await Turn("在呢", "stop");
        Check(r.end == TurnEnd.Done, "写完了：照旧");

        var model = new KModel { Next = () => new LolisChat.Kernel.Muse.ModelReply { Ok = false, Unfinished = true, Error = "断在半句", Text = "我想" } };
        var budget = new LolisChat.Kernel.Budget.BudgetBook(null, new LolisChat.Kernel.Time.ManualClock(new DateTime(2026, 12, 31, 10, 0, 0)), () => new LolisChat.Kernel.Budget.BudgetSettings { SidePerDay = 3 });
        var muse = new LolisChat.Kernel.Muse.MuseService(model, budget, _ => new LolisChat.Kernel.Muse.MuseContext());
        var m = await muse.AskAsync(new LolisChat.Kernel.Muse.MuseRequest("recap", "写几句"));
        Check(!m.Ok && m.Unfinished && !m.Silent && m.Tried && m.Text.Length == 0 && budget.Used(LolisChat.Kernel.Budget.CostKind.Side) == 1, "旁路请求没写完：不算写好，也不算她没出声；试过一次、次数不退");

        var now = new DateTime(2026, 12, 30, 23, 50, 0);
        var cfg = new LolisConfig { Model = "m", ThinkingLevel = "high" };
        var watch = new AnswerWatch { Clock = () => now, Main = () => cfg };
        int struck = 0;
        watch.Struck += () => struck++;
        ChatResult Of(string text, string end) => new ChatResult { Message = Msg.Assistant(text), FinishReason = end };
        watch.Note(cfg, Of("", "length")); watch.Note(cfg, Of("", "length"));
        watch.Note(cfg, Of("好", "stop"));
        watch.Note(cfg, Of("", "length")); watch.Note(cfg, Of("", "length"));
        Check(struck == 0 && watch.Text() == null, "中间写成过一次：重新数");
        now = now.AddMinutes(20);
        watch.Note(cfg, Of("", "length"));
        Check(struck == 0, "过了零点：重新数");
        watch.Note(cfg, Of("", "length")); watch.Note(cfg, Of("", "length"));
        Check(struck == 1 && watch.Text().Contains("思考档位"), "连着三次：提醒，开着思考的叫他调低档位", watch.Text());
        watch.Note(cfg, Of("半", "length"));
        Check(struck == 2 && watch.Text().Contains(" 4 次") && watch.Text().Contains("长度上限"), "还没说出口：再没写完就再排一次，原因按最近一次的");
        watch.Told();
        watch.Note(cfg, Of("", "length"));
        Check(struck == 2, "说过了：今天不再说");
        watch.Note(cfg, Of("好", "stop"));
        Check(watch.Text() != null, "后来写成了：设置页今天仍看得到");
        cfg = new LolisConfig { Model = "换一个" };
        Check(watch.Text() == null, "换了模型：收掉");
        Check(watch.Text() == null && "（模型今天 10 次没写完回答：字数都用在思考上，建议调低「思考档位」）".Length <= 36, "提示够短");
        // 「碰上过关不掉的」记在整个进程里：清掉，后面的测试用同一个模型名
        foreach (var f in typeof(ThinkRoom).GetFields(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static))
            if (f.GetValue(null) is System.Collections.Concurrent.ConcurrentDictionary<string, bool> met) met.Clear();
    }
}
