#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Dialogue;

/// <summary>小助手管着哪些：关着只聊天，替他看、查、办的工具都收起来；打开原样回来；工作台不受影响。</summary>
internal static partial class Program
{
    /// <summary>关着小助手也留在聊天里的，就这些：她自己的事、你们之间的事。要加新的先想清楚它是不是在替他办事。</summary>
    private static readonly string[] AlwaysChat =
        { "remember", "recall", "control_pet", "start_activity", "stop_activity", "note_takeaway", "get_work_log", "quest_done", "draw_picture" };

    /// <summary>测试用工具：关着小助手也留在聊天里的那种。</summary>
    private sealed class ChatHookTool : ITool
    {
        public ChatHookTool(string name) { Name = name; }
        public string Name { get; }
        public string Description => "测试";
        public string ParametersSchema => "{\"type\":\"object\",\"properties\":{}}";
        public bool AlwaysInChat => true;
        public Task<string> ExecuteAsync(JsonElement args, CancellationToken ct) => Task.FromResult("聊天的");
    }

    private static void ErrandScopeTests()
    {
        Console.WriteLine("[小助手管着哪些] 关着只聊天，打开原样回来，工作台不受影响");
        int ran = 0;
        ToolRegistry Tools() => new ToolRegistry()
            .Add(new HookTool("read_file", _ => { ran++; return Task.FromResult("内容"); })).Add(new ChatHookTool("recall"))
            .Add(new HookTool("search_web", _ => { ran++; return Task.FromResult("结果"); })).Add(new ChatHookTool("draw_picture"));
        static string Names(ToolRegistry r) => string.Join(",", r.Tools.Select(t => t.Name));
        static string Run(ToolRegistry r, string name) => r.ExecuteAsync(new ToolCall { Id = "c", Name = name, Arguments = "{}" }, CancellationToken.None).GetAwaiter().GetResult();

        // ---- 工具表 ----
        var reg = Tools();
        string before = reg.Definitions.ToJsonString();
        Check(reg.Errands && Names(reg) == "read_file,recall,search_web,draw_picture" && reg.PutAway.Count == 0, "工具表默认全给（工作台就是这样）");
        reg.Errands = false;
        Check(Names(reg) == "recall,draw_picture" && reg.PutAway.SequenceEqual(new[] { "read_file", "search_web" }), "关着：替他办事的收起来，没写明的新工具也算");
        Check(reg.Definitions.Count == 2 && !reg.Definitions.ToJsonString().Contains("read_file"), "关着：工具定义里没有它们");
        var sub = reg.DefinitionsFor(new HashSet<string> { "recall", "read_file" }, ToolGate.MetaDefinition(reg.Tools));
        Check(sub.Count == 2 && !sub.ToJsonString().Contains("read_file") && !sub.ToJsonString().Contains("search_web"), "关着：按需挂载挂不上，more_tools 的清单里也没有");
        Check(Run(reg, "read_file").Contains("小助手") && ran == 0 && Run(reg, "recall") == "聊天的", "关着：硬调也不跑，告诉她是小助手关着；聊天的照常");
        Check(Run(reg, "没有的").Contains("没有叫"), "真不认识的还是说没有");
        bool dup = false; try { reg.Add(new HookTool("read_file", _ => Task.FromResult(""))); } catch (ArgumentException) { dup = true; }
        Check(dup, "收起来的名字也占着，不会重复登记");
        reg.Add(new HookTool("later", _ => Task.FromResult("")));
        Check(Names(reg) == "recall,draw_picture" && reg.PutAway.Contains("later") && reg.Remove("later") && !reg.PutAway.Contains("later"), "关着时登记的、撤回的都认");
        reg.Errands = true;
        Check(reg.Definitions.ToJsonString() == before && Run(reg, "read_file") == "内容", "再打开：定义一字不差，顺序不变");

        // ---- 说话规矩 ----
        string on = PromptAssembler.RulesFor(errands: true), off = PromptAssembler.RulesFor(errands: false);
        Check(on.Contains("open_workbench") && on.Contains("先用工具看真的再开口") && !on.Contains("小助手"), "打开：规矩和以前一样");
        Check(!off.Contains("先用工具看真的") && off.Contains("「小助手」") && off.Contains("工作台") && off.Contains("必须真的调用对应工具"), "关着：不再教她去查去看，教她直说办不了、去哪打开");
        var named = Regex.Matches(off, "[a-z]+_[a-z_]+").Select(m => m.Value).ToList();
        Check(named.All(AlwaysChat.Contains), "关着：规矩里不提收起来的工具" + (named.Count > 0 ? "（提到 " + string.Join("、", named) + "）" : ""));
        Check(Math.Abs(on.Length - off.Length) < 120, $"两份差不多长（开 {on.Length}，关 {off.Length}）");

        // ---- 他给她看的图 ----
        Check(LookNote.Compose("一只猫", "a.png").Contains("see_image a.png") && LookNote.Compose("一只猫", null) is var note && !note.Contains("see_image") && note.Contains("一只猫") && note.EndsWith("］") && LookNote.Short(note) == "［给她看了一块屏幕］",
            "关着：框给她看的照样看得到，不提要自己去细看");

        // ---- 整轮：关着时请求里没有；聊到一半打开，下一轮就有 ----
        foreach (bool lean in new[] { false, true })
        {
            var api = new FakeApi();
            var cfg = new LolisConfig { ApiKey = "k", LeanTools = lean };
            var tools = Tools(); tools.Errands = false;
            var loop = new AgentLoop(new DeepSeekClient(() => cfg, api), tools, new HistoryStore(null), new PromptAssembler(() => "sys"), null, () => cfg) { ToolGate = new ToolGate() };
            void Say(string text) => loop.RunTurnAsync(text, null, CancellationToken.None).GetAwaiter().GetResult();
            api.Script.Enqueue(FakeApi.Call("c1", "search_web", "{}")); api.Script.Enqueue(FakeApi.Text("办不了"));
            ran = 0; Say("帮我搜一下");
            string tools0 = api.Requests[0]["tools"]!.ToJsonString();
            Check(ran == 0 && !tools0.Contains("search_web") && !tools0.Contains("read_file") && tools0.Contains("recall"), $"关着说「搜一下」：请求里没有，硬调也不跑（按需挂载 {(lean ? "开" : "关")}）");
            tools.Errands = true;
            api.Script.Enqueue(FakeApi.Text("好")); Say("帮我搜一下");
            Check(api.Requests[^1]["tools"]!.ToJsonString().Contains("search_web"), "打开后下一轮就有");
        }

        // ---- 源码里谁声明了留在聊天 ----
        var declared = new List<string>();
        foreach (string f in Directory.EnumerateFiles(Path.Combine(RepoRoot(), "src"), "*.cs", SearchOption.AllDirectories))
            foreach (string cls in Regex.Split(File.ReadAllText(f), @"(?=\bclass \w+)").Where(c => c.Contains("bool AlwaysInChat => true")))
                declared.Add(Regex.Match(cls, @"string Name => ""(\w+)""").Groups[1].Value);
        Check(declared.OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(AlwaysChat.OrderBy(n => n, StringComparer.Ordinal)), "关着也留在聊天里的就是名单上这些（" + string.Join("、", declared) + "）");
    }
}
