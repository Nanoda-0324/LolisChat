using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;

/// <summary>降低门槛：去哪拿密钥、要不要钱、抓到模型列表以后挑哪个、接不上时怎么说。界面上的样子在 PluginRig panel 里看。</summary>
internal static partial class Program
{
    private static async Task ConnectTests()
    {
        PresetTable();
        PickAfterFetch();
        Troubles();
        await SlowFetch();
        await ThinkingSwitchTests();
        await UnfinishedTests();
    }

    private static void PresetTable()
    {
        Console.WriteLine("[接模型] 服务商表：去哪拿密钥、要不要钱");
        var all = ModelPresets.All;
        Check(all[0].Name == "智谱" && all[1].Name == "DeepSeek 官方" && all.TakeLast(2).All(p => p.Cost == ModelPresets.Cost.Local), "顺序：能免费试的、作者在用的在前，本机跑的在最后");
        // 按钮会用浏览器打开它：只许这几家自己的网站，不带参数
        var own = new Dictionary<string, string>
        {
            ["智谱"] = "bigmodel.cn", ["DeepSeek 官方"] = "deepseek.com", ["硅基流动"] = "siliconflow.cn", ["阿里云百炼"] = "aliyun.com", ["Kimi"] = "kimi.com",
            ["OpenAI"] = "openai.com", ["OpenRouter"] = "openrouter.ai", ["本地 Ollama"] = "ollama.com", ["本地 LM Studio"] = "lmstudio.ai",
        };
        Check(all.All(p => own.TryGetValue(p.Name, out string site) && Uri.TryCreate(p.KeyUrl, UriKind.Absolute, out var u) && u.Scheme == "https"
            && (u.Host == site || u.Host.EndsWith("." + site)) && u.Query == "" && u.Fragment == ""), "拿密钥的网页：都是各家自己的 https 网站，不带参数");
        Check(DateTime.TryParseExact(ModelPresets.Checked, "yyyy-MM-dd", null, 0, out _) && all.All(p => p.CostNote.Length is > 0 and < 70), "要不要钱：每家一句话，有查的日期");
        Check(all.All(p => !Regex.IsMatch(p.CostNote, @"\d+\s*(万|元|块|次|天|token|%|％)")), "…不写送多少、多少钱：各家随时会改");
        var zhipu = all[0];
        Check(zhipu.Model.Length > 0 && zhipu.CostNote.Contains(zhipu.Model) && zhipu.ToProfile("智谱").ThinkingParam, "智谱：模型名预填好，带上能关思考的参数（它默认先想再答，短句会被想光字数）");
        Check(all.First(p => p.Name == "阿里云百炼").CostNote.Contains("自动按量计费"), "百炼：试用完会自动扣钱，说清楚");
        Check(all.All(p => !(p.CostNote + p.Tip + p.Name).Contains("免费")), "预置的几家不写「免费」（12-31 用户定的：各家随时会变，写了又用不了更糟）");
        Check(Uri.TryCreate(ModelPresets.FreeNow.Url, UriKind.Absolute, out var free) && free.Scheme == "https" && free.Host.EndsWith("." + ModelPresets.FreeNow.Name.ToLowerInvariant() + ".cn") && free.Query == "" && free.Fragment == ""
            && DateTime.TryParseExact(ModelPresets.FreeNow.Date, "yyyy-MM-dd", null, 0, out _) && ModelPresets.FreeNow.Model.Length > 0, "最近的免费 API：那一家自己的 https 网页，写着哪天验证的、哪个模型");
        Check(ModelPresets.ByAddress("https://api.deepseek.com/v1")?.Name == "DeepSeek 官方" && ModelPresets.ByAddress("https://relay.example/v1") == null && ModelPresets.ByAddress("") == null
            && ModelPresets.ByAddress("http://localhost:1234/v1")?.Name == "本地 LM Studio", "按地址认是哪一家；不认识的不猜");
        Check(!ModelPresets.MayAutoSend(zhipu.BaseUrl, typing: false, typedKey: true, picked: null, savedAddress: "https://x.example"), "认得出是哪家、可他没亲手选：刚填的密钥照旧不自动发");
    }

    private static void PickAfterFetch()
    {
        Console.WriteLine("[接模型] 抓到列表以后：他填的不替他换，可能要钱的不替他挑");
        var zhipu = ModelPresets.All.First(p => p.Name == "智谱");
        var flow = ModelPresets.All.First(p => p.Name == "硅基流动");
        var deep = ModelPresets.All.First(p => p.Name == "DeepSeek 官方");
        var r = ModelApi.AfterFetch(new[] { "deepseek-v4-flash", "deepseek-v4-pro" }, "", deep);
        Check(r == ("deepseek-v4-flash", "已获取 2 个模型，已预选 deepseek-v4-flash", false), "空着：替他挑一个：" + r.say);
        r = ModelApi.AfterFetch(new[] { "deepseek-v4-flash", "deepseek-v4-pro" }, "deepseek-v4-pro", deep);
        Check(r == ("deepseek-v4-pro", "已获取 2 个模型", false) && !r.say.Contains("密钥"), "他挑过的在列表里：留着；只说抓到几个，不说密钥没问题");
        r = ModelApi.AfterFetch(new[] { "gpt-x", "gpt-chat" }, "nope", null);
        Check(r.model == "nope" && r.bad && r.say.Contains("没有「nope」"), "他手打的不在列表里：不换，说一声：" + r.say);
        r = ModelApi.AfterFetch(new[] { "glm-5", "glm-4.7-flash" }, zhipu.Model, zhipu);
        Check(r == (zhipu.Model, "已获取 2 个模型", false), "预填的那个在列表里：就用它");
        r = ModelApi.AfterFetch(new[] { "glm-5-flash", "glm-5" }, zhipu.Model, zhipu);
        Check(r.model == zhipu.Model && !r.bad && r.say.Contains("没有预填的「glm-4.7-flash」") && r.say.Contains("不代表不可用") && r.say.Contains("连通测试"), "预填的不在列表里（智谱就这样，照样能用）：不替他换，也不说成没有了：" + r.say);
        r = ModelApi.AfterFetch(new[] { "Qwen/chat", "b-flash" }, "", flow);
        Check(r.model == "" && !r.bad && r.say.Contains("请选择一个"), "有免费也有收费的那几家：空着也不替他挑：" + r.say);
        r = ModelApi.AfterFetch(Array.Empty<string>(), "手打的", flow);
        Check(r.model == "手打的" && r.bad, "没给列表：留着他填的，叫他手打");
    }

    private static void Troubles()
    {
        Console.WriteLine("[接模型] 接不上时怎么说");
        Check(ConnectTrouble.Explain("不通：HTTP 503 忙（401 ms）")?.kind == ConnectTrouble.NoNet, "耗时正好是 401 毫秒：不当成密钥不对");
        Check(ConnectTrouble.Explain("HTTP 401：无效的令牌")?.kind == ConnectTrouble.BadKey && ConnectTrouble.Explain("奇怪的话") == null && ConnectTrouble.Explain(null) == null, "认得出的归类，认不出的给原话");
        foreach (string e in new[] { "HTTP 401", "HTTP 402", "HTTP 429", "HTTP 404", "超时" })
            Check(!Regex.IsMatch(ConnectTrouble.Explain(e)!.Value.why, "去接模型|重试打招呼|第 2 步"), "原因那半不提引导里才有的按钮：" + e);
        Check(ConnectTrouble.Greeting(true, false, "HTTP 429", false).where.Contains("重试打招呼") && ConnectTrouble.Greeting(true, false, "HTTP 401", false).where.Contains("去接模型"), "引导里照旧说点哪个按钮");
    }

    private static async Task SlowFetch()
    {
        Console.WriteLine("[接模型] 抓列表等太久要说，他不要了才不出声");
        System.Net.Http.HttpClient.DefaultProxy = new WebProxy();
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();   // 接上了，一直不回
        string url = $"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}/v1";
        async Task<Exception> Fails(Func<Task> go) { try { await go(); return null; } catch (Exception ex) { return ex; } }
        var slow = await Fails(() => ModelApi.FetchModelsAsync(url, "k", default, waitSeconds: 1));
        Check(slow is TimeoutException && slow.Message == "超时，1 秒没有响应" && ConnectTrouble.Explain(slow.Message)?.kind == ConnectTrouble.NoNet, "一直不回：超时，说得出来：" + slow?.Message);
        using var stop = new CancellationTokenSource(200);
        var gone = await Fails(() => ModelApi.FetchModelsAsync(url, "k", stop.Token, waitSeconds: 20));
        Check(gone is OperationCanceledException, "他换了地址、走开了：是取消，不是超时");
    }
}
