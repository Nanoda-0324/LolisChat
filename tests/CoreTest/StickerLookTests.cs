#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Bond;

/// <summary>攒贴纸解锁（表是自带的内容包，LookPackTests 读进来的）：哪件第几枚、该报哪几件、换上换下；图鉴怎么写、没到的节日漏不漏。</summary>
internal static partial class Program
{
    private static void FreeDayGuideTest()
    {
        var look = new LookItem("demo/a", 0, LookKind.Chat, "样本", "") { Days = new[] { "demo/day" }, First = 2026 };
        var all = new[] { look };
        var state = new StarState();
        DateTime? On(string id, int year) => new DateTime(year, 4, 2);
        var start = On("", 2026)!.Value;
        var late = start.AddDays(20);
        Stars.Open(state, 0, start.AddDays(-3));
        IReadOnlyList<GuideRow> Rows(DateTime now, string? label) => LookGuide.Rows(all, Stars.Owned(state), state.Bought, 0, now, On, _ => label);
        Check(Rows(start.AddDays(-1), "甲").Count == 0 && Rows(start, "甲").Count == 0, "尚未取得时图鉴沿用日期可见范围");
        Check(Stars.Gifts(state, all, start, On).Count == 1 && Stars.Gifts(state, all, late, On).Count == 0 &&
            Stars.CanBuy(state, look, late, On) == BuyResult.NotNow, "日期零价件只在开放期取得");
        Check(Rows(late, "甲").Single().How.Contains("甲") && Rows(late, "甲").Single().How.Contains("下次") &&
            !Rows(late, null).Single().How.Contains("0 颗"), "日期零价件错过后提示等待，下次日期无名也不标价");
        Stars.Take(state, look, 0, start);
        Check(Rows(late, "甲").Single().Have && !Rows(late, "甲").Single().How.Contains("下次"), "已拥有的仍列来源");
    }

    private static void StickerLookTests()
    {
        Console.WriteLine("[装扮] 攒贴纸解锁气泡、摸头特效、主面板皮肤");
        FreeDayGuideTest();
        var table = Looks.BySticker.ToList();
        string Ids(IEnumerable<LookItem> list) => string.Join(" ", list.Select(l => l.Id));

        // 表
        Check(string.Join(" ", table.Select(l => l.At + l.Id)) == "1p-confetti 5heartstar 10cream 15p-nest 20flower 25sakura 30p-bloom 35paw 40mint 45p-wood 50snow 55night 60p-moon", "攒贴纸的 13 件：第几枚、Id 定了不改（存在他的存档里），头一枚一件，往后每 5 枚一件", string.Join(" ", table.Select(l => l.At + l.Id)));
        Check(Looks.All.Select(l => l.Id).Distinct().Count() == Looks.All.Count, "表里不重名");
        Check(Looks.All.All(l => l.Name.Length is > 0 and <= 6 && l.About.Length is > 0 and <= 20), "名字、说明都短，格子里放得下");

        // 该报哪几件
        var s = new LookState();
        Check(Ids(Looks.News(1, s)) == "p-confetti" && Looks.News(0, s).Count == 0, "头一枚贴纸就有一件");
        s.Told.Add("p-confetti");
        Check(Looks.News(4, s).Count == 0 && Looks.Next(4, s) is { Id: "heartstar" }, "4 枚：还没有，下一件是第 5 枚的");
        Check(Ids(Looks.News(12, s)) == "heartstar cream", "装上时就有 12 枚：前两件一起补", Ids(Looks.News(12, s)));
        s.Told.AddRange(new[] { "heartstar", "cream" });
        Check(Looks.News(12, s).Count == 0 && Looks.Next(12, s) is { Id: "p-nest", At: 15 }, "报过的不再报");
        Check(Looks.Unlocked(Looks.Find("cream")!, 0, s) && !Looks.Unlocked(Looks.Find("night")!, 0, s), "委托簿坏了重新数：报过的不收回");
        Check(Looks.Next(60, s) == null, "都到了：没有下一件");

        // 换上
        var w = new LookState();
        Check(Looks.Wear(w, LookKind.Bubble, "cream", 12) && w.Bubble == "cream" && Looks.Worn(Looks.Find("cream")!, w), "解锁了的换得上");
        Check(!Looks.Wear(w, LookKind.Bubble, "night", 12) && !Looks.Wear(w, LookKind.Bubble, "heartstar", 12) && !Looks.Wear(w, LookKind.Bubble, "没有这个", 12) && !Looks.Wear(w, LookKind.Panel, "p-nest", 12) && w.Bubble == "cream", "没解锁的、不是这一种的、没有的：不换");
        Check(Looks.Wear(w, LookKind.Pat, "heartstar", 12) && Looks.Wear(w, LookKind.Panel, "p-nest", 15) && w is { Bubble: "cream", Pat: "heartstar", Panel: "p-nest" }, "几种各选各的");
        Check(Looks.Wear(w, LookKind.Bubble, null, 0) && w is { Bubble: null, Pat: "heartstar", Panel: "p-nest" }, "换回原来的，随时都行");
        var broken = new LookState { Told = null! }; LookState.Fix(broken);
        Check(broken.Told.Count == 0, "文件里缺了的补上");

        // 说给她听
        var two = new[] { Looks.Find("cream")!, Looks.Find("p-nest")! };
        string ask = QuestPrompts.LooksAsk(15, two);
        Check(ask.Contains("奶油") && ask.Contains("主面板多了一种皮肤「猫窝」") && ask.Contains("挑一个") && QuestPrompts.LooksStub(two).Contains("气泡「奶油」、主面板皮肤「猫窝」"), "告诉她解锁了什么，让他挑一个换上", ask);

        // 图鉴
        var now = new DateTime(2026, 12, 25, 12, 0, 0);
        DateTime? On(string id, int year) => id == "xmas" ? new DateTime(year, 12, 25) : id == "newyear" ? new DateTime(year, 1, 1) : null;
        string? Day(string id) => id == "xmas" ? "圣诞节" : id == "newyear" ? "元旦" : null;
        var bought = new[] { new StarBuy { Id = "xmas-bubble", Price = 0, At = now }, new StarBuy { Id = "sea", Price = 100, At = now.AddDays(-1) } };
        List<GuideRow> Guide(DateTime at, IEnumerable<string> have, params StarBuy[] got) => LookGuide.Rows(Looks.All, have.ToList(), got, 12, at, On, Day).ToList();
        var guide = Guide(now, new[] { "heartstar", "cream", "xmas-bubble", "sea" }, bought);
        string How(string id) => guide.Single(g => g.Look.Id == id).How;
        Check(How("cream") == "攒到 10 枚贴纸获得" && How("p-nest") == "15 枚贴纸，还差 3" && How("xmas-bubble") == "12-25 圣诞节赠送" && How("sea") == "12-24 用 100 颗星糖兑换" && How("p-sea") == "120 颗", "图鉴：有的写怎么来的，没有的写怎么得", string.Join("；", guide.Select(g => g.Look.Id + " " + g.How)));
        Check(guide.Count(g => g.Have) == 4 && guide.Where(g => !g.Have).All(g => g.Look.Id is not ("cream" or "sea")), "有没有分得清");
        Check(!guide.Any(g => g.Look.Days.Contains("newyear")) && Guide(new DateTime(2026, 12, 24, 23, 0, 0), Array.Empty<string>()).All(g => g.Look.Days.Length == 0), "还没到的节日：一件都不列，图、名字都不漏");
        Check(Guide(new DateTime(2027, 1, 1, 12, 0, 0), Array.Empty<string>()).Single(g => g.Look.Id == "xmas-panel").How == "圣诞节专属，140 颗", "过去了的：写是哪个节的、几颗", Guide(new DateTime(2027, 1, 1, 12, 0, 0), Array.Empty<string>()).Single(g => g.Look.Id == "xmas-panel").How);
    }
}
