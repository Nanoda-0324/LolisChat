using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Companion;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.Time;

/// <summary>12-18 体验改进：心气区间（最低、最高、大多时候）、看图接口和搜索服务。</summary>
internal static partial class Program
{
    private static void ExperienceTests()
    {
        Console.WriteLine("[体验改进] 心气区间");
        var s = new MoraleHistoryState();
        var day = new DateTime(2026, 12, 18);
        MoraleHistory.Record(s, day, 60, 0.5);
        MoraleHistory.Record(s, day, 60, 300);   // 一笔最多算 2 分钟（VPet 卡住、电脑睡眠回来那段不算）
        for (int i = 0; i < 100; i++) MoraleHistory.Record(s, day, 63.4, 0.5);
        MoraleHistory.Record(s, day, 78, 0.5);
        MoraleHistory.Record(s, day, 51.6, 0.5);
        var r = MoraleHistory.Range(s, day);
        Check(r != null && r.Min == 51.6 && r.Max == 78 && r.Typical == 63 && Math.Abs(r.Minutes - 53.5) < 0.01,
            "心气区间：最低、最高按原值，大多时候按待的时间算中位数（换档那几下不算），一笔最多 2 分钟");
        Check(MoraleHistory.Range(s, day.AddDays(1)) == null && MoraleHistory.Range(null, day) == null, "那天没记：空的");

        MoraleHistory.Record(s, day.AddDays(1), 40, 0);
        MoraleHistory.Record(s, day.AddDays(1), double.NaN, 1);
        Check(s.Days.Count == 1, "0 分钟、不是数的不记");
        MoraleHistory.Record(s, day.AddDays(MoraleHistory.KeepDays + 1), 50, 1);
        Check(s.Days.Count == 1 && s.Days[0].Day == MoraleHistory.Key(day.AddDays(MoraleHistory.KeepDays + 1)), "太旧的日子删掉");

        var json = JsonSerializer.Serialize(s);
        var back = JsonSerializer.Deserialize<MoraleHistoryState>(json);
        Check(MoraleHistory.Range(back, day.AddDays(MoraleHistory.KeepDays + 1))?.Typical == 50, "存盘读回来一样");
    }

    private static async Task LineTests()
    {
        Console.WriteLine("[体验改进] 看图接口、搜索服务");
        // ---- 看图：不填跟着对话模型，填了地址走单独的接口 ----
        Check(VisionConfig.BaseUrl("api.v.example") == "https://api.v.example/v1" && VisionConfig.BaseUrl("https://a.example/v1/") == "https://a.example/v1"
            && VisionConfig.BaseUrl("https://a.example/api/v3/chat/completions") == "https://a.example/api/v3" && VisionConfig.BaseUrl("  ") == "",
            "看图地址：补 https://、只写域名补 /v1、写了路径照用、去掉 /chat/completions");
        var cur = new LolisConfig { ApiBaseUrl = "https://relay.example/v1", ApiKey = "chat-key", Model = "chat-model", Profile = "中转" };
        Check(SeeImageTool.Route(cur, new VisionConfig(), null, null) is var same && same.ApiBaseUrl == cur.ApiBaseUrl && same.Model == "chat-model", "看图都不填：用对话模型自己看");
        var own = SeeImageTool.Route(cur, new VisionConfig { Endpoint = "vl.example", Model = "qwen-vl" }, "vl-key", null);
        Check(own.ChatEndpoint == "https://vl.example/v1/chat/completions" && own.ApiKey == "vl-key" && own.Model == "qwen-vl" && cur.ApiKey == "chat-key", "填了看图地址：走它的地址、密钥、模型（对话那份不动）");
        var ownNoKey = SeeImageTool.Route(cur, new VisionConfig { Endpoint = "vl.example" }, "", null);
        var sameHostNoKey = SeeImageTool.Route(cur, new VisionConfig { Endpoint = "relay.example/v2" }, "", null);
        Check(ownNoKey.ApiKey == "" && ownNoKey.Model == "chat-model" && sameHostNoKey.ApiKey == "chat-key", "看图地址填了不同域名不继承对话密钥；同域名才继承");
        Check(new VisionConfig().Model == "", "看图模型默认空（跟着对话模型），不再写死 deepseek-flash");

        // ---- 搜索服务：去哪 ----
        Check(SearchProviders.Target(new SearchConfig(), "k").Provider == SearchProviders.Web, "不填：免费的网页搜索");
        var noKey = SearchProviders.Target(new SearchConfig { Provider = "bocha" }, "");
        Check(noKey.Provider == SearchProviders.Web && noKey.Fallback.Contains("博查"), "选了要密钥的服务没填密钥：先用网页搜索，写明原因");
        var missing = SearchProviders.Target(new SearchConfig { Provider = "searxng", Endpoint = "  " }, null);
        var empty = new LambdaHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("") });
        using var http = new HttpClient(empty);
        string message = await new SearchWebTool(http, () => missing).ExecuteAsync(Args("""{"query":"离线样本"}"""), default);
        Check(empty.Seen.Count == 0 && message.Contains("SearXNG") && message.Contains("网址"), "自建搜索缺地址时提示并且零请求");
        string sites = System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRoot(), "src/Plugin/Features/Abilities/ErrandModule.Sites.cs"));
        int stop = sites.IndexOf("if (target.MissingAddress", StringComparison.Ordinal);
        Check(stop >= 0 && stop < sites.IndexOf("_host.SearchWebAsync", StringComparison.Ordinal), "查陌生网站也先拦缺地址，再考虑公共搜索");
        Check(missing.Provider == SearchProviders.SearXNG && missing.Fallback == null
            && SearchProviders.Target(new SearchConfig { Provider = "searxng", Endpoint = "sx.example" }, null).Url == "https://sx.example/search", "SearXNG 要填网址，写到域名就行");
        var tav = SearchProviders.Target(new SearchConfig { Provider = "tavily" }, "", "tvly-old", "https://relay.example/s");
        Check(tav.Provider == SearchProviders.Tavily && tav.Key == "tvly-old" && tav.Url == "https://relay.example/s", "选 Tavily 没填 search.key：认早先的 tavily.key 和它的 endpoint");
        Check(SearchProviders.Target(new SearchConfig { Provider = "brave" }, "bk").Url == SearchProviders.DefaultUrl("brave")
            && SearchProviders.Target(new SearchConfig { Provider = "BOCHA", Endpoint = "relay.example/bocha" }, "k").Url == "https://relay.example/bocha", "网址空用官方的，填了用填的");
        var cfg = new SearchConfig { Provider = "什么", Endpoint = "  " };
        SearchConfig.Normalize(cfg);
        Check(cfg.Provider == SearchProviders.Web && cfg.Endpoint == "", "认不出的服务当不填");

        // ---- 几家的结果写成一样的格式 ----
        string bocha = SearchProviders.Format("bocha", "q", "{\"code\":200,\"data\":{\"webPages\":{\"value\":[{\"name\":\"标题甲\",\"url\":\"https://a.example\",\"snippet\":\"短的\",\"summary\":\"长一点的摘要\"}]}}}");
        Check(bocha.Contains("1. 标题甲") && bocha.Contains("https://a.example") && bocha.Contains("长一点的摘要"), "博查：data.webPages.value，摘要优先 summary");
        string brave = SearchProviders.Format("brave", "q", "{\"web\":{\"results\":[{\"title\":\"B&amp;C\",\"url\":\"https://b.example\",\"description\":\"有<strong>高亮</strong>\"}]}}");
        Check(brave.Contains("1. B&C") && brave.Contains("有高亮"), "Brave：web.results，去掉高亮标签");
        string sx = SearchProviders.Format("searxng", "q", "{\"results\":[{\"title\":\"S\",\"url\":\"https://s.example\",\"content\":\"内容\"},{\"title\":\"\",\"url\":\"\"}]}");
        Check(sx.Contains("1. S") && !sx.Contains("2. "), "SearXNG：results，空的跳过");
        Check(SearchProviders.Format("brave", "q", "{}").Contains("（没有结果）"), "认不出的：没有结果");

        // ---- 请求：密钥只在请求头 ----
        var h = new LambdaHandler(r => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"web\":{\"results\":[{\"title\":\"T\",\"url\":\"https://t.example\"}]}}") });
        var t = SearchProviders.Target(new SearchConfig { Provider = "brave" }, "brave-key");
        string res = await new SearchWebTool(new HttpClient(h), () => t).ExecuteAsync(Args("{\"query\":\"天 气\"}"), CancellationToken.None);
        Check(h.Seen[0].RequestUri.AbsoluteUri.Contains("q=%E5%A4%A9+%E6%B0%94") && h.Seen[0].Headers.GetValues("X-Subscription-Token").Single() == "brave-key" && !res.Contains("brave-key") && res.Contains("1. T"),
            "Brave：搜索词进网址，密钥在请求头、不进结果");

        // ---- 服务报错：退回网页搜索，前面写一句为什么 ----
        var hf = new LambdaHandler(r => r.RequestUri.Host == "www.bing.com"
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<li class=\"b_algo\"><h2><a href=\"https://x.example\">备胎</a></h2><p>摘要</p></li>") }
            : new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("{\"message\":\"invalid key\"}") });
        var tb = SearchProviders.Target(new SearchConfig { Provider = "bocha" }, "bad");
        res = await new SearchWebTool(new HttpClient(hf), () => tb).ExecuteAsync(Args("{\"query\":\"q\"}"), CancellationToken.None);
        Check(res.StartsWith("（博查 没连上：401 invalid key") && res.Contains("1. 备胎") && hf.Seen.Count == 2, "服务报错：退回网页搜索，结果前面写明为什么");
    }

    private static void TransferTests()
    {
        Console.WriteLine("[体验改进] 设置的导出、导入、恢复默认");
        string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lolis-transfer-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            System.IO.File.WriteAllText(path, "{\"vision\":{\"enabled\":false,\"note\":\"手写的说明\"},\"search\":{\"provider\":\"bocha\"}}");
            var store = new SettingsStore(path, new ManualClock(new DateTime(2026, 12, 18, 12, 0, 0)));
            var vision = store.Section<VisionConfig>();
            var search = store.Section<SearchConfig>();
            Check(!vision.Value.Enabled && search.Value.Provider == "bocha", "读进来");

            var env = SettingsTransfer.Export(store.Snapshot(), "2.0.0", new DateTime(2026, 12, 18, 12, 30, 0));
            Check((string)env["kind"] == SettingsTransfer.Mark && (string)env["exported"] == "2026-12-18 12:30" && env["settings"]["vision"]["note"].ToString() == "手写的说明", "导出：信封带记号、时间，里面是整份设置（没写说明的键也在）");

            var back = SettingsTransfer.Import(env.ToJsonString(), out string err);
            Check(back != null && err == "" && back.Count == 2, "导入认自己导出的信封");
            var raw = SettingsTransfer.Import("{\"vision\":{\"enabled\":true},\"oops\":3}", out err);
            Check(raw != null && raw.Count == 1 && raw.ContainsKey("vision"), "也认直接拷过来的 settings.json（不是对象的项丢掉）");
            Check(SettingsTransfer.Import("不是 json", out err) == null && err.StartsWith("不是 JSON")
                && SettingsTransfer.Import("{\"kind\":\"别家\",\"settings\":{}}", out err) == null && err.Contains("不是 LolisChat")
                && SettingsTransfer.Import("{}", out err) == null && err == "文件中没有设置项" && SettingsTransfer.Import("[1]", out err) == null,
                "读不懂、别家的、空的、不是对象的：不导入，写明原因");

            int changed = 0;
            vision.Changed += _ => changed++;
            store.ReplaceAll(raw);
            Check(vision.Value.Enabled && search.Value.Provider == SearchProviders.Web && changed == 1, "整份换掉：文件里有的节照它，没有的回到默认，变了的节收到通知");
            var onDisk = new SettingsStore(path, new ManualClock(new DateTime(2026, 12, 18, 13, 0, 0)));
            Check(onDisk.Section<VisionConfig>().Value.Enabled && !onDisk.Has("search"), "换完写进了文件");
            store.ReplaceAll(new System.Text.Json.Nodes.JsonObject());
            Check(!store.Has("vision") && vision.Value.Enabled && vision.Value.Model == "", "全部恢复默认：每节都用默认值");
        }
        finally { try { System.IO.File.Delete(path); } catch (System.IO.IOException) { } }
    }
}
