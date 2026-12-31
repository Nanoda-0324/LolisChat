using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Features.Abilities;

/// <summary>斜杠指令 2：一条指令做几步、校验、模板、删掉的内置指令不补回来、她写的草稿怎么解析。</summary>
internal static partial class Program
{
    private static void SlashStepTests()
    {
        Console.WriteLine("[斜杠指令 2] 几步、校验、模板、删内置、她帮写的草稿");
        static SlashCommand Cmd(string names, params (string a, string arg)[] steps) => new SlashCommand
        {
            Names = names.Split(' ').ToList(),
            Steps = steps.Select(s => new SlashStep(s.a, s.arg)).ToList(),
        };

        // 老写法、新写法
        var legacy = new SlashCommand { Names = new List<string> { "/2" }, Action = "run", Run = "x.ps1", Say = "去吧" };
        Check(legacy.Plan().Count == 1 && legacy.Plan()[0].Action == "run" && legacy.Plan()[0].Arg == "x.ps1" && legacy.Risky, "老写法（action + run）折成一步，带命令的标出来");
        var gn = Cmd("/晚安", (SlashActions.Hush, "今晚"), (SlashActions.MonitorOff, null));
        gn.Say = "晚安";
        Check(gn.Describe() == "安静到明早 → 熄屏；她说「晚安」" && !gn.Risky, "给人看的一行：" + gn.Describe());
        var modern = legacy.Modern();
        Check(modern.Steps.Count == 1 && modern.Action == null && modern.Run == null && modern.Steps[0].Arg == "x.ps1", "编辑时改成新写法，意思不变");

        // 校验
        var cfg = SlashConfig.Default();
        var (e1, _) = cfg.Check(Cmd("/晚安", (SlashActions.Hush, "今晚"), (SlashActions.MonitorOff, null)));
        Check(e1.Count == 0, "正常的一条：没有错");
        Check(cfg.Check(Cmd("晚安", (SlashActions.Say, "嗯"))).errors.Any(e => e.Contains("要以 / 开头")), "名字要 / 开头");
        Check(cfg.Check(Cmd("/2", (SlashActions.Say, "嗯"))).errors.Any(e => e.Contains("被别的指令用了")), "和别的指令撞名");
        Check(cfg.Check(Cmd("/2", (SlashActions.Say, "嗯")), cfg.Match("/2")).errors.Count == 0, "改的就是它自己：不算撞名");
        Check(cfg.Check(Cmd("/5", (SlashActions.Say, "嗯"))).errors.Any(e => e.Contains("别的用处")) && cfg.Check(Cmd("/调试", (SlashActions.Say, "嗯"))).errors.Count > 0, "/5 打分、/调试 留给别的模块");
        Check(cfg.Check(Cmd("/a /A", (SlashActions.Say, "嗯"))).errors.Any(e => e.Contains("重复")), "自己的名字重复（不分大小写）");
        Check(cfg.Check(Cmd("/x")).errors.Any(e => e.Contains("至少要做一件事")), "一步都没有");
        Check(cfg.Check(Cmd("/x", Enumerable.Repeat((SlashActions.Wait, "1"), 9).ToArray())).errors.Any(e => e.Contains("最多")), "步数有上限");
        Check(cfg.Check(Cmd("/x", ("跳舞", null))).errors.Any(e => e.Contains("没有「跳舞」")), "不认识的动作");
        Check(cfg.Check(Cmd("/x", (SlashActions.Say, ""))).errors.Any(e => e.Contains("要写那句话")), "要参数的动作没写：" + string.Join("；", cfg.Check(Cmd("/x", (SlashActions.Say, ""))).errors));
        Check(cfg.Check(Cmd("/x", (SlashActions.Wait, "99"))).errors.Count > 0 && cfg.Check(Cmd("/x", (SlashActions.Wait, "5秒"))).errors.Count == 0, "等几秒：1~30，带「秒」也认");
        Check(cfg.Check(Cmd("/x", (SlashActions.Hush, "abc"))).errors.Count > 0 && cfg.Check(Cmd("/x", (SlashActions.Hush, "30分钟"))).errors.Count == 0 && cfg.Check(Cmd("/x", (SlashActions.Hush, null))).errors.Count == 0, "安静：分钟数 / 今晚 / 恢复，不写 = 60 分钟");
        Check(cfg.Check(Cmd("/x", (SlashActions.Panel, "仓库"))).errors.Count > 0 && cfg.Check(Cmd("/x", (SlashActions.Panel, "回忆册"))).errors.Count == 0, "主面板只认那几栏");
        Check(cfg.Check(Cmd("/x", (SlashActions.Screenshot, "半屏"))).errors.Count > 0 && cfg.Check(Cmd("/x", (SlashActions.Screenshot, "框选"))).errors.Count == 0, "截图：这块屏 / 框选 / 全部屏幕");
        Check(cfg.Check(Cmd("/x", (SlashActions.Open, "javascript:alert(1)"))).errors.Count > 0 && cfg.Check(Cmd("/x", (SlashActions.Open, "ms-settings:display"))).errors.Count > 0
            && cfg.Check(Cmd("/x", (SlashActions.Open, "https://www.bilibili.com"))).errors.Count == 0 && cfg.Check(Cmd("/x", (SlashActions.Open, @"D:\游戏"))).errors.Count == 0
            && cfg.Check(Cmd("/x", (SlashActions.Open, @"%USERPROFILE%\Desktop"))).errors.Count == 0, "打开：只认 http(s) 和本机路径");
        var (e2, w2) = cfg.Check(Cmd("/x", (SlashActions.Run, "notepad")));
        Check(e2.Count == 0 && w2.Single().Contains("notepad"), "跑命令：能存，但提醒一句");
        Check(SlashActions.ParseScope(null) == SlashActions.ShotScope.Screen && SlashActions.ParseScope("全部屏幕") == SlashActions.ShotScope.All, "截图不写 = 鼠标所在那块屏");

        // 内置指令：删掉的不再补回来
        var mine = SlashConfig.Default();
        mine.Commands.RemoveAll(c => c.Id == "hush");
        Check(mine.EnsureBuiltins() && mine.Match("/安静") != null, "老配置没有 /安静：补上");
        mine.Commands.RemoveAll(c => c.Id == "hush");
        mine.Removed.Add(SlashConfig.BuiltinIdOf(SlashConfig.Default().Commands.First(c => c.Id == "hush")));
        Check(!mine.EnsureBuiltins() && mine.Match("/安静") == null, "他删掉的：不再补回来");
        var oldShot = new SlashCommand { Names = new List<string> { "/3" }, Action = "screenshot", Say = "截好了：{path}" };
        Check(SlashConfig.BuiltinIdOf(oldShot) == "screenshot" && SlashConfig.BuiltinIdOf(legacy) == null && SlashConfig.BuiltinIdOf(gn) == null, "老写法认得出是哪条内置的；自己加的不算");
        var oldCfg = new SlashConfig { Commands = new List<SlashCommand> { oldShot } };
        oldCfg.EnsureBuiltins();
        Check(oldCfg.Commands.Count(c => c.Plan().Any(s => s.Action == "screenshot")) == 1, "老的 /3 截图在：不再补一条新写法的截图");

        // 「和她玩一局」有两条内置的：看玩哪种，不只看动作
        var games = new SlashConfig { Commands = new List<SlashCommand> { new SlashCommand { Names = new List<string> { "/来一把" }, Steps = new List<SlashStep> { new SlashStep(SlashActions.Play, "骰子") } } } };
        games.EnsureBuiltins();
        Check(games.Match("/猜拳")?.Id == "rps" && games.Match("/骰子") == null && games.Commands.Count(c => c.Plan().Any(s => s.Action == SlashActions.Play)) == 2, "他自己有掷骰子的指令：只补猜拳那条");
        Check(SlashConfig.Default().Match("/猜拳", a => a == SlashActions.Play) == null && SlashConfig.Default().Match("/骰子")?.Plan()[0].Arg == "骰子", "小游戏关着：/猜拳 当没有");

        // 模板
        Check(SlashTemplates.All.Count >= 5 && SlashTemplates.All.All(t => cfg.Check(t.Command).errors.Count == 0 && !string.IsNullOrEmpty(t.Title)), "模板拿来就能存（名字不和默认指令撞）");

        // 她帮写的草稿
        var sys = SlashDraft.System(new[] { "/1", "/晚安" });
        Check(sys.Contains("/晚安") && sys.Contains("/5") && SlashActions.All.All(a => sys.Contains(a.Key)), "给她的规矩：列出所有动作、别用的名字");
        var d = SlashDraft.Parse("好的～\n```json\n{\"names\":[\"下班\",\"/off\"],\"steps\":[{\"action\":\"HUSH\",\"arg\":\"今晚\"},{\"action\":\"monitoroff\"}],\"say\":\"辛苦啦\",\"id\":\"chatlog\",\"action\":\"run\",\"run\":\"rm\"}\n```", out string err);
        Check(d != null && err == null && d.Names.SequenceEqual(new[] { "/下班", "/off" }) && d.Steps.Count == 2 && d.Steps[0].Action == "hush" && d.Say == "辛苦啦"
            && d.Id == null && d.Action == null && d.Run == null, "草稿：去掉代码块和废话、补 /、动作小写，冒充内置、老写法字段一律不认");
        Check(SlashDraft.Parse("{\"names\":[\"/飞\"],\"steps\":[],\"note\":\"桌宠没法让你飞\"}", out string e3) == null && e3.Contains("做不到") && e3.Contains("飞"), "她说做不到：给出原因");
        Check(SlashDraft.Parse("我不会", out string e4) == null && e4 != null && SlashDraft.Parse("{坏的 json", out string e5) == null && e5 != null, "没写出 JSON、JSON 坏了：给出原因");
    }
}
