using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LolisChat.Features.Life;

/// <summary>研究成果：选题轮换、书的资料、拆选题和要点、笔记文件。</summary>
internal static partial class Program
{
    private static void ResearchSteps()
    {
        Console.WriteLine("[成果] 研究选题轮换、资料、要点、笔记");
        var c = new OutputsConfig();
        Check(!c.Enabled && Research.IsResearchWork(c, "研究") && Research.IsResearchWork(c, "研究 ×9") && !Research.IsResearchWork(c, "学画画"), "默认关；只认研究");

        // 轮着来；轮到的那处没东西就跳过
        var src = c.Sources;
        Check(Research.PickSource(src, 0, null) == ("book", 1) && Research.PickSource(src, 1, null) == ("chat", 2) && Research.PickSource(src, 2, null) == ("curious", 3), "三处按顺序轮");
        Check(Research.PickSource(src, 3, null) == ("book", 1), "转一圈回到书架");
        Check(Research.PickSource(src, 0, s => s != "book") == ("chat", 2), "书架空：跳到他提过的事");
        Check(Research.PickSource(src, 1, s => s == "curious") == ("curious", 3), "没聊过天：跳到她好奇的");
        Check(Research.PickSource(src, 0, s => false).source == null && Research.PickSource(new List<string>(), 0, null).source == null, "都没东西：不研究");

        var pages = Enumerable.Range(1, 20).Select(i => $"第{i}页" + new string('字', 200)).ToList();
        var (text, last) = Research.BookMaterial(pages, 3, 900);
        Check(text.StartsWith("第4页") && last > 3 && text.Length <= 901, "书的资料：从当前页往后拼，到字数上限为止");
        Check(Research.BookMaterial(pages, 99, 300).text.StartsWith("第20页") && Research.BookMaterial(new List<string>(), 0).text == null, "页号越界夹住；空书没资料");

        Check(Research.TopicAsk("book", "一段书", new[] { "猫为什么呼噜" }).Contains("一段书") && Research.TopicAsk("curious", null, new[] { "猫为什么呼噜" }).Contains("别重复"), "选题说明：带资料、带最近研究过的");
        Check(Research.ParseTopic("题目：「彩虹为什么是弯的」\n因为下雨后看到了") == ("彩虹为什么是弯的", "因为下雨后看到了"), "拆选题：去掉「题目：」和引号");
        Check(Research.ParseTopic("").topic == null && Research.ParseTopic(new string('长', 40)).topic == null, "空的、太长的不算");

        var pts = Research.ParsePoints("好的\n- 光在水滴里折射\n2. 角度大约 42 度\n• 外圈红内圈紫\n随便一句");
        Check(pts.SequenceEqual(new[] { "光在水滴里折射", "角度大约 42 度", "外圈红内圈紫" }), "拆要点：认 - / 数字. / • 开头的行");
        Check(Research.PointsAsk("彩虹", null, "凭她自己知道的").Contains("凭你自己知道") && Research.PointsAsk("彩虹", "资料", "网上").Contains("资料"), "记要点的说明");

        var job = new ResearchJob { Topic = "彩虹为什么是弯的", Why = "下雨后看到了", Source = "curious", Points = pts, MaterialFrom = "网上搜了「彩虹」" };
        var now = new DateTime(2026, 12, 13, 21, 5, 0);
        string ask = Research.NoteAsk(job, now, false);
        Check(ask.Contains("光在水滴里折射") && ask.Contains("—— 萝莉斯 · 12-13") && !ask.Contains("半份"), "写笔记的说明带要点和落款");
        Check(Research.NoteAsk(job, now, true).Contains("半份"), "中途停了：半份笔记");

        string dir = Path.Combine(Path.GetTempPath(), "lolis_research_test");
        try { Directory.Delete(dir, true); } catch { }
        Directory.CreateDirectory(dir);
        string p1 = Research.NotePath(dir, now, "彩虹/为什么? 是弯的");
        File.WriteAllText(p1, "x");
        string p2 = Research.NotePath(dir, now, "彩虹/为什么? 是弯的");
        Check(Path.GetFileName(p1) == "研究_20261213_2105_彩虹为什么是弯的.md" && p2.EndsWith("_2.md"), "笔记文件名：去掉不能用的字、同名加 _2");
        string file = Research.NoteFile("```\n正文第一段。\n```", job);
        Check(file.StartsWith("# 彩虹为什么是弯的") && !file.Contains("```") && file.Contains("自己好奇的") && file.Contains("网上搜了"), "笔记全文：补标题、去代码块、末尾写选题和资料来源");
        Check(Research.NoteTitle("# 彩虹的秘密\n正文", "彩虹") == "彩虹的秘密" && Research.NoteTitle("正文", "彩虹") == "彩虹", "笔记标题");
        Check(Research.Preview("# 标题\n\n第一段内容。\n第二段") == "第一段内容。", "卡片预览：标题后的第一段");

        Check(Research.SearchUsable("搜索：彩虹\n概览：The sources indicate that rainbows form when sunlight is refracted in droplets.")
            && !Research.SearchUsable("搜索失败：连接超时") && !Research.SearchUsable("搜索超时。") && !Research.SearchUsable("搜索：彩虹\n（没有结果）") && !Research.SearchUsable(""),
            "搜索结果：成功的能当资料，失败、超时、没结果的不算");

        string sp = Path.Combine(dir, "research_state.json");
        var sf = ResearchState.Open(sp);
        sf.Value.NextSource = 2;
        sf.Value.RecentTopics.Add("彩虹");
        sf.Save();
        var back = ResearchState.Open(sp).Value;
        Check(back.NextSource == 2 && back.RecentTopics.SequenceEqual(new[] { "彩虹" }), "研究状态存盘读回");
        try { Directory.Delete(dir, true); } catch { }
    }
}
