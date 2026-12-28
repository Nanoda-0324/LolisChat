using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using LolisChat.Features.Abilities;

/// <summary>MCP 的 server 什么时候开、什么时候关。假 server 见 ToolsTests.FakeMcpJs。</summary>
internal static partial class Program
{
    private static async Task McpPoolTests(McpServerConfig cfg)
    {
        Console.WriteLine("[MCP] 用到才开，闲着就关");
        var now = new DateTime(2026, 12, 26, 20, 0, 0);
        int opened = 0;
        var keep = new McpServerConfig { Command = cfg.Command, Args = cfg.Args, KeepRunning = true };
        var bad = new McpServerConfig { Command = "node", Args = new List<string> { "没有这个文件.js" } };
        McpServerConfig Of(string n) => n switch { "甲" => cfg, "常开" => keep, "坏的" => bad, _ => null };
        using var pool = new McpPool(Of, (_, c) => { opened++; return c.Tools.Count == 2 ? null : "；工具不对"; }, () => now);
        Check(pool.StatusOf("甲") == null && pool.Rest().Count == 0, "没人用：一个都不开");
        var two = await Task.WhenAll(pool.Get("甲"), pool.Get("甲"));
        Check(two[0] is { Running: true } && two[0] == two[1] && opened == 1 && pool.StatusOf("甲").StartsWith("运行中（fake，2 个工具）"), "两处一起要：只开一个，都拿到它", pool.StatusOf("甲"));
        now += TimeSpan.FromMinutes(29);
        Check(pool.Rest().Count == 0 && await pool.Get("甲") == two[0], "闲了二十九分钟：还开着");
        now += TimeSpan.FromMinutes(29);
        Check(pool.Rest().Count == 0, "刚才用过，重新数");
        var always = await pool.Get("常开");
        now += TimeSpan.FromMinutes(31);
        Check(pool.Rest().SequenceEqual(new[] { "甲" }) && !two[0].Running && pool.StatusOf("甲") == null && always.Running, "半小时没用：关掉；写了一直开着的不关");
        var again = await pool.Get("甲");
        Check(again is { Running: true } && again != two[0] && opened == 3, "再用到：重新开，不用等");
        again.Dispose();
        Check(pool.StatusOf("甲").StartsWith("退出了") && await pool.Get("甲") is { Running: true } back && back != again, "自己退出了的：再用时重连");
        (await pool.Get("甲")).Dispose();
        Check(await pool.Get("甲") == null, "刚重连过又退出：三十秒内不反复试");
        now += TimeSpan.FromSeconds(31);
        Check(await pool.Get("甲") is { Running: true }, "过了三十秒：再试");
        Check(await pool.Get("坏的") == null && pool.StatusOf("坏的").StartsWith("失败："), "开不起来：照实说", pool.StatusOf("坏的"));
        Check(await pool.Get("没有的") == null && pool.StatusOf("没有的") == null, "没配的、停用的：不开");
        var last = await pool.Get("甲");
        pool.Dispose();
        Check(!last.Running && !always.Running && await pool.Get("甲") == null, "退出 VPet：全关掉，也不再开新的");
    }
}
