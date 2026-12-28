using System;
using LolisChat.Core;
using LolisChat.Features.Bond;

internal static partial class Program
{
    /// <summary>模型写到半截又重写，几份草稿一起交回来：只留写完的那份。样子照真碰到的编。</summary>
    private static void DraftTests()
    {
        const string one = "今天的小点心居然全吃完了，勉强给你盖个小红章喵。\n外面下雨了，记得带", two = "今天的小点心又全吃完了，勉强给你盖个小红章喵。\n窗外在下雨，趁",
            three = "今天的小点心都吃完了，勉强给你盖个小红章喵。\n外面下着雨，出门记得带伞。\n\n—— 你的桌宠";
        Check(Drafts.Last(one + "\n\n" + two + "\n\n" + three) == three, "三份草稿：留写完的最后一份，落款也在", Drafts.Last(one + "\n\n" + two + "\n\n" + three));
        Check(Drafts.Last(three.Replace("\n\n", "\n") + "\n\n" + one) == three.Replace("\n\n", "\n"), "最后一份写到半截就没了：留前面写完的", Drafts.Last(three.Replace("\n\n", "\n") + "\n\n" + one));
        Check(Drafts.Last("被你摸得暖呼呼的\n\n[开心]今天真开心，再来一次嘛。") == "今天真开心，再来一次嘛。", "半句加上自己编的标签：留后一份，标签去掉", Drafts.Last("被你摸得暖呼呼的\n\n[开心]今天真开心，再来一次嘛。"));
        Check(Drafts.Last("被你摸得暖呼呼的\n\n[害羞]今天真开心。") == "[害羞]今天真开心。", "认得的标签留着，后面照样换成动作");
        foreach (var fine in new[] { three, "……", "", "先说第一件：伞在门口。\n\n再说第二件：汤在锅里，记得热一下再喝。", "第一段没写句号的\n\n可是第二段说的完全是别的事情。", "[害羞]就一句话。" })
            Check(Drafts.Last(fine) == fine, "只有一份的：一个字不动", Drafts.Last(fine));
        Check(Drafts.Mend("被你摸得暖呼呼的  [乐]今天真…") == "被你摸得暖呼呼的" && Drafts.Mend("（凑过去）真香！") == "（凑过去）真香！", "早先截短存下来的评语：混进来的下一份去掉");

        string lng = "今天跟你一起听了那么那么久的歌，从第一首一直听到了最后一首，中间还换了两回杯子里的热茶，窗外的雨也从大下到小，人家一点都不困呢。";
        string cut = QuestBook.FirstSentence(lng, 60);
        Check(cut.EndsWith("窗外的雨也从大下到小") && QuestBook.FirstSentence("真好吃！明天还要。", 60) == "真好吃！明天还要。" && QuestBook.FirstSentence("今天真好吃呀！明天还要。", 60) == "今天真好吃呀！", "评语留一整句；太长的在逗号那儿收住", cut);
    }
}
