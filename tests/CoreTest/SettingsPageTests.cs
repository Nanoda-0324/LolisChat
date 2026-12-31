using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LolisChat.Features.Companion;
using LolisChat.Features.Abilities;
using LolisChat.Kernel;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.Time;

/// <summary>设置页：页和卡怎么排、怎么搜、一项一项改、撤销、恢复默认。</summary>
internal static partial class Program
{
    [SettingsSection("pgdemo", "陪伴", "作息", Summary = "A 的说明", Order = 2)]
    [SettingPreset("频率", "少|适中|多", "gap=240,180,120")]
    [SettingCard("接口", Page = "连接与花费", Summary = "放到别的页的卡")]
    public sealed class KPageA
    {
        [Setting("开关", Switch = true, Costs = true)] public bool Enabled { get; set; } = true;
        [Setting("间隔", Unit = "分钟", Min = 15, Max = 1440, Level = SettingLevel.Tune, Keywords = "冷却")] public double Gap { get; set; } = 180;
        [Setting("几点睡", Format = SettingFormat.Time)] public string From { get; set; } = "23:00";
        [Setting("定点", Format = SettingFormat.OptionalTime)] public string At { get; set; } = "";
        [Setting("地址", Card = "接口")] public string Endpoint { get; set; } = "";
        [Setting("隐藏参数", Level = SettingLevel.Lab)] public int Secret { get; set; } = 7;
        [Setting("词表", Level = SettingLevel.Tune)] public List<string> Words { get; set; } = new List<string> { "乖" };
    }

    [SettingsSection("pgdemo2", "陪伴", "作息", Summary = "B 的说明", Order = 1)]
    public sealed class KPageB
    {
        [Setting("安静时段")] public bool Quiet { get; set; } = true;
        [Setting("只在实验室", Level = SettingLevel.Lab, Card = "实验卡")] public int Hidden { get; set; } = 1;
    }

    [SettingsSection("pgmoot", "陪伴", "找你")]
    [SettingCard("找你", Summary = "平时的说明", When = "way=Both", Otherwise = "这会儿用不上")]
    public sealed class KPageMoot
    {
        [Setting("找你", Switch = true)] public bool Enabled { get; set; } = true;
        [Setting("多久一次")] public int Every { get; set; } = 5;
        [Setting("方式", Order = -1, Options = "Both=主动|Asked=被动", Notes = "她来找你|你找她")] public string Way { get; set; } = "Both";
        [Setting("照样管用的", Card = "作息")] public bool Still { get; set; } = true;
    }

    [SettingsSection("pgtwo", "陪伴", "两个开关")]
    public sealed class KPageTwoSwitches
    {
        [Setting("一", Switch = true)] public bool A { get; set; }
        [Setting("二", Switch = true)] public bool B { get; set; }
    }

    /// <summary>「关于 LolisChat」的字：每个大括号都换得出数，写法没走样。</summary>
    private static void AboutPage(List<SectionDescriptor> sections)
    {
        string root = RepoRoot();
        string text = File.ReadAllText(Path.Combine(root, "mod", "lolischat", "about.md"));
        var cards = GuideBook.Parse(text);
        var settings = sections.SelectMany(s => s.Settings.Select(x => (s, x))).ToList();
        string Value(string hole) => LolisChat.Plugin.AboutFacts.Value(hole, settings, s => Activator.CreateInstance(s.Type));
        Check(cards.Count >= 20 && cards.All(c => c.Group.Length > 0 && c.Lead.Length > 0 && c.Lines.Count > 0 && c.Lines.All(l => l.Name.Length > 0 && l.Name.Sum(ch => ch < 128 ? 1 : 2) <= 16 && l.Text.Length > 0)),
            $"关于页：{cards.Count} 张卡都有组、有一句说明，每条都是「名字：解释」，名字不超过八个字的宽");
        Check(cards.Select(c => c.Title).Distinct().Count() == cards.Count, "…卡名不重");
        var start = cards.TakeWhile(c => c.Group == "快速上手").ToList();
        Check(start.Count is >= 8 and <= 12 && start.All(c => c.Lines.Count <= 5 && c.Lines.All(l => !l.Text.Contains('{'))) && cards.Count(c => c.Group == "快速上手") == start.Count, $"…「快速上手」排在最前：{start.Count} 张，每张不过五条，不写数");
        Check(cards.GroupBy(c => c.Group).All(g => g.Select(c => c.GroupLead).Distinct().Count() == 1) && start[0].GroupLead.Length > 0 && cards.First(c => c.Group != "快速上手").GroupLead.Contains("你现在的设置"), "…组上那句说明各归各组");
        Check(!cards.Any(c => c.Lead.Contains('{')), "…那句说明里不写数（收着时也看得到，不替它填）");
        string all = string.Join("\n", cards.SelectMany(c => c.Lines.Select(l => l.Text)));
        var holes = GuideBook.Holes(all).ToList();
        var missing = holes.Where(h => string.IsNullOrWhiteSpace(Value(h))).ToList();
        Check(holes.Count > 60 && missing.Count == 0, $"…{holes.Count} 个数都从设置和程序里取得到" + (missing.Count == 0 ? "" : "：" + string.Join("、", missing)));
        var idle = LolisChat.Plugin.AboutFacts.Fixed.Keys.Where(k => !holes.Contains("=" + k)).ToList();
        Check(idle.Count == 0, "…登记了的定数都用上了" + (idle.Count == 0 ? "" : "：" + string.Join("、", idle)));
        string filled = GuideBook.Fill(all, Value);
        Check(!filled.Contains('{') && !filled.Contains('？') && filled.Contains("说话 +3（隔 10 分钟") && filled.Contains("100 / 500 / 1000"), "…填好以后没有漏的，数写得对");
        var over = System.Text.RegularExpressions.Regex.Matches(filled, @"(\d+)%").Where(m => int.Parse(m.Groups[1].Value) > 100).Select(m => m.Value).ToList();
        Check(over.Count == 0, "…没有超过 100% 的" + (over.Count == 0 ? "" : "：" + string.Join("、", over)));
        Check(!new[] { "元旦", "跨年", "春节", "元宵", "情人节" }.Any(text.Contains), "…不提前透露节日安排");
    }

    private static void ConfirmListRoundTrip()
    {
        var field = SettingsCatalog.Describe<ConfirmConfig>().Find("blockPatterns")!;
        var defaults = new ConfirmConfig().BlockPatterns;
        Check(field.TryParse(field.Display(defaults), out var round, out _) && field.Same(defaults, round), "命令列表默认文字显示再读，空格原样保留");
        var clock = new ManualClock(new DateTime(2026, 1, 1));
        string path = Path.Combine(KTemp("list"), "settings.json");
        var source = new SettingsStore(path, clock).Section<ConfirmConfig>();
        var history = new SettingsHistory();
        string[] want = { "  蓝天 ", " 小树 ", "白云  " };
        Check(field.TryParse("  蓝天 \r\n \t \r\n 小树 \n白云  ", out var parsed, out _) && field.Same(want, parsed),
            "只去掉空白行，保留首行开头和末行末尾");
        history.Set(source, field, parsed);
        List<string> Read() => new SettingsStore(path, clock).Section<ConfirmConfig>().Value.BlockPatterns;
        Check(field.Same(want, Read()), "命令列表提交后重开，空格还在");
        history.Set(source, field, new[] { want[0], " 中间 ", want[2] });
        history.Undo();
        Check(field.Same(want, Read()), "撤销单行编辑不改其他行");
        history.Undo();
        Check(field.Same(defaults, Read()), "撤销到默认列表保留原值");
    }

    private static void KernelSettingsPage()
    {
        ConfirmListRoundTrip();
        Console.WriteLine("[内核·设置页] 按页和卡排、搜索、改一项、撤销、恢复默认");
        var a = SettingsCatalog.Describe<KPageA>();
        var b = SettingsCatalog.Describe<KPageB>();
        var layout = SettingsLayout.Build(new[] { a, b }, new[] { new CardDecl(SettingsPages.Her, "人设", 1, "她是谁", "persona 性格"), new CardDecl(SettingsPages.Companion, "作息", 9, "手搭的说明") });
        Check(layout.Pages.Select(p => p.Name).SequenceEqual(SettingsPages.All), "页按固定的顺序排，没东西的页也在");
        var sleep = layout.Card(SettingsPages.Companion, "作息");
        Check(sleep != null && sleep.Settings.Count == 7 && sleep.Settings[0].setting.Label == "安静时段" && sleep.Settings.Select(x => x.section.Key).Distinct().Count() == 2,
            "两节同页同名的卡合成一张，Order 小的节排前面");
        Check(sleep.Summary == "B 的说明", "合成的卡用 Order 小的那节的说明");
        Check(sleep.HandBuilt && sleep.Summary != "手搭的说明", "手搭的内容放进同名的卡，不抢说明");
        Check(sleep.Switch?.setting.Path == "enabled" && sleep.Costs && !sleep.Main.Any(x => x.setting.Switch), "总开关单拎出来，花钱的标 ¥");
        Check(sleep.Main.Select(x => x.setting.Label).SequenceEqual(new[] { "安静时段", "几点睡", "定点" }) && sleep.Tune.Count() == 2 && sleep.Lab.Count() == 1, "主项 / 细调 / 实验室分三层");
        Check(sleep.Presets.Count == 1, "档位跟着节自己的卡");
        var api = layout.Card(SettingsPages.Connection, "接口");
        Check(api != null && api.Settings.Single().setting.Path == "endpoint" && api.Summary == "放到别的页的卡", "[SettingCard] 写了页的，卡放到那一页");
        var lab = layout.Card(SettingsPages.Companion, "实验卡");
        Check(lab != null && !lab.VisibleWithoutLab && sleep.VisibleWithoutLab && layout.Card(SettingsPages.Her, "人设")!.VisibleWithoutLab, "全是实验室项的卡平时不显示");
        Check(layout.Page(SettingsPages.Companion)!.Cards.First().Title == "作息", "卡在页里按 Order 排");

        var hits = layout.Search("冷却");
        Check(hits.Count == 1 && hits[0].Settings.Single().Label == "间隔" && !hits[0].CardMatched, "搜索词能搜到细调里的项");
        Check(layout.Search("性格").Single().Card.Title == "人设" && layout.Search("性格").Single().CardMatched, "手搭的卡按它的搜索词搜到");
        Check(layout.Search("隐藏").Single().Settings.Single().Level == SettingLevel.Lab, "实验室的项也搜得到");
        var both = layout.Search("作息 定点").Single();
        Check(!both.CardMatched && both.Settings.Single().Label == "定点", "几个词都要对上（卡名算进项里）");
        Check(layout.Search("作息").Single(h => h.Card.Title == "作息").Settings.Count == 0, "只搜到卡名：整张卡算命中，不逐项标");
        Check(layout.Search("   ").Count == 0 && layout.Search("没有这个词").Count == 0, "空的、对不上的：没结果");

        bool threw = false;
        try { SettingsLayout.Build(new[] { SettingsCatalog.Describe<KPageTwoSwitches>() }); } catch (InvalidOperationException ex) { threw = ex.Message.Contains("总开关"); }
        Check(threw, "一张卡两个总开关：直接报错");

        // 填的字能不能存
        var gap = a.Find("gap")!;
        Check(gap.TryParse("99999", out var v1, out _) && (double)v1! == 1440 && !gap.TryParse("十分钟", out _, out var why) && why!.Contains("15～1440"), "数字：超出夹住，不是数字说明范围");
        var from = a.Find("from")!;
        Check(from.TryParse("7:30", out _, out _) && !from.TryParse("七点", out _, out _) && !from.TryParse("", out _, out _), "时刻：要写成 23:00 这样");
        Check(a.Find("at")!.TryParse("", out _, out _) && !a.Find("at")!.TryParse("25:99", out _, out _), "时刻或留空");
        Check(a.Find("words")!.TryParse(" 乖\n\n 聪明 ", out var words, out _) && ((List<string>)words!).SequenceEqual(new[] { "乖", "聪明" }), "列表：一行一个，空行去掉");
        Check(gap.Display(1440.0) == "1440" && a.Find("enabled")!.Display(true) == "开" && gap.Same(180.0, 180) && !gap.Same(180.0, 181.0), "显示和比较");

        // 存储：一项一项改，null 删键回默认；键名大小写不同的旧键会被换掉
        string dir = KTemp("settingspage");
        string path = Path.Combine(dir, "settings.json");
        var clock = new ManualClock(new DateTime(2026, 12, 15, 9, 0, 0));
        var store = new SettingsStore(path, clock, new MemoryLog());
        File.WriteAllText(path, "{ \"pgdemo\": { \"Gap\": 60, \"keep\": 1, \"From\": \"22:00\" } }", Encoding.UTF8);
        clock.Advance(TimeSpan.FromSeconds(3));
        var src = store.Section(typeof(KPageA));
        Check(ReferenceEquals(src, store.Section<KPageA>()) && ((KPageA)src.Current).Gap == 60, "按 Type 拿到的就是那一节");
        Check(ReferenceEquals(store.Find("PGDEMO"), src) && store.Find("没有这节") == null, "按节名找已经打开的那一节（不挑大小写）");
        int touched = 0;
        src.Changed += () => touched++;
        var history = new SettingsHistory();
        history.Set(src, gap, 90.0);
        var raw = store.ReadSection("pgdemo");
        Check(((KPageA)src.Current).Gap == 90 && raw["gap"]?.GetValue<double>() == 90 && raw["Gap"] == null && raw["keep"] != null && touched == 1, "改一项：大小写不同的旧键换掉，别的键不动，通知");
        Check(history.Last == "间隔 → 90", "记下改了什么");
        history.Set(src, from, "6:30");
        Check(history.Undo() == "几点睡 → 6:30" && ((KPageA)src.Current).From == "22:00", "撤销：回到原来写的");
        Check(history.Undo() == "间隔 → 90" && store.ReadSection("pgdemo")["gap"]?.GetValue<double>() == 60, "再撤销一步");
        Check(history.Undo() == null, "没有可撤销的了");

        history.Set(src, a.Find("secret")!, 9);
        Check(store.ReadSection("pgdemo")["secret"]?.GetValue<int>() == 9, "原来没写的键写进去");
        history.Undo();
        Check(store.ReadSection("pgdemo")["secret"] == null && ((KPageA)src.Current).Secret == 7, "撤销：原来没写的键删掉，回到代码默认值");

        // 档位一次改几项、跨两节的一次改动，撤销都是一步
        var bSrc = store.Section(typeof(KPageB));
        history.Apply("恢复默认：作息",
            (src, new Dictionary<string, JsonNode> { ["gap"] = null, ["from"] = null }),
            (bSrc, new Dictionary<string, JsonNode> { ["quiet"] = JsonValue.Create(false) }));
        Check(((KPageA)src.Current).Gap == 180 && ((KPageA)src.Current).From == "23:00" && !((KPageB)bSrc.Current).Quiet && store.ReadSection("pgdemo")["from"] == null, "跨两节一起改（删键 = 回默认）");
        history.Undo();
        Check(((KPageA)src.Current).Gap == 60 && ((KPageA)src.Current).From == "22:00" && ((KPageB)bSrc.Current).Quiet && !store.ReadSection("pgdemo2").ContainsKey("quiet"), "一步撤销两节");

        // 一次改了两项，后来又亲手改过其中一项：撤销只退没动过的那项
        history.Apply("换一套", (src, new Dictionary<string, JsonNode> { ["gap"] = JsonValue.Create(30.0), ["from"] = JsonValue.Create("20:00") }));
        src.Write(new Dictionary<string, JsonNode> { ["gap"] = JsonValue.Create(45.0) });
        Check(history.Undo() == "换一套（后来改过的 1 项没有变动）" && ((KPageA)src.Current).Gap == 45 && ((KPageA)src.Current).From == "22:00", "撤销：后来自己又改过的那项不盖回去，说得出留了几项");

        // 在别处改过、又改回一样的：值看着没变，也不能盖回去
        history.Apply("省钱", (src, new Dictionary<string, JsonNode> { ["gap"] = JsonValue.Create(20.0) }));
        store.Section<KPageA>().Update(x => x.Gap = 70);
        store.Section<KPageA>().Update(x => x.Gap = 20);
        Check(history.Undo() == "省钱（后来改过的 1 项没有变动）" && ((KPageA)src.Current).Gap == 20, "撤销：别处改过又改回一样的，算他亲手定的，不动");
        history.Apply("省钱", (src, new Dictionary<string, JsonNode> { ["gap"] = 25 }));
        store.ReplaceAll(store.Snapshot());
        Check(history.Undo() == "省钱（后来改过的 1 项没有变动）" && ((KPageA)src.Current).Gap == 25, "撤销：别处导入了整份设置，里面写着一样的，也算他定的");
        history.Apply("省钱", (src, new Dictionary<string, JsonNode> { ["gap"] = 35 }));
        foreach (int by in new[] { 50, 35 })
        {
            var hand = store.Snapshot();
            hand["pgdemo"]["gap"] = by;
            File.WriteAllText(store.Path, hand.ToJsonString());
            File.SetLastWriteTimeUtc(store.Path, DateTime.UtcNow.AddSeconds(by));
            store.Refresh(now: true);
        }
        Check(history.Undo() == "省钱（后来改过的 1 项没有变动）" && ((KPageA)src.Current).Gap == 35, "撤销：文件在外面改过又改回来，也认得出");
        store.Section<KPageA>().Update(x => x.Gap = 20);
        // 连着改三次同一项，撤销自己写的那几下不算「别处改过」；中间被别处插过一下，再往前的就不退了
        foreach (double g in new[] { 21.0, 22, 21 }) history.Set(src, gap, g);
        history.Undo();
        history.Undo();
        Check(history.Undo() == "间隔 → 21" && ((KPageA)src.Current).Gap == 20 && history.Count == 0, "撤销：同一项连着改了几次，一步一步退得回去");
        history.Set(src, gap, 21.0);
        store.Section<KPageA>().Update(x => x.Gap = 80);
        store.Section<KPageA>().Update(x => x.Gap = 21);
        history.Set(src, gap, 22.0);
        history.Undo();
        Check(((KPageA)src.Current).Gap == 21 && history.Undo() == "间隔 → 21（后来改过的 1 项没有变动）" && ((KPageA)src.Current).Gap == 21, "撤销：退到他在别处定的那次为止");

        store.Section<KPageA>().ResetToDefaults();
        var after = store.ReadSection("pgdemo");
        Check(after["keep"] != null && after["gap"] == null && after["from"] == null && ((KPageA)src.Current).Gap == 180, "整节恢复默认：删掉认识的键（以后代码默认值改了也跟着走），不认识的留着");
        try { Directory.Delete(dir, true); } catch { }

        var moot = SettingsLayout.Build(new[] { SettingsCatalog.Describe(typeof(KPageMoot)) }).Card("陪伴", "找你")!;
        var way = moot.Lead.Single().setting;
        Check(way.Label == "方式" && moot.Main.First().setting == way && way.HintFor("Both") == "她来找你" && way.HintFor("Asked") == "你找她" && way.HintFor("别的") == way.Hint, "Order 是负数的摆在最上面；选项各有说明的，说现在选着的那个");
        Check(moot.WhyMoot(_ => new KPageMoot()) == null && moot.WhyMoot(_ => new KPageMoot { Way = "Asked" }) == "这会儿用不上" && moot.Settings[0].section.WhyMoot("作息", new KPageMoot { Way = "Asked" }) == null, "这张卡用不用得上，看另一项选的是什么；别的卡不受影响");

        // 守门：项目里真的那些节排出来的设置页
        var real = typeof(Program).Assembly.GetTypes()
            .Where(ty => ty.GetCustomAttributes(typeof(SettingsSectionAttribute), false).Length > 0 && !ty.Name.StartsWith("K"))
            .Select(SettingsCatalog.Describe).ToList();
        var bad = real.SelectMany(s => s.Cards.Select(c => (s.Key, c.page))).Where(x => !SettingsPages.IsKnown(x.page)).ToList();
        Check(bad.Count == 0, "各节的页名都在设置页的页名单里" + (bad.Count == 0 ? "" : "：" + string.Join("、", bad.Select(x => x.Key + "=" + x.page))));
        AboutPage(real);
        SettingsLayout real2 = null;
        try { real2 = SettingsLayout.Build(real); } catch (Exception ex) { Check(false, "真的设置页排不出来：" + ex.Message); }
        if (real2 != null)
        {
            int main = real2.Cards.Where(c => SettingsPages.ParentOf(c.Page) == null).Sum(c => c.Main.Count() + (c.Switch != null ? 1 : 0) + c.Presets.Count);
            int all = real2.Cards.Sum(c => c.Settings.Count);
            // 12-31 从 60 放到 62：多了「桌面表情」一张卡（一个开关、一排「出现频率」）
            Check(main <= 62, $"默认看得见的项 {main} 个（共 {all} 项，其余收在细调和实验室）"
                + (main <= 62 ? "" : "：" + string.Join("；", real2.Cards.Select(c => $"{c.Page}·{c.Title} " + string.Join("/", c.Main.Select(m => m.setting.Label))))));
            var sub = real2.Page(SettingsPages.Acts)!.Cards;
            Check(SettingsPages.ParentOf(SettingsPages.Acts) == SettingsPages.Overview && sub.Sum(c => c.Main.Count()) <= 16 && sub.All(c => !c.Tune.Any()) && sub.Count(c => c.Switch != null) == 6, "「动作」是概览下面的一页：项都摆在明面上，每类时候一个总开关");
            Check(sub.Select(c => c.Title).SequenceEqual(new[] { "她的动作", "碰她时", "闲着时", "听你说话时", "有事时", "说话时", "姿势" }) && sub.All(c => c.Fold == (c.Title != "她的动作")) && real2.Cards.Where(c => c.Fold).All(c => c.Page == SettingsPages.Acts && c.Summary?.Length is > 0 and <= 26),
                "…除了最上面那张，别的平时都折成一行，那句说明一行放得下");
            var talk = real2.Card(SettingsPages.Companion, "主动搭话")!;
            Check(talk.Lead.Single().setting.Label == "对话模式" && talk.WhyMoot(_ => new ProactiveConfig()) == null && talk.WhyMoot(_ => new ProactiveConfig { Talk = TalkStyle.Asked })?.Contains("被动应答") == true
                && talk.Presets.Any(p => p.preset.Label == "黏人程度") && real2.Card(SettingsPages.Companion, "作息")!.Main.Any(m => m.setting.Label == "每天定点说一句"),
                "对话模式摆在最上面；选了被动应答，黏人程度用不上；定点那句不归它管");
            Check(real2.Card(SettingsPages.Companion, "作息")?.Settings.Select(x => x.section.Key).Distinct().Count() == 2, "「作息」由陪伴和夜间睡眠两节合成");
            Check(real2.Card(SettingsPages.Connection, "绘画接口") != null && real2.Card(SettingsPages.Abilities, "工作台") != null && real2.Card(SettingsPages.Us, "心愿簿")?.Settings.Count >= 4,
                "跨页的卡：绘画接口在连接与花费、工作台在能力与安全、心愿单进心愿簿");
            // 界面上的字：叫他「你」，不写只有代码里才有的词
            var said = real.SelectMany(s => s.Settings.Select(x => $"{x.Label}：{x.Hint} {x.Unit}")).Concat(real2.Cards.Select(c => $"{c.Title}：{c.Summary}"))
                .Concat(real.SelectMany(s => s.Presets.Select(p => $"{p.Label}：{p.Hint}"))).ToList();
            string[] codeWords = { "旁路", "实况", "see_image", "recall", "maxTokens", "confirm.json", "HH:mm", "本地挑", "程序集" };
            var odd = said.Where(x => codeWords.Any(x.Contains) || System.Text.RegularExpressions.Regex.IsMatch(x, "(?<![其吉])他(?!人)")).ToList();
            Check(odd.Count == 0, "设置页的字：叫你「你」，不写行话" + (odd.Count == 0 ? "" : "：" + string.Join("；", odd)));
            // 小字：看名字就懂的不写；要写就一句话，例外和「关掉会怎样」留给「关于 LolisChat」和使用说明
            var wordy = real.SelectMany(s => s.Settings.Select(x => (x.Label, Text: x.Hint ?? ""))).Concat(real.SelectMany(s => s.Presets.Select(p => (p.Label, Text: p.Hint ?? ""))))
                .Where(x => !x.Text.StartsWith("一行一个") && (x.Text.Length > 34 || x.Text.Contains('；'))).ToList();
            Check(wordy.Count == 0, "设置页的小字一句话说完（34 字以内、不用分号）" + string.Join("、", wordy.Select(x => $"{x.Label}（{x.Text.Length}）")));
            // 12-31 名字改成书面语：旧名字留在搜索词里，按以前的叫法也搜得到
            var renamed = new (string old, string now)[]
            {
                ("平常的命令直接跑", "普通命令直接执行"), ("要问的命令片段", "需要确认的命令片段"), ("没找到就上网查一下", "没找到时上网搜索"), ("画存在哪", "画作保存位置"),
                ("她管你", "她提醒你照顾自己"), ("两次嘀咕至少隔", "两次自言自语的最短间隔"), ("全屏时只记不弹", "全屏时只记录，不弹出"), ("照日程来", "按日程行动"),
            };
            var lost = renamed.Where(r => !real2.Search(r.old).Any(h => h.Settings.Any(x => x.Label == r.now))).ToList();
            Check(lost.Count == 0, "改过名字的设置，搜旧名字也找得到" + string.Join("、", lost.Select(r => $"{r.old} → {r.now}")));
            var share = real.SelectMany(s => s.Settings).Where(x => x.Min >= 0 && x.Max <= 1 && x.Unit == null).ToList();
            Check(share.Count == 0 && real.SelectMany(s => s.Settings).Any(x => x.Unit == "（0.4 就是 40%）"), "0～1 的比例旁边都举了例子" + string.Join("、", share.Select(x => x.Label)));
            Check(real2.Cards.Where(c => c.Switch != null).All(c => c.Switch.Value.setting.Kind == SettingKind.Bool), "总开关都是开关");
        }
    }
}
