#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Companion;
using LolisChat.Features.Dialogue;
using LolisChat.Kernel;
using LolisChat.Kernel.Time;

/// <summary>12-23 问题清单里的小毛病：每条都是「以前会出错的那个样子」。</summary>
internal static partial class Program
{
    private static async Task SmallFixTests()
    {
        Console.WriteLine("[小毛病] 收回的打开、带冒号的名字、版本号不是 IP、网页只收一截、历史边读边写");
        OpenFixes();
        PrivacyFixes();
        FocusSavedTests();
        PatchTogetherTests();
        HistoryWhileReadingTests();
        await WebReadTests();
    }

    private static void OpenFixes()
    {
        OpenEntry P(string name) => new OpenEntry(OpenKind.Program, name, $@"C:\Menu\{name.Replace(':', '_').Replace('/', '_')}.lnk");
        var cat = new OpenCatalog(new[] { P("记事本"), P("画图"), P("Re:Zero"), P("AC/DC"), P("Steam") });
        var now = new DateTime(2026, 12, 23, 1, 0, 0);
        OpenDecision Ask(string name, params string[] said) => OpenRequest.Decide(new TurnContext(null, said.Select(s => new UserLine(s, now)).ToArray()), name, cat, _ => true);
        bool Nothing(OpenDecision d) => d.Direct == null && d.Choices.Count == 0;

        foreach (string back in new[] { "打开记事本，还是算了", "打开记事本吧，算了", "帮我打开记事本。不用了", "打开记事本，先别开了", "把记事本打开，算了吧～", "打开记事本 还是不要了喵" })
            Check(Nothing(Ask("记事本", back)), $"同一句里又收回了，卡片也不出：{back}");
        foreach (var (name, said) in new[] { ("记事本", "算了，打开记事本"), ("记事本", "打开记事本，别的不用管"), ("画图", "打开画图，不用打开记事本"), ("记事本", "打开记事本，不要忘了") })
            Check(!Nothing(Ask(name, said)), $"不是收回，照样能开（话里有「不」的出卡片）：{said}");
        Check(!Nothing(Ask("记事本", "打开记事本，算了", "打开记事本吧")), "收回以后又说打开：听后面的");

        Check(Ask("Re:Zero", "打开Re:Zero").Direct?.Name == "Re:Zero" && Ask("AC/DC", "打开AC/DC").Direct?.Name == "AC/DC", "名字里带冒号、斜杠的，目录里有就能开");
        Check(!OpenRequest.LooksLikeAddress("Re:Zero") && !OpenRequest.LooksLikeAddress("Fate: Grand Order") && !OpenRequest.LooksLikeAddress("使命召唤：黑色行动") && !OpenRequest.LooksLikeAddress("Nier:Automata"), "名字里的冒号不是网址");
        foreach (string bad in new[] { "C:foo", @"C:\a.exe", "javascript:alert(1)", "ms-settings:about", "steam:run", "mailto:a", "a.com:8080", @"\\nas\x", "%appdata%", "foo://bar" })
            Check(OpenRequest.LooksLikeAddress(bad) && Nothing(Ask(bad, "打开" + bad)), $"路径、网址、协议照旧不当名字：{bad}");

        Check(UrlShortcut.Steam("steam://rungameid/00730") == "steam://rungameid/730" && UrlShortcut.Steam("steam://rungameid/000") == null, "编号前面多写的 0 去掉，全是 0 的不算");
        Check(UrlShortcut.Entry("桌宠", "桌宠", "steam://rungameid/01920960") == null && OpenCatalog.ParseFavorite("桌宠 = steam://rungameid/0001920960").entry == null
            && OpenCatalog.Accept("桌宠", @"C:\Steam\steam.exe", "-applaunch 01920960", @"C:\Windows") == null, "VPet 的编号前面加 0 也认得出");
    }

    private static void PrivacyFixes()
    {
        var c = new PrivacyConfig();
        string S(string s) => PrivacyGuard.Scrub(s, c);
        foreach (string plain in new[]
        {
            "这次花了 token：1500", "token: 12,345 左右", "token=3k", "输入token：2.5万", "Chrome/122.0.0.0 Safari/537.36", "驱动 v101.2.3.4", "版本 122.0.6261.95", "version: 8.0.21.3",
            "12:30:45", "网卡 00:1A:2B:3C:4D:5E", "本机 ::1", "局域网 fe80::1ff:fe23:4567:890a", "内网 fd12:3456:789a::1", "std::vector<int>", "比分 3:2:1",
        })
            Check(S(plain) == plain && Log.Redact(plain) == plain, $"不是秘密，原样留着：{plain}");
        foreach (string secret in new[] { "token：a8f3Kq", "token=123456789", "access_token: 12345", "密码：1500", "api_key=12345", "令牌：88888" })
            Check(S(secret).Contains("已隐去") && Log.Redact(secret).Contains("…"), $"是秘密，照样藏：{secret}");
        Check(S("我的地址是 2408:8207:78a1:b20::3f 对吧").Contains("[已隐去:IP]") && S("[2001:4860:4860::8888]:443").Contains("[已隐去:IP]") && S("8.8.8.8").Contains("[已隐去:IP]") && S("http://8.8.8.8/x").Contains("[已隐去:IP]"), "公网地址两种写法都藏");
    }

    private static void FocusSavedTests()
    {
        using var temp = new PaintSandbox();
        string path = Path.Combine(temp.Next(), "focus.json");
        var clock = new ManualClock(new DateTime(2026, 12, 23, 9, 0, 0));
        var desk = new FocusDesk(new StateFile<FocusState>(path), clock);
        desk.StartPomodoro(new FocusConfig());
        Check(desk.Saved && File.Exists(path), "专心计时：开始，存上了");
        using (Hold(path, FileShare.Read))
        {
            Check(desk.Stop(() => true) != null && !desk.Saved, "停下时存不进去：停是停了，但知道没存上");
        }
        clock.Advance(TimeSpan.FromMinutes(2));
        desk.Tick(new FocusConfig(), (_, _) => null!, (_, _) => true);
        Check(desk.Saved && !new StateFile<FocusState>(path).Value.Running, "放开以后自己补上");
    }

    private static void PatchTogetherTests()
    {
        using var temp = new PaintSandbox();
        string path = Path.Combine(temp.Next(), "config.json");
        File.WriteAllText(path, "{}");
        Parallel.For(0, 24, i => JsonFile.Patch(path, new Dictionary<string, object> { ["k" + i] = i }));
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        Check(doc.RootElement.EnumerateObject().Count() == 24, "几处同时改 config.json 的不同项：一项都不丢");
    }

    private static void HistoryWhileReadingTests()
    {
        var h = new HistoryStore(null);
        for (int i = 0; i < 500; i++) h.Add(Msg.User("旧"));
        Exception? broke = null;
        bool stop = false;
        var reader = Task.Run(() =>
        {
            try { while (!Volatile.Read(ref stop)) { int n = 0; foreach (var m in h.Messages) n += m.Content.Length; _ = h.Messages.Count(m => m.Role == "user") + h.TotalChars; } }
            catch (Exception ex) { broke = ex; }
        });
        for (int i = 0; i < 3000; i++) { h.Add(Msg.User("新")); if (i % 7 == 0) h.TruncateAfter(h.Messages.Count - 2); }
        Volatile.Write(ref stop, true);
        reader.Wait();
        Check(broke == null, "她一边往历史里加，别处一边在读：不出错" + (broke == null ? "" : "：" + broke.Message));

        var before = h.Messages;
        int count = before.Count;
        h.Add(Msg.Assistant("在"));
        Check(before.Count == count && h.Messages.Count == count + 1 && ReferenceEquals(h.Messages, h.Messages), "拿到手的那份不会自己变；没改动时不重复抄");
        var taken = h.TakeFrom(count - 1);
        Check(taken.Count == 2 && taken[1].Content == "在" && h.Messages.Count == count - 1, "从某条起整段拿出来");
        h.Replace(0, Msg.User("换过"));
        Check(h.Messages[0].Content == "换过", "换掉一条");
        h.Clear();
        Check(h.Messages.Count == 0 && h.LastUserIndex() == -1, "清空");
    }

    // ---------------- 读网页 ----------------

    /// <summary>没完没了的正文：数着被读走了多少。</summary>
    private sealed class EndlessBody : Stream
    {
        public long Read1;
        public bool Stall;
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (Stall) await Task.Delay(Timeout.Infinite, ct);
            buffer.Span.Fill((byte)'a');
            Read1 += buffer.Length;
            return buffer.Length;
        }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static async Task WebReadTests()
    {
        var body = new EndlessBody();
        HttpClient Serve(HttpContent content, string type)
        {
            content.Headers.TryAddWithoutValidation("Content-Type", type);
            return new HttpClient(new LambdaHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = content }));
        }
        Task<IPAddress[]> Outside(string host, CancellationToken _) => Task.FromResult(new[] { IPAddress.Parse("93.184.216.34") });
        async Task<string> Read(HttpClient http) => await new ReadWebpageTool(http, Outside).ExecuteAsync(Args("{\"url\":\"https://p.example/\"}"), CancellationToken.None);

        string r = await Read(Serve(new StreamContent(body), "text/plain"));
        Check(r.Contains("后面截掉了") && body.Read1 <= ReadWebpageTool.MaxBytes, "没完没了的网页：收够 4 MB 就停");

        var slow = Serve(new StreamContent(new EndlessBody { Stall = true }), "text/html");
        slow.Timeout = TimeSpan.FromMilliseconds(300);
        var limit = Task.Delay(TimeSpan.FromSeconds(20));
        var reading = Read(slow);
        Check(await Task.WhenAny(reading, limit) == reading && (await reading).StartsWith("打开超时"), "头收到了、正文一直不来：到点算超时，不会一直等");

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var gbk = Encoding.GetEncoding("gb2312");
        Check((await Read(Serve(new ByteArrayContent(gbk.GetBytes("<title>老站</title><p>中文正文</p>")), "text/html; charset=gb2312"))).Contains("中文正文"), "响应头写着 gb2312：按它读");
        Check((await Read(Serve(new ByteArrayContent(gbk.GetBytes("<meta http-equiv=\"Content-Type\" content=\"text/html; charset=gb2312\"><title>老站</title><p>中文正文</p>")), "text/html"))) is var meta && meta.StartsWith("老站") && meta.Contains("中文正文"), "只在网页里写了编码：也认");
        Check((await Read(Serve(new ByteArrayContent(Encoding.UTF8.GetBytes("<title>新站</title><p>好</p>")), "text/html; charset=\"没这种\""))).StartsWith("新站"), "编码名写得不对：当 UTF-8，不出错");

        // 连上去之前再查一次：查的时候是外网，连的时候换成了本机
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        Task<IPAddress[]> Home(string host, CancellationToken _) => Task.FromResult(new[] { IPAddress.Parse("93.184.216.34"), IPAddress.Loopback });
        bool refused = false;
        try { using var s = await ReadWebpageTool.ConnectAsync(new DnsEndPoint("evil.example", port), new Uri($"http://evil.example:{port}/"), Home, CancellationToken.None); }
        catch (HttpRequestException) { refused = true; }
        Check(refused && !listener.Pending(), "查的时候是外网、连的时候解析到本机：不连");
        using (var s = await ReadWebpageTool.ConnectAsync(new DnsEndPoint("127.0.0.1", port), new Uri("https://p.example/"), Home, CancellationToken.None))
            Check(s.CanWrite && listener.Pending(), "走本机的代理软件：照常连");
    }
}
