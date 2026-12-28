using System;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Life;
using LolisChat.Kernel.Settings;

/// <summary>吃喝和心情：缺到哪里来找他、缺到哪里才自己买；五档。</summary>
internal static partial class Program
{
    private static void NeedsTests()
    {
        Console.WriteLine("[吃喝和心情] 先来找他，等不到才自己买");
        var c = new NeedsConfig();
        var t0 = new DateTime(2026, 12, 24, 10, 0, 0);
        NeedLevels V(double food, double drink = 0.9, double feeling = 0.9) => new NeedLevels(food, drink, feeling);
        NeedMoment At(double minutes, bool home = true, bool see = true, bool quiet = false) => new NeedMoment(t0.AddMinutes(minutes), home, see, quiet);

        // 缺什么
        Check(Needs.Want(V(0.55), c) == "饿" && Needs.Want(V(0.9, 0.55), c) == "渴" && Needs.Want(V(0.5, 0.5), c) == "又饿又渴" && Needs.Want(V(0.9, 0.9, 0.4), c) == "闷", "缺什么：饿、渴、又饿又渴、闷");
        Check(Needs.Want(V(0.55, 0.68), c) == "又饿又渴" && Needs.Want(V(0.68, 0.55), c) == "又饿又渴" && Needs.Want(V(0.55, 0.7), c) == "饿" && Needs.Want(V(0.65, 0.65), c) == null, "饿了，口渴也快到线了：一起说；两样都还没到线：不说");
        Check(Needs.Want(V(0.6, 0.6, 0.5), c) == null && Needs.Want(V(-1, -1, -1), c) == null, "刚好在线上、读不到：不算缺");
        Check(Needs.Want(V(0.5, 0.9, 0.1), c) == "饿", "又饿又闷：先说饿");

        // 让不让 VPet 自己买
        Check(!Needs.MayShop(V(0.69, 0.69, 0.49), c) && Needs.VPetWouldShop(V(0.69)) && !Needs.VPetWouldShop(V(0.7, 0.7, 0.5)), "VPet 七成就想买：先不让，等他来");
        Check(Needs.MayShop(V(0.39), c) && Needs.MayShop(V(0.9, 0.39), c) && Needs.MayShop(V(0.9, 0.9, 0.34), c), "他一直没管，掉到线下：让她自己买");
        Check(!Needs.MayShop(V(0.9, 0.9, -1), c), "低落、心情压着（心情当作读不到）：不为心情买");

        // 什么时候来找
        var n = new Needs();
        NeedAsk Come(Needs who, double minutes, NeedLevels v) { var a = who.ShouldAsk(At(minutes), v, c); if (a != null) who.Said(a); return a; }   // 来了，也说出口了
        Check(Come(n, 0, V(0.55)) == new NeedAsk("饿", 0), "低于线、他在：来找");
        Check(Come(n, 30, V(0.5)) == null && Come(n, 61, V(0.45)) == null && Come(n, 90, V(0.45)) == new NeedAsk("饿", 1) && Come(n, 209, V(0.42)) == null && Come(n, 210, V(0.42))?.Before == 2, "他没管：再来隔得一次比一次久（一小时半、两小时），记得之前找过几次");
        Check(Needs.Gap(0, c) == 60 && Needs.Gap(4, c) == 180 && Needs.Gap(9, c) == 180, "…最多隔三倍");
        n.Cared(t0.AddMinutes(215));
        Check(n.ShouldAsk(At(270), V(0.55), c) == new NeedAsk("饿", 0), "喂过了：重新数");
        Check(n.ShouldAsk(At(280), V(0.9), c) == null && n.ShouldAsk(At(330), V(0.55), c)?.Before == 0, "补满了又掉下来：也重新数");
        var sw = new Needs(); Come(sw, 0, V(0.55));
        Check(Come(sw, 61, V(0.9, 0.9, 0.4)) == new NeedAsk("闷", 0), "之前为饿找过，这回是闷：不说「之前为这个找过」");
        sw = new Needs(); Come(sw, 0, V(0.55));
        Check(Come(sw, 90, V(0.55, 0.55)) == new NeedAsk("又饿又渴", 1), "饿着又渴了：还是那回事，接着数");
        var miss = new Needs(); var lost = miss.ShouldAsk(At(0), V(0.55), c); miss.Missed(t0.AddMinutes(8));
        Check(lost != null && miss.Today(t0) == 0 && miss.ShouldAsk(At(17), V(0.55), c) == null && miss.ShouldAsk(At(18), V(0.55), c) == new NeedAsk("饿", 0), "没说出口（他正好全屏了）：不占次数、不算找过，过十分钟再试");
        var still = new Needs(); var hungry = still.ShouldAsk(At(0), V(0.55), c)!;
        Check(still.Still(hungry, At(1), V(0.55), c) && still.Still(hungry, At(1), V(0.5, 0.5), c) && !still.Still(hungry, At(1), V(0.9), c) && !still.Still(hungry, At(1), V(0.9, 0.5), c), "话想好了，已经不缺这个了：不说了");
        Check(!still.Still(hungry, At(1, home: false), V(0.55), c) && !still.Still(hungry, At(1, see: false), V(0.55), c) && !still.Still(hungry, At(1, quiet: true), V(0.55), c), "…她睡着了、他全屏了、开始写代码了：也不说了");
        still.Cared(t0.AddMinutes(1)); still.Said(hungry);
        Check(!still.Still(hungry, At(1), V(0.55), c) && still.ShouldAsk(At(70), V(0.55), c)?.Before == 0, "正要说他就喂了一口，还没饱：这句不说，也不记成找过他");
        var bored = new Needs(); var lonely = bored.ShouldAsk(At(0), V(0.9, 0.9, 0.4), c)!;
        bool before = bored.Still(lonely, At(1), V(0.9, 0.9, 0.4), c); bored.Company(t0.AddMinutes(1));
        Check(before && !bored.Still(lonely, At(2), V(0.9, 0.9, 0.4), c), "想着怎么说闷的时候他来说话了：不说了");
        var q = new Needs();
        Check(q.ShouldAsk(At(0, home: false), V(0.1), c) == null && q.ShouldAsk(At(0, see: false), V(0.1), c) == null && q.ShouldAsk(At(0, quiet: true), V(0.1), c) == null
            && q.ShouldAsk(At(0), V(0.1), new NeedsConfig { Ask = false }) == null && q.Today(t0) == 0, "睡着或出门、他看不见、安静着、关了：不来，也不占次数");
        Check(q.ShouldAsk(At(0), V(0.1), c) != null, "…条件一到马上来");
        var many = new Needs();
        int asked = Enumerable.Range(0, 13).Count(h => many.ShouldAsk(At(h * 61), V(0.5), c) != null);
        Check(asked == c.AskDailyCap && many.Today(t0) == asked && many.ShouldAsk(new NeedMoment(t0.Date.AddDays(1).AddHours(9), true, true, false), V(0.5), c) != null, "一天最多几次，过了零点重新算：" + asked);
        var lone = new Needs(); lone.Company(t0);
        Check(lone.ShouldAsk(At(20), V(0.9, 0.9, 0.3), c) == null && lone.ShouldAsk(At(31), V(0.9, 0.9, 0.3), c)?.Want == "闷", "他刚理过她：不说闷，过半小时才说");
        lone = new Needs(); lone.Company(t0);
        Check(lone.ShouldAsk(At(1), V(0.3), c)?.Want == "饿", "…饿了不管这个");

        // 说法
        string Ask(string want, NeedLevels v, int before = 0) => Needs.AskInstruction(new NeedAsk(want, before), v);
        Check(Ask("饿", V(0.55)).Contains("有点饿了") && Ask("饿", V(0.4)).StartsWith("你饿了") && Ask("饿", V(0.2)).Contains("饿坏了") && Ask("又饿又渴", V(0.55, 0.55)).Contains("有点饿，也有点渴"), "饿到什么程度说什么");
        Check(Ask("渴", V(0.8, 0.12)).Contains("喝的") && !Ask("渴", V(0.8, 0.12)).Contains("%") && Ask("闷", V(0.9, 0.9, 0.4), 2).Contains("要点陪"), "讨什么");
        Check(Ask("饿", V(0.5)).Contains(Asking.Softly) && !Ask("饿", V(0.5)).Contains("讨") && Ask("饿", V(0.5), 1).Contains(Asking.Softly)
            && Ask("饿", V(0.5), 2).Contains("讨点吃的") && Ask("饿", V(0.2)).Contains("讨点吃的"), "头两次只露一点；找过两次没管、或者饿坏了才直说");
        Check(Ask("饿", V(0.5), 2).Contains("找过他 2 次") && !Ask("饿", V(0.5)).Contains("找过") && !Ask("饿", V(0.5), 1).Contains("找过"), "找过几次没管：到了直说那回才告诉她，早说了她就埋怨");
        Check(Needs.Fragment(V(0.55), c) == "你有点饿了（心里有数就行，他问起再说）" && Needs.Fragment(V(0.2), c) == "你饿坏了，想让他喂你" && Needs.Fragment(V(0.9), c) == null && Needs.Fragment(V(0.55), new NeedsConfig { Ask = false }) == null, "实况里带一句；不缺、关了就没有");

        // 五档
        var levels = PresetLevels(typeof(NeedsConfig), "自理程度");
        Check(levels.Length == 5 && Same(levels[2], c), "五档，中间那档就是默认");
        Check(new[] { V(0.71, 0.71, 0.51), V(0.69), V(0.9, 0.69), V(0.9, 0.9, 0.49), V(0.2, 0.2, 0.2) }.All(v => Needs.MayShop(v, levels[0]) == Needs.VPetWouldShop(v)) && Needs.Want(V(0.69, 0.69, 0.1), levels[0]) == null, "全靠自己：照 VPet 自己的规矩买，几乎不来找");
        Check(levels.Skip(1).All(l => l.AskBelow > l.ShopBelow && l.LonelyBelow > l.GiftBelow && l.LonelyBelow >= l.PlayBelow || l == levels[1] && l.AskBelow > l.ShopBelow), "别的档：先来找他，再自己买");
        Check(levels.Zip(levels.Skip(1)).All(p => p.Second.ShopBelow < p.First.ShopBelow && p.Second.GiftBelow < p.First.GiftBelow && p.Second.AskBelow > p.First.AskBelow && p.Second.LonelyBelow > p.First.LonelyBelow && p.Second.AskDailyCap >= p.First.AskDailyCap),
            "越往右：越早来找他，越晚自己买");
        Check(levels.All(l => l.ShopBelow > Needs.Starving && l.GiftBelow > 0.25), "哪一档都不会饿坏：开始扣健康之前自己吃一点，心情也不会低到扣好感");

        static bool Same(NeedsConfig a, NeedsConfig b) => typeof(NeedsConfig).GetProperties().All(p => Equals(p.GetValue(a), p.GetValue(b)));
    }

    /// <summary>把一根档位滑条的每一档套到默认设置上。</summary>
    private static NeedsConfig[] PresetLevels(Type type, string label)
    {
        var preset = type.GetCustomAttributes(typeof(SettingPresetAttribute), false).Cast<SettingPresetAttribute>().Single(p => p.Label == label);
        int count = preset.Levels.Split('|').Length;
        return Enumerable.Range(0, count).Select(i =>
        {
            var c = new NeedsConfig();
            foreach (string item in preset.Values.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = item.Split('=');
                var p = type.GetProperty(char.ToUpperInvariant(kv[0].Trim()[0]) + kv[0].Trim()[1..])!;
                p.SetValue(c, Convert.ChangeType(kv[1].Split(',')[i], p.PropertyType, System.Globalization.CultureInfo.InvariantCulture));
            }
            return c;
        }).ToArray();
    }
}
