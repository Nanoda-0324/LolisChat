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

/// <summary>发言本。</summary>
internal static partial class Program
{
    private static void FeedbackTests()
    {
        Console.WriteLine("[发言本] 读写蒸馏本、/分 /意见、找最近一句、搭话提醒、话头去重、沉默、历史短版");
        string md = string.Join("\r\n", new[]
        {
            "# 萝莉斯发言蒸馏本", "", "## 一、金句库（待打分）", "", "## 二、打分记录", "",
            "| 日期 | 分数 | 原话 | 备注 |", "| --- | --- | --- | --- |",
            "| 2026-10-31 | 6 | 催饭那句 | 主动搭话·催饭 |",
            "| 2026-10-31 | 3 | （学书法）手先酸了 | 人不在家，等于自说自话 |",
            "| 2026-10-31 | 未评分 | 燕麦 | 误记 |",
            "| 2026-11-02 | 4 | 是没睡好还是压根没睡 | 猜错状态 |",
            "", "## 三、蒸馏出来的味道", "", "### 味道一：从确定的地方开口", "正文", "### 味道二：冷知识要落回人身上", "",
            "## 四、意见本（不是打分）", "", "| 日期 | 我的原话（片段） | 他的意见 | 病灶 |", "| --- | --- | --- | --- |",
            "| 2026-11-16 | 歇着吧 | 突兀，八股味 | 劝告，不是观察 |", "", "### 还没验过的", "尾巴",
        });
        var scores = LolisChat.Features.Abilities.SpeechNotebook.ParseScores(md);
        Check(scores.Count == 4 && scores[0].Score == 6 && scores[2].Score == null && scores[1].Note == "人不在家，等于自说自话", "读打分表（未评分记为空）");
        Check(LolisChat.Features.Abilities.SpeechNotebook.ParseFlavors(md).SequenceEqual(new[] { "味道一：从确定的地方开口", "味道二：冷知识要落回人身上" }), "读味道标题");
        Check(LolisChat.Features.Abilities.SpeechNotebook.ParseOpinions(md).Single().Lesion == "劝告，不是观察", "读意见本");

        string md2 = LolisChat.Features.Abilities.SpeechNotebook.InsertScore(md, new DateTime(2026, 12, 1), 8, "第一行\n第二行 | 竖线", "主动搭话 09:49");
        var lines2 = md2.Split("\r\n");
        int idx = Array.IndexOf(lines2, "| 2026-12-01 | 8 | 第一行 第二行 ｜ 竖线 | 主动搭话 09:49 |");
        Check(idx > 0 && lines2[idx - 1].StartsWith("| 2026-11-02 | 4") && lines2[idx + 1] == "", "新打分插在打分表末尾（换行、竖线转义，保留 CRLF）");
        Check(md2.Contains("### 还没验过的\r\n尾巴") && LolisChat.Features.Abilities.SpeechNotebook.ParseScores(md2).Count == 5, "其余内容原样");
        string fresh = LolisChat.Features.Abilities.SpeechNotebook.InsertScore("# 空本子\n", new DateTime(2026, 12, 1), 9, "x", "y");
        Check(LolisChat.Features.Abilities.SpeechNotebook.ParseScores(fresh).Single().Score == 9, "没有打分节就新建表");

        Check(LolisChat.Features.Abilities.FeedbackCommand.TryParse("/5 8 有点新意", out int? sc, out string cm) && sc == 8 && cm == "有点新意", "/5 8 理由");
        Check(LolisChat.Features.Abilities.FeedbackCommand.TryParse("／5 10", out sc, out cm) && sc == 10 && cm == null, "全角、无理由");
        Check(LolisChat.Features.Abilities.FeedbackCommand.TryParse("/5 3分 人不在家", out sc, out cm) && sc == 3 && cm == "人不在家", "/5 3分");
        Check(LolisChat.Features.Abilities.FeedbackCommand.TryParse("/5 结尾又自贬了", out sc, out cm) && sc == null && cm == "结尾又自贬了", "/5 意见（不打分）");
        Check(LolisChat.Features.Abilities.FeedbackCommand.TryParse("/5", out sc, out cm) && sc == null && cm == null, "光 /5");
        Check(!LolisChat.Features.Abilities.FeedbackCommand.TryParse("/分 8", out _, out _) && !LolisChat.Features.Abilities.FeedbackCommand.TryParse("/50", out _, out _)
            && !LolisChat.Features.Abilities.FeedbackCommand.TryParse("5 8", out _, out _), "旧 /分、/50、没斜杠都不认");
        Check(LolisChat.Features.Abilities.FeedbackCommand.TryParse("/5 11 太长", out sc, out cm) && sc == null && cm == "11 太长", "超范围的数当意见");
        string tk = LolisChat.Features.Abilities.SpeechNotebook.InsertTakeaway("# 本\r\n\r\n## 五、我自己的收获\r\n\r\n- 11-30 旧的\r\n\r\n## 六、别的\r\n", new DateTime(2026, 12, 1), "说完就停");
        Check(tk.Contains("- 11-30 旧的\r\n- 12-01 说完就停\r\n\r\n## 六、别的"), "收获插在那一节末尾，保留 CRLF");
        Check(LolisChat.Features.Abilities.SpeechNotebook.InsertTakeaway("# 本\n", new DateTime(2026, 12, 1), "a").Contains("## 五、我自己的收获\n\n- 12-01 a"), "没有那一节就新建");

        var hist = new List<Msg>
        {
            Msg.User("［实况 12-01 周二 09:49｜桌宠：空闲｜前台：chrome｜B站］\n［系统·主动搭话｜静默 63 分钟，你自己开了口］"),
            Msg.Assistant("橡皮擦其实是把石墨粘走。"),
            Msg.User("［实况 12-01 周二 10:02｜桌宠：空闲］\n这我知道"),
            new Msg { Role = "assistant", ToolCalls = new List<ToolCall> { new ToolCall { Id = "t", Name = "recall", Arguments = "{}" } } },
            Msg.Tool("t", "x"),
            Msg.Assistant("那就当我没说。"),
        };
        var last = LolisChat.Features.Abilities.ScoredLine.LastFrom(hist);
        Check(last.Text == "那就当我没说。" && last.Kind == "聊天" && last.UserSaid == "这我知道" && last.Time == "10:02", "最近一句：跳过工具，带上他说的话和时间");
        var pro = LolisChat.Features.Abilities.ScoredLine.LastFrom(hist.Take(2).ToList());
        Check(pro.Kind == "主动搭话" && pro.Foreground == "chrome" && pro.Situation() == "主动搭话 09:49，前台 chrome", "主动搭话的处境");

        string g = LolisChat.Features.Abilities.SpeechNotebook.Guidance(md, new[] { "橡皮擦其实是把石墨粘走" });
        Check(g.StartsWith("他嫌过的地方：") && g.Contains("劝告，不是观察") && g.Contains("猜错状态") && g.Contains("人不在家")
            && !g.Contains("味道") && !g.Contains("石墨") && !g.Contains("主动搭话·催饭"), "搭话提醒只给病灶：不带原句、味道");
        Check(g.Contains("最近几次主动开口是用「橡皮擦其」开头的，这次换个开头。"), "话头只给开头几个字");
        Check(LolisChat.Features.Abilities.SpeechNotebook.Guidance("# 空", new[] { "主人刚才整理B站收藏，不会…", "主人，人家才没睡着", "文案总算熬完了" })
            == "最近几次主动开口是用「主人刚才」「主人」「文案总算」开头的，这次换个开头。", "没病灶也提醒换开头");
        Check(LolisChat.Features.Abilities.SpeechNotebook.Guidance("# 空", null) == "", "没病灶就不注入");

        string rp = Path.Combine(Path.GetTempPath(), "lolis_open_" + Guid.NewGuid().ToString("N") + ".json");
        var ro = new LolisChat.Features.Abilities.RecentOpenings(rp, 3);
        foreach (var r in new[] { "（学习）\n背了会单词。", "嗯", "a一", "b二", "c三" }) ro.Add(r);
        Check(ro.Items.SequenceEqual(new[] { "a一", "b二", "c三" }) && new LolisChat.Features.Abilities.RecentOpenings(rp, 3).Items.Count == 3, "话头只留最近 3 个，存盘");
        Check(LolisChat.Features.Abilities.RecentOpenings.Opening("（学习）\n背了会单词。") == "背了会单词。", "去掉类别标取第一句");
        File.Delete(rp);

        Check(LolisChat.Core.Speech.IsSilent("嗯") && LolisChat.Core.Speech.IsSilent("嗯。") && LolisChat.Core.Speech.IsSilent("……")
            && !LolisChat.Core.Speech.IsSilent("嗯，刚才那句话我说得太顺了。"), "「嗯」算不开口，「嗯，…」不算");

        string stub = LolisChat.Features.Companion.ProactivePrompts.HistoryStub(LolisChat.Features.Companion.ProactiveKind.Activity, DateTime.Now, 0, "- 00:53 跳绳，做了 10分钟（1758.53 经验）");
        var v = ChatLog.Visible(new List<Msg> { Msg.User("［实况 12-01］\n" + stub), Msg.Assistant("（玩耍）跳完了") });
        Check(v[0].IsNote && v[0].Text.Contains("00:53 跳绳"), "活动短版仍能在聊天记录里显示结算备注");
        Check(LolisChat.Features.Companion.ProactivePrompts.HistoryStub(LolisChat.Features.Companion.ProactiveKind.Idle, DateTime.Now, 63.4, null) == "［系统·主动搭话｜静默 63 分钟，你自己开了口］", "普通搭话短版");
    }
}
