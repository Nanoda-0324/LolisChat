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
        Check(today.Contains("【今天】请求 2 次") && today.Contains("命中率 63.3%") && today.Contains("自理挑活 1 次") && today.Contains("聊天 1 次"), "今天：两条，命中率按 hit/(hit+miss)，按来源分开");
        Check(book.Report("today", new DateTime(2026, 11, 30, 12, 0, 0)).Contains("请求 1 次"), "今天只算到此刻");
        Check(book.Report("week", new DateTime(2026, 11, 30, 23, 59, 0)).Contains("请求 3 次"), "多个目录同格式合并");
        Check(book.Report("all", new DateTime(2026, 11, 30, 23, 59, 0)).Contains("自 2026-11-29"), "all 从最早一天起");
        Check(book.Report("yesterday", new DateTime(2026, 11, 30, 23, 59, 0)).Contains("请求 1 次"), "昨天");
        var tool = new LolisChat.Features.Abilities.TokenUsageTool(() => book);
        Check((await tool.ExecuteAsync(Args("{}"), CancellationToken.None)).StartsWith("【今天】"), "工具默认 today");

        Directory.Delete(root, true);
    }
}
