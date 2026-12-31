using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Expression;
using LolisChat.Features.Companion;
using LolisChat.Features.Life;
using LolisChat.Features.Dialogue;
using LolisChat.Features.Memory;
using LolisChat.Kernel;

/// <summary>12-08 代码审查修的那些问题，和备用线路。</summary>
internal static class ReviewTests
{
    private static JsonElement J(string s) => JsonDocument.Parse(s).RootElement;
    private static string Args(object o) => JsonSerializer.Serialize(o, JsonOptions.Data);

    /// <summary>按域名决定怎么回的假接口。</summary>
    private sealed class FakeNet : HttpMessageHandler
    {
        public Func<string, HttpResponseMessage> On;
        public readonly List<string> Hosts = new List<string>();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            lock (Hosts) Hosts.Add(r.RequestUri.Host);
            return Task.FromResult(On(r.RequestUri.Host));
        }
        public static HttpResponseMessage Say(string text, string mime = "application/json") => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(mime == "application/json" ? "{\"model\":\"m\",\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"" + text + "\"}}],\"usage\":{\"prompt_tokens\":10}}" : text, Encoding.UTF8, mime),
        };
        public static HttpResponseMessage Code(int code) => new HttpResponseMessage((HttpStatusCode)code) { Content = new StringContent("no") };
    }

    public static async Task Run(Action<bool, string> check)
    {
        string dir = Path.Combine(Path.GetTempPath(), "lolis-review-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            await Lines(check);
            await PaintCheck(check);
            Keys(check, Path.Combine(dir, "keys"));
            Look(check, dir);
            check(BubbleHold.Ticks(50, 60) == 300 && BubbleHold.Ticks(400, 60) == 400 && BubbleHold.Ticks(50, 0) == 50 && BubbleHold.Ticks(50, 1e9) == 18000, "气泡停留：拉到设置的秒数，长句照 VPet 的，0 不改");
            Files(check, dir);
            Config(check, dir);
            await Tools(check, dir);
            await Talk(check, dir);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    // ---------------- 绘画接口的连通测试 ----------------

    /// <summary>本机小服务：回一次就关。返回根地址。</summary>
    private static string ServeOnce(string status, string body)
    {
        var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        l.Start();
        _ = Task.Run(async () =>
        {
            using var c = await l.AcceptTcpClientAsync();
            l.Stop();
            var s = c.GetStream();
            await s.ReadAsync(new byte[4096]);
            byte[] b = Encoding.UTF8.GetBytes(body);
            await s.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Length: {b.Length}\r\nConnection: close\r\n\r\n"));
            await s.WriteAsync(b);
        });
        return $"http://127.0.0.1:{((IPEndPoint)l.LocalEndpoint).Port}/v1";
    }

    private static async Task PaintCheck(Action<bool, string> check)
    {
        Console.WriteLine("[绘画接口] 连通测试分得清是地址、密钥还是模型不对");
        HttpClient.DefaultProxy = new WebProxy();   // 测试只连本机，别走系统代理
        async Task<(bool ok, string text)> Try(string status, string body) => await ModelApi.CheckModelAsync(ServeOnce(status, body), "k", "gpt-image-x", default);
        var r = await Try("200 OK", "{\"data\":[{\"id\":\"gpt-image-x\"},{\"id\":\"b\"}]}");
        check(r.ok && r.text.StartsWith("已连通") && r.text.Contains("gpt-image-x"), "都对：" + r.text);
        r = await Try("200 OK", "{\"data\":[{\"id\":\"b\"}]}");
        check(!r.ok && r.text.Contains("模型列表里没有") && !r.text.Contains("密钥") && r.text.Contains("抓取模型"), "模型不在列表里：" + r.text);
        r = await Try("200 OK", "{\"data\":[]}");
        check(r.ok && r.text.Contains("试画一张"), "列表是空的：" + r.text);
        r = await Try("401 Unauthorized", "{\"error\":{\"message\":\"无效的令牌\"}}");
        check(!r.ok && r.text.Contains("密钥没有通过验证") && r.text.Contains("无效的令牌"), "密钥不对：" + r.text);
        r = await Try("401 Unauthorized", "");
        check(!r.ok && r.text.EndsWith("HTTP 401"), "报错没说明：" + r.text);
        r = await Try("404 Not Found", "<html>nginx</html>");
        check(!r.ok && r.text.Contains("地址可能填错了") && !r.text.Contains("<"), "路径不对：" + r.text);
        r = await Try("200 OK", "<!doctype html><html></html>");
        check(!r.ok && r.text.Contains("不是接口数据"), "回的是网页：" + r.text);
        r = await Try("502 Bad Gateway", "");
        check(!r.ok && r.text.Contains("接口出错"), "接口挂了：" + r.text);
        var free = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        free.Start(); int port = ((IPEndPoint)free.LocalEndpoint).Port; free.Stop();
        r = await ModelApi.CheckModelAsync($"http://127.0.0.1:{port}/v1", "k", "m", default);
        check(!r.ok && r.text.StartsWith("测试未通过"), "连不上：" + r.text);
    }

    // ---------------- 密钥加密存放 ----------------

    private static void Keys(Action<bool, string> check, string dir)
    {
        Console.WriteLine("[密钥] 文件里是加密的，内存里是原文；旧文件自动换");
        Directory.CreateDirectory(dir);
        string P(string f) => Path.Combine(dir, f);
        string enc = Secret.Protect(" sk-abc123 ");
        check(enc.StartsWith(Secret.Mark) && !enc.Contains("abc123") && Secret.Reveal(enc) == "sk-abc123", "加密再还原");
        check(Secret.Protect(enc) == enc && Secret.Protect("") == "" && Secret.Reveal("sk-plain\n") == "sk-plain" && Secret.Reveal(null) == "", "不重复加密；没加密的照样认");
        check(Secret.Reveal(Secret.Mark + "AAAA") == "" && Secret.Reveal(Secret.Mark + "不是编码") == "", "解不开当没填");

        new LolisConfig { ApiKey = "sk-abc123", Model = "m" }.Save(P("config.json"));
        check(!File.ReadAllText(P("config.json")).Contains("abc123") && LolisConfig.LoadOrCreate(P("config.json")).ApiKey == "sk-abc123", "config.json");
        var ms = ModelProfiles.Load(P("models.json"), new LolisConfig { ApiKey = "sk-abc123" });
        ms.Items[0].ApiKey = "sk-def456"; ms.Save(P("models.json"));
        check(!File.ReadAllText(P("models.json")).Contains("def456") && !File.ReadAllText(P("models.json.bak")).Contains("abc123")
            && ModelProfiles.Load(P("models.json"), null).Items[0].ApiKey == "sk-def456", "models.json 和它的备份");
        JsonFile.Patch(P("config.json"), ModelProfiles.ConfigPatch(ms.Items[0]));
        check(!File.ReadAllText(P("config.json")).Contains("def456") && LolisConfig.LoadOrCreate(P("config.json")).ApiKey == "sk-def456", "切档案写进 config.json 的也是加密的");

        string old = P("old"); Directory.CreateDirectory(old);
        string O(string f) => Path.Combine(old, f);
        File.WriteAllText(O("config.json"), "{\n  // 注释留着\n  \"ApiKey\": \"sk-abc123\",\n  \"Model\": \"m\"\n}");
        File.WriteAllText(O("config.json.before-lean"), "{\"ApiKey\":\"sk-abc123\"}");
        File.WriteAllText(O("models.json.bad-1"), "{\"items\":[{\"apiKey\":\"sk-abc123\"},{\"apiKey\":\"\"},{\"apiKey\":\"sk-def456\"");
        File.WriteAllText(O("paint.key"), "sk-abc123\n");
        File.WriteAllText(O("other.json"), "{\"ApiKey\":\"sk-abc123\"}");
        var done = Secret.ProtectFolder(old);
        string now = File.ReadAllText(O("config.json"));
        check(done.Count == 4 && now.Contains("// 注释留着") && now.Contains("\"Model\": \"m\""), "旧文件换成加密的，别的内容不动：" + string.Join("、", done));
        check(Directory.GetFiles(old).Where(x => !x.EndsWith("other.json")).All(x => !File.ReadAllText(x).Contains("sk-")) && File.ReadAllText(O("other.json")).Contains("sk-abc123"), "备份、坏掉的那份也换了，无关文件不碰");
        check(Secret.ReadFile(O("paint.key")) == "sk-abc123" && Secret.ReadFile(O("没有.key")) == "" && Secret.ProtectFolder(old).Count == 0, "再跑一遍没有要改的");
        Secret.WriteFile(O("tavily.key"), "# 说明\ntvly-abcdefghijklmnopqrst\nendpoint = https://x.test/search");
        SearchWebTool.LoadKey(new[] { O("tavily.key") }, out string tk, out string ep);
        check(tk == "tvly-abcdefghijklmnopqrst" && ep == "https://x.test/search", "联网搜索的密钥文件整份加密，照样认出密钥和接口");
    }

    // ---------------- 框一块屏幕给她看 ----------------

    private static void Look(Action<bool, string> check, string dir)
    {
        Console.WriteLine("[框屏幕] 指令后面能接话；画面说明只给她看");
        var c = LolisChat.Features.Abilities.SlashConfig.Default();
        string Rest(string s) => c.Match(s, out string r)?.Action == "look" ? r : null;
        check(Rest("/看") == "" && Rest("／6") == "" && Rest("/看 这个报错 ABC 什么意思") == "这个报错 ABC 什么意思" && Rest("/看这个") == "这个" && Rest("/6 这个") == "这个", "单独用、接一句话都行");
        check(Rest("/60") == null && Rest("看这个") == null && c.Match("/2 顺便看看", out _) == null && c.Match("/3", out string r3).Plan()[0].Action == "screenshot" && r3 == "", "别的指令还是只认整句");
        c.Commands.RemoveAll(x => x.Action == "look");
        c.Commands.Add(new LolisChat.Features.Abilities.SlashCommand { Names = new List<string> { "/6" }, Action = "run", Run = "x" });
        var back = c.Commands.FirstOrDefault(x => x.Id == "look");
        check(c.EnsureBuiltins() && (back = c.Commands.FirstOrDefault(x => x.Id == "look")) != null && back.Names.Single() == "/看" && !c.EnsureBuiltins(), "旧的 slash.json 自动补上，不抢他占用的名字");
        c.Enabled = false;
        check(c.Match("/看 这个", out _) == null, "关了就不拦");

        string note = LookNote.Compose("弹窗写着［错误］\n404 " + new string('长', 600), "screenshots\\看_1.png");
        check(!note.Contains('\n') && note.Length < 520 && note.IndexOf('］') == note.Length - 1 && note.Contains("see_image screenshots\\看_1.png"), "说明是一行，画面里的方括号不会截断它");
        check(LookNote.Short("什么意思\n" + note) == "什么意思\n［给她看了一块屏幕］" && LookNote.Short("平常的话［注］") == "平常的话［注］", "聊天记录里收成一句");
        check(LookNote.Ask("").Contains("只说画面") && !LookNote.Ask("").Contains("这句话") && LookNote.Ask("好看吗").Contains("「好看吗」"), "给看图模型的话");
        var seen = ChatLog.Visible(new[] { Msg.User("［实况 12-08］\n看这个\n" + note), Msg.Assistant("哇") });
        check(seen.Count == 2 && seen[0].IsUser && seen[0].Text == "看这个\n［给她看了一块屏幕］", "算他说的话，不当系统消息");
    }

    // ---------------- 备用线路 ----------------

    private static async Task Lines(Action<bool, string> check)
    {
        Console.WriteLine("[备用线路] 主线路实在不通才切、过一阵再试、通了换回来");
        var main = new LolisConfig { ApiBaseUrl = "https://main.test", ApiKey = "k1", Model = "a", Profile = "中转", MaxTokens = 77 };
        var bak = new ModelProfile { Name = "官方", BaseUrl = "https://bak.test", ApiKey = "k2", Model = "b", ThinkingParam = true, EffortStyle = "deepseek" };
        var now = new DateTime(2026, 12, 8, 12, 0, 0);
        var states = new List<LineGuard.Line>();
        var net = new FakeNet();
        LineGuard line = null;
        LolisConfig used = null;
        void Fresh(bool backup = true)
        {
            line = new LineGuard { Backup = c => backup ? used = c.With(bak) : null, Clock = () => now, Wait = (_, __) => Task.CompletedTask };
            states.Clear(); net.Hosts.Clear();
            line.Changed += states.Add;
            DeepSeekClient.Line = line;
        }
        var client = new DeepSeekClient(() => main, net);
        Task<ChatResult> Send(CancellationToken ct = default) => client.SendAsync(new List<Msg> { Msg.User("在吗") }, null, ct);
        async Task<Exception> Fails(CancellationToken ct = default) { try { await Send(ct); return null; } catch (Exception ex) { return ex; } }
        try
        {
            Fresh();
            int drop = 1;
            net.On = h => h == "main.test" && drop-- > 0 ? throw new HttpRequestException("reset") : FakeNet.Say(h);
            var r = await Send();
            check(r.Message.Content == "main.test" && r.Profile == "中转" && net.Hosts.Count == 2 && states.Count == 0 && line.Text() == null, "抖一下：原地再试就好，不切");

            Fresh();
            net.On = h => h == "main.test" ? throw new HttpRequestException("SSL", new System.Net.Sockets.SocketException(10054)) : FakeNet.Say(h);
            r = await Send();
            check(r.Message.Content == "bak.test" && r.Profile == "官方" && net.Hosts.Count(h => h == "main.test") == 3, "连着三次不通：这次走备用，记账记备用那份");
            check(used.ApiKey == "k2" && used.Model == "b" && used.EffortStyle == "deepseek" && used.MaxTokens == 77 && main.ApiKey == "k1", "备用只换接口，别的参数照旧，主配置不动");
            check(states.SequenceEqual(new[] { LineGuard.Line.Backup }) && line.Text() == "「中转」12:00 起无法连接（连接被重置），暂时使用「官方」", "状态：" + line.Text());
            net.Hosts.Clear(); now = now.AddMinutes(4); await Send();
            check(net.Hosts.SequenceEqual(new[] { "bak.test" }), "5 分钟内直接走备用，不让他等");
            net.Hosts.Clear(); now = now.AddMinutes(2); await Send();
            check(net.Hosts[0] == "main.test" && net.Hosts.Last() == "bak.test" && states.Count == 1, "到点再试主线路，还不通继续用备用，不重复通知");
            net.Hosts.Clear(); now = now.AddMinutes(9); await Send();
            check(net.Hosts.SequenceEqual(new[] { "bak.test" }), "第二次隔 10 分钟");
            net.On = h => FakeNet.Say(h); now = now.AddMinutes(2); r = await Send();
            check(r.Message.Content == "main.test" && line.Current == LineGuard.Line.Ok && line.Text() == null && states.Last() == LineGuard.Line.Ok, "主线路通了就换回来");

            foreach (int code in new[] { 500, 503, 429 })
            {
                Fresh(); net.On = h => h == "main.test" ? FakeNet.Code(code) : FakeNet.Say(h);
                check((await Send()).Message.Content == "bak.test", "接口报 " + code + " → 备用");
            }
            foreach (int code in new[] { 400, 401, 402, 403 })
            {
                Fresh(); net.On = h => h == "main.test" ? FakeNet.Code(code) : FakeNet.Say(h);
                check((await Fails())?.Message.Contains("API " + code) == true && net.Hosts.Count == 1, "接口报 " + code + " → 直接报错，不切");
            }
            Fresh(); net.On = h => h == "main.test" ? FakeNet.Say("<html>维护中</html>", "text/html") : FakeNet.Say(h);
            check((await Send()).Message.Content == "bak.test", "返回网页不是接口数据 → 备用");

            Fresh(); net.On = h => throw new HttpRequestException("断网");
            var ex2 = await Fails();
            check(ex2 is HttpRequestException && ex2.Message.Contains("「中转」无法连接") && ex2.Message.Contains("备用「官方」也无法连接") && line.Current == LineGuard.Line.Down, "都不通：说清楚两条都试过");
            net.Hosts.Clear(); net.On = h => FakeNet.Say(h); r = await Send();
            check(r.Message.Content == "main.test" && line.Current == LineGuard.Line.Ok, "都不通之后，下一次照样先试主线路");

            Fresh(backup: false); net.On = h => throw new HttpRequestException("断网");
            check((await Fails())?.Message == "「中转」无法连接（断网）" && line.Text().Contains("没有设置备用线路"), "没设备用：直接报主线路的错");

            Fresh(); using (var cts = new CancellationTokenSource())
            {
                net.On = h => { cts.Cancel(); throw new OperationCanceledException(cts.Token); };
                check(await Fails(cts.Token) is OperationCanceledException && net.Hosts.Count == 1 && states.Count == 0, "他叫停的不算断线");
            }
            Fresh(); net.On = h => h == "main.test" ? throw new HttpRequestException("x") : FakeNet.Say(h);
            await Send(); line.Reset(); net.Hosts.Clear(); net.On = h => FakeNet.Say(h); await Send();
            check(net.Hosts.SequenceEqual(new[] { "main.test" }), "换档案 / 测通之后马上回主线路");

            // 流式：没出字可以换，出了字不换
            HttpResponseMessage Sse(Stream s) => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(s) };
            string ok = "data: {\"choices\":[{\"delta\":{\"content\":\"好\"}}]}\n\ndata: [DONE]\n\n";
            Fresh(); net.On = h => h == "main.test" ? throw new HttpRequestException("x") : Sse(new MemoryStream(Encoding.UTF8.GetBytes(ok)));
            var got = new StringBuilder();
            r = await client.SendStreamAsync(new List<Msg> { Msg.User("x") }, null, default, d => got.Append(d));
            check(got.ToString() == "好" && r.Profile == "官方", "流式也能走备用");
            Fresh(); net.On = h => Sse(new Broken("data: {\"choices\":[{\"delta\":{\"content\":\"说到一半\"}}]}\n\n"));
            got.Clear(); Exception cut = null;
            try { await client.SendStreamAsync(new List<Msg> { Msg.User("x") }, null, default, d => got.Append(d)); } catch (Exception ex) { cut = ex; }
            check(cut is IOException && got.ToString() == "说到一半" && net.Hosts.Count == 1, "已经出字了就不换线路重来");
        }
        finally { DeepSeekClient.Line = null; client.Dispose(); }
        check(BubbleReplayLogic.IsNoise("（线路：「中转」连不上）", null, null), "线路提示不当成她说的话");
        check(!JsonSerializer.Serialize(new ModelProfiles { Items = { bak }, Current = "官方" }).Contains("CurrentProfile") && !JsonSerializer.Serialize(main).Contains("ChatEndpoint"), "算出来的字段不写进文件（密钥不多存一份）");
        var book = new UsageBook(new[] { "." }, new Pricing(null, 7) { ProfileLookup = n => n == "g" ? new ModelProfile { Name = "g", PriceMiss = 1, PriceOut = 1, Currency = "CNY" } : null });
        check(Math.Abs(book.CostCny(new ChatResult { Model = "gemini", Profile = "g", Usage = new Usage { Prompt = 1000000 } }, now) - 1) < 1e-6, "工作台实时花费按档案价格算");
    }

    /// <summary>读完给定内容就断线的流。</summary>
    private sealed class Broken : MemoryStream
    {
        public Broken(string s) : base(Encoding.UTF8.GetBytes(s)) { }
        public override int Read(Span<byte> b) => Position < Length ? base.Read(b) : throw new IOException("断了");
        public override ValueTask<int> ReadAsync(Memory<byte> b, CancellationToken ct = default) => Position < Length ? base.ReadAsync(b, ct) : throw new IOException("断了");
    }

    // ---------------- 存取文件 ----------------

    private static void Files(Action<bool, string> check, string dir)
    {
        Console.WriteLine("[存取] 被占用重试、坏了用备份、历史修复、档案不丢密钥");
        string p = Path.Combine(dir, "a.json");
        AtomicFile.Write(p, "1");
        var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.Read);
        var free = Task.Run(async () => { await Task.Delay(80); fs.Dispose(); });
        AtomicFile.Write(p, "2");
        free.Wait();
        check(File.ReadAllText(p) == "2" && !File.Exists(p + ".tmp"), "目标被占用一会儿：重试后写成");
        bool missing = false, stop = false;
        var watch = Task.Run(() => { while (!Volatile.Read(ref stop)) if (!File.Exists(p)) missing = true; });
        for (int i = 0; i < 60; i++) AtomicFile.Write(p, i.ToString());
        Volatile.Write(ref stop, true); watch.Wait();
        check(!missing, "换文件时没有「文件不存在」的空档（不会被别的线程当成要重建默认配置）");

        string mp = Path.Combine(dir, "memory.json");
        var mem = new MemoryStore(mp); mem.Add("core", "fact", "第一条"); mem.Add("core", "fact", "第二条");
        File.WriteAllBytes(mp, new byte[300]);   // 断电后常见的样子：全是 0
        var again = new MemoryStore(mp); again.Load();
        check(again.Live.Count == 1 && again.Live[0].Content == "第一条" && Directory.GetFiles(dir, "memory.json.bad-*").Length == 1, "记忆文件坏了：用上一版备份，坏的留着");

        string mo = Path.Combine(dir, "models.json");
        File.WriteAllText(mo, "{\"items\":[{\"name\":\"A\",\"apiKey\":\"KEY-A\"},{\"name\":\"B\",\"apiKey\":\"KEY-B\"},],}");
        check(ModelProfiles.Load(mo, new LolisConfig()).Items.Count == 2, "models.json 多个逗号也读得出");
        File.WriteAllText(mo, "{\"items\":[{\"name\":\"A\",\"apiKey\":\"KEY-A\"");
        var models = ModelProfiles.Load(mo, new LolisConfig());
        ModelProfiles.Load(mo, new LolisConfig());
        check(models.Items.Count == 2 && File.ReadAllText(mo).Contains("KEY-A") && Directory.GetFiles(dir, "models.json.bad-*").Length == 1, "真坏了：用上次读到的，不覆盖原文件，坏的只另存一份");

        var h = new HistoryStore(Path.Combine(dir, "h.json"));
        var call = new Msg { Role = "assistant", ToolCalls = new List<ToolCall> { new ToolCall { Id = "c1", Name = "x" }, new ToolCall { Id = "c2", Name = "y" } } };
        foreach (var m in new[]
        {
            Msg.User("［实况 12-07 周一 10:00］\n［系统·主动搭话｜静默 1 分钟，你自己开了口］"), Msg.User("在吗"), Msg.Assistant("在"),
            Msg.User("［系统·主动搭话｜静默 9 分钟，你自己开了口］"), Msg.Assistant("主人～"), Msg.Tool("zzz", "没主的"),
            Msg.User("编译一下"), call, Msg.Tool("c1", "好了"), Msg.User("［系统｜这会儿你想开口了｜这句不是他打的］"),
        }) h.Add(m);
        h.Save();
        var h2 = new HistoryStore(Path.Combine(dir, "h.json")); h2.LoadOrEmpty();
        check(string.Join(",", h2.Messages.Select(m => m.Role)) == "user,assistant,user,assistant,user,assistant,tool,tool"
            && h2.Messages[0].Content == "在吗" && h2.Messages[7].ToolCallId == "c2" && h2.Messages[7].Content.Contains("被中断"), "历史修复：空的系统消息去掉，没跑完的工具调用补上结果");
        check(h2.Repair() == 0, "修过的再修没有变化");

        var old = new MemoryStore(null); var e = old.Add("archive", "fact", "旧事"); e.Timestamp = DateTime.Now.AddDays(-40);
        old.Update(e.Id, "common"); old.Rebalance(DateTime.Now, new MemoryBudget());
        bool stay = e.Tier == MemoryTier.Common;
        old.Rebalance(DateTime.Now.AddDays(31), new MemoryBudget());
        check(stay && e.Tier == MemoryTier.Archive, "手动挪到常用的旧记忆不会马上退回去，一个月没用才退");
    }

    // ---------------- 热更新的配置、文字小工具 ----------------

    private static void Config(Action<bool, string> check, string dir)
    {
        Console.WriteLine("[配置] 没有就建、改了就重读、坏了沿用上一份");
        string p = Path.Combine(dir, "bubble.json");
        int changed = 0;
        var hot = new HotConfig<BubbleConfig>(p, BubbleConfig.LoadOrCreate, () => new BubbleConfig { AwaySeconds = 1 }, checkSeconds: 0);
        hot.Changed += (a, b) => { if (a.AwaySeconds != b.AwaySeconds) changed++; };
        void Write(string s, int day) { File.WriteAllText(p, s); File.SetLastWriteTimeUtc(p, new DateTime(2026, 1, day)); }
        check(hot.Value.AwaySeconds == 90 && File.ReadAllText(p).Contains("\"awaySeconds\": 90") && changed == 0, "没有文件：写一份默认的");
        Write("{ // 注释\n\"AwaySeconds\": 120, \"ignoreKeywords\": [\" 广告 \", \"\"], }", 1);
        check(hot.Value.AwaySeconds == 120 && hot.Value.IgnoreKeywords.Single() == "广告" && changed == 1, "改了就重读；注释、多余逗号、大小写都行；不合理的值修正");
        var same = hot.Value;
        check(ReferenceEquals(hot.Value, same), "没改就不重读");
        Write("{ \"awaySeconds\": ", 2);
        check(hot.Value.AwaySeconds == 120 && changed == 1, "改坏了：沿用上一份");
        Write("{ \"awaySeconds\": 60 }", 3);
        check(hot.Value.AwaySeconds == 60 && changed == 2, "改好了接着用新的");
        Write("坏的", 4);
        check(new HotConfig<BubbleConfig>(p, BubbleConfig.LoadOrCreate, () => new BubbleConfig { AwaySeconds = 1 }).Value.AwaySeconds == 1 && File.ReadAllText(p) == "坏的", "第一次就坏：用兜底值，不动他的文件");
        check(Txt.Folder(@"D:\画\小本子\") == "小本子" && Txt.Folder(@"D:\") == @"D:\" && Txt.Folder(null) == "", "文件夹叫什么：路径最后一段，盘符照原样");
        check(Txt.Brief(" 一\r\n二  三 ", 10) == "一 二 三" && Txt.Brief("一二三四", 2) == "一二…" && Txt.Cut(null, 3) == "" && Txt.WeekDay(new DateTime(2026, 12, 8)) == "周二", "并成一行、截短、周几");
    }

    // ---------------- 工具 ----------------

    private static async Task Tools(Action<bool, string> check, string dir)
    {
        Console.WriteLine("[危险命令] 参数怎么排都认，普通命令不打扰");
        var cc = new ConfirmConfig();
        foreach (var c in new[]
        {
            @"Remove-Item C:\x -Recurse -Force", @"Remove-Item -Recurse:$true C:\x", @"ri C:\x -r -fo", @"rm -r C:\x", "rm -rf x", "rm -fR x", "sudo rm --recursive x",
            @"rmdir /q /s C:\x", @"rd /s/q C:\x", @"del /q /s C:\x\*", @"cmd /c ""rd /q /s C:\x""", @"Get-ChildItem C:\x | Remove-Item -Force", @"gci x | % { rm $_ }",
            @"Get-Date -Format yyyy; Remove-Item C:\x -Recurse", @"git log --format=%H & rmdir /s /q C:\x", @"[IO.Directory]::Delete('C:\x', $true)", "python -c \"import shutil; shutil.rmtree('x')\"",
            @"robocopy C:\empty C:\x /MIR", "git push -f", "git push origin main --force", "git push --force-with-lease", "git push origin +main", "git -C x clean -xdf", "Format-Volume -DriveLetter D", "format d:", "npx rimraf dist",
        })
            check(cc.Match(c) != null, "问：" + c);
        foreach (var c in new[]
        {
            @"Remove-Item C:\x\a.txt -Force", "rm a.txt", "rm -f a.txt", "del a.txt", "git rm -r --cached x", "docker rm -f c", "git push", "git push -u origin main", "git clean -n",
            "Get-ChildItem -Recurse | Select-Object Name", "dir /s *.cs", "dotnet format src", "git log --format=%H", "Get-Date -Format yyyy-MM-dd", "npm run build", @"robocopy a b /E", "grep -r foo src", "Remove-Item x -Recurse:$false", "echo platform ready",
        })
            check(cc.Match(c) == null, "不问：" + c);

        Console.WriteLine("[文件工具] 编码、截断、参数容错");
        var gbk = Encoding.GetEncoding(936);
        string g = Path.Combine(dir, "a.bat");
        File.WriteAllBytes(g, gbk.GetBytes("@echo off\r\nset A=1\r\necho 中文提示\r\n"));
        var edit = new EditFileTool(() => dir);
        string r = await edit.ExecuteAsync(J(Args(new { path = g, old_text = "set A=1", new_text = "set A=二" })), default);
        check(gbk.GetString(File.ReadAllBytes(g)) == "@echo off\r\nset A=二\r\necho 中文提示\r\n" && r.Contains("GBK"), "改 GBK 文件：只动那一处，中文不毁");
        r = await edit.ExecuteAsync(J(Args(new { path = g, old_text = "set A=二", new_text = "set A=😀" })), default);
        check(r.StartsWith("没改") && gbk.GetString(File.ReadAllBytes(g)).Contains("set A=二"), "GBK 存不下的字：不改，说清楚");
        check((await new ReadFileTool(() => dir).ExecuteAsync(J(Args(new { path = g })), default)).Contains("3\techo 中文提示"), "读 GBK 文件不乱码");
        string b = Path.Combine(dir, "a.bin"); File.WriteAllBytes(b, new byte[] { 65, 0, 66, 255, 65 });
        r = await edit.ExecuteAsync(J(Args(new { path = b, old_text = "A", new_text = "C", replace_all = true })), default);
        check(r.StartsWith("没改") && File.ReadAllBytes(b)[0] == 65, "二进制不改");
        foreach (var enc in new Encoding[] { new UTF8Encoding(true), new UnicodeEncoding(false, true) })
        {
            string u = Path.Combine(dir, "u.txt"); File.WriteAllText(u, "一\r\n二", enc);
            await edit.ExecuteAsync(J(Args(new { path = u, old_text = "二", new_text = "三" })), default);
            check(File.ReadAllBytes(u).SequenceEqual(enc.GetPreamble().Concat(enc.GetBytes("一\r\n三"))), "编码和 BOM 保持原样：" + enc.WebName);
        }
        string cut = AgentLoop.Truncate("开头" + new string('x', 9000) + "[退出码 1]", 6000);
        check(cut.StartsWith("开头") && cut.EndsWith("[退出码 1]") && cut.Length < 6100, "长结果头尾都留：退出码还在");

        var mem = new MemoryStore(null);
        for (int i = 0; i < 12; i++) mem.Add("archive", "fact", "他喜欢第 " + i + " 件事");
        var reg = new ToolRegistry().Add(new RecallTool(mem)).Add(new RememberTool(mem));
        async Task<string> Call(string n, string a) => await reg.ExecuteAsync(new ToolCall { Name = n, Arguments = a }, default);
        check((await Call("recall", "{\"id\":\"12\"}")).Contains("#12") && (await Call("recall", "{\"id\":12.0}")).Contains("#12") && (await Call("recall", "{\"id\":\"#12\"}")).Contains("#12"), "编号写成 \"12\"、12.0、\"#12\" 都认");
        r = await Call("remember", "{\"action\":\"forget\",\"keywords\":\"他\"}");
        check(r.StartsWith("没删：命中 12 条") && mem.Live.Count == 12, "关键词太泛：一条都不删，列编号");
        check((await Call("remember", "{\"action\":\"forget\",\"keywords\":\"第 3 件\"}")).StartsWith("删了 1 条") && mem.Live.Count == 11, "命中少的照删");

        var pc = new PrivacyConfig();
        string a1 = Args(new { content = "url = \"http://x?token=abcdef12\"", password = "hunter22", n = 1 }), s1 = PrivacyGuard.ScrubJson(a1, pc);
        check(J(s1).GetProperty("content").GetString() == "url = \"http://x?token=[已隐去]\"" && J(s1).GetProperty("password").GetString() == "[已隐去]" && J(s1).GetProperty("n").GetInt32() == 1, "参数脱敏后还是合法 JSON");
        check(PrivacyGuard.ScrubJson("{ \"path\" : \"a.txt\" }", pc) == "{ \"path\" : \"a.txt\" }", "没有要隐去的：一个字节都不变");

        var cur = new LolisConfig { ApiBaseUrl = "https://relay.test", ApiKey = "r", Model = "gemini", Profile = "中转" };
        var ps = new[] { new ModelProfile { Name = "空的", Model = "deepseek-flash", BaseUrl = "https://x" }, new ModelProfile { Name = "官方", Model = "deepseek-flash", BaseUrl = "https://ds.test", ApiKey = "d" } };
        check(SeeImageTool.Route(cur, "deepseek-flash", ps).Profile == "官方" && SeeImageTool.Route(cur, "", ps) == cur && SeeImageTool.Route(cur, "qwen-vl", ps) is var q && q.Model == "qwen-vl" && q.ApiKey == "r", "看图：模型在哪份档案就走哪份");

        foreach (var (js, want) in new[] { ("{\"choices\":[]}", "接口没有返回内容"), ("{\"error\":{\"message\":\"余额不足\"}}", "余额不足") })
        {
            string msg = null; try { DeepSeekClient.ParseResponse(js); } catch (Exception ex) { msg = ex.Message; }
            check(msg?.Contains(want) == true, "空结果报人话：" + msg);
        }
        var parsed = DeepSeekClient.ParseResponse("{\"choices\":[{\"message\":{\"tool_calls\":[{\"id\":\"\",\"function\":{\"name\":\"x\",\"arguments\":{\"q\":1}}}]}}]}").Message.ToolCalls[0];
        check(parsed.Arguments == "{\"q\":1}" && parsed.Id.Length > 0, "参数给成对象、id 给空串也能用");
    }

    // ---------------- 说话 ----------------

    private static async Task Talk(Action<bool, string> check, string dir)
    {
        Console.WriteLine("[说话] 失败不留空消息、排队、开口欲不卡死、打分和聊天记录");
        var cfg = new LolisConfig { ApiKey = "k", ApiBaseUrl = "https://main.test" };
        var net = new FakeNet { On = _ => throw new HttpRequestException("断网") };
        var hist = new HistoryStore(null);
        var loop = new AgentLoop(new DeepSeekClient(() => cfg, net), new ToolRegistry(), hist, new PromptAssembler(() => "s"), null, () => cfg);
        hist.Add(Msg.User("早")); hist.Add(Msg.Assistant("早"));
        try { await loop.RunTurnAsync("长提示", "［实况］", default, "proactive-proactive", "［系统·主动搭话｜…］"); } catch { }
        check(hist.Messages.Count == 2, "搭话没成：历史里什么都不留");
        try { await loop.RunTurnAsync("在吗", null, default); } catch { }
        check(hist.Messages.Count == 3 && hist.Messages[2].Content == "在吗", "他说的那句没成：留着");

        var gate = new TaskCompletionSource();
        var slow = new AgentLoop(new DeepSeekClient(() => cfg, new FakeNet { On = _ => { gate.Task.Wait(); return FakeNet.Say("好"); } }), new ToolRegistry(), new HistoryStore(null), new PromptAssembler(() => "s"), null, () => cfg);
        var first = Task.Run(() => slow.RunTurnAsync("一", null, default));
        while (!slow.Busy) await Task.Delay(5);
        bool busy = false; try { await slow.RunTurnAsync("二", null, default); } catch (AgentBusyException) { busy = true; }
        var second = slow.RunTurnAsync("三", null, default, wait: true);
        bool waited = !second.IsCompleted && !slow.IdleAsync().IsCompleted;
        gate.SetResult();
        check(busy && waited && await first == "好" && await second == "好", "忙的时候：默认报忙，wait 就排着等");

        var drive = new SpeakDrive(); var dc = new DriveConfig();
        bool free = false;
        drive.AddRate(() => { free = Task.Run(() => drive.Bump(1)).Wait(2000); return 1; });
        drive.Step(new DateTime(2026, 12, 8, 12, 0, 0), dc); drive.Step(new DateTime(2026, 12, 8, 12, 1, 0), dc);
        check(free, "算倍率时不占锁：别的线程照样能动开口欲（以前会和界面线程互相等死）");

        var hs = new List<Msg> { Msg.User("在吗"), Msg.Assistant("在呢，主人。"), Msg.User("［系统·主动搭话｜…］"), Msg.Assistant("…") };
        check(ScoredLine.LastFrom(hs).Text == "在呢，主人。", "/5 不会打到「…」头上");
        string md = SpeechNotebook.InsertScore("# 本\n", DateTime.Now, 3, "原话", new ScoredLine { Kind = "主动搭话", Time = "21:55", Foreground = "chrome" }.Situation());
        check(SpeechNotebook.Guidance(md, null) == "" && SpeechNotebook.Guidance(SpeechNotebook.InsertScore(md, DateTime.Now, 2, "原话", "太端着"), null) == "他嫌过的地方：太端着。", "低分的处境不当成毛病，他写的理由才算");
        var ops = new List<ActOption> { new ActOption { Name = "写代码" }, new ActOption { Name = "写代码LV10" } };
        check(SelfCareLogic.ParsePick(ops, 1, "那就去写代码LV10吧").Name == "写代码LV10" && SelfCareLogic.ParsePick(ops, 1, "去写代码吧").Name == "写代码", "挑活：名字互相包含时取最长的");
        check(ChatLog.Visible(new[] { Msg.User("[1,2,3] 怎么排序"), Msg.User("［注］记得带伞"), Msg.User("［系统·定点搭话｜23:00］"), Msg.User("［自理］挑一件") }).Count == 2, "他打的方括号开头的话照样显示，系统消息不显示");
    }
}
