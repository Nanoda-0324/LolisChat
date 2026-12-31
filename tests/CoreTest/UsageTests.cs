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

/// <summary>用量账本。</summary>
internal static partial class Program
{
    private static async Task UsageTests()
    {
        Console.WriteLine("[用量] 峰谷、节假日、合并两个账本、按来源分");
        var p = new LolisChat.Features.Abilities.Pricing(LolisChat.Features.Abilities.Pricing.ParseHolidays("# x\n2026-10-01 国庆\n"), LolisChat.Features.Abilities.Pricing.ParseRate("# 汇率\n7.00\n"));
        Check(p.IsPeak(new DateTime(2026, 11, 30, 10, 0, 0)) && !p.IsPeak(new DateTime(2026, 11, 30, 13, 0, 0))
            && !p.IsPeak(new DateTime(2026, 11, 29, 10, 0, 0)) && !p.IsPeak(new DateTime(2026, 10, 1, 10, 0, 0)) && p.IsPeak(new DateTime(2026, 11, 30, 17, 59, 0)),
            "峰时：工作日 9–12、14–18；周末、节假日、午休不算");
        var rec = new LolisChat.Features.Abilities.UsageRecord { Time = new DateTime(2026, 11, 30, 10, 0, 0), Model = "deepseek-flash", Prompt = 1_000_000, CacheHit = 0, CacheMiss = 1_000_000, Completion = 1_000_000 };
        Check(Math.Abs(p.Cost(rec) - 1.50) < 1e-9, "峰时 100 万未命中 + 100 万输出 = $1.50");
        rec.Time = rec.Time.AddHours(3);
        Check(Math.Abs(p.Cost(rec) - 0.75) < 1e-9, "谷时半价");
        Check(p.Cost(new LolisChat.Features.Abilities.UsageRecord { Model = "deepseek-pro", Prompt = 100 }) == 0, "非 flash 不估价");

        string root = Path.Combine(Path.GetTempPath(), "lolischat_usage_" + Guid.NewGuid().ToString("N"));
        string a = Path.Combine(root, "a"), b = Path.Combine(root, "b");
        Directory.CreateDirectory(a); Directory.CreateDirectory(b);
        File.WriteAllText(Path.Combine(a, "usage-20261130.jsonl"),
            "{\"t\":\"10:00:00\",\"m\":\"deepseek-flash\",\"p\":1000,\"c\":10,\"h\":900,\"mi\":100,\"rt\":0}\n" +
            "{\"t\":\"23:54:22\",\"m\":\"deepseek-flash\",\"p\":2000,\"c\":30,\"h\":1000,\"mi\":1000,\"rt\":0,\"tag\":\"selfcare\"}\n坏行\n");
        File.WriteAllText(Path.Combine(b, "usage-20261129.jsonl"), "{\"t\":\"12:00:00\",\"m\":\"deepseek-flash\",\"p\":500,\"c\":5,\"h\":0,\"mi\":500}\n");
        var book = new LolisChat.Features.Abilities.UsageBook(new[] { a, b }, p);
        string today = book.Report("today", new DateTime(2026, 11, 30, 23, 59, 0));
        Check(today.Contains("【今天】请求 2 次") && today.Contains("命中率 63.3%") && today.Contains("自理时选活动 1 次") && today.Contains("聊天 1 次"), "今天：两条，命中率按 hit/(hit+miss)，按来源分开");
        Check(book.Report("today", new DateTime(2026, 11, 30, 12, 0, 0)).Contains("请求 1 次"), "今天只算到此刻");
        Check(book.Report("week", new DateTime(2026, 11, 30, 23, 59, 0)).Contains("请求 3 次"), "多个目录同格式合并");
        Check(book.Report("all", new DateTime(2026, 11, 30, 23, 59, 0)).Contains("自 2026-11-29"), "all 从最早一天起");
        Check(book.Report("yesterday", new DateTime(2026, 11, 30, 23, 59, 0)).Contains("请求 1 次"), "昨天");
        var tool = new LolisChat.Features.Abilities.TokenUsageTool(() => book);
        Check((await tool.ExecuteAsync(Args("{}"), CancellationToken.None)).StartsWith("【今天】"), "工具默认 today");

        Directory.Delete(root, true);
        string flying = Path.Combine(Path.GetTempPath(), "lolis_flight_" + Guid.NewGuid().ToString("N"));
        var firstRate = new ModelProfile { Name = "备用", BaseUrl = "https://a.example/v1", PriceMiss = 2, Currency = "USD" };
        var nextRate = new ModelProfile { Name = "备用", BaseUrl = "https://b.example/v1", PriceMiss = 100, Currency = "USD" };
        ModelProfile current = firstRate;
        var during = new UsageLedger(flying) { Prices = _ => current };
        var route = new LolisConfig { ApiBaseUrl = firstRate.BaseUrl, Profile = firstRate.Name, ApiKey = "mock", Model = "mock" };
        using var client = new DeepSeekClient(() => route, new LambdaHandler(_ =>
        {
            current = null; // 发出后改名，回包后又用原名配了另一家
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"choices\":[{\"message\":{\"content\":\"ok\"}}],\"usage\":{\"prompt_tokens\":1000000}}") };
        }));
        client.Ledger = during;
        during.Record(await client.SendAsync(new[] { Msg.User("试") }, null, CancellationToken.None));
        current = nextRate;
        var rates = new Pricing(null, 7) { ProfileLookup = _ => current };
        Check(rates.Cost(new UsageBook(new[] { flying }, rates).Load(DateTime.Now).Single()) == 2, "在途时改名又复用旧名：保留发出时的价");
        Directory.Delete(flying, true);
        LedgerPriceTests(p);
    }

    /// <summary>同一份档案换成别家（12-31 起选服务商不另建）：以前的账按当时那家的价，不按新一家的重算。</summary>
    private static void LedgerPriceTests(Pricing p)
    {
        string dir = Path.Combine(Path.GetTempPath(), "lolischat_price_" + Guid.NewGuid().ToString("N"));
        var now = new ModelProfile { Name = "我的", BaseUrl = "https://a.example/v1", PriceHit = 1, PriceMiss = 2, PriceOut = 3, OffPeakFactor = 1, Currency = "USD" };
        var led = new UsageLedger(dir) { Prices = n => n == now?.Name ? now : null };
        ChatResult Asked(string url) => new ChatResult { Model = "x-flash", Profile = "我的", BaseUrl = url, Usage = new Usage { Prompt = 1_000_000, CacheHit = 0, CacheMiss = 1_000_000 } };
        led.Record(Asked("https://user:secret@a.example/v1?key=secret"));
        string line = File.ReadAllText(Directory.GetFiles(dir).Single());
        Check(line.Contains("\"at\":\"https://a.example\"") && !line.Contains("secret") && !line.Contains("/v1"), "账本只记协议和域名，不带账号、路径、参数");
        var price = new Pricing(new List<DateTime>(), 7) { ProfileLookup = n => n == now?.Name ? now : null };
        double[] Costs() => new UsageBook(new[] { dir }, price).Load(DateTime.Now).Select(price.Cost).ToArray();
        Check(Costs().SequenceEqual(new[] { 2.0 }), "没换过：按档案的价格");
        now.PriceMiss = 5;
        Check(Costs().SequenceEqual(new[] { 5.0 }), "同一家改了价格：以前的跟着改（填错了改得回来）");
        now = new ModelProfile { Name = "我的", BaseUrl = "https://b.example/v1", PriceMiss = 100, OffPeakFactor = 1, Currency = "USD" };
        Check(Costs().SequenceEqual(new[] { 2.0 }), "换成更贵的一家：以前的不涨");
        led.Record(Asked("https://b.example/v1"));
        now = new ModelProfile { Name = "我的", BaseUrl = "https://free.example/v1", OffPeakFactor = 1 };
        led.Record(Asked("https://free.example/v1"));
        led.Record(Asked("https://b.example/v1"));   // 换之前发出去、换之后才回来的：对不上价格，不拿新一家的充数
        Check(Costs().SequenceEqual(new[] { 2.0, 100.0, 0.0, 0.0 }), "再换成不收费的：花过的不清零，不收费的是 0");
        now = new ModelProfile { Name = "我的", BaseUrl = "https://b.example/v1", PriceMiss = 100, OffPeakFactor = 1, Currency = "USD" };
        Check(Costs()[2] == 0, "从不收费的换到收费的：免费那阵子不变成花钱");
        now = null;
        Check(Costs().SequenceEqual(new[] { 2.0, 100.0, 0.0, 0.0 }), "档案删了、改了名：照样按当时的价格，不当成 DeepSeek 估");
        led.Record(new ChatResult { Model = "x-flash", Profile = "看图接口", BaseUrl = "https://eye.example/v1", Usage = new Usage { Prompt = 1_000_000, CacheHit = 0, CacheMiss = 1_000_000 } });
        Check(Costs().Last() > 0 && !File.ReadLines(Directory.GetFiles(dir).Single()).Last().Contains("\"at\""), "单独的看图接口不在档案表里：照旧估价，不变成 0");
        File.WriteAllText(Directory.GetFiles(dir).Single(), "{\"t\":\"00:00:01\",\"m\":\"x\",\"p\":1,\"pf\":\"我的\",\"at\":\"https://a.example\",\"pr\":[1,\"坏\"]}\n");
        Check(Costs().SequenceEqual(new[] { 0.0 }), "价格那几格坏了：这一条照样算进次数，只是不估价");
        string bad = "{\"t\":\"00:00:01\",\"m\":\"x\",\"p\":1000000,\"pf\":\"我的\",\"at\":\"https://a.example\",\"pr\":";
        File.WriteAllLines(Directory.GetFiles(dir).Single(), new[] { "[1,-2,3,1],\"pc\":\"USD\"}", "[1,1e999,3,1],\"pc\":\"USD\"}",
            "[1,2,3,1],\"pc\":\"坏\"}", "[1,2,3,2],\"pc\":\"USD\"}" }.Select(x => bad + x));
        Check(Costs().SequenceEqual(new[] { 0d, 0d, 0d, 0d }), "负价、溢出、坏币种和坏折扣仍计次数，不计金额");
        Directory.Delete(dir, true);
    }
}
