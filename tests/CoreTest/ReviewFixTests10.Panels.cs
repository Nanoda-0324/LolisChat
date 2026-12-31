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
    private static async Task FixEditEncoding()
    {
        using var sandbox = new PaintSandbox();
        string dir = sandbox.Next(), path = Path.Combine(dir, "记事.txt");
        var edit = new EditFileTool(() => dir);
        var args = JsonSerializer.SerializeToElement(new { path, old_text = "甲", new_text = "甲乙" });
        foreach (bool big in new[] { false, true })
        {
            var wide = new System.Text.UTF32Encoding(big, true, true);
            File.WriteAllText(path, "甲丙", wide);
            byte[] before = File.ReadAllBytes(path);
            string reply = await edit.ExecuteAsync(args, default);
            byte[] after = File.ReadAllBytes(path);
            Check(reply.StartsWith("没改") && before.SequenceEqual(after),
                $"工作台：拒绝把 UTF-32{(big ? "BE" : "LE")} 当成 UTF-16，{before.Length} → {after.Length} 字节，{reply.Split('：')[0]}");
            var normal = new System.Text.UnicodeEncoding(big, true, true);
            File.WriteAllText(path, "甲丙", normal);
            reply = await edit.ExecuteAsync(args, default);
            Check(reply.StartsWith("已改") && File.ReadAllBytes(path).SequenceEqual(normal.GetPreamble().Concat(normal.GetBytes("甲乙丙"))),
                "工作台：UTF-16 的字节序和正文保留，反序 " + big);
        }
    }

    private static void FixKeptUndo()
    {
        string code = File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin/Features/Abilities/ErrandModule.Sites.cs"));
        string undo = code.Split("private bool Forget(").Last().Split("private void ShowKept(").First();
        Check(undo.IndexOf("WriteFavorites(left)", StringComparison.Ordinal) < undo.LastIndexOf("CloseKept()", StringComparison.Ordinal),
            "收藏撤销：存好才收卡，否则要能再点");
    }

    private static void FixPrivateNotes()
    {
        const string at = "[2026-06-22 09:12:00] ";
        foreach (string body in new[]
        {
            "小惦记：06-23 问「示例面试失败」", "见识：示例实验失败", "成果：搜索失败，凭她知道的记：示例短文",
            "熟练度：点了 ♥（研究_20260708_1520_示例错误.md）", "画画：他点名要「示例失败」", "画画：问她画什么失败，到时随手画：示例原文",
            @"小书架就绪：D:\示例\错误日记（1 本）", @"成果就绪：笔记存到 D:\示例\错误日记", "放歌识别：AIMP 窗口挂着「示例错误」，在出声，算在放",
            "日程：提醒那句没写成，说原话（接口错误 示例）", "小计划：今天定了 示例失败", "游记：那趟没写成（接口错误 示例）",
            "回顾：没写成（接口错误 示例）", "来找他：「示例失败」", "想去干活：「示例失败」", "快下雨提醒：没说成 接口错误 示例",
            "掉档嘀咕：「示例错误」", "小委托：开口失败 示例", "自言自语调用失败：示例", "专心计时：她那句没写成（示例错误）",
            "装扮：她没说出来 示例错误", "小游戏：话没写成（示例错误）", "特殊日子：示例错误", "跨年：示例错误",
        })
        {
            string line = Log.Redact(at + body);
            Check(!Diagnosis.IsProblemEntry(line) || !Diagnosis.Scrub(line).Contains("示例"), "笔记诊断：不带用户内容 " + body);
        }
        Check(Diagnosis.IsProblemEntry(at + "成果：写笔记失败"), "笔记诊断：真正的写入失败仍可见");
    }

    private static void FixErrandExport()
    {
        foreach (string body in new[] { "没打开，找不到叫「示例甲」的", "没看屏幕，接口失败 示例乙", "其实没办成，她却说了「错误示例丙」，下一轮提醒她" })
        {
            string line = Log.Redact("[2026-06-22 09:12:00] 小助手：" + body);
            Check(Diagnosis.IsProblemEntry(line) && !Diagnosis.Scrub(line).Contains("示例"), "小助手诊断：保留问题位置，省略用户内容 " + body);
        }
    }

    private static async Task FixProjectAndLookExport()
    {
        using var sandbox = new PaintSandbox();
        string dir = sandbox.Next(), path = Path.Combine(dir, "虚构.png");
        File.WriteAllBytes(path, new byte[] { 137, 80, 78, 71 });
        var fake = new LambdaHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("""{"error":{"message":"示例甲"}}""")
        });
        using var http = new HttpClient(fake);
        var see = new SeeImageTool(http, () => new LolisConfig { ApiKey = "test", ApiBaseUrl = "https://api.example" }, () => new VisionConfig(), () => dir);
        var (ok, reason) = await see.SeeAsync(path, "描述", default);
        Check(!ok && fake.Seen.Count == 1 && reason.Contains("400") && reason.Contains("示例甲"), "看图：假接口回显仍可供界面说明原因");
        foreach (string body in new[]
        {
            "给她看图：没看成 " + reason, "框屏幕没成：异常 示例乙", "see_image：错误示例.png（1 KB），tokens 入 2 / 出 1",
            @"write_file：新建 D:\示例\错误汇总.txt（1 行）", @"edit_file：D:\示例\错误汇总.txt（UTF-8，替换 1 处）",
            "工作台：「错误示例」换了文件夹", @"工作台：没切到「甲」（当前项目的记录存不上）：写入错误 D:\示例\甲",
            @"打开项目：启动不了 找不到 D:\示例", "陪写代码：她说了「示例出错啦」", "套路嗅探：最近提到的活（错误示例）",
            "假动作检查（聊天）：没调工具却写了「（打开了错误示例）」，下一轮提醒她",
        })
        {
            string line = Log.Redact("[2026-06-22 09:12:00] " + body);
            Check(!Diagnosis.IsProblemEntry(line) || !Diagnosis.Scrub(line).Contains("示例"), "项目和看图诊断：不导出原文 " + body.Split('：')[0]);
        }
        string Read(string file) => File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin/Features/Abilities", file));
        Check(!Read("LolisChatPlugin.Look.cs").Contains("没看成 \" + seen") && !Read("ErrandModule.Look.cs").Contains("没看屏幕，\" + why"),
            "看图：框选和小助手的失败日志不用接口回显");
    }

    private static void FixSenseCache()
    {
        string code = File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin/Features/Senses/SceneModule.cs"));
        string state = code.Split("host.State.AddOneShot", 2).Last().Split("_k.Heartbeat").First();
        Check(state.Contains(".Music") && state.Contains(".Scene") && state.Contains(".Machine"),
            "桌面感知：拼请求时复查听歌、场景和机器开关");
    }

    private static void FixQueuedProjectName()
    {
        string code = File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin/Features/Companion/CodemateModule.cs"));
        Check(code.Split("string? Moved(").Last().Contains("then.Project != null && !Cfg.ShareProject"),
            "陪写：排队和显示前复查项目名分享开关");
    }

    private static void FixClosedCornerCard()
    {
        string code = File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin/Features/Expression/CornerCards.cs"));
        int start = code.IndexOf("w.Closed +=", StringComparison.Ordinal);
        int end = code.IndexOf("_window = w;", start, StringComparison.Ordinal);
        Check(code[start..end].Contains("Dismiss("), "角落卡片：从系统关窗也结束当前卡片");
    }

    private static void FixLookNotice()
    {
        string Read(string name) => File.ReadAllText(Path.Combine(RepoRoot(), name));
        var cmd = SlashConfig.Default().Match("/6", out _);
        Check(cmd?.Plan()[0].Action == SlashActions.Look, "截图说明：默认 /6 是给她看");
        var guide = GuideBook.Parse(Read("mod/lolischat/about.md"));
        var quick = guide.Single(c => c.Title == "快捷指令");
        Check(quick.Lead.Contains("看图") && quick.Lead.Contains("收费") &&
            !guide.Single(c => c.Title == "小助手和工作台").Lines.Any(l => l.Name == "斜杠指令" && l.Text.Contains("不经过模型")) &&
            !Read("docs/使用说明.md").Contains("快捷指令不经过模型"), "截图说明：不能把会发图、会聊天的指令说成全免费");
        string tip = Read("src/Plugin/Windows/Screenshot.cs").Split('\n').Single(l => l.Contains("const string DefaultTip"));
        Check(tip.Contains("看图模型") && tip.Contains("保存") && tip.Contains("收费") && tip.Contains("取消"),
            "截图说明：框选前说明去向、保存、收费和取消");
    }

    private static void FixSettingsTestLog()
    {
        foreach (string stage in new[] { "测试看图接口", "试搜", "拉取绘画模型", "抓取绘画模型", "测试绘画接口", "试画一张，一般几十秒" })
        {
            string line = Log.Redact($"[2026-06-22 09:12:00] 设置页：{stage}，没成：HTTP 401 错误 MockZXkey");
            Check(Diagnosis.IsProblemEntry(line) && Diagnosis.Scrub(line).Contains(stage) && !Diagnosis.Scrub(line).Contains("MockZXkey"),
                "设置测试：旧诊断省略接口回显 " + stage);
        }
        foreach (string part in new[] { "Connection", "Lines" })
        {
            string file = File.ReadAllText(Path.Combine(RepoRoot(), $"src/Plugin/Settings/SettingsBlocks.{part}.cs"));
            string[] log = file.Split('\n').Where(s => s.Contains("Log.Write(") && s.Contains("doing")).ToArray();
            Check(log.Length == 2 && log.All(s => !s.Contains("+ text") && !s.Contains("+ why")) && log.Any(s => s.Contains("Diagnosis.TurnFailure(ex)")),
                "设置测试：日志不写联网结果和异常原话 " + part);
        }
    }

    private static async Task FixPaintEcho()
    {
        using var temp = new PaintSandbox();
        const string echo = "MockZXkey";
        foreach (var status in new[] { HttpStatusCode.Unauthorized, HttpStatusCode.BadRequest, HttpStatusCode.OK })
        {
            using var beat = new Heartbeat(new ManualClock(new DateTime(2026, 1, 2, 10, 0, 0)));
            using var m = new PaintModule(temp.Next(), beat, new GateSpeaker());
            m.Api.ErrorBody = m.Api.Result = """{"error":{"message":"密钥错误 MockZXkey"}}""";
            m.Api.Reply.SetResult(status);
            Exception? failure = null;
            try { await m.DrawForTest(); } catch (Exception ex) { failure = ex; }
            Check(failure != null && !failure.ToString().Contains(echo) && (status == HttpStatusCode.OK
                ? failure.Message.Contains("结果不明") : failure is HttpRequestException h && h.StatusCode == status),
                "出图错误回显不进入失败原因，保留状态 " + status);
            Check(m.Api.Paths.Count == 1 && m.Budget.Used(CostKind.Image) == (status == HttpStatusCode.OK ? 1 : 0),
                "出图错误处理不重发，额度照旧 " + status);
        }
        foreach (string step in new[] { "没画成 ", "接口拒绝带图请求（", "草稿没画成（", "涂色没画成（" })
        {
            string old = Log.Redact($"[2026-06-22 09:12:00] 画画：{step}接口 401 密钥错误 {echo}");
            Check(Diagnosis.IsProblemEntry(old) && !Diagnosis.Scrub(old).Contains(echo), "旧出图日志不把报错原文带进诊断 " + step);
        }
    }

    private static void FixKeyDraft()
    {
        var draft = new OwnKeys.Draft();
        Check(draft.Matches("") && draft.Matches("https://a.example/v1") && draft.Matches("https://A.example:443/v2"),
            "独立密钥草稿：第一次确定地址，默认端口写不写等效");
        foreach (string other in new[] { "", "http://a.example", "https://a.example:9443", "https://b.example" })
            Check(!draft.Matches(other), "独立密钥草稿：不能带到另一条线路 " + other);
        Check(draft.Matches("https://a.example") && new OwnKeys.Draft().Matches("https://b.example"),
            "独立密钥草稿：恢复原线路或清空后重填才放行");
        string Read(string part) => File.ReadAllText(Path.Combine(RepoRoot(), $"src/Plugin/Settings/SettingsBlocks.{part}.cs"));
        Check(Read("Editors").Contains("OwnKeys.Save(path, k, target)") && Read("Connection").Contains("key.ReadFor(") &&
            Read("Lines").Split("key.ReadFor(").Length == 3, "独立密钥草稿：存、试画、测看图和试搜都检查去向");
    }

    private static void FixPrivateSettingsLog()
    {
        foreach (string change in new[] { "privacy.words → 错误示例小镇", "撤销「自己要隐去的词 → 错误示例小镇」", "network.address → http://demo:MockZXkey@错误.invalid" })
        {
            string line = Log.Redact("[2026-06-22 09:12:00] 设置页：" + change);
            Check(Diagnosis.IsProblemEntry(line) && Diagnosis.Scrub(line).Contains("设置页") &&
                !Diagnosis.Scrub(line).Contains("示例小镇") && !Diagnosis.Scrub(line).Contains("MockZXkey"),
                "设置隐私：旧的保存与撤销记录不能带出填写内容 " + change.Split(' ')[0]);
        }
        string view = File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin/Settings/SettingsView.cs"));
        string[] log = view.Split('\n').Where(s => s.Contains("Log.Write(")).Select(s => s.Substring(s.IndexOf("Log.Write(", StringComparison.Ordinal))).ToArray();
        Check(!log.Any(s => s.Contains("setting.Display") || s.Contains("撤销") && s.Contains("what")),
            "设置隐私：保存和撤销时不再记填写内容");
    }
}
