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
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.Time;
using LolisChat.Features.Abilities;
using LolisChat.Features.Dialogue;

/// <summary>工具、隐私、MCP、配置文件、斜杠指令、工作台项目。</summary>
internal static partial class Program
{
    private static void PrivacyTest()
    {
        Console.WriteLine("[隐私防护] 默认全线路，旧设置仍可只对中转站生效");
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        try
        {
            PrivacyConfig Read() => new SettingsStore(path, new ManualClock(new DateTime(2026, 1, 1))).Section<PrivacyConfig>().Value;
            Check(!Read().RelayOnly, "新装没有设置文件也保护受信线路");
            File.WriteAllText(path, """{"privacy":{}}""");
            Check(!Read().RelayOnly, "隐私空节使用新默认值");
            File.WriteAllText(path, """{"privacy":{"relayOnly":true,"blockImages":true}}""");
            Check(Read().RelayOnly && Read().BlockImages, "已明确只防中转站的用户保留原选择");
            File.WriteAllText(path, """{"privacy":{"relayOnly":false,"enabled":false}}""");
            Check(!Read().RelayOnly && !Read().Enabled, "已关隐私防护的用户不强开");
        }
        finally { File.Delete(path); }

        var pc = new PrivacyConfig { Words = new List<string> { "张小明" } };
        var g = new PrivacyGuard(() => pc);
        const string trusted = "https://api.deepseek.com/chat/completions";
        var sample = Msg.User("张小明");
        Check(!pc.RelayOnly && g.Filter(new[] { sample }, trusted)[0].Content != sample.Content
            && sample.Content == "张小明" && !g.BlockImagesFor(trusted), "新装：受信线路也遮隐私词，本地正文和传图开关不变");
        pc.RelayOnly = true;
        Check(!g.ActiveFor("https://api.deepseek.com/chat/completions") && g.ActiveFor("https://api.relay.example.com/chat/completions"), "官方不脱敏，中转站脱敏");
        Check(!g.ActiveFor("https://sub.api.openai.com/v1/chat/completions"), "信任域名的子域名也算信任");
        string raw = "key 是 sk-abcdEFGH1234567890abcd，password=hunter2pass，连 http://bob:pw123@proxy.local:7890 "
            + "出口 140.127.157.195，网关 192.168.1.1，假 IP 198.18.0.5，邮箱 a.b@example.com，手机 13812345678，"
            + "卡 4111 1111 1111 1111，我叫张小明。文件 history.before-reset-20261202-173911.json，commit 7f3e2a1";
        var orig = new Msg { Role = "user", Content = raw };
        var tc = new Msg { Role = "assistant", ToolCalls = new List<ToolCall> { new ToolCall { Id = "1", Name = "run", Arguments = "{\"cmd\":\"curl -H 'Authorization: Bearer abcdefghijklmnop1234'\"}" } } };
        var outp = g.Filter(new[] { orig, tc }, "https://api.relay.example.com/chat/completions");
        string s = outp[0].Content;
        Check(orig.Content == raw, "本地消息原样不动");
        Check(!s.Contains("sk-abcd") && !s.Contains("hunter2") && !s.Contains("pw123"), "密钥、密码、URL 里的账号密码换掉");
        Check(!s.Contains("140.127") && s.Contains("192.168.1.1") && s.Contains("198.18.0.5"), "公网 IP 换掉，局域网和假 IP 留着");
        Check(!s.Contains("example.com") && !s.Contains("13812345678") && !s.Contains("4111 1111"), "邮箱、手机、卡号换掉");
        Check(!s.Contains("张小明") && s.Contains("history.before-reset-20261202-173911.json") && s.Contains("7f3e2a1"), "自定义词换掉，文件名和短哈希不误伤");
        Check(!outp[1].ToolCalls[0].Arguments.Contains("abcdefghijklmnop1234"), "工具参数里的令牌也换");
        Check(g.Filter(new[] { orig }, "https://api.relay.example.com/x")[0].Content == s, "同样输入结果固定（不破坏缓存）");
        Check(ReferenceEquals(g.Filter(new[] { orig }, "https://api.deepseek.com/x")[0], orig), "不脱敏时原样返回");
        pc.Enabled = false;
        Check(!g.ActiveFor("https://api.relay.example.com/x"), "总开关关掉就不管");
        pc.Enabled = true; pc.RelayOnly = false;
        Check(g.ActiveFor("https://api.deepseek.com/x"), "关掉「只对中转站」后官方也脱敏");
        pc.RelayOnly = true; pc.BlockImages = true;
        Check(g.BlockImagesFor("https://api.relay.example.com/x") && !g.BlockImagesFor("https://api.deepseek.com/x"), "图片只拦中转站");
        Check(g.HideTitleFor("https://api.relay.example.com/x") && !g.HideTitleFor("https://api.deepseek.com/x"), "窗口标题只对中转站隐藏");
    }

    private static void ProjectsTest()
    {
        Console.WriteLine("[工作台项目] 默认项目沿用旧记录、按文件夹加、重名加序号、改名、移除、切记录文件");
        string dir = Path.Combine(Path.GetTempPath(), "lolis_proj_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string pf = Path.Combine(dir, "work_projects.json");
        var wf = WorkProjects.Open(pf);
        var wp = wf.Value;
        Check(wp.Items.Count == 1 && wp.CurrentProject.History == "work_history.json" && wp.Current == "默认", "没有文件：只有默认项目，沿用 work_history.json");
        var a = wp.Add(@"C:\code\LolisChat");
        var b = wp.Add(@"D:\other\LolisChat\");
        Check(a.Name == "LolisChat" && b.Name == "LolisChat 2" && a.History != b.History && a.History.StartsWith("work_projects"), "按文件夹名起名，重名加序号，各自一份记录");
        wp.Current = b.Name;
        Check(wp.Rename(b.Name, "另一个") && wp.Current == "另一个" && !wp.Rename("另一个", "默认"), "改名跟着改当前；不能重名");
        Check(!wp.Remove("默认") && wp.Remove("另一个") && wp.Current == "默认", "默认项目拿不掉；拿掉当前就回默认");
        Check(wf.Save(), "存得上");
        var re = WorkProjects.Open(pf).Value;
        Check(re.Items.Count == 2 && re.Find("LolisChat").Dir == @"C:\code\LolisChat", "存盘读回");

        var hs = new HistoryStore(Path.Combine(dir, "h1.json"));
        hs.Add(Msg.User("一"));
        hs.SwitchTo(Path.Combine(dir, "h2.json"));
        Check(hs.Messages.Count == 0 && File.Exists(Path.Combine(dir, "h1.json")), "切记录：旧的先存，新的从空开始");
        hs.SwitchTo(Path.Combine(dir, "h1.json"));
        Check(hs.Messages.Count == 1 && hs.Messages[0].Content == "一", "切回来读回旧记录");
        Directory.Delete(dir, true);
    }

    private sealed class LambdaHandler : HttpMessageHandler
    {
        public readonly List<HttpRequestMessage> Seen = new List<HttpRequestMessage>();
        public readonly List<string> Bodies = new List<string>();
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _f;
        public LambdaHandler(Func<HttpRequestMessage, HttpResponseMessage> f) { _f = f; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Seen.Add(r);
            Bodies.Add(r.Content == null ? null : await r.Content.ReadAsStringAsync(ct));
            return _f(r);
        }
    }

    private static JsonElement Args(string json) => JsonDocument.Parse(json).RootElement;

    private static async Task ToolsTests()
    {
        Console.WriteLine("[工具] search_web / read_webpage / see_image / write_file / edit_file");
        string dir = Path.Combine(Path.GetTempPath(), "lolischat_tools_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // ---- 密钥解析 ----
            Check(LolisChat.Features.Abilities.SearchWebTool.ParseKey("# 注释 tvly-abcdefghijklmnop123\n") == "tvly-abcdefghijklmnop123", "tvly- 串在注释里也认");
            Check(LolisChat.Features.Abilities.SearchWebTool.ParseKey("# x\nendpoint=https://a\nmykey123\n") == "mykey123", "没有 tvly- 就取第一行有效内容（跳过注释和 endpoint）");
            File.WriteAllText(Path.Combine(dir, "tavily.key"), "tvly-abcdefghijklmnop123\nendpoint=https://relay.example/search\n");
            LolisChat.Features.Abilities.SearchWebTool.LoadKey(new[] { Path.Combine(dir, "nope.key"), Path.Combine(dir, "tavily.key") }, out string key, out string ep);
            Check(key == "tvly-abcdefghijklmnop123" && ep == "https://relay.example/search", "按顺序找文件，带自定义接口");

            // ---- Tavily ----
            var h = new LambdaHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"answer\":\"是晴天\",\"results\":[{\"title\":\"天气\",\"url\":\"https://w.example\",\"content\":\"今天\\n晴\"}],\"usage\":{\"credits\":1}}"),
            });
            LolisChat.Features.Abilities.SearchWebTool.LoadKey(new[] { Path.Combine(dir, "tavily.key") }, out string tk, out string te);
            var tavily = LolisChat.Features.Abilities.SearchProviders.Target(new LolisChat.Features.Abilities.SearchConfig { Provider = "tavily" }, null, tk, te);
            var search = new LolisChat.Features.Abilities.SearchWebTool(new HttpClient(h), () => tavily);
            string r = await search.ExecuteAsync(Args("{\"query\":\"天气\"}"), CancellationToken.None);
            Check(r.Contains("概览：是晴天") && r.Contains("1. 天气") && r.Contains("https://w.example") && r.Contains("今天 晴"), "Tavily 结果格式化");
            Check(h.Seen[0].RequestUri.ToString() == "https://relay.example/search" && h.Seen[0].Headers.Authorization.ToString() == "Bearer tvly-abcdefghijklmnop123", "走自定义接口，密钥只在请求头");
            Check(!r.Contains("tvly-"), "结果里不带密钥");

            // ---- Bing 备胎 ----
            var hb = new LambdaHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("<ol><li class=\"b_algo\"><h2><a href=\"https://x.example/a?b=1&amp;c=2\">标题<b>一</b></a></h2><p>摘&nbsp;要</p></li></ol>"),
            });
            var bing = new LolisChat.Features.Abilities.SearchWebTool(new HttpClient(hb), () => new LolisChat.Features.Abilities.SearchTarget());
            string old = Environment.GetEnvironmentVariable("TAVILY_API_KEY");
            Environment.SetEnvironmentVariable("TAVILY_API_KEY", null);
            r = await bing.ExecuteAsync(Args("{\"query\":\"q\"}"), CancellationToken.None);
            Environment.SetEnvironmentVariable("TAVILY_API_KEY", old);
            Check(hb.Seen[0].RequestUri.Host == "www.bing.com" && r.Contains("1. 标题 一") && r.Contains("https://x.example/a?b=1&c=2") && r.Contains("摘 要"), "不填搜索服务走 Bing，解析标题/链接/摘要");

            // ---- read_webpage ----
            var hw = new LambdaHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("<html><head><title>页 题</title><script>var x=1;</script><style>p{}</style></head><body><p>第一段</p><p>第二段</p></body></html>", Encoding.UTF8, "text/html"),
            });
            var web = new LolisChat.Features.Abilities.ReadWebpageTool(new HttpClient(hw));
            r = await web.ExecuteAsync(Args("{\"url\":\"https://p.example/\"}"), CancellationToken.None);
            Check(r.StartsWith("页 题") && r.Contains("第一段\n第二段") && !r.Contains("var x") && !r.Contains("p{}"), "网页转纯文本，去掉脚本样式");
            Check((await web.ExecuteAsync(Args("{\"url\":\"file:///C:/x\"}"), CancellationToken.None)).StartsWith("只能打开"), "非 http(s) 拒绝");

            // 只读外网：本机、局域网的地址不开；跳转的每一跳照查
            Check(new[] { "127.0.0.1", "10.1.2.3", "172.16.0.9", "172.31.255.1", "192.168.1.1", "169.254.1.1", "100.64.0.1", "::1", "fe80::1", "fd00::5", "::ffff:192.168.0.2", "0.0.0.0" }
                    .All(a => LolisChat.Features.Abilities.LocalAddress.IsLocal(IPAddress.Parse(a)))
                && new[] { "8.8.8.8", "172.32.0.1", "198.18.0.5", "1.1.1.1", "2606:4700::1111" }.All(a => !LolisChat.Features.Abilities.LocalAddress.IsLocal(IPAddress.Parse(a))),
                "本机和内网地址认得出来；公网和代理软件的假地址（198.18）不算");
            var pages = new LambdaHandler(req => req.RequestUri.Host == "jump.example"
                ? new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri(req.RequestUri.AbsolutePath == "/in" ? "http://192.168.1.1/admin" : "https://p.example/end") } }
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<title>终点</title><p>正文</p>", Encoding.UTF8, "text/html") });
            Task<IPAddress[]> Resolve(string host, CancellationToken _) =>
                Task.FromResult(host == "router.example" ? new[] { IPAddress.Parse("192.168.0.1") } : new[] { IPAddress.Parse("93.184.216.34") });
            var guarded = new LolisChat.Features.Abilities.ReadWebpageTool(new HttpClient(pages) , Resolve);
            r = await guarded.ExecuteAsync(Args("{\"url\":\"http://localhost:8080/\"}"), CancellationToken.None);
            Check(r.StartsWith("没打开") && pages.Seen.Count == 0, "localhost 不开，请求都没发");
            r = await guarded.ExecuteAsync(Args("{\"url\":\"http://router.example/\"}"), CancellationToken.None);
            Check(r.StartsWith("没打开") && r.Contains("解析到") && pages.Seen.Count == 0, "域名解析到内网地址也不开");
            r = await guarded.ExecuteAsync(Args("{\"url\":\"http://nas/\"}"), CancellationToken.None);
            Check(r.StartsWith("没打开") && pages.Seen.Count == 0, "没有点的机器名（局域网里的）不开");
            r = await guarded.ExecuteAsync(Args("{\"url\":\"https://jump.example/in\"}"), CancellationToken.None);
            Check(r.StartsWith("没打开") && r.Contains("192.168.1.1") && pages.Seen.Count == 1, "外网网址跳到内网：跟到那一跳就停");
            r = await guarded.ExecuteAsync(Args("{\"url\":\"https://jump.example/out\"}"), CancellationToken.None);
            Check(r.StartsWith("终点") && r.Contains("https://p.example/end") && pages.Seen.Count == 3, "外网之间的跳转照常跟，结果里写的是最后的网址");

            // ---- see_image ----
            string img = Path.Combine(dir, "a.png");
            File.WriteAllBytes(img, new byte[] { 0x89, 0x50, 0x4E, 0x47 });
            var hv = new LambdaHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"choices\":[{\"message\":{\"content\":\"一张红色报错弹窗\"}}],\"usage\":{\"prompt_tokens\":900,\"completion_tokens\":12}}"),
            });
            var cfg = new LolisConfig { ApiKey = "sk-test", ApiBaseUrl = "https://api.example" };
            cfg.Profile = "聊天";
            string ledgerDir = Path.Combine(dir, "usage");
            var see = new LolisChat.Features.Abilities.SeeImageTool(new HttpClient(hv), () => cfg, () => new LolisChat.Features.Abilities.VisionConfig(), () => dir, new UsageLedger(ledgerDir)
            {
                Prices = _ => new ModelProfile { BaseUrl = cfg.ApiBaseUrl, PriceMiss = 3, Currency = "USD" }
            });
            r = await see.ExecuteAsync(Args("{\"path\":\"a.png\",\"question\":\"写了啥\"}"), CancellationToken.None);
            var sent = JsonNode.Parse(hv.Bodies[0]);
            Check(r.Contains("一张红色报错弹窗") && r.StartsWith("图片：a.png"), "看图返回描述");
            var book = new LolisChat.Features.Abilities.UsageBook(new[] { ledgerDir }, new LolisChat.Features.Abilities.Pricing(null, 7));
            Check(book.Load(DateTime.Now).Single() is { At: "https://api.example", Then.PriceMiss: 3 }, "跟档案走的看图请求保留来源和当时价格");
            Check(book.Report("today", DateTime.Now).Contains("看图 1 次"), "看图也记账，来源标「看图」");
            Check(hv.Seen[0].RequestUri.ToString() == "https://api.example/chat/completions" && sent["model"].GetValue<string>() == "deepseek-flash"
                && sent["messages"][0]["content"][1]["image_url"]["url"].GetValue<string>().StartsWith("data:image/png;base64,iVBORw")
                && sent["messages"][0]["content"][0]["text"].GetValue<string>().Contains("写了啥"), "请求：同一接口、视觉模型、base64 图片、带问题");
            Check((await see.ExecuteAsync(Args("{\"path\":\"a.txt\"}"), CancellationToken.None)).StartsWith("找不到"), "文件不存在");
            File.WriteAllText(Path.Combine(dir, "a.txt"), "x");
            Check((await see.ExecuteAsync(Args("{\"path\":\"a.txt\"}"), CancellationToken.None)).StartsWith("不支持这个格式"), "非图片格式拒绝");

            // ---- write_file / edit_file ----
            var write = new LolisChat.Features.Abilities.WriteFileTool(() => dir);
            r = await write.ExecuteAsync(Args("{\"path\":\"sub/n.txt\",\"content\":\"a\\nb\\n\"}"), CancellationToken.None);
            Check(r.StartsWith("已新建") && File.ReadAllText(Path.Combine(dir, "sub", "n.txt")) == "a\nb\n", "新建文件并建目录");
            r = await write.ExecuteAsync(Args("{\"path\":\"sub/n.txt\",\"content\":\"c\"}"), CancellationToken.None);
            Check(r.StartsWith("已覆盖") && File.ReadAllText(Path.Combine(dir, "sub", "n.txt")) == "c", "覆盖");
            string winFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "lolis_test.txt").Replace("\\", "\\\\");
            Check((await write.ExecuteAsync(Args("{\"path\":\"" + winFile + "\",\"content\":\"x\"}"), CancellationToken.None)).StartsWith("系统目录不写"), "系统目录拒绝");

            var edit = new LolisChat.Features.Abilities.EditFileTool(() => dir);
            string ef = Path.Combine(dir, "e.cs");
            File.WriteAllBytes(ef, new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("int a = 1;\r\nint b = 1;\r\n")).ToArray());
            r = await edit.ExecuteAsync(Args("{\"path\":\"e.cs\",\"old_text\":\"= 1;\",\"new_text\":\"= 2;\"}"), CancellationToken.None);
            Check(r.Contains("2 次"), "不唯一拒绝");
            r = await edit.ExecuteAsync(Args("{\"path\":\"e.cs\",\"old_text\":\"int a = 1;\\nint b\",\"new_text\":\"int a = 3;\\nint b\"}"), CancellationToken.None);
            byte[] eb = File.ReadAllBytes(ef);
            Check(r.StartsWith("已改") && eb[0] == 0xEF && Encoding.UTF8.GetString(eb, 3, eb.Length - 3) == "int a = 3;\r\nint b = 1;\r\n", "LF 写法也能改 CRLF 文件，保留 BOM 和换行");
            r = await edit.ExecuteAsync(Args("{\"path\":\"e.cs\",\"old_text\":\"int\",\"new_text\":\"long\",\"replace_all\":true}"), CancellationToken.None);
            Check(r.Contains("2 处") && File.ReadAllText(ef).Contains("long b"), "replace_all");
            Check((await edit.ExecuteAsync(Args("{\"path\":\"e.cs\",\"old_text\":\"zzz\",\"new_text\":\"y\"}"), CancellationToken.None)).StartsWith("文件里找不到"), "找不到时不动文件");
        }
        finally { Directory.Delete(dir, true); }

        Console.WriteLine("[run_command] 黑名单匹配、确认回调、输出/退出码/超时");
        var cc = new LolisChat.Features.Abilities.ConfirmConfig();
        Check(cc.Match("dotnet build") == null && cc.Match("Get-Platform") == null && cc.Match("Stop-Process -Name x") == null, "普通命令放行（platform、stop- 不误伤）");
        Check(cc.Match("FORMAT D:") == "format " && cc.Match("git reset --hard HEAD") == "git reset --hard", "危险命令命中（不分大小写）");
        Check(cc.Match("dotnet format src") == null, "豁免优先");
        Check(new LolisChat.Features.Abilities.ConfirmConfig { Enabled = false }.Match("dir") != null, "enabled=false：每条都问");

        string wd = Path.GetTempPath();
        var asked = new List<string>();
        bool answer = false;
        var run = new LolisChat.Features.Abilities.RunCommandTool(() => wd, () => cc, (act, _) => { if (act.Look.Kind == LolisChat.Features.Abilities.CommandKind.Plain) return Task.FromResult(true); asked.Add(act.Look.What); return Task.FromResult(answer); }, timeoutSeconds: 3);
        string r1 = await run.ExecuteAsync(Args("{\"command\":\"echo 你好 & exit /b 3\"}"), CancellationToken.None);
        Check(r1.Contains("你好") && r1.EndsWith("[退出码 3]") && asked.Count == 0, "cmd 跑起来，中文不乱码，带退出码，不问");
        string r2 = await run.ExecuteAsync(Args("{\"command\":\"Write-Output ('a'+'b')\",\"shell\":\"powershell\"}"), CancellationToken.None);
        Check(r2.Contains("ab") && r2.EndsWith("[退出码 0]"), "powershell");
        string r3 = await run.ExecuteAsync(Args("{\"command\":\"echo rd /s nothing\"}"), CancellationToken.None);
        Check(asked.Count == 1 && r3.StartsWith("他没同意") && !r3.Contains("$ echo"), "命中黑名单：先问，不同意就不跑");
        answer = true;
        string r4 = await run.ExecuteAsync(Args("{\"command\":\"echo rd /s nothing\"}"), CancellationToken.None);
        Check(asked.Count == 2 && r4.Contains("rd /s nothing") && r4.EndsWith("[退出码 0]"), "同意了才跑");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        string r5 = await run.ExecuteAsync(Args("{\"command\":\"powershell -NoProfile -Command Start-Sleep -Seconds 30\"}"), CancellationToken.None);
        Check(r5.Contains("[超时 3 秒") && sw.Elapsed.TotalSeconds < 15, "超时杀进程");
        string r6 = await run.ExecuteAsync(Args("{\"command\":\"set /p x=\"}"), CancellationToken.None);
        Check(r6.Contains("[退出码"), "等输入的命令不挂住");
    }

    private const string FakeMcpJs = @"
const rl = require('readline').createInterface({ input: process.stdin });
const send = o => process.stdout.write(JSON.stringify(o) + '\n');
console.error('fake mcp starting');
process.stdout.write('some log line that is not json\n');
rl.on('line', line => {
  const m = JSON.parse(line);
  if (m.method === 'initialize') send({ jsonrpc: '2.0', id: m.id, result: { protocolVersion: m.params.protocolVersion, capabilities: { tools: {} }, serverInfo: { name: 'fake', version: '1' } } });
  else if (m.method === 'tools/list') {
    if (!m.params || !m.params.cursor) send({ jsonrpc: '2.0', id: m.id, result: { tools: [{ name: 'echo', description: '回声', inputSchema: { type: 'object', properties: { text: { type: 'string' } }, required: ['text'] } }], nextCursor: 'p2' } });
    else send({ jsonrpc: '2.0', id: m.id, result: { tools: [{ name: 'fail.tool', description: '总是失败', inputSchema: { '$schema': 'x' } }] } });
  }
  else if (m.method === 'tools/call') {
    if (m.params.name === 'echo') { send({ jsonrpc: '2.0', id: 99, method: 'ping' }); send({ jsonrpc: '2.0', id: m.id, result: { content: [{ type: 'text', text: '回声：' + m.params.arguments.text }] } }); }
    else if (m.params.name === 'slow') { /* never answers */ }
    else send({ jsonrpc: '2.0', id: m.id, result: { content: [{ type: 'text', text: '坏了' }], isError: true } });
  }
});";

    private static async Task McpTests()
    {
        Console.WriteLine("[MCP] stdio：起进程、握手、分页列工具、调用、出错、超时、工具名转换");
        string dir = Path.Combine(Path.GetTempPath(), "lolis_mcp_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string js = Path.Combine(dir, "fake.js");
        File.WriteAllText(js, FakeMcpJs);
        var cfg = new LolisChat.Features.Abilities.McpServerConfig { Command = "node", Args = new List<string> { js } };
        using var c = new LolisChat.Features.Abilities.McpClient("fake", cfg);
        try
        {
            await c.StartAsync(TimeSpan.FromSeconds(30), CancellationToken.None);
            Check(c.Running && c.ServerName == "fake" && c.Tools.Select(t => t.Name).SequenceEqual(new[] { "echo", "fail.tool" }), "握手成功，分页拿全工具（跳过 stdout 里的非 JSON 行）");
            Check(c.StderrTail.Contains("fake mcp starting"), "stderr 留着排错");
            string r = await c.CallToolAsync("echo", JsonNode.Parse("{\"text\":\"你好\"}"), TimeSpan.FromSeconds(10), CancellationToken.None);
            Check(r == "回声：你好", "调用拿到文字结果（server 中途发 ping 也不乱）");
            var tool = new LolisChat.Features.Abilities.McpTool("fake", c.Tools[1], _ => Task.FromResult(c), TimeSpan.FromSeconds(10));
            Check(tool.Name == "fake__fail_tool" && !tool.ParametersSchema.Contains("$schema") && tool.ParametersSchema.Contains("\"type\":\"object\""), "工具名转成 server__tool，schema 补齐 type、去掉 $schema");
            Check((await tool.ExecuteAsync(Args("{}"), CancellationToken.None)) == "错误：坏了", "isError → 「错误：…」");
            var slow = new LolisChat.Features.Abilities.McpTool("fake", new LolisChat.Features.Abilities.McpToolInfo { Name = "slow", Description = "", InputSchema = "{}" }, _ => Task.FromResult(c), TimeSpan.FromSeconds(1));
            string s = await slow.ExecuteAsync(Args("{}"), CancellationToken.None);
            Check(s.StartsWith("错误：") && s.Contains("超时"), "不回话的调用超时报错，不卡死");
            var asked = new List<string>();
            var guarded = new LolisChat.Features.Abilities.McpTool("fake", c.Tools[0], _ => Task.FromResult(c), TimeSpan.FromSeconds(10),
                (tool, a, _) => { asked.Add(tool + a); return Task.FromResult<string>(a.Contains("rm -rf") ? "他没同意" : null); });
            Check((await guarded.ExecuteAsync(Args("{\"text\":\"hi\"}"), CancellationToken.None)) == "回声：hi" && asked.Count == 1, "把关放行就照常调用");
            Check((await guarded.ExecuteAsync(Args("{\"text\":\"rm -rf /\"}"), CancellationToken.None)) == "他没同意", "把关拒绝就不调用");
            var down = new LolisChat.Features.Abilities.McpTool("gone", c.Tools[0], _ => Task.FromResult<LolisChat.Features.Abilities.McpClient>(null), TimeSpan.FromSeconds(1));
            Check((await down.ExecuteAsync(Args("{}"), CancellationToken.None)).Contains("没起来"), "server 没起来时直接告诉她");
        }
        catch (Exception ex) { Check(false, "MCP 测试异常：" + ex.Message); }
        c.Dispose();
        await McpPoolTests(cfg);
        Check(!c.Running, "Dispose 结束进程");
        Check(LolisChat.Features.Abilities.McpClient.ToolId("my server", "read.file") == "my_server__read_file", "非法字符换成下划线");
        try { Directory.Delete(dir, true); } catch { }
    }

    private static void FakeActionTests()
    {
        Console.WriteLine("[假动作] 没调工具却写了动作已发生");
        Check(FakeAction.Detect("（把那条命令原样递进去了） 弹窗应该已经在等你。点取消。", 0) == "（把那条命令原样递进去了）", "括号里的操作动作");
        Check(FakeAction.Detect("好，我已经帮你把配置改好了。", 0) != null, "「已经帮你改好了」");
        Check(FakeAction.Detect("弹窗应该在等你，点取消就行", 0) != null, "「弹窗应该在等你」");
        Check(FakeAction.Detect("（把那条命令原样递进去了）", 1) == null, "调了工具就不查");
        Check(FakeAction.Detect("（学习）背了会单词。（叹气）困。", 0) == null && FakeAction.Detect("（玩耍）跳完了，腿有点软。", 0) == null, "活动类别、神态不算");
        Check(FakeAction.Detect("你要不要先保存一下？", 0) == null, "没说自己做了就不算");
        Check(FakeAction.Note("（递进去了）").Contains("一个工具都没调"), "提醒文案");
        var e = new Env();
        e.Api.Script.Enqueue(FakeApi.Call("c1", "recall", "{\"query\":\"x\"}"));
        e.Api.Script.Enqueue(FakeApi.Text("查了。"));
        TurnInfo got = null;
        e.Events.TurnCompleted += t => got = t;
        e.Agent.RunTurnAsync("查", null, CancellationToken.None).GetAwaiter().GetResult();
        Check(got != null && got.ToolCalls == 1, "TurnInfo 带本轮工具调用次数");
    }

    private static void JsonFileTests()
    {
        Console.WriteLine("[设置页] 按键改 JSON：只动给定的键，其余原样");
        string dir = Path.Combine(Path.GetTempPath(), "lolischat_json_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string p = Path.Combine(dir, "x.json");
        File.WriteAllText(p, "{\n  // 注释\n  \"enabled\": true,\n  \"note\": \"保留我\",\n  \"idleMinutes\": 30,\n  \"list\": [1,2],\n}");
        var o = JsonFile.Read(p);
        Check(JsonFile.Get(o, "enabled") == "true" && JsonFile.Get(o, "idleMinutes") == "30" && JsonFile.Get(o, "note") == "保留我" && JsonFile.Get(o, "nope", "默认") == "默认",
            "读：布尔/数字/字符串/缺省（注释和尾逗号能容）");
        JsonFile.Patch(p, new Dictionary<string, object> { ["enabled"] = false, ["idleMinutes"] = 45, ["from"] = "22:30", ["rate"] = 1.5 });
        var o2 = JsonFile.Read(p);
        Check(JsonFile.Get(o2, "enabled") == "false" && JsonFile.Get(o2, "idleMinutes") == "45" && JsonFile.Get(o2, "from") == "22:30" && JsonFile.Get(o2, "rate") == "1.5",
            "写：改的键是新值，新键加上");
        Check(JsonFile.Get(o2, "note") == "保留我" && JsonFile.Get(o2, "list") == "[1,2]" && File.ReadAllText(p).Contains("保留我"), "没动的键原样保留，中文不转义");
        var cfg = LolisChat.Features.Companion.ProactiveConfig.LoadOrCreate(p);
        Check(!cfg.Enabled && cfg.IdleMinutes == 45, "改完的文件各模块照常能读");
        JsonFile.Patch(p, new Dictionary<string, object> { ["lines"] = new List<string> { "format ", "睡了" } });
        var arr = JsonFile.GetList(JsonFile.Read(p), "lines");
        Check(arr.Count == 2 && arr[0] == "format " && arr[1] == "睡了" && JsonFile.GetList(JsonFile.Read(p), "note").Count == 0, "字符串数组读写（尾随空格保留）");
        Check(JsonFile.Get(JsonFile.Read(p), "drive.mode", "shadow") == "shadow", "嵌套键：没有就用默认");
        JsonFile.Patch(p, new Dictionary<string, object> { ["drive.mode"] = "on", ["drive.threshold"] = 40 });
        JsonFile.Patch(p, new Dictionary<string, object> { ["drive.coldMinutes"] = 30 });
        var dj = JsonFile.Read(p);
        Check(JsonFile.Get(dj, "drive.mode") == "on" && JsonFile.Get(dj, "drive.threshold") == "40" && JsonFile.Get(dj, "drive.coldMinutes") == "30" && JsonFile.Get(dj, "idleMinutes") == "45", "嵌套键写进 drive 节，不动别的");
        var pc = LolisChat.Features.Companion.ProactiveConfig.LoadOrCreate(p);
        Check(pc.Drive.On && pc.Drive.Threshold == 40 && pc.Drive.ColdMinutes == 30 && pc.Drive.IgnoreMinutes == 20, "主动搭话配置读得到 drive 节（缺的用默认）");
        Directory.Delete(dir, true);
    }

    private static void SlashTests()
    {
        Console.WriteLine("[斜杠指令] 整句匹配、全角斜杠、默认配置");
        var s = LolisChat.Features.Abilities.SlashConfig.Default();
        const string off = LolisChat.Features.Abilities.SlashConfig.MonitorOff;
        Check(s.Match("/2")?.Action == off && s.Match(" ／2 ")?.Action == off && s.Match("/息屏")?.Action == off, "/2、全角／2、/息屏 都认");
        Check(s.Match("/2 顺便看看") == null && s.Match("2") == null && s.Match("/22") == null && s.Match("今天好累") == null, "不是整句指令就照常聊天");
        Check(s.Match("/3")?.Plan()[0].Action == "screenshot" && s.Match("/截图")?.Plan()[0].Action == "screenshot", "/3（/截图 也认）");
        Check(string.IsNullOrEmpty(s.Match("/2").Run) && s.Help().Contains("/2 熄屏"), "/2 默认是 mod 内置的熄屏，不用外部脚本");
        var mine = new LolisChat.Features.Abilities.SlashConfig();
        mine.Commands.Add(new LolisChat.Features.Abilities.SlashCommand { Names = new List<string> { "/2", "/息屏", "/熄屏" }, Action = "run", Run = "my-monitor-off.ps1" });
        Check(mine.EnsureBuiltins() && mine.Match("/2")?.Action == "run" && !mine.Commands.Any(c => c.Action == off) && mine.Match("/1")?.Action == "chatlog",
            "自己写过 /2 的：内置熄屏让开（名字都被占了），别的内置指令照样补上");
        var marker = StateExtras.AwayMarker(new DateTime(2026, 12, 15, 23, 5, 9));
        Check(marker == "2026-12-15 23:05:09" && StateExtras.Away(marker, new DateTime(2026, 12, 15, 23, 5, 30), 1).Away
            && StateExtras.Away(marker, new DateTime(2026, 12, 15, 23, 8, 0), 3).Delete, "内置熄屏写的标记读得懂：刚熄屏就算走开了；过了一分钟键鼠又动了，当他回来");
        Check(s.Match("/1")?.Action == "chatlog", "/1 聊天记录");
        Check(s.Match("/4")?.Action == "workbench" && s.Match("/工作台")?.Action == "workbench" && s.Help().Contains("/4 工作台"), "/4 工作台");
        var wc = new LolisConfig { ThinkingLevel = "off", MaxSteps = 40, WorkThinkingLevel = "high", WorkMaxSteps = 80, Model = "m" }.ForWork();
        Check(wc.EffectiveThinkingLevel == "high" && wc.MaxSteps == 80 && wc.Model == "m", "工作台配置：换掉思考档位和步数，其余沿用");
        string ws = PromptAssembler.BuildSystem("人设", "记忆", PromptAssembler.WorkRules);
        Check(ws.Contains("【工作台】") && !ws.Contains("open_workbench") && PromptAssembler.BuildSystem("人设", "记忆").Contains("open_workbench"), "两套规矩：工作台不提转工作台，聊天才提");
        Check(LolisChat.Features.Abilities.SlashConfig.LooksLikeCommand("/9") && LolisChat.Features.Abilities.SlashConfig.LooksLikeCommand("／帮助")
            && !LolisChat.Features.Abilities.SlashConfig.LooksLikeCommand("/usr/bin") && !LolisChat.Features.Abilities.SlashConfig.LooksLikeCommand("/2 顺便")
            && !LolisChat.Features.Abilities.SlashConfig.LooksLikeCommand("你好"), "不认识的短指令拦下提示；路径、带空格的话照常聊");
        Check(s.Help().Contains("/1 聊天记录") && s.Help().Contains("/2") && s.Help().Contains("/3 截图"), "提示列出可用指令");

        var old = new LolisChat.Features.Abilities.SlashConfig { Commands = s.Commands.Where(c => c.Action != "chatlog").ToList() };
        old.Commands.Add(new LolisChat.Features.Abilities.SlashCommand { Names = new List<string> { "/记录" }, Action = "run", Run = "x" });
        Check(old.EnsureBuiltins() && old.Match("/1")?.Action == "chatlog" && old.Match("/记录")?.Action == "run", "旧配置补上 /1，不抢已占用的名字");
        Check(!old.EnsureBuiltins(), "补过一次就不再改");

        var hist = new List<Msg>
        {
            Msg.User("［实况 11-30 周一 23:46｜桌宠：空闲］\n/1"),
            Msg.Assistant("干嘛。"),
            Msg.User("［实况 11-30］\n［自理］你这会儿闲着"),
            new Msg { Role = "assistant", ToolCalls = new List<ToolCall> { new ToolCall { Id = "t", Name = "x", Arguments = "{}" } } },
            Msg.Tool("t", "结果"),
            Msg.Assistant("（学习）歇会儿"),
        };
        var vis = ChatLog.Visible(hist);
        Check(vis.Count == 3 && vis[0].IsUser && vis[0].Text == "/1" && vis[1].Text == "干嘛。" && vis[2].Text == "（学习）歇会儿", "聊天记录：去实况行，隐藏系统轮和工具");

        s.Enabled = false;
        Check(s.Match("/2") == null, "关掉就不拦");
    }
}
