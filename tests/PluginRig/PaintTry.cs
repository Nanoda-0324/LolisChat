using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

/// <summary>
/// 试画：换一份画画提示词，用你自己的生图接口真出几张，看看效果再决定用不用（花出图的钱，一张一次，失败不重试）。
///   PluginRig paint &lt;dll 文件夹&gt; &lt;工作文件夹&gt; 模板.txt 题材 又一个题材……
/// 走的是插件自己那条出图的路：模型、尺寸、质量按你的设置，密钥由插件自己解开。图和用的提示词存在工作文件夹的「试画」里，不算她画的。
/// 先设 DRY=1 看一眼会发给哪家、最后发出去的提示词，不出图。对话在用的那家不能出图、又没单独填出图地址时，用 AT=域名 指一家（要在你的模型档案里）；只在这份临时数据里算数。
/// </summary>
internal static partial class Program
{
    private static async Task TryPaint(object mod, string[] lines)
    {
        string template = File.ReadAllText(lines[0]), style = Path.GetFileNameWithoutExtension(lines[0]);
        var logic = T("LolisChat.Features.Life.PaintLogic");
        object paint = ((Delegate)Get(mod, "TestPaint")).Target;
        var mine = JsonNode.Parse(File.ReadAllText(Path.Combine(_talkFrom, "settings.json")))["paint"]?.DeepClone() ?? new JsonObject();
        mine["outputDir"] = Folder("试画");
        if (Environment.GetEnvironmentVariable("AT") is { Length: > 0 } at) mine["endpoint"] = at;
        object cfg = mine.Deserialize(T("LolisChat.Features.Life.PaintConfig"), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        object route = paint.GetType().GetMethods(Any).First(m => m.Name == "Route" && m.IsStatic).Invoke(null, new[] { mod, cfg, null });
        if (route.GetType().GetProperty("Why").GetValue(route) is string why) { Console.WriteLine("画不了，一张也没出：" + why); return; }
        Console.WriteLine($"发给 {new Uri((string)Get(route, "Endpoint")).Host}，{Get(cfg, "Model")} {Get(cfg, "Size")} {Get(cfg, "Quality")}");
        if (Environment.GetEnvironmentVariable("DRY") == "1")
        {
            foreach (string idea in lines.Skip(1)) Console.WriteLine(logic.GetMethod("BuildPrompt").Invoke(null, new object[] { template, idea, DateTime.Now }) + "\n");
            return;
        }
        File.WriteAllText((string)GetField(paint, "_promptPath"), template);
        var generate = paint.GetType().GetMethod("GenerateAsync", BindingFlags.Instance | BindingFlags.NonPublic);
        int n = 0;
        foreach (string idea in lines.Skip(1))
        {
            n++;
            try { Console.WriteLine("画好了：" + await (Task<string>)generate.Invoke(paint, new object[] { cfg, idea, null, $"{style}{n}_", null, false, null, false })); }
            catch (Exception ex) { Console.WriteLine($"没画成（{style}{n}）：{(ex.InnerException ?? ex).Message}"); }
        }
        string log = ReadShared(Path.Combine(_root, "data", "logs", "log.txt"));
        foreach (string l in log.Split('\n').Where(l => l.Contains("画画：画好了"))) Console.WriteLine("  " + l[(l.IndexOf('（') < 0 ? 0 : l.IndexOf('（'))..].Trim());
    }
}
