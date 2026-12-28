using System;
using System.Linq;
using LolisChat.Features.Memory;

/// <summary>知识库：切段、算像不像、书架（来源替换、文件夹重读）、附进实况的样子。</summary>
internal static partial class Program
{
    private static void KnowledgeTests()
    {
        Console.WriteLine("[知识库] 切段、相似度、书架");
        var t = Knowledge.Terms("VPet 的旅行DLC，12月发售");
        Check(t.Contains("旅行") && t.Contains("vpet") && t.Contains("dlc") && t.Contains("12") && !t.Contains("行d") && t.Contains("月发"), "词：两字一组、英文数字串转小写；汉字和英文不连");

        var chunks = Knowledge.Split("文件:设定.md", "设定", "# 喜欢的东西\n草莓蛋糕。\n\n下雨天窝在被子里。\n# 讨厌的东西\n打雷。\n", 300);
        Check(chunks.Count == 2 && chunks[0].Title == "喜欢的东西" && chunks[0].Text.Contains("草莓蛋糕") && chunks[0].Text.Contains("被子") && chunks[1].Title == "讨厌的东西", "按小标题切，短段凑在一起");
        var longText = string.Concat(Enumerable.Repeat("这是一句很长很长的话。", 40));
        Check(Knowledge.Split("x", "长", longText, 100).All(c => c.Text.Length <= 100) && Knowledge.Split("x", "长", longText, 100).Count >= 4, "太长的段按句子切到上限以内");
        Check(Knowledge.Split("x", "空", "\n\n  \n").Count == 0 && Knowledge.Split("x", "无标题", "一句话")[0].Title == "无标题", "空文件没有段；没小标题用文件名");

        var shelf = new KnowledgeShelf();
        shelf.Set("文件:设定.md", chunks);
        shelf.Set("mod:天气助手", new[] { new KnowledgeChunk { Source = "mod:天气助手", Title = "WeatherTalk", Text = "WeatherTalk 会在开机时播报天气。" } });
        var hits = shelf.Search("你喜欢吃草莓蛋糕吗", 3, 0.5);
        Check(hits.Count == 1 && hits[0].chunk.Title == "喜欢的东西", "按他这句话翻到最像的那段");
        Check(shelf.Search("今天天气怎么样呀", 3, 0.5).Count == 0, "闲聊翻不到东西（只重合一个常见词不算）");
        Check(shelf.Search("weathertalk 是什么", 3, 0.5).FirstOrDefault().chunk?.Title == "WeatherTalk", "一个四个字符以上的英文词（mod 名）也能翻到");
        Check(shelf.Search("讨厌吗", 3, 0.5).FirstOrDefault().chunk?.Title == "讨厌的东西" && shelf.Search("我讨厌下班路上堵车", 3, 0.5).Count == 0, "只重合一个词：就在小标题里、整句差不多就说它才算");
        shelf.Set("文件:截图.md", Knowledge.Split("文件:截图.md", "截图", "# 看我的屏幕\n也叫：截图给你看、瞄一眼桌面\n也叫:拍下窗口\n打 /6 框一块。\n\n看完就删。\n# 别的\n没有别的说法。"));
        var also = shelf.Search("能不能把窗口拍下来，让你瞄一眼", 3, 0.5);
        Check(also.Count == 1 && also[0].chunk.Title == "看我的屏幕" && also[0].chunk.Text == "打 /6 框一块。\n看完就删。" && !Knowledge.Fragment(also).Contains("瞄一眼桌面")
            && Knowledge.Split("x", "x", "# 甲\n也叫：乙\n正文\n# 丙\n正文").Last().Also == "", "「也叫：」那行：照别的说法也翻得到，只管自己那个小标题，不发给她");
        Check(shelf.Search("weathertalk 打折了，钱包又要保不住了，怎么办才好", 3, 0.5).Count == 1, "英文词就在小标题里：长句子也翻得到");
        shelf.Set("文件:店.md", Knowledge.Split("文件:店.md", "店", "# 创意工坊\n在 Steam 里订阅。"));
        Check(shelf.Search("steam 打折了，钱包又要保不住了，怎么办才好", 3, 0.5).Count == 0 && shelf.Search("steam 是什么", 3, 0.5).Count == 1, "正文里碰巧有的英文词：长句子里提到不算，专门问它才算");
        shelf.Set("文件:名字.md", Knowledge.Split("文件:名字.md", "名字", string.Concat(Enumerable.Range(1, 6).Select(i => $"# Lolis 第{(char)('甲' + i)}条\n正文。\n"))));
        Check(shelf.Search("Lolis 晚安", 3, 0.5).Count == 0, "资料里到处都有的词（她的名字）：叫一声不会翻出一堆");
        shelf.Set("文件:名字.md", Array.Empty<KnowledgeChunk>()); shelf.Set("文件:店.md", Array.Empty<KnowledgeChunk>());
        shelf.Set("文件:怎么用.md", Knowledge.Split("文件:怎么用.md", "怎么用", "# 这是什么\n今天想干什么就写什么，没什么规矩，就是随便写写。"));
        Check(shelf.Search("你今天都做了什么，没什么事就是问问", 3, 0.2).Count == 0 && Knowledge.Telling("你今天在干什么呢").Count == 0, "虚词和到处都有的词对上了不算");
        shelf.Keep("文件:", new System.Collections.Generic.HashSet<string>());
        Check(shelf.Sources().Count == 1 && shelf.Sources()[0].source == "mod:天气助手", "文件夹重读：删了的文件跟着消失，别的 mod 登记的不动");
        shelf.Set("mod:天气助手", Array.Empty<KnowledgeChunk>());
        Check(shelf.Sources().Count == 0 && shelf.Search("weathertalk", 3, 0.1).Count == 0, "登记空内容等于删掉");

        string frag = Knowledge.Fragment(hits);
        Check(frag.Contains("「喜欢的东西」草莓蛋糕") && frag.Contains("别照念") && Knowledge.Fragment(Array.Empty<(KnowledgeChunk, double)>()) == null, "附进实况：说明一句 + 原文；没翻到不附");
    }
}
