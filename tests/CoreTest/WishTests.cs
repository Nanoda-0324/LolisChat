#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Bond;
using LolisChat.Features.Companion;
using LolisChat.Kernel.Journal;

/// <summary>心愿成真：越难得心气加得越多，之后心满意足一阵；委托做得完、做完有回应；右键菜单里的快捷指令。</summary>
internal static partial class Program
{
    private static void WishTests()
    {
        Console.WriteLine("[心愿成真] 越难得加得越多、心满意足一阵；委托减半");
        var shop = new[] { 5.0, 20, 45, 45, 100, 1000, 11000 }.Select((p, i) => new Wishlist.Item { Name = "东西" + i, Price = p, Type = "Gift" })
            .Append(new Wishlist.Item { Name = "药", Price = 90000, Type = "Drug" }).Append(new Wishlist.Item { Name = "粽子", Price = 80000, Type = "Meal", Limited = true }).ToList();
        double Rare(double p) => Wishlist.Rarity(p, shop);
        Check(Rare(11000) == 1 && Rare(45) == 0 && Rare(5) == 0 && Rare(1000) is > 0.5 and < 0.6 && Rare(100) is > 0.1 and < 0.2 && Rare(99999) == 1, $"难得的程度：中间的是 0，最贵的是 1（药、节日限定不算），1000 金币 {Rare(1000):0.00}");
        Check(Wishlist.Rarity(100, null) == 0 && Wishlist.Rarity(100, new List<Wishlist.Item>()) == 0 && Wishlist.Rarity(45, shop.Take(1)) == 0, "物品表是空的、只有一件：当平常的");

        var c = new MoraleConfig(); var t = new DateTime(2026, 12, 25, 10, 0, 0);
        double Gift(double from, double level) { var x = new Morale(from, null, t); x.Treat(c, "收到了心心念念的东西", level); return x.Value; }
        Check(Gift(60, 1) == 100 && Gift(0, 1) == 100 && Gift(60, 0) == 75 && Gift(60, 0.56) is > 80 and < 85 && Gift(60, 0.1) == 75, "最难得的直接加满，平常的照旧 +15，中间的在两者之间");
        var m = new Morale(60, null, t); m.Treat(c, "收到了心心念念的东西", 1);
        Check(m.ContentMinutes == 24 * 60 && m.Level == "心满意足" && m.ContentNote()!.Contains("约 24 小时") && m.Word(c)!.StartsWith("心气：美滋滋（收到了"), "最难得的：心满意足 24 小时");
        var now = t;
        void Pass(double hours, bool asleep = false, double feeling = 0.2) { for (double i = 0; i < hours * 12; i++) { now = now.AddMinutes(5); m.Step(now, c, asleep, feeling: feeling, nightSleep: asleep, asleep: asleep); } }
        Pass(0.1); double left = m.ContentMinutes;
        Pass(9); m.Ignored(c); m.Letdown(c, 5, "委托过期");
        Check(m.Value == 100 && Math.Abs(left - 9 * 60 - m.ContentMinutes) < 1, "九个小时没理她、饿着、晾了她两回：心气没动", $"{m.Value} {m.ContentMinutes}");
        left = m.ContentMinutes; Pass(8, asleep: true);
        Check(m.Value == 100 && m.ContentMinutes == left, "她睡着的八小时不算");
        now = now.AddHours(10); Pass(0.1);
        Check(left - m.ContentMinutes <= 20, "电脑关了的那十个小时也不算");
        var kept = new Morale(m.Value, m.Reason, m.LastUserTalk, m.HurtState, m.ContentMinutes);
        Check(kept.ContentMinutes == m.ContentMinutes && kept.Level == "心满意足", "重启后接着算");
        Pass(16, feeling: 0.9);
        Check(m.ContentMinutes == 0 && m.ContentNote() == null && m.Value < 100 && m.Level != "心满意足", "过了那阵子：照平常慢慢回落", $"{m.Value} {m.ContentMinutes}");

        var bad = new Morale(60, null, t); bad.Treat(c, "吃到了心心念念的东西", 1); bad.UserSaid("你好烦", t, c);
        Check(bad.Value == 80 && bad.ContentMinutes > 0, "心满意足时凶她：照扣");
        for (int i = 1; i < 6; i++) bad.UserSaid("你好烦", t.AddMinutes(i * 5), c);
        Check(bad.IsHurt && bad.ContentMinutes == 0 && bad.Level != "心满意足", "一直凶：伤了心，心满意足也没了");
        bad.Treat(c, "收到了心心念念的东西", 0.2);
        Check(bad.IsHurt && bad.HurtState.Comforts == 1 && bad.ContentMinutes == 0, "伤着心时买来平常的心愿：算哄了一下");
        bad.Treat(c, "收到了心心念念的东西", 1);
        Check(!bad.IsHurt && bad.Value == 100, "难得的：当场哄好");
        var off = new MoraleConfig { ContentHours = 0 }; var none = new Morale(60, null, t); none.Treat(off, "x", 1);
        Check(none.Value == 100 && none.ContentMinutes == 0, "设成 0：只加心气，不稳");
        var r = Reward.From(new JournalEntry { Kind = "x", Data = new Reward { Treat = true, Level = 0.5625 }.ToData() })!;
        Check(r.Treat && Math.Abs(r.Level - 0.5625) < 0.001 && new Reward { Treat = true }.ToData().Count == 1, "难得的程度写进事件簿、读得回来；0 就不写");

        string path = Path.Combine(Path.GetTempPath(), "lolis_wish_" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, "{\"LastFulfilled\":\"GTC5090\",\"FulfilledType\":\"Gift\",\"FulfilledAt\":\"2026-12-25T02:05:38\"}");   // 上一版存下的
            var w = new Wishlist(path);
            Check(w.TakeReward(t) == "GTC5090" && w.TakeReward(t) == null && new Wishlist(path).TakeReward(t) == null, "上一版今天实现的：补一次，只补一次");
            File.WriteAllText(path, "{\"LastFulfilled\":\"GTC5090\",\"FulfilledAt\":\"2026-12-20T02:05:38\"}");
            Check(new Wishlist(path).TakeReward(t) == null && new Wishlist(path).Now.Rewarded, "好几天前实现的不补");
        }
        finally { File.Delete(path); }

        var rng = new Random(7);
        var made = Enumerable.Range(0, 4000).Select(i => QuestGen.Pick(i % 2 == 0, new QuestContext { Now = t, Morale = 60, MusicSense = true }, rng, null, new QuestConfig())).OfType<Quest>().ToList();
        (int min, int max) Range(QuestKind k, bool daily) { var all = made.Where(q => q.Kind == k && q.Daily == daily).Select(q => q.Target).ToList(); return (all.Min(), all.Max()); }
        Check(Range(QuestKind.Chat, true) == (5, 10) && Range(QuestKind.Music, true) == (10, 20) && Range(QuestKind.Pat, true) == (8, 15), "今日委托减半：聊 5~10 句、听 10~20 分钟、摸 8~15 下");
        Check(Range(QuestKind.Chat, false) == (2, 3) && Range(QuestKind.Music, false) == (5, 5) && Range(QuestKind.Pat, false) == (2, 4), "随口一句的也减半");
        Check(QuestBook.DoneReward(new Quest { Kind = QuestKind.Chat, Daily = true }).Mood == "欢呼" && QuestBook.DoneReward(new Quest { Kind = QuestKind.Chat }).Mood == null
            && QuestBook.DoneReward(new Quest { Kind = QuestKind.Sleep, Daily = true }).Mood == null, "今日委托做完：当场蹦起来");

        var slash = SlashConfig.Default();
        string Menu(SlashConfig s, Func<string, bool>? no = null) => string.Join("、", s.Menu(no).Select(x => x.title));
        Check(Menu(slash, a => a == "project") == "聊天记录　/1、熄屏　/2、截图　/3、工作台　/4、给她看　/6、她的作品　/作品", "右键「快捷指令」：开着的都列，小功能里有的不重复", Menu(slash));
        slash.Commands.Add(new SlashCommand { Names = new List<string> { "/摸鱼" }, Note = "打开视频和音乐", Steps = new List<SlashStep> { new SlashStep(SlashActions.Panel, "回忆册") } });
        Check(Menu(slash).EndsWith("、打开视频和音乐　/摸鱼") && slash.Menu().Last().command == "/摸鱼", "自己加的也在，写的是备注");
        slash.Enabled = false;
        Check(slash.Menu().Count == 0, "斜杠指令关着：空的");
    }
}
