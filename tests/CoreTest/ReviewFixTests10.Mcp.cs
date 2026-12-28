#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Net;
using System.Net.Http;
using LolisChat.Plugin;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Budget;
using System.Threading;
using LolisChat.Features.Dialogue;
using LolisChat.Kernel.Settings;
using LolisChat.Features.Bond;
using LolisChat.Kernel.Journal;
using LolisChat.Features.Expression;
using LolisChat.Features.Life;
using LolisChat.Features.Calendar;
using LolisChat.Features.Companion;
using LolisChat.Features.Abilities;
using LolisChat.Kernel.World;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.Showcase;
using LolisChat.Kernel.Storage;
using LolisChat.Features.Memory;
using Api = LolisChat.LolisChatApi;
using LolisChat.Kernel.Muse;
using LolisChat.Core;
using LolisChat.Kernel;

internal static partial class Program
{
    private static async Task FixMcpLog()
    {
        using var sandbox = new PaintSandbox();
        string root = sandbox.Next(), js = Path.Combine(root, "fake.js"), log = Path.Combine(root, "log.txt");
        string? old = Log.Path;
        try
        {
            Log.Path = log;
            File.WriteAllText(js, FakeMcpJs.Replace("fake mcp starting", "测试回显甲")
                .Replace("else if (m.method === 'tools/list') {", "else if (m.method === 'tools/list') { send({id:m.id, error:{message:'测试回显乙'}}); return;"));
            using var pool = new McpPool(_ => new McpServerConfig { Command = "node", Args = new() { js } }, (_, _) => null, () => DateTime.Now);
            Check(await pool.Get("模拟") == null && pool.StatusOf("模拟")!.Contains("测试回显乙"), "MCP 回显：本机设置仍能看到启动失败原因");
            string text = File.ReadAllText(log);
            Check(text.Contains("启动失败") && !text.Contains("测试回显"), "MCP 回显：启动报错和标准错误不写日志");
            File.WriteAllText(js, FakeMcpJs.Replace("name: 'fake'", "name: '测试回显丙'"));
            Check(await pool.Get("正常") != null && !File.ReadAllText(log).Contains("测试回显丙"), "MCP 回显：握手返回的名字也不写日志");
        }
        finally { Log.Path = old; }
        foreach (string body in new[] { "MCP「模拟」启动失败：MCP 错误：测试回显乙", "MCP「模拟」：运行中（错误测试回显丙，2 个工具）" })
        {
            string line = Log.Redact("[2026-12-24 12:00:00] " + body);
            Check(Diagnosis.IsProblemEntry(line) && !Diagnosis.Scrub(line).Contains("测试回显"), "MCP 回显：旧日志反馈省略详情");
        }
    }

    private static async Task FixMcpStartup()
    {
        using var sandbox = new PaintSandbox();
        string js = Path.Combine(sandbox.Next(), "pages.js");
        async Task<string> Read(string script, int seconds, CancellationToken ct = default)
        {
            File.WriteAllText(js, script);
            using var client = new McpClient("模拟", new McpServerConfig { Command = "node", Args = new() { js } });
            try { await client.StartAsync(TimeSpan.FromSeconds(seconds), ct); return "读完"; }
            catch (TimeoutException) when (client.Tools.Count == 0) { return "超时"; }
            catch (InvalidDataException) when (client.Tools.Count == 0) { return "分页重复"; }
            catch (OperationCanceledException) { return "取消"; }
        }
        // 模拟一次重复的翻页标记，第三页才结束，旧实现不会一直跑。
        string repeat = "let page = 0;\n" + FakeMcpJs.Replace("!m.params.cursor", "++page <= 2");
        Check(await Read(repeat, 10) == "分页重复", "MCP 启动：重复的下一页不能继续累积工具，也不能交出半份清单");
        string slow = FakeMcpJs.Replace("const send =", "const write =").Replace("const rl =", "const send = o => setTimeout(() => write(o), 900);\nconst rl =");
        Check(await Read(slow, 2) == "超时", "MCP 启动：握手和所有分页合用一次时限");
        using var stop = new CancellationTokenSource(150);
        Check(await Read(slow, 10, stop.Token) == "取消", "MCP 启动：主动取消不报超时");
    }

    private static void FixMcpEmptyServer()
    {
        using var sandbox = new PaintSandbox();
        string file = Path.Combine(sandbox.Next(), "mcp.json");
        const string text = """{"mcpServers":{"未填":null,"正常":{"command":"模拟"},"停用":{"disabled":true}}}""";
        File.WriteAllText(file, text);
        var cfg = McpConfig.LoadOrCreate(file);
        try
        {
            var names = cfg.McpServers.Where(p => !p.Value.Disabled).Select(p => p.Key);
            Check(names.SequenceEqual(new[] { "正常" }) && cfg.McpServers["未填"].Disabled, "MCP 空项：重新连接只处理可用服务");
        }
        catch (NullReferenceException) { Check(false, "MCP 空项：重新连接遇到空项抛错"); }
        Check(File.ReadAllText(file) == text, "MCP 空项：不写回手改中的文件");
        File.WriteAllText(file, text.Replace("null", "{}"));
        Check(!McpConfig.LoadOrCreate(file).McpServers["未填"].Disabled, "MCP 空项：改回对象后重新读取");
    }

    private static async Task FixMcpStop()
    {
        using var sandbox = new PaintSandbox();
        string root = sandbox.Next(), js = Path.Combine(root, "server.js");
        string starting = Path.Combine(root, "starting");
        File.WriteAllText(js, "require('fs').writeFileSync(__dirname + '/starting','ok'); setTimeout(() => process.exit(), 4500);");
        var now = new DateTime(2026, 12, 25, 9, 0, 0);
        var cfg = new McpServerConfig { Command = "node", Args = new() { js } };
        using var pool = new McpPool(_ => cfg, (_, _) => null, () => now);
        var startup = pool.Get("临时");
        for (int i = 0; i < 300 && !File.Exists(starting); i++) await Task.Delay(20);
        Check(File.Exists(starting), "MCP 收尾：模拟服务已启动，握手还没回");
        pool.StopAll();
        Check(await Task.WhenAny(startup, Task.Delay(1500)) == startup && await startup == null, "MCP 收尾：重连不留旧握手等到自然退出");
        await startup.WaitAsync(TimeSpan.FromSeconds(10));
        File.WriteAllText(js, FakeMcpJs);
        var c = (await pool.Get("临时"))!;
        var work = c.CallToolAsync("slow", null, TimeSpan.FromSeconds(6), default);
        now = now.AddMinutes(31);
        Check(c.Busy && pool.Rest().Count == 0 && c.Running, "MCP 收尾：自动休息不打断正在用的服务");
        pool.StopAll();
        try { await work.WaitAsync(TimeSpan.FromSeconds(2)); Check(false, "MCP 收尾：断线不能算成功"); }
        catch (IOException) { Check(!c.Busy && !c.Running, "MCP 收尾：已发未回的调用收到断线"); }
        catch (TimeoutException) { Check(false, "MCP 收尾：关闭后调用还在等"); }
    }
}
