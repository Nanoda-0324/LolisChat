#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using LolisChat.Core;
using LolisChat.Features.Life;
using LolisChat.Kernel;
using LolisChat.Kernel.Storage;

/// <summary>修复回归测试（甲_正影响主人）：PrivacyGuard 保留 Mood、画画/研究状态文件迁移合并。</summary>
internal static partial class Program
{
    private static void FixTestsGroupA()
    {
        Console.WriteLine("[修复·甲] PrivacyGuard 保留 Mood；paint_state / research_state 迁移合并");

        // 1. PrivacyGuard.Filter：保留 Mood，Content / Reasoning 照常脱敏，Doing 不复制，信任域名原样返回
        var pc = new PrivacyConfig { RelayOnly = true, Words = new List<string> { "张小明" } };
        var guard = new PrivacyGuard(() => pc);
        var at = new DateTime(2026, 12, 19, 10, 0, 0);
        const string relay = "https://api.relay.example.com/chat/completions";
        const string raw = "张小明的密钥 sk-abcdEFGH1234567890abcd，手机 13812345678";
        var orig = new Msg
        {
            Role = "assistant",
            Content = raw,
            Reasoning = "password=hunter2pass",
            ToolCallId = "tc1",
            At = at,
            Mood = "闪亮",
            Doing = "学习：学画画",
        };
        var filtered = guard.Filter(new[] { orig }, relay);
        var copy = filtered[0];
        string wireContent = DeepSeekClient.ToJson(copy)["content"]!.GetValue<string>();
        Check(copy.Mood == "闪亮" && copy.Role == "assistant" && copy.ToolCallId == "tc1" && copy.At == at, "隐私过滤：Mood、Role、ToolCallId、At 原样保留");
        Check(!copy.Content.Contains("张小明") && !copy.Content.Contains("sk-abcd") && !copy.Content.Contains("13812345678") && copy.Content.Contains("[已隐去]"), "隐私过滤：Content 照样脱敏");
        Check(!copy.Reasoning.Contains("hunter2"), "隐私过滤：Reasoning 照样脱敏");
        Check(wireContent.StartsWith("[闪亮]") && !wireContent.Contains("张小明") && !wireContent.Contains("sk-abcd") && !wireContent.Contains("13812345678"), "隐私过滤后经 ToJson：开头仍有 [闪亮]，正文已脱敏");
        Check(copy.Doing == null && orig.Doing == "学习：学画画" && orig.Content == raw && orig.Mood == "闪亮", "隐私过滤：不复制仅本地显示的 Doing，原消息不动");
        pc.Words.Add("闪亮");
        Check(guard.Filter(new[] { orig }, relay)[0].Mood == "闪亮", "隐私过滤：自定义词撞上标签名时不破坏 Mood");
        Check(ReferenceEquals(guard.Filter(new[] { orig }, "https://api.deepseek.com/chat/completions")[0], orig), "隐私过滤：信任域名原样返回同一对象");

        // 2. paint_state.json / research_state.json 路径映射与一次性合并迁移
        string dir = Path.Combine(Path.GetTempPath(), "lolis_fix_a_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var t0 = new DateTime(2026, 12, 18, 10, 0, 0, DateTimeKind.Utc);

            // 2.0 布局路径核对
            string v2Root = Path.Combine(dir, "v2");
            var layout = new DataLayout(v2Root);
            layout.EnsureDirectories();
            layout.MarkVersion(DataLayout.CurrentVersion, t0.ToLocalTime(), DataLayout.FreshNote);
            string paintTarget = layout.FileOf("paint_state.json");
            string researchTarget = layout.FileOf("research_state.json");
            Check(paintTarget == Path.Combine(v2Root, @"state\paint_state.json") && researchTarget == Path.Combine(v2Root, @"state\research_state.json"), "2.0 布局：paint_state.json 与 research_state.json 指向 state\\");
            Check(layout.FileOf("paint_state.Value.json") == Path.Combine(v2Root, "paint_state.Value.json"), "2.0 布局：错名 *.Value.json 会落到根目录");

            // PaintState：.Value.json 更新，两边都有内容 → 列表新的在前去重、Count 相加、EditsFailedAt 取更晚
            string paintStray = Path.Combine(v2Root, "paint_state.Value.json");
            var pOld = PaintState.Open(paintTarget);
            pOld.Value.RecentThemes = new List<string> { "窗外的天气和光线", "小动物", "好吃的东西" };
            pOld.Value.RecentIdeas = new List<string> { "旧画1", "旧画2" };
            pOld.Value.StockUsed = new List<string> { "file:a.png", "file:b.png" };
            pOld.Value.Count = 12;
            pOld.Value.EditsFailedAt = t0.AddDays(-2);
            pOld.Save();
            File.SetLastWriteTimeUtc(paintTarget, t0);

            var pNew = PaintState.Open(paintStray);
            pNew.Value.RecentThemes = new List<string> { "小动物", "想象中的地方" };
            pNew.Value.RecentIdeas = new List<string> { "新画1", "旧画1" };
            pNew.Value.StockUsed = new List<string> { "file:c.png", "file:a.png" };
            pNew.Value.Count = 3;
            pNew.Value.EditsFailedAt = t0.AddDays(-10);
            pNew.Save();
            File.SetLastWriteTimeUtc(paintStray, t0.AddHours(1));

            bool paintMigrated = PaintState.MigrateStray(paintStray, paintTarget);
            var pAfter = PaintState.Open(paintTarget).Value;
            Check(paintMigrated && !File.Exists(paintStray) && File.Exists(paintStray + ".bak") && File.Exists(paintTarget + ".bak"), "画画状态迁移：合并后 .Value.json 改名 .bak 留底，旧目标也留 .bak");
            Check(pAfter.RecentThemes.SequenceEqual(new[] { "小动物", "想象中的地方", "窗外的天气和光线", "好吃的东西" }), "画画状态合并：RecentThemes 新的在前去重");
            Check(pAfter.RecentIdeas.SequenceEqual(new[] { "新画1", "旧画1", "旧画2" }), "画画状态合并：RecentIdeas 新的在前去重");
            Check(pAfter.StockUsed.SequenceEqual(new[] { "file:c.png", "file:a.png", "file:b.png" }), "画画状态合并：仓库里用过的合在一起");
            Check(pAfter.Count == 15 && pAfter.EditsFailedAt == t0.AddDays(-2), "画画状态合并：Count 相加，EditsFailedAt 取更晚时间");
            Check(!PaintState.MigrateStray(paintStray, paintTarget) && PaintState.Open(paintTarget).Value.Count == 15, "画画状态迁移：再次启动幂等，不重复累加 Count");

            var capped = PaintState.Merge(
                new PaintState { RecentThemes = Enumerable.Range(1, 4).Select(i => "新" + i).ToList() },
                new PaintState { RecentThemes = Enumerable.Range(1, 5).Select(i => "旧" + i).ToList() });
            Check(capped.RecentThemes.Count == 6 && capped.RecentThemes.Take(4).SequenceEqual(new[] { "新1", "新2", "新3", "新4" }), "画画状态合并：RecentThemes 截断至上限 6");

            // ResearchState：.Value.json 更新 → NextSource 用新的，RecentTopics 新的在前去重
            string researchStray = Path.Combine(v2Root, "research_state.Value.json");
            var rOld = ResearchState.Open(researchTarget);
            rOld.Value.NextSource = 1;
            rOld.Value.RecentTopics = new List<string> { "旧题1", "旧题2" };
            rOld.Save();
            File.SetLastWriteTimeUtc(researchTarget, t0);

            var rNew = ResearchState.Open(researchStray);
            rNew.Value.NextSource = 2;
            rNew.Value.RecentTopics = new List<string> { "新题1", "旧题1" };
            rNew.Save();
            File.SetLastWriteTimeUtc(researchStray, t0.AddHours(1));

            bool resMigrated = ResearchState.MigrateStray(researchStray, researchTarget);
            var rAfter = ResearchState.Open(researchTarget).Value;
            Check(resMigrated && !File.Exists(researchStray) && File.Exists(researchStray + ".bak"), "研究状态迁移：.Value.json 改名 .bak 留底");
            Check(rAfter.NextSource == 2 && rAfter.RecentTopics.SequenceEqual(new[] { "新题1", "旧题1", "旧题2" }), "研究状态合并：.Value.json 更新时取其 NextSource，题目新的在前去重");

            // ResearchState：state\ 更新 → NextSource 保留 state\ 的，题目以 state\ 在前
            var rStrayOlder = ResearchState.Open(researchStray);
            rStrayOlder.Value.NextSource = 2;
            rStrayOlder.Value.RecentTopics = new List<string> { "较旧的题" };
            rStrayOlder.Save();
            File.SetLastWriteTimeUtc(researchStray, t0);
            var rTargetNewer = ResearchState.Open(researchTarget);
            rTargetNewer.Value.NextSource = 0;
            rTargetNewer.Value.RecentTopics = new List<string> { "更新的题" };
            rTargetNewer.Save();
            File.SetLastWriteTimeUtc(researchTarget, t0.AddHours(2));

            bool resMigrated2 = ResearchState.MigrateStray(researchStray, researchTarget);
            var rAfter2 = ResearchState.Open(researchTarget).Value;
            Check(resMigrated2 && rAfter2.NextSource == 0 && rAfter2.RecentTopics.SequenceEqual(new[] { "更新的题", "较旧的题" }), "研究状态合并：state\\ 更新时保留其 NextSource 和列表顺序");
            Check(Directory.GetFiles(v2Root, "research_state.Value.json.bak*").Length == 2, "迁移留底：已有 .bak 时不覆盖，另起带时间戳的新文件名");

            // 只有 .Value.json、没有目标文件
            string onlyDir = Path.Combine(dir, "only");
            string onlyStray = Path.Combine(onlyDir, "paint_state.Value.json");
            string onlyTarget = Path.Combine(onlyDir, @"state\paint_state.json");
            var only = PaintState.Open(onlyStray);
            only.Value.Count = 4;
            only.Save();
            Check(PaintState.MigrateStray(onlyStray, onlyTarget) && PaintState.Open(onlyTarget).Value.Count == 4 && File.Exists(onlyStray + ".bak") && !File.Exists(onlyTarget + ".bak"), "迁移：目标不存在时直接迁入并留底，不生成多余的目标 .bak");

            // 暂时被占与损坏兜底
            string edgeDir = Path.Combine(dir, "edge");
            string edgeStray = Path.Combine(edgeDir, "research_state.Value.json");
            string edgeTarget = Path.Combine(edgeDir, "research_state.json");
            Directory.CreateDirectory(edgeDir);
            File.WriteAllText(edgeStray, "{\"NextSource\":2,\"RecentTopics\":[\"A\"]}");
            File.WriteAllText(edgeTarget, "{\"NextSource\":1,\"RecentTopics\":[\"B\"]}");
            using (Hold(edgeStray, FileShare.None))
                Check(!ResearchState.MigrateStray(edgeStray, edgeTarget), "迁移：.Value.json 被占时跳过，下次再试");
            using (Hold(edgeTarget, FileShare.None))
                Check(!ResearchState.MigrateStray(edgeStray, edgeTarget), "迁移：目标文件被占时跳过，下次再试");
            Check(File.Exists(edgeStray) && ResearchState.Open(edgeTarget).Value.NextSource == 1, "迁移：被占跳过后两边原文件都在");

            File.WriteAllText(edgeStray, "{坏");
            Check(!ResearchState.MigrateStray(edgeStray, edgeTarget) && File.Exists(edgeStray) && ResearchState.Open(edgeTarget).Value.NextSource == 1, "迁移：.Value.json 损坏时不合并、不动目标");

            string badTargetDir = Path.Combine(dir, "bad_target");
            string btStray = Path.Combine(badTargetDir, "paint_state.Value.json");
            string btTarget = Path.Combine(badTargetDir, "paint_state.json");
            Directory.CreateDirectory(badTargetDir);
            File.WriteAllText(btStray, "{\"Count\":5}");
            File.WriteAllText(btTarget, "{坏");
            Check(PaintState.MigrateStray(btStray, btTarget) && PaintState.Open(btTarget).Value.Count == 5 && !File.Exists(btTarget + ".bak") && Directory.GetFiles(badTargetDir, "paint_state.json.bad-*").Length == 1 && File.Exists(btStray + ".bak"),
                "迁移：目标损坏时用 .Value.json 恢复，坏文件另存 .bad-*，不写损坏的 .bak");

            // 目标损坏但有完好 .bak（ReadState.FromBackup）：按 .bak 的原始时间比较，不按 ReadJson 写回此刻的时间
            string fbDir = Path.Combine(dir, "from_backup");
            string fbStray = Path.Combine(fbDir, "research_state.Value.json");
            string fbTarget = Path.Combine(fbDir, "research_state.json");
            Directory.CreateDirectory(fbDir);
            File.WriteAllText(fbTarget + ".bak", "{\"NextSource\":0,\"RecentTopics\":[\"旧备份题\"]}");
            File.SetLastWriteTimeUtc(fbTarget + ".bak", t0.AddDays(-5));
            File.WriteAllText(fbTarget, "{坏");
            File.SetLastWriteTimeUtc(fbTarget, t0.AddDays(-1));
            File.WriteAllText(fbStray, "{\"NextSource\":2,\"RecentTopics\":[\"新错名题\"]}");
            File.SetLastWriteTimeUtc(fbStray, t0.AddDays(-2));
            bool fbMigrated = ResearchState.MigrateStray(fbStray, fbTarget);
            var fbAfter = ResearchState.Open(fbTarget).Value;
            Check(fbMigrated && fbAfter.NextSource == 2 && fbAfter.RecentTopics.SequenceEqual(new[] { "新错名题", "旧备份题" })
                && File.ReadAllText(fbTarget + ".bak").Contains("旧备份题"),
                "迁移：目标损坏但从 .bak 恢复时，按 .bak 的旧时间比，.Value.json 仍算更新且 .bak 保持完好");
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }
}
