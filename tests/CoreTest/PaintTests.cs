using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LolisChat.Features.Life;

/// <summary>画画第二版：题材轮换、临摹节奏、临摹接口、仓库里拿图、风格模板、状态存盘。</summary>
internal static partial class Program
{
    private static void PaintStep2()
    {
        Console.WriteLine("[画画] 题材轮换、临摹、仓库、风格提示词");
        var rng = new Random(5);
        Check(PaintTopics.Parse("和他聊过的事*0.4") == ("和他聊过的事", 0.4) && PaintTopics.Parse("小动物") == ("小动物", 1), "题材权重后缀");
        var usual = PaintTopics.Directions(PaintTopics.Defaults);
        var today0 = new DateTime(2026, 12, 22, 15, 0, 0);
        List<string> Draw(IReadOnlyList<PaintTopic> directions, IReadOnlyList<PaintTopic> today, PaintState s, Func<string, bool> loved = null, int n = 4000) =>
            Enumerable.Range(0, n).Select(_ => PaintTopics.Pick(directions, today, s, today0, loved ?? (_ => false), rng)?.Text).ToList();
        var none = Array.Empty<PaintTopic>();
        var picks = Draw(usual, none, new PaintState());
        int food = picks.Count(x => x == "好吃的东西"), animal = picks.Count(x => x == "小动物");
        Check(picks.Distinct().Count() == PaintTopics.Defaults.Length && food < animal / 2, "没有今天的事：默认题材都会抽到，吃的比别的少得多");
        Check(Draw(usual, none, new PaintState { RecentThemes = { "小动物", "想象中的地方", "这个季节的风景" } }).Count(x => x == "小动物") < animal / 3, "老版本留下的「最近抽过」没有日期：照旧少抽");
        Check(Draw(none, none, new PaintState(), n: 1)[0] == null && Draw(PaintTopics.Directions(new[] { "x*0" }), none, new PaintState(), n: 1)[0] == null, "没有题材（或权重都是 0）：不抽");
        Check(usual.Single(t => t.Kind == PaintTopicKind.Chat).Text == "和他聊过的事", "固定方向里只有聊过的事要看聊天");

        // 今天的事
        var today = PaintTopics.FromToday(new PaintToday { Works = new[] { "跳绳", "学习" }, Quests = new[] { "摸摸头" }, Song = "闲聊波尔卡", Weather = "小雨", Festival = "冬至", Mood = "挺高兴", Book = "聊斋" });
        Check(today.Count == 8 && today.All(t => t.Kind is not (PaintTopicKind.Chat or PaintTopicKind.Direction)), "歌名、书名里带「聊」字：不算聊过的事，不看聊天");
        Check(PaintTopics.FromToday(new PaintToday()).Count == 0, "今天什么都没有：没有题材");
        Check(new[] { "和他聊过的事", "最近聊到的东西", "聊天里提过的地方", "我们闲聊的事" }.All(PaintTopics.NeedsChat) && !new[] { "无聊的小猫", "百无聊赖的下午", "无聊过头的周末", "小动物", "" }.Any(PaintTopics.NeedsChat), "题材里写着「无聊」的不算聊过的事，不把聊天交出去");
        var mixed = Draw(usual, today, new PaintState());
        int fromToday = mixed.Count(x => today.Any(t => t.Text == x));
        Check(fromToday is > 2650 and < 2950, "有今天的事：七成从里面抽");
        Check(mixed.Count(x => x == "冬至的气氛") > fromToday * 0.4 && mixed.Count(x => x.Contains("跳绳") || x.Contains("学习")) is var acts && acts < mixed.Count(x => x.Contains("小雨")) * 1.3, "节日那天多半画节日；活干了好几件也只算一份");

        // 一周内不重复
        var st = new PaintState();
        PaintTopics.Remember(st, today.Single(t => t.Kind == PaintTopicKind.Festival), today0.AddHours(-3));
        Check(!Draw(usual, today, st).Contains("冬至的气氛"), "节日画过一张：同一天第二张不再画它");
        foreach (var t in today) PaintTopics.Remember(st, t, today0.AddDays(-1));
        Check(Draw(usual, today, st).All(x => usual.Any(t => t.Text == x)), "今天的事都画过了：全从固定方向抽");
        for (int i = 0; i < usual.Count; i++) PaintTopics.Remember(st, usual[i], today0.AddDays(-2).AddMinutes(i));
        Check(Draw(usual, today, st, n: 50).All(x => x == usual[0].Text), "两边一周内都画过：挑最久没画的");
        PaintTopics.Remember(st, usual[3], today0.AddDays(-7));
        Check(Draw(usual, today, st, n: 50).All(x => x == usual[3].Text) && st.Topics.Count(t => t.Text == usual[3].Text) == 1 && st.RecentThemes.Count == 6, "满七天又能画；同一个题材只记最近那天");
        Check(Draw(PaintTopics.Directions(new[] { "小动物" }), none, new PaintState { Topics = { new PaintedTopic { Text = "小动物", At = today0 } } }, n: 3).All(x => x == "小动物"), "只写了一个方向：每次都是它");

        // ♥：点过的那类多抽，取消马上不算，最多 2.5 倍，写了 0 的还是 0
        var loved = new PaintState();
        for (int i = 0; i < 9; i++) PaintTopics.Finished(loved, $"C:\\画\\{i}.png", "小动物");
        PaintTopics.Finished(loved, "C:\\画\\0.PNG", "小动物");
        PaintTopics.Finished(loved, "C:\\画\\x.png", null);
        Check(loved.Works.Count == 9, "同一张只记一次；不知道归哪类的不记");
        var two = PaintTopics.Directions(new[] { "小动物", "想象中的地方", "好吃的东西*0" });
        int more = Draw(two, none, loved, f => f.EndsWith("1.png")).Count(x => x == "小动物"), most = Draw(two, none, loved, _ => true).Count(x => x == "小动物"), off = Draw(two, none, loved).Count(x => x == "小动物");
        Check(more is > 2280 and < 2520 && most is > 2740 and < 2980 && off is > 1870 and < 2130, "一个 ♥ 1.5 倍，再多也封顶 2.5 倍，取消就不算");
        Check(PaintTopics.Boost(0) == 1 && PaintTopics.Boost(2) == 2 && PaintTopics.Boost(30) == 2.5, "♥ 的倍数");
        for (int i = 0; i < 250; i++) PaintTopics.Finished(loved, i + ".png", "x");
        Check(loved.Works.Count == PaintTopics.KeepWorks, "成品只记最近 200 张");
        var merged = PaintState.Merge(new PaintState { Topics = { new PaintedTopic { Text = "甲", At = today0 } }, Works = { new PaintedWork { File = "a.png", Group = "新" } } },
            new PaintState { Topics = { new PaintedTopic { Text = "甲", At = today0.AddDays(-3) }, new PaintedTopic { Text = "乙", At = today0.AddDays(-1) } }, Works = { new PaintedWork { File = "A.png", Group = "旧" }, new PaintedWork { File = "b.png", Group = "旧" } } });
        Check(merged.Topics.Select(t => t.Text).SequenceEqual(new[] { "甲", "乙" }) && merged.Topics[0].At == today0 && merged.Works.Count == 2 && merged.Works[0].Group == "新", "两份状态合并：题材留晚的那天，同一张画留新的");

        string sys = PaintLogic.IdeaSystem("小动物"), user = PaintLogic.IdeaUser(new DateTime(2026, 12, 13, 15, 0, 0), null, new[] { "雪地里的狐狸" });
        Check(sys.Contains("小动物") && user.Contains("雪地里的狐狸") && user.Contains("不一样") && !user.Contains("最近几句"), "想画什么：带题材、带最近画过的、不带聊天");

        var c = new PaintConfig();
        var now = new DateTime(2026, 12, 13, 15, 0, 0);
        Check(!PaintLogic.ShouldCopy(c, 0, 3, DateTime.MinValue, now) && PaintLogic.ShouldCopy(c, 4, 3, DateTime.MinValue, now), "每 5 张临摹一次（第 5 张）");
        Check(!PaintLogic.ShouldCopy(c, 4, 0, DateTime.MinValue, now) && !PaintLogic.ShouldCopy(c, 4, 3, now.AddDays(-2), now) && PaintLogic.ShouldCopy(c, 4, 3, now.AddDays(-8), now), "没参考图不临摹；临摹失败一周内不再试");
        Check(!PaintLogic.ShouldCopy(new PaintConfig { CopyEvery = 0 }, 4, 3, DateTime.MinValue, now), "copyEvery = 0：不临摹");
        Check(PaintLogic.EditsEndpoint("https://x.com/v1/images/generations") == "https://x.com/v1/images/edits", "临摹接口：generations → edits");
        Check(PaintLogic.CopyIdea("窗边的猫").Contains("reference") && PaintLogic.CopyIdea("窗边的猫").Contains("窗边的猫"), "临摹那句带上画面");

        string dir = Path.Combine(Path.GetTempPath(), "lolis_stock_test");
        try { Directory.Delete(dir, true); } catch { }
        Directory.CreateDirectory(dir);
        foreach (var n in new[] { "a.png", "b.JPG", "c.webp", "说明.txt", "d.gif" }) File.WriteAllText(Path.Combine(dir, n), "x");
        var files = PaintLogic.ImageFiles(dir);
        Check(files.Count == 3 && files.All(f => !f.EndsWith(".txt") && !f.EndsWith(".gif")), "图只认 png / jpg / webp / bmp");
        Check(PaintLogic.ImageFiles(Path.Combine(dir, "没有")).Count == 0, "文件夹不在：空");
        StockTests(Path.Combine(dir, "仓库"));
        var lst = new List<string> { "x", "y" };
        PaintLogic.PushRecent(lst, "y", 2); PaintLogic.PushRecent(lst, "z", 2);
        Check(lst.SequenceEqual(new[] { "z", "y" }), "最近列表：挪到前面、只留几个");

        string tpl = PaintLogic.FinishStyleTemplate("```\nA painting by Lolis.\nSoft watercolor, pale palette.\nNo text, no watermark, no signature.\n```", now, 4);
        Check(tpl.StartsWith("# ") && tpl.Contains("{idea}") && !tpl.Contains("```") && tpl.Contains("4 张"), "风格模板：去掉代码块、补上 {idea}、顶上加说明");
        Check(PaintLogic.FinishStyleTemplate("  ", now, 1) == null && PaintLogic.StyleWriterUser(new[] { "soft", "warm" }).Contains("{idea}"), "空回答不算；合成要求里写明占位符");
        Check(PaintLogic.BuildPrompt(tpl, "窗边的猫", now).Contains("窗边的猫") && !PaintLogic.BuildPrompt(tpl, "窗边的猫", now).Contains("# "), "写好的模板能直接用");

        string sp = Path.Combine(dir, "paint_state.json");
        var sf = PaintState.Open(sp);
        sf.Value.Count = 7; sf.Value.EditsFailedAt = now;
        PaintLogic.PushRecent(sf.Value.RecentThemes, "小动物", 6);
        sf.Save();
        var back = PaintState.Open(sp).Value;
        Check(back.Count == 7 && back.EditsFailedAt == now && back.RecentThemes.SequenceEqual(new[] { "小动物" }) && back.StockUsed != null, "画画状态存盘读回");
        Check(new PaintConfig().Source == PaintSource.None && new[] { "auto", "gallery", "", null }.All(x => new PaintConfig { Source = x! }.Source == PaintSource.None) && new PaintConfig { Source = "api" }.Source == PaintSource.Model && new PaintConfig().Themes.Count == PaintTopics.Defaults.Length, "默认不产出，以前的几种来路也当不产出；题材用默认表");

        // 分三步画
        Check(!new PaintConfig().Stages && new PaintConfig().StageQuality == "low", "默认一次画完；打开分三步时过程图用 low");
        PaintConfig Draws(bool stages = false) => new PaintConfig { Source = PaintSource.Model, Stages = stages };
        Check(!AutoPaint.Allowed(Draws(), process: true) && AutoPaint.Allowed(Draws(), process: false) && AutoPaint.Allowed(Draws(true), process: true), "没开分三步：不出过程图，成品照出");
        var (s1, s2) = PaintLogic.StageTimes(90);
        Check(s1 == 30 && s2 == 60, "草稿在三分之一、涂色在三分之二");
        var (q1, q2) = PaintLogic.StageTimes(0);
        Check(q1 >= 0.2 && q2 > q1, "活很短也有先后");
        string sk = PaintLogic.StagePrompt("Subject: {idea}", "窗边的猫", now, "sketch", false);
        Check(sk.StartsWith("[Stage 1 of 3") && sk.Contains("no color") && sk.Contains("窗边的猫") && !sk.Contains("reference"), "草稿：要求在最前面、只要线稿");
        Check(PaintLogic.StagePrompt("Subject: {idea}", "猫", now, "sketch", true).Contains("reference image"), "临摹时草稿照着参考图");
        Check(PaintLogic.StagePrompt("Subject: {idea}", "猫", now, "color", true).Contains("attached sketch") && PaintLogic.StagePrompt("Subject: {idea}", "猫", now, "final", true).Contains("work-in-progress"), "涂色在草稿上、成型在涂色稿上");
        Check(PaintLogic.StagePrompt("Subject: {idea}", "猫", now, null, false) == "Subject: 猫", "不分步：照旧");
        Check(PaintLogic.StageWord("sketch") == "草稿" && PaintLogic.StageWord("color") == "涂色" && PaintLogic.StageWord("final") == "成型" && PaintLogic.StageSay("sketch", rng).Length > 0, "三步的叫法");
        try { Directory.Delete(dir, true); } catch { }
    }

    /// <summary>仓库：先模组自带的再自己的，按文件名先后一张一张拿，用过的不再拿，用尽了说得出来；画叫什么。</summary>
    private static void StockTests(string dir)
    {
        string mod = Path.Combine(dir, "模组"), pack = Path.Combine(dir, "别人的包"), mine = Path.Combine(dir, "自己的");
        void Put(string at, string name, string text = "图") { Directory.CreateDirectory(at); File.WriteAllText(Path.Combine(at, name), text); }
        Put(mod, "02_窗边的猫.png"); Put(mod, "01.png"); Put(mod, "说明.txt"); Put(pack, "IMG_4711.jpg"); Put(mine, "a.webp");
        File.WriteAllText(Path.Combine(mine, "a.txt"), "\n下雪天\n第二行");
        List<StockPicture> All(string which) => PaintStock.All(which, new[] { ("lolis", mod), ("demo", pack) }, mine);
        string Names(IEnumerable<StockPicture> l) => string.Join(" ", l.Select(p => Path.GetFileName(p.File)));
        Check(Names(All(PaintStock.Both)) == "01.png 02_窗边的猫.png IMG_4711.jpg a.webp" && Names(All(PaintStock.Mod)) == "01.png 02_窗边的猫.png IMG_4711.jpg" && Names(All(PaintStock.Mine)) == "a.webp", "用哪个仓库：两边都用、模组自带的、自己的；按文件名排，说明不算", Names(All(PaintStock.Both)));
        var used = new List<string>();
        var got = new List<StockPicture>();
        while (PaintStock.Next(All(PaintStock.Both), used) is { } p) { got.Add(p); used.Add(p.Key); }
        Check(got.Count == 4 && got.Distinct().Count() == 4 && PaintStock.Status(All(PaintStock.Both), used) == "仓库用尽，4 张都用过了", "一张一张拿完，不重样；用尽了", PaintStock.Status(All(PaintStock.Both), used));
        Check(string.Join("|", got.Select(p => p.Title() ?? "没名字")) == "没名字|窗边的猫|没名字|下雪天", "画叫什么：旁边的 .txt，或者写在文件名里；相机编号那种不拿来当名字", string.Join("|", got.Select(p => p.Title())));
        Put(mod, "01.png", "换了一张图");
        Check(PaintStock.Next(All(PaintStock.Both), used) is { } fresh && Path.GetFileName(fresh.File) == "01.png" && PaintStock.Status(All(PaintStock.Both), used) == "仓库里 4 张，还剩 1 张没用过", "同名换了一张新图：算没用过");
        Check(PaintStock.All(PaintStock.Mine, Array.Empty<(string, string)>(), Path.Combine(dir, "没有")) is { Count: 0 } none && PaintStock.Next(none, used) == null && PaintStock.Status(none, used) == "仓库是空的", "文件夹不在：空的");
    }
}
