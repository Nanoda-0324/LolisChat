#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LolisChat.Features.Bond;
using LolisChat.Features.Calendar;
using LolisChat.Kernel.Journal;

/// <summary>星糖的账：哪件事给几颗、不重复给、关着的不补、存档退回去补得回来；节日专属三步；换东西。</summary>
internal static partial class Program
{
    private static void StarTests()
    {
        Console.WriteLine("[星糖] 得、换、过节送、存档坏了照事件簿补");
        var t0 = new DateTime(2026, 12, 25, 12, 0, 0);
        JournalEntry E(string kind, DateTime at, string text, params string[] kv)
        {
            var d = new Dictionary<string, string>();
            for (int i = 0; i + 1 < kv.Length; i += 2) d[kv[i]] = kv[i + 1];
            return new JournalEntry { Kind = kind, At = at, Text = text, Data = d };
        }
        JournalEntry Quest(string id, DateTime at, string type = "care", int streak = 0) => E(JournalKinds.QuestDone, at, "做完了 " + id, streak > 0 ? new[] { "quest", type, "questId", id, "streak", streak.ToString(CultureInfo.InvariantCulture) } : new[] { "quest", type, "questId", id });
        StarState New(int welcome = 0) { var x = new StarState(); Stars.Open(x, welcome, t0); return x; }

        // 得
        var s = New(Stars.Welcome(23));
        Check(Stars.Balance(s) == 92 && Stars.Welcome(200) == Stars.WelcomeMax && Stars.Welcome(0) == 0, "开张：一枚贴纸折 4 颗，最多 200", Stars.Balance(s).ToString());
        var day = new[] { Quest("old", t0.AddHours(-1)), Quest("d1", t0.AddHours(1), "daily", 6), Quest("c1", t0.AddHours(2)), Quest("c2", t0.AddHours(3), "quick"), Quest("c3", t0.AddHours(4)), Quest("c4", t0.AddHours(5)) };
        var (got, back) = Stars.Settle(s, day, t0.AddHours(6));
        Check(got.Sum(g => g.Stars) == 10 + 4 * 3 && back.Count == 0 && got.All(g => g.Key != "small:old"), "今日委托 10、小委托 4，一天最多算三个；开张前的不算", string.Join(" ", got.Select(g => g.Key + g.Stars)));
        Check(Stars.Settle(s, day, t0.AddHours(7)).got.Count == 0 && Stars.Balance(s) == 92 + 22, "同一件事对多少遍都只给一次");
        var (n, from) = Stars.Today(s, t0.AddHours(8));
        Check(n == 92 + 22 && from.Contains("今日委托 10") && from.Contains("小委托 12") && from.Contains("见面礼 92"), "今天得了几颗、从哪来", from);
        Check(Stars.Today(s, t0.AddDays(1)).stars == 0 && Stars.Settle(s, new[] { Quest("c5", t0.AddDays(1)) }, t0.AddDays(1)).got.Count == 1, "第二天重新数");
        Check(Stars.Settle(s, new[] { Quest("d7", t0.AddDays(2), "daily", 7), Quest("d8", t0.AddDays(3), "daily", 8), Quest("d14", t0.AddDays(9), "daily", 14) }, t0.AddDays(9)).got.Sum(g => g.Stars) == 30 + Stars.Week * 2, "连着 7 天、14 天各再加 20");
        int Wish(double level) => Stars.Of(E(JournalKinds.WishMet, t0, "愿望", Reward.LevelKey, level.ToString(CultureInfo.InvariantCulture))).Single().Stars;
        Check(Wish(0.1) == 5 && Wish(0.3) == 15 && Wish(0.7) == 40 && Wish(1) == 100 && Stars.Of(E(JournalKinds.WishMet, t0, "以前记的")).Single().Stars == 5, "心愿按难得的程度 5、15、40、100；没写程度的按最小");
        Check(Stars.Of(E(JournalKinds.Milestone, t0, "认识 100 天", "key", "days", "at", "100")).Single().Stars == 20 && !Stars.Of(new JournalEntry { Kind = JournalKinds.Milestone, At = t0, Text = "补上了 9 枚" }).Any() && !Stars.Of(E("chat.done", t0, "聊天")).Any(), "里程碑 20；装上时补齐的那条、别的事不给");
        // 键不跟着时区走
        var utc = new DateTime(2026, 12, 26, 1, 2, 3, DateTimeKind.Utc);
        Check(Stars.Of(E(JournalKinds.WishMet, utc, "愿望")).Single().Key == Stars.Of(E(JournalKinds.WishMet, utc.ToLocalTime(), "愿望")).Single().Key, "同一刻换个时区写，还是同一件事");

        // 关了又开
        s = New();
        var closed = new[] { E(JournalKinds.Shop, t0.AddHours(1), "小铺关了", Stars.SwitchKey, "off"), Quest("off", t0.AddHours(2)), E(JournalKinds.Shop, t0.AddHours(3), "小铺开着", Stars.SwitchKey, "on"), Quest("on", t0.AddHours(4)) };
        Check(Stars.Settle(s, closed, t0.AddHours(5)).got.Select(g => g.Key).SequenceEqual(new[] { "small:on" }), "小铺关着时做的不补");
        s = New(); s.From = t0.AddYears(5);
        Stars.Settle(s, Array.Empty<JournalEntry>(), t0.AddDays(1));
        Check(s.From == t0.AddDays(1), "系统时间拨到几年后又拨回来：不会以后一颗都不给");

        // 换
        DateTime? On(string id, int year) => SpecialDays.All(new DateTime(2000, 7, 8)).FirstOrDefault(d => d.Id == id)?.On(year);
        LookItem Of(string id) => Looks.Find(id)!;
        s = New(100);
        var now = t0.AddHours(1);
        Check(Stars.CanBuy(s, Of("sea"), now, On) == BuyResult.Ok && Stars.CanBuy(s, Of("p-sea"), now, On) == BuyResult.Short && Stars.CanBuy(s, Of("cream"), now, On) == BuyResult.NotNow, "够就能换，不够的、攒贴纸的不行");
        var b = Stars.Take(s, Of("sea"), Of("sea").Price, now);
        Check(Stars.Balance(s) == 0 && Stars.CanBuy(s, Of("sea"), now, On) == BuyResult.Have && Stars.Owned(s).Contains("sea"), "换了：扣掉，不能再换一回");
        var w = new LookState();
        Check(!Looks.Wear(w, LookKind.Bubble, "sea", 99) && Looks.Wear(w, LookKind.Bubble, "sea", 0, Stars.Owned(s)) && !Looks.Wear(w, LookKind.Paper, "sea", 0, Stars.Owned(s)), "没换到手的穿不上，贴纸再多也不行");
        Check(Looks.News(99, new LookState()).All(l => l.At > 0), "攒贴纸那边不会把小铺的东西当解锁报出来");

        // 存档退回上一版、整个没了
        var log = new List<JournalEntry> { E(JournalKinds.Shop, t0, "小铺开张", Stars.OpenKey, "100"), Quest("c1", t0.AddMinutes(30)), new JournalEntry { Kind = JournalKinds.Shop, At = now, Text = "小铺换了", Data = Stars.Data(b) } };
        var old = New(100);
        var fix = Stars.Settle(old, log, now.AddDays(1));
        Check(fix.back.Single().Id == "sea" && Stars.Balance(old) == 4 && Stars.Owned(old).Contains("sea") && Stars.Settle(old, log, now.AddDays(1)) is { got.Count: 0, back.Count: 0 }, "存档退回换之前：照事件簿把换到的补回来，糖也扣上，不多给");
        var again = Stars.Rebuild(log, now.AddDays(1))!;
        Check(Stars.Balance(again) == 4 && Stars.Owned(again).Contains("sea") && again.Opened == t0 && Stars.Rebuild(new[] { Quest("x", t0) }, now) == null, "存档没了：从开张那条起重算；没开过张就是没有");
        Check(Stars.ReadFrom(again, t0.AddDays(60)) == again.Bought[0].At && Stars.ReadFrom(again, t0.AddDays(1)) == t0.AddDays(1 - Stars.LookBackDays), "很旧的存档：从它最后一笔看起");
        var broken = new StarState { Got = null!, Bought = new List<StarBuy> { null! }, Untold = null!, Unsaid = null! }; StarState.Fix(broken);
        Check(broken.Got.Count == 0 && broken.Bought.Count == 0 && broken.Untold.Count == 0 && broken.Unsaid.Count == 0, "文件里缺了的补上");

        // 过节
        var gift = Of("xmas-bubble");
        FestiveStage At(LookItem l, int y, int m, int d, int hour = 12) => Stars.Stage(l, new DateTime(y, m, d, hour, 0, 0), On);
        Check(At(gift, 2026, 12, 24, 23) == FestiveStage.NotYet && At(gift, 2026, 12, 25, 0) == FestiveStage.Here && At(gift, 2026, 12, 31, 23) == FestiveStage.Here && At(gift, 2027, 1, 1) == FestiveStage.Past && At(gift, 2027, 6, 1) == FestiveStage.Past && At(gift, 2027, 12, 25) == FestiveStage.Here, "圣诞：前一天什么都不说，当天起一周白送，过后能换，明年再送");
        Check(At(Of("ny-pat"), 2026, 12, 31) == FestiveStage.NotYet && At(Of("ny-pat"), 2027, 1, 1) == FestiveStage.Here && At(Of("ny-pat"), 2026, 1, 1) == FestiveStage.NotYet, "元旦从 2027 起：以前的不算错过");
        var spring = new LookItem("sp", 0, LookKind.Chat, "红纸", "") { Price = 120, Days = new[] { "eve", "spring" }, First = 2027 };
        Check(At(spring, 2027, 2, 4) == FestiveStage.NotYet && At(spring, 2027, 2, 5) == FestiveStage.Here && At(spring, 2027, 2, 12) == FestiveStage.Here && At(spring, 2027, 2, 13) == FestiveStage.Past, "除夕和春节连着：从除夕送到初七");
        Check(At(gift with { Days = new[] { "没有这个日子" } }, 2026, 12, 25) == FestiveStage.NotYet, "日子没了（那个包停用）：当没到");
        s = New();
        Check(Stars.Gifts(s, Looks.All, t0, On).Count == 5 && Stars.CanBuy(s, gift, t0, On) == BuyResult.NotNow, "圣诞当天开张：五件都送，不用换");
        foreach (var l in Stars.Gifts(s, Looks.All, t0, On)) Stars.Take(s, l, 0, t0);
        Check(Stars.Gifts(s, Looks.All, t0.AddHours(1), On).Count == 0 && Stars.Gifts(s, Looks.All, new DateTime(2027, 1, 1, 9, 0, 0), On).All(l => l.Days.Contains("newyear")), "送过的不再送；元旦只送元旦的");
        var late = new StarState(); Stars.Open(late, 0, new DateTime(2026, 12, 29, 12, 0, 0));
        Check(Stars.Gifts(late, Looks.All, new DateTime(2026, 12, 29, 13, 0, 0), On).Count == 5 && Stars.Gifts(New(), Looks.All, new DateTime(2026, 12, 31, 23, 0, 0), On).Count == 5 && Stars.Gifts(New(), Looks.All, new DateTime(2027, 1, 8, 13, 0, 0), On).Count == 0, "那一周里哪天开着都送，晚几天才装上的也有；过了一周用星糖换");
        Check(Stars.Gifts(new StarState(), Looks.All, t0, On).Count == 0, "还没开张：不送");

        // 到手的她提一句：只有已经是他的、一周以内的；明年同一天不会又冒出来
        var told = New();
        told.Unsaid.AddRange(Looks.All.Where(l => l.Days.Length > 0).Select(l => l.Id));   // 就算记多了，没到手的也说不出来
        Check(Stars.Unsaid(told, Looks.All, t0).Count == 0, "还没到手的节日专属：一件都不给她说");
        foreach (var l in Stars.Gifts(told, Looks.All, t0, On)) Stars.Take(told, l, 0, t0);
        Check(Stars.Unsaid(told, Looks.All, t0).Count == 5 && Stars.Unsaid(told, Looks.All, t0).All(l => l.Days.Contains("xmas")) && Stars.Unsaid(told, Looks.All, t0.AddDays(Stars.GraceDays)).Count == 5
            && Stars.Unsaid(told, Looks.All, t0.AddDays(Stars.GraceDays + 1)).Count == 0 && Stars.Unsaid(told, Looks.All, t0.AddYears(1)).Count == 0, "到手的说得出来，过了一周、到了明年都不再提");
        Check(Stars.Unsaid(told, Looks.All, t0.AddDays(-1)).Count == 0, "时钟回到发放前，不提前提及");
        var five = Stars.Unsaid(told, Looks.All, t0);
        string inside = QuestPrompts.GiftsInGreeting("圣诞节", five), alone = QuestPrompts.GiftsAsk("圣诞节", five);
        Check(new[] { inside, alone }.All(a => five.All(l => a.Contains(Looks.Title(l))) && a.Contains("都不提") && !Looks.All.Where(l => l.Days.Length > 0 && !five.Contains(l)).Any(l => a.Contains(l.Name)) && !a.Contains("星糖")),
            "给她的话：只有到手的几件，别的节日叫她别提", inside + "\n" + alone);
    }
}
