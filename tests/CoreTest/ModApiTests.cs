using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using Api = LolisChat.LolisChatApi;

/// <summary>插件协议：别的 mod 登记的工具（名字、参数说明、限时、出错）、工具表的增删、关键词挂工具。</summary>
internal static partial class Program
{
    private static void ModWithdrawTest()
    {
        string stem = new string('z', 32), raw = stem + "工具", id = ModTool.SafeName(raw);
        bool Add(string name) => Api.RegisterTool("撤回测试", name, "", null, _ => "好");
        bool Has(string name) => Api.Registered().Contains($"工具 {name}（撤回测试）");
        try
        {
            Check(Add(stem) && Add(raw) && !Api.RegisterTool("另一家", stem, "", null, _ => ""), "长短原名分别登记，换署名不能覆盖");
            Check(Api.UnregisterTool(id) && !Has(id) && Has("mod_" + stem), "撤回长公开名不能误删短名");
            Check(!Api.UnregisterTool(id) && Has("mod_" + stem), "重复撤回不再截短猜测");
            Check(Api.UnregisterTool(stem) && Add(raw) && Add(id), "原名能撤回，公开名也能是别的工具原名");
            Check(!Api.UnregisterTool(id) && Has(id) && Has("mod_" + stem), "撤回名称有两种解释时两项都保留");
            Check(Api.UnregisterTool(" " + raw + " ") && Api.UnregisterTool(id), "消除歧义后可分别按原名撤回");
        }
        finally
        {
            Api.UnregisterTool(raw);
            Api.UnregisterTool("mod_" + stem);
        }
    }

    private static void ModSchemaTest()
    {
        const string schema = """{"type":"object","properties":{"他方":{"type":"string","description":"问他","enum":["他"],"default":"他","examples":["他"]},"description":{"$ref":"#/$defs/他的值"}},"required":["他方"],"$defs":{"他的值":{"type":"string"}}}""";
        var tool = new ModTool("样本", "fields", "问他", schema, _ => "");
        var reg = new ToolRegistry().Add(tool);
        var old = Who.Pronoun;
        try
        {
            foreach (string who in new[] { "他", "她", "TA", "他" })
            {
                Who.Pronoun = () => who;
                foreach (var defs in new[] { reg.DefinitionsFor(new[] { tool.Name }), reg.Definitions })
                {
                    var fn = defs[0]["function"];
                    var expected = System.Text.Json.Nodes.JsonNode.Parse(schema);
                    expected["properties"]["他方"]["description"] = "问" + who;
                    Check(fn["description"].ToString().EndsWith("问" + who) &&
                        System.Text.Json.Nodes.JsonNode.DeepEquals(fn["parameters"], expected), "称呼只改说明，保留参数结构及示例 " + who);
                }
            }
            Check(Api.RegisterTool("样本", "fields", "", null, _ => ""), "允许不带参数的工具");
            foreach (string bad in new[] { "{", "[]", """{"type":"array"}""", """{"properties":[]}""", """{"required":[1]}""", """{"properties":{"x":{},"x":{}}}""" })
                Check(!Api.RegisterTool("样本", "fields", "", bad, _ => ""), "拒绝错误的工具参数声明 " + bad);
            Check(Api.UnregisterTool("fields"), "声明有误不撤掉已有登记");
        }
        finally { Who.Pronoun = old; Api.UnregisterTool("fields"); }
    }

    private static async Task ModApiTests()
    {
        Console.WriteLine("[插件协议] mod 工具、工具表增删、关键词");
        Check(ModTool.SafeName("Weather Now!") == "mod_weather_now" && ModTool.SafeName("mod_abc") == "mod_abc" && System.Text.RegularExpressions.Regex.IsMatch(ModTool.SafeName("天气"), "^mod_tool_[0-9a-f]{6}$"), "工具名：加 mod_ 前缀、只留小写字母数字下划线");
        // 专项复查 19：中文名换掉后不撞名，同一个名字每次都一样
        Check(ModTool.SafeName("查天气") != ModTool.SafeName("读书") && ModTool.SafeName("查天气") == ModTool.SafeName(" 查天气 "), "中文工具名：不同的名字不撞，同一个名字编号固定");
        Check(ModTool.ValidSchema("{\"type\":\"object\",\"properties\":{\"city\":{\"type\":\"string\"}}}").Contains("city") && ModTool.ValidSchema("[1,2]").Contains("\"properties\":{}") && ModTool.ValidSchema(null).Contains("object"), "参数说明：读不懂的换成没有参数");

        ModWithdrawTest();
        ModSchemaTest();
        var echo = new ModTool("天气助手", "forecast", "查天气", null, a => "收到 " + a);
        using var doc = JsonDocument.Parse("{\"city\":\"杭州\"}");
        Check(echo.Description.StartsWith("（来自 mod「天气助手」）") && (await echo.ExecuteAsync(doc.RootElement, CancellationToken.None)).Contains("杭州"), "执行：参数原样给过去，说明标上是哪个 mod 的");
        var bad = new ModTool("坏 mod", "boom", "", null, a => throw new InvalidOperationException("炸了"));
        string failure = await bad.ExecuteAsync(doc.RootElement, CancellationToken.None);
        Check(failure.Contains("坏 mod") && failure.Contains("出错") && !failure.Contains("炸了"), "对方抛异常：说清哪个工具出错，不带异常原文");
        var slow = new ModTool("慢 mod", "slow", "", null, a => { Thread.Sleep(3000); return "迟到"; }, TimeSpan.FromMilliseconds(200));
        Check((await slow.ExecuteAsync(doc.RootElement, CancellationToken.None)).Contains("没回话"), "对方太慢：限时，不卡住这一轮");

        var reg = new ToolRegistry().Add(echo);
        int defs = reg.Definitions.Count;
        Check(reg.Remove("mod_forecast") && reg.Definitions.Count == defs - 1 && !reg.Remove("mod_forecast")
            && (await reg.ExecuteAsync(new ToolCall { Name = "mod_forecast", Arguments = "{}" }, CancellationToken.None)).Contains("没有叫"), "工具表：撤回以后定义和调用都没了");

        var gate = new ToolGate();
        gate.SetKeywords("mod_forecast", new[] { "天气预报", "下雨吗" });
        Check(gate.Begin("明天下雨吗").Contains("mod_forecast") && !new ToolGate().Begin("明天下雨吗").Contains("mod_forecast"), "关键词：他的话里出现就挂上 mod 的工具");
    }
}
