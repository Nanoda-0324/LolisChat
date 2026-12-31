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
using LolisChat.Features.Life;
using LolisChat.Features.Bond;
using LolisChat.Features.Dialogue;
using LolisChat.Features.Memory;
using LolisChat.Features.Senses;

/// <summary>她自己的生活：心愿单、书架、场景、闪回、画画，和几轮审稿修补。</summary>
internal static partial class Program
{
    private static void Review1()
    {
        Console.WriteLine("[审稿修补] 书架节流、心愿偷看与礼物措辞、挂工具、闪回长句、more_tools 坏参数");
        string bd2 = Path.Combine(Path.GetTempPath(), "lolis_shelf2_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(bd2);
        File.WriteAllText(Path.Combine(bd2, "a.txt"), new string('甲', 45));
        var sh2 = new Bookshelf(Path.Combine(bd2, "s.json"));
        var r0 = new DateTime(2026, 12, 3, 22, 0, 0);
        sh2.Turn(bd2, r0);
        Check(sh2.Peek(r0) != null && sh2.Peek(r0) != null && sh2.Fragment(r0) != null && sh2.Fragment(r0) != null && sh2.Fragment(r0) == null && sh2.Peek(r0) != null,
            "对他说话的轮最多带 2 次；嘀咕偷看不计次");
        Directory.Delete(bd2, true);

        string wp2 = Path.Combine(Path.GetTempPath(), "lolis_wish2_" + Guid.NewGuid().ToString("N") + ".json");
        var wl2 = new Wishlist(wp2);
        wl2.Refresh(new[] { new Wishlist.Item { Name = "显卡", Price = 800, Type = "Gift" } }, r0, new Random(1));
        Check(wl2.Peek(r0, 0) == "心里一直想要「显卡」（800 金币）" && wl2.Fragment(r0, 0)?.Contains("想要「显卡」") == true && wl2.Fragment(r0.AddMinutes(1), 0) == null, "礼物说想要；偷看不占两小时额度");
        wl2.Ate("显卡", r0.AddHours(1));
        Check(wl2.Fragment(r0.AddHours(1.2), 0)?.StartsWith("刚收到了心心念念的「显卡」") == true, "礼物到手说「收到了」");
        File.Delete(wp2);

        var pg = new ToolGate();
        pg.Pin("note_takeaway", 3);
        Check(pg.Begin("嗯").Contains("note_takeaway") && pg.Begin("嗯").Contains("note_takeaway") && pg.Begin("嗯").Contains("note_takeaway") && !pg.Begin("嗯").Contains("note_takeaway"), "Pin 挂上接下来 3 轮");

        var lm = new List<MemoryEntry> { new MemoryEntry { Id = 9, Tier = MemoryTier.Common, Content = "主人线性代数期中考砸了，一月中旬再考，还压着数据结构", Summary = "线代期中", Topic = "他的学业" } };
        Check(Flashback.Pick(lm, "今天下午去图书馆坐了一整天，晚饭随便吃了点，回来路上一直在想线性代数期中考砸了这事，一月中旬再考，还压着数据结构，心里有点乱", new DateTime(2026, 12, 3)) ?.Id == 9, "长句里重合够多也能闪回");

        var api3 = new FakeApi();
        api3.Script.Enqueue(FakeApi.Call("x1", "more_tools", "{names: 坏"));
        api3.Script.Enqueue(FakeApi.Text("好"));
        var reg3 = new ToolRegistry().Add(new HookTool("recall", _ => Task.FromResult("r")));
        var c3 = new LolisConfig { ApiKey = "k", LeanTools = true };
        string r3 = new AgentLoop(new DeepSeekClient(() => c3, api3), reg3, new HistoryStore(null), new PromptAssembler(() => "sys"), null, () => c3) { ToolGate = new ToolGate() }
            .RunTurnAsync("在吗", null, CancellationToken.None).GetAwaiter().GetResult();
        Check(r3 == "好" && api3.Requests.Count == 2, "more_tools 参数坏了不炸整轮");
    }

    private static void Review2()
    {
        Console.WriteLine("[审稿修补二] 小惦记顺延期内照收、心愿措辞、请求组成");
        string lp2 = Path.Combine(Path.GetTempPath(), "lolis_loops2_" + Guid.NewGuid().ToString("N") + ".json");
        var ol2 = new OpenLoops(lp2);
        var late = new List<OpenLoops.Item> { new OpenLoops.Item { What = "体检", From = new DateTime(2026, 12, 3), Ask = new DateTime(2026, 12, 4) } };
        Check(ol2.Add(late, new DateTime(2026, 12, 5, 9, 0, 0)) == 1 && ol2.Fragment(new DateTime(2026, 12, 5, 10, 0, 0)).Contains("体检"), "日记补写晚了：顺延期内照收照问");
        Check(ol2.Add(new List<OpenLoops.Item> { new OpenLoops.Item { What = "太晚", From = new DateTime(2026, 12, 1), Ask = new DateTime(2026, 12, 2) } }, new DateTime(2026, 12, 5)) == 0, "过了顺延期不收");
        File.Delete(lp2);

        string wp3 = Path.Combine(Path.GetTempPath(), "lolis_wish3_" + Guid.NewGuid().ToString("N") + ".json");
        var wl3 = new Wishlist(wp3);
        var q0 = new DateTime(2026, 12, 3, 22, 0, 0);
        wl3.Refresh(new[] { new Wishlist.Item { Name = "显卡", Price = 800, Type = "Gift" } }, q0, new Random(1));
        Check(wl3.Fragment(q0, 9999)?.Contains("钱是够的，就是还没买") == true, "礼物钱够了说「还没买」");
        wl3.Ate("显卡", q0.AddHours(1));
        Check(wl3.Peek(q0.AddHours(1.5), 0) == "刚收到了心心念念的「显卡」，还美着呢", "刚收到时嘀咕也知道");
        File.Delete(wp3);

        var cm = new List<Msg> { Msg.System("sssss"), Msg.User("旧的"), Msg.Assistant("嗯"), Msg.User("这一轮") };
        var cd = new System.Text.Json.Nodes.JsonArray { new System.Text.Json.Nodes.JsonObject { ["name"] = "记忆" } };
        Check(AgentLoop.Composition(cm, cd) == "system 5 字｜历史 2 条 3 字｜本轮 3 字｜工具 1 个 15 字", "请求组成按原字符数：" + AgentLoop.Composition(cm, cd));
    }

    private static void Batch4()
    {
        Console.WriteLine("[第四批] 心愿单、小书架、场景感知");
        var foods = new List<Wishlist.Item>
        {
            new Wishlist.Item { Name = "白开水", Price = 1, Type = "Drink" }, new Wishlist.Item { Name = "面包", Price = 5, Type = "Snack" },
            new Wishlist.Item { Name = "抹茶巴菲", Price = 80, Type = "Snack" }, new Wishlist.Item { Name = "牛排", Price = 120, Type = "Meal" },
            new Wishlist.Item { Name = "感冒药", Price = 200, Type = "Drug" },
        };
        var picked = Wishlist.Pick(foods, new Random(1));
        Check(picked != null && (picked.Name == "抹茶巴菲" || picked.Name == "牛排"), "只挑中位价以上的正餐/零食/饮料/礼物（药不算）");
        var withZongzi = new List<Wishlist.Item>(foods) { new Wishlist.Item { Name = "甜粽子", Price = 135, Type = "Meal", Limited = true } };
        bool never = true;
        for (int i = 0; i < 50; i++) if (Wishlist.Pick(withZongzi, new Random(i))?.Name == "甜粽子") never = false;
        Check(never, "节日限定（端午粽子）不挑");
        string wp = Path.Combine(Path.GetTempPath(), "lolis_wish_" + Guid.NewGuid().ToString("N") + ".json");
        var wl = new Wishlist(wp);
        var w0 = new DateTime(2026, 12, 3, 10, 0, 0);
        Check(wl.Refresh(foods, w0, new Random(1)) && !wl.Refresh(foods, w0.AddDays(1), new Random(2)), "没心愿就挑；3 天内不换");
        string wish = wl.Now.Name;
        Check(wl.Fragment(w0, 50)?.Contains(wish) == true && wl.Fragment(w0.AddHours(7), 50) == null && wl.Fragment(w0.AddHours(8.1), 9999)?.Contains("钱是够的") == true, "八小时最多提一次，带钱够不够");
        Check(!wl.Ate("面包", w0) && wl.Ate(wish, w0.AddHours(9)), "吃到心愿那件才算");
        Check(wl.Fragment(w0.AddHours(9.5), 0)?.Contains("刚吃到了心心念念的") == true && wl.Now.Name == null, "吃到后挂惊喜、清掉心愿");
        Check(new Wishlist(wp).Now.LastFulfilled == wish, "存盘读得回");
        Check(!wl.Refresh(foods, w0.AddHours(9).AddDays(1.9), new Random(3)) && wl.Refresh(foods, w0.AddHours(9).AddDays(2.1), new Random(3)), "实现一件后歇 2 天才馋下一件");
        Check(wl.Peek(w0.AddDays(3), 0) != null && wl.Peek(w0.AddDays(3).AddHours(1), 0) == null && wl.Peek(w0.AddDays(3).AddHours(8.1), 0) != null, "嘀咕想起心愿也隔八小时");
        Check(wl.Fragment(w0.AddDays(3), 0)?.Contains("别另外编商店里没有的东西") == true, "提醒别编店里没有的");
        File.Delete(wp);

        Check(string.Join("|", Bookshelf.Pages("# 标题\n\n第一段很短\n\n" + new string('长', 50) + "\n\n最后")) == "标题 第一段很短 " + new string('长', 50) + "|最后", "按空行切页、短段合并、去标题符号");
        string bd = Path.Combine(Path.GetTempPath(), "lolis_shelf_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(bd);
        File.WriteAllText(Path.Combine(bd, "书架说明.txt"), "不读");
        File.WriteAllText(Path.Combine(bd, "a诗.txt"), new string('甲', 45) + "\n\n" + new string('乙', 45));
        File.WriteAllText(Path.Combine(bd, "b冷知识.md"), new string('丙', 45));
        var shelf = new Bookshelf(Path.Combine(bd, "state.json"));
        var b0 = new DateTime(2026, 12, 3, 12, 0, 0);
        Check(shelf.Turn(bd, b0).StartsWith("甲") && shelf.Turn(bd, b0).StartsWith("乙") && shelf.Turn(bd, b0).StartsWith("丙") && shelf.Turn(bd, b0).StartsWith("甲"), "一页页翻，翻完换本，转一圈回来；说明不读");
        Check(shelf.Fragment(b0.AddMinutes(30)).Contains("《a诗》") && shelf.Fragment(b0.AddMinutes(100)) == null, "翻到的挂 90 分钟");
        Check(new Bookshelf(Path.Combine(bd, "state.json")).Now.Page == 0 && shelf.DueIdle(b0.AddHours(3.1), 3) && !shelf.DueIdle(b0.AddHours(1), 3), "进度存盘、闲 3 小时才再翻");
        Directory.Delete(bd, true);

        Check(Scene.Classify("Code", null, false) == Scene.Code && Scene.Classify("somegame_dx12", @"D:\Games\Steam\steamapps\common\Some Game\somegame_dx12.exe", true) == Scene.Game
            && Scene.Classify("VPet-Simulator.Windows", @"D:\Games\Steam\steamapps\common\VPet\VPet-Simulator.Windows.exe", false) == Scene.Other
            && Scene.Classify("chrome", null, false) == Scene.Web && Scene.Classify("chrome", null, true) == Scene.Video && Scene.Classify("QQ", null, false) == Scene.Chat
            && Scene.Classify("someGame", null, true) == Scene.Game && Scene.Classify("explorer", null, true) == Scene.Other, "场景归类");
        Check(Scene.Classify("Trae", null, false) == Scene.Code && Scene.Classify("Godot_v4.3-stable_win64", null, false) == Scene.Code && Scene.Classify("QQLive", null, true) == Scene.Video
            && Scene.Classify("WXWork", null, false) == Scene.Chat && Scene.Classify("blender", @"D:\Steam\steamapps\common\Blender\blender.exe", true) == Scene.Office
            && Scene.Classify("360se", null, false) == Scene.Web && Scene.Classify("360se", null, true) == Scene.Video, "场景归类：国内外常见的程序都认得，从 Steam 装的工具不当成游戏");
        Check(Scene.Classify("Client-Win64-Shipping", null, false) == Scene.Game && Scene.Classify("foo", @"D:\Epic Games\Foo\foo.exe", false) == Scene.Game
            && Scene.Classify("EpicGamesLauncher", @"C:\Program Files (x86)\Epic Games\Launcher\Portal\EpicGamesLauncher.exe", false) == Scene.Other
            && Scene.Classify("cloudmusic", null, false) == Scene.Other && Scene.Classify(null, null, true) == Scene.Other, "场景归类：别家平台装的游戏也认得，平台的主界面不算");
        Check(Scene.Song("cloudmusic", "Rainy proof - HACHI") == "Rainy proof - HACHI" && Scene.Song("cloudmusic", "网易云音乐") == null && Scene.Song("chrome", "a - b") == null, "认歌名");
        Check(Scene.Song("foobar2000", @"D:\某人的歌\私密\a.flac - foobar2000") == null && Scene.Song("aimp", "file:///C:/x/a.mp3 - AIMP") == null && Scene.Song("spotify", "AC/DC - Back in Black") != null, "播放器标题里带着文件位置：不当歌名，不往外带");
        const string smtc = "MediaPlayer SMTC window - {C0CA79E2-2AE3-4789-AAD9-458348D9CB53}";
        Check(Scene.SongIn("cloudmusic", new[] { "桌面歌词", smtc, "迷你播放器", "Rainy proof - HACHI" }) == "Rainy proof - HACHI"
            && Scene.SongIn("cloudmusic", new[] { "桌面歌词", smtc, "网易云音乐" }) == null && Scene.SongIn("cloudmusic", new string[0]) == null, "几个窗口里认歌名：桌面歌词、程序自己藏着的窗口都跳过");
        Check(Scene.Players.All(n => Scene.Song(n, "a - b") == "a - b" && Scene.Song(n.ToLowerInvariant(), "a - b") == "a - b") && Scene.Song(null, "a - b") == null, "认得的播放器：名单里每一个都认，不分大小写");
        var st = new SceneTracker(); var s0 = new DateTime(2026, 12, 3, 14, 0, 0);
        void Stay(string scene, int from, int to) { for (int m = from; m < to; m++) st.Feed(scene, s0.AddMinutes(m), false, out _); }   // 每分钟喂一次，和真的一样
        Stay(Scene.Game, 0, 10);
        Check(st.Feed(Scene.Code, s0.AddMinutes(10), false, out bool p1) == null && !p1, "不到 20 分钟的切换不提");
        Stay(Scene.Code, 11, 80);
        string sw = st.Feed(Scene.Other, s0.AddMinutes(80), false, out bool p2);
        Check(sw == "他刚结束「写代码」（1 小时10 分），回到桌面了" && p2, "切回桌面提一次、给开口欲加一截：" + sw);
        Stay(Scene.Game, 81, 81 + 120);
        string two = st.Feed(Scene.Game, s0.AddMinutes(81 + 120), false, out _);
        Stay(Scene.Game, 81 + 121, 299);
        Check(two?.Contains("连续「打游戏」2 小时") == true && st.Feed(Scene.Game, s0.AddMinutes(299), false, out _) == null, "连续 2 小时提一次");
        Check(st.Feed(Scene.Code, s0.AddMinutes(300), true, out _) == null && st.Current == Scene.Game, "他不在时不算");
        var nap = new SceneTracker(); nap.Feed(Scene.Code, s0, false, out _); nap.Feed(Scene.Code, s0.AddMinutes(1), false, out _);
        Check(nap.Feed(Scene.Code, s0.AddHours(3), false, out _) == null && nap.Since == s0.AddHours(3), "电脑睡了三个小时：不说连续写了三小时，重新起头");
        nap.Feed(Scene.Code, s0.AddHours(3).AddMinutes(20), false, out _);
        Check(nap.Feed(Scene.Web, s0.AddHours(3).AddMinutes(21), false, out bool p3) == null && !p3, "睡了十九分钟：那十九分钟不算进去");
        nap.Feed(Scene.Code, s0, false, out _);
        Check(nap.Since == s0, "时钟往回拨过：重新起头");
        var lt = new LoadTracker();
        for (int m = 0; m < 9; m++) lt.Feed(95, s0.AddMinutes(m));
        Check(lt.Feed(95, s0.AddMinutes(9)) == null && lt.Feed(95, s0.AddMinutes(10))?.Contains("满负荷跑了 10 分钟") == true && lt.Feed(30, s0.AddMinutes(11)) == null, "CPU 连续 10 分钟 ≥80% 才算");
        lt.Feed(95, s0.AddMinutes(20));
        Check(lt.Feed(95, s0.AddMinutes(80)) == null, "中间电脑睡了一小时：不算满负荷跑了一小时");
    }

    private static void Batch3()
    {
        Console.WriteLine("[第三批] 闪回、表情标签、工具按需挂载");
        var fnow = new DateTime(2026, 12, 3, 21, 0, 0);
        var fm = new List<MemoryEntry>
        {
            new MemoryEntry { Id = 1, Tier = MemoryTier.Core, Content = "主人在上线性代数，期中考砸了", Summary = "线代", Topic = "学业" },
            new MemoryEntry { Id = 2, Tier = MemoryTier.Common, Content = "主人线性代数期中考砸了，一月中旬再考，还压着数据结构", Summary = "线代期中", Topic = "他的学业" },
            new MemoryEntry { Id = 3, Tier = MemoryTier.Archive, Content = "代理前置实验已撤回，旧节点作废", Summary = "代理", Topic = "网络配置" },
        };
        Check(Flashback.Pick(fm, "线性代数一月中旬又要考了好烦", fnow)?.Id == 2, "像常用层那条 → 闪回 #2（核心层不参与）");
        Check(Flashback.Pick(fm, "今天吃什么好呢", fnow) == null, "不相干不闪");
        Check(Flashback.Pick(fm, "嗯", fnow) == null, "太短不闪");
        fm[1].LastUsed = fnow.AddHours(-1);
        Check(Flashback.Pick(fm, "线性代数一月中旬又要考了好烦", fnow) == null, "6 小时内闪过的不再闪");
        Check(Flashback.Fragment(fm[2]).StartsWith("脑子里闪过一条记忆 #3"), "片段写法");

        Check(MoodTag.Parse("[害羞] 才没有呢") == ("害羞", "才没有呢") && MoodTag.Parse("［闪亮］画好啦").mood == "闪亮", "拆开头标签（半角全角都认）");
        Check(MoodTag.Parse("我说[害羞]是装的") == (null, "我说[害羞]是装的") && MoodTag.Parse("[开心] 好") == (null, "好"), "中间的不动；表里没有的去掉、不配动作");

        var gate = new ToolGate();
        var a1 = gate.Begin("你好呀");
        Check(a1.SetEquals(ToolGate.CoreTools), "普通一句只挂常用工具");
        var a2 = gate.Begin("帮我搜一下明天的天气");
        Check(a2.Contains("search_web") && a2.Contains("read_webpage") && !a2.Contains("read_file"), "说「搜」挂上网页工具");
        var a3 = gate.Begin("嗯"); var a4 = gate.Begin("嗯"); var a5 = gate.Begin("嗯"); var a6 = gate.Begin("嗯");
        Check(a3.Contains("search_web") && a5.Contains("search_web") && !a6.Contains("search_web"), "挂过的再挂 3 轮");
        var reg = new ToolRegistry().Add(new HookTool("recall", _ => Task.FromResult("r"))).Add(new HookTool("read_file", _ => Task.FromResult("内容")));
        var sub = reg.DefinitionsFor(new HashSet<string> { "recall" }, ToolGate.MetaDefinition(reg.Tools));
        Check(sub.Count == 2 && sub[0]["function"]["name"].GetValue<string>() == "recall" && sub[1]["function"]["name"].GetValue<string>() == "more_tools"
            && sub[1]["function"]["description"].GetValue<string>().Contains("read_file"), "子集定义 + more_tools 列出没挂的");

        // 整轮：她先调 more_tools 挂 read_file，再调 read_file，最后回话
        var api = new FakeApi();
        api.Script.Enqueue(FakeApi.Call("c1", "more_tools", "{\"names\":\"read_file\"}"));
        api.Script.Enqueue(FakeApi.Call("c2", "read_file", "{}"));
        api.Script.Enqueue(FakeApi.Text("[认真] 看完了"));
        var lcfg = new LolisConfig { ApiKey = "k", LeanTools = true };
        var lag = new AgentLoop(new DeepSeekClient(() => lcfg, api), reg, new HistoryStore(null), new PromptAssembler(() => "sys"), null, () => lcfg) { ToolGate = new ToolGate() };
        string lr = lag.RunTurnAsync("在吗", null, CancellationToken.None).GetAwaiter().GetResult();
        bool Has(int i, string n) => (api.Requests[i]["tools"] as JsonArray).Any(t => t["function"]["name"].GetValue<string>() == n);
        Check(api.Requests.Count == 3 && !Has(0, "read_file") && Has(0, "more_tools") && Has(1, "read_file") && Has(2, "read_file"), "more_tools 挂上后同一轮下一步就带 read_file");
        Check(lr == "看完了" && lag.LastMood == "认真", "回复去掉表情标签、记下标签");
        var fcfg = new LolisConfig { ApiKey = "k", LeanTools = false };
        var api2 = new FakeApi(); api2.Script.Enqueue(FakeApi.Text("好"));
        new AgentLoop(new DeepSeekClient(() => fcfg, api2), reg, new HistoryStore(null), new PromptAssembler(() => "sys"), null, () => fcfg) { ToolGate = new ToolGate() }
            .RunTurnAsync("在吗", null, CancellationToken.None).GetAwaiter().GetResult();
        Check(((JsonArray)api2.Requests[0]["tools"]).Count == 2, "开关关着照旧全挂");
    }

    private static void Batch2()
    {
        Console.WriteLine("[第二批] 套路嗅探、小惦记、工作台带上最近聊天");
        LolisChat.Features.Abilities.PatternSniffer.Said S(string t, string a = null) => new LolisChat.Features.Abilities.PatternSniffer.Said { Text = t, Activity = a };
        var PS = typeof(LolisChat.Features.Abilities.PatternSniffer);
        Check(LolisChat.Features.Abilities.PatternSniffer.Check(new[] { S("在干嘛呢？"), S("要不要歇会儿喵？") })?.Contains("问句收尾") == true, "两句问句收尾 → 提醒");
        Check(LolisChat.Features.Abilities.PatternSniffer.Check(new[] { S("在干嘛呢？"), S("我去摸鱼了。") }) == null, "只一句不提醒");
        Check(LolisChat.Features.Abilities.PatternSniffer.Check(new[] { S("……算了，不问了"), S("当我没说喵") })?.Contains("收回") == true, "两句自己收回 → 提醒");
        Check(LolisChat.Features.Abilities.PatternSniffer.Check(new[] { S("挂着学画画好无聊", "学画画"), S("学画画还剩好久", "学画画") })?.Contains("学画画") == true, "两句都提手上的活 → 提醒");
        Check(LolisChat.Features.Abilities.PatternSniffer.ActivityOf("［实况 12-03 周四 20:01｜桌宠：在干活｜正在：卷!!（学习，自己挑的，还剩 133 分钟）］\n你好") == "卷!!", "从实况取活名");
        var ph = new List<Msg>
        {
            Msg.User("［实况 12-03 周四 20:00｜正在：学画画（学习）］\n［系统·主动搭话｜静默 30 分钟，你自己开了口］"), Msg.Assistant("学画画好慢"),
            Msg.User("［实况 12-03 周四 20:20｜正在：学画画（学习）］\n［系统·自言自语｜你自己嘀咕了一句，不是对他说的］"), Msg.Assistant("学画画还没完"),
            Msg.User("［实况 12-03 周四 20:40｜正在：学画画（学习）］\n［系统·主动搭话｜静默 30 分钟，你自己开了口］"), Msg.Assistant("…"),
            Msg.User("［实况 12-03 周四 20:50｜正在：学画画（学习）］\n在吗"), Msg.Assistant("学画画画到一半啦"),
        };
        var rec = LolisChat.Features.Abilities.PatternSniffer.Recent(ph);
        Check(rec.Count == 2 && rec[0].Text == "学画画好慢" && rec[1].Activity == "学画画", "取最近两句：跳过嘀咕和沉默");

        var day = new DateTime(2026, 12, 3);
        var loops = OpenLoops.Parse("{\"diary\":\"x\",\"loops\":[{\"what\":\"去体检\",\"ask\":\"12-05\"},{\"what\":\"太远\",\"ask\":\"12-20\"},{\"what\":\"当天\",\"ask\":\"12-03\"},{\"what\":\"打完那关\",\"ask\":\"12-06\"},{\"what\":\"第三件\",\"ask\":\"12-07\"}]}", day);
        Check(loops.Count == 2 && loops[0].What == "去体检" && loops[0].Ask == new DateTime(2026, 12, 5) && loops[1].What == "打完那关", "只收 1~7 天后的，最多 2 件");
        Check(OpenLoops.Parse("{\"loops\":[{\"what\":\"跨年\",\"ask\":\"01-02\"}]}", new DateTime(2026, 12, 30))[0].Ask == new DateTime(2027, 1, 2), "跨年日期");
        Check(OpenLoops.Parse("{\"diary\":\"x\"}", day).Count == 0 && OpenLoops.Parse("乱写", day).Count == 0, "没有 loops 或不是 JSON 就空");
        string lp = Path.Combine(Path.GetTempPath(), "lolis_loops_" + Guid.NewGuid().ToString("N") + ".json");
        var ol = new OpenLoops(lp);
        Check(ol.Add(loops, day) == 2 && ol.Add(loops, day) == 0, "同一件事不重复加");
        Check(ol.Fragment(new DateTime(2026, 12, 4, 10, 0, 0)) == null && ol.Fragment(new DateTime(2026, 12, 5, 10, 0, 0)).Contains("去体检（他 12-03 说的）"), "到日子那天才挂");
        Check(new OpenLoops(lp).Items.Count == 2, "存盘读得回");
        Check(ol.Fragment(new DateTime(2026, 12, 7, 10, 0, 0)).Contains("去体检"), "那天没开电脑：顺延两天还会挂");
        ol.Add(null, new DateTime(2026, 12, 8));
        Check(ol.Items.Count == 1 && ol.Items[0].What == "打完那关", "过了顺延期的清掉");
        ol.Add(new[] { new OpenLoops.Item { What = "修自行车", From = new DateTime(2026, 12, 7), Ask = new DateTime(2026, 12, 9) } }, new DateTime(2026, 12, 8));
        Check(ol.Fragment(new DateTime(2026, 12, 9, 10, 0, 0)).Contains("修自行车") && (ol.Fragment(new DateTime(2026, 12, 9, 12, 0, 0)) ?? "").Contains("修自行车") == false, "刚挂过：三小时内不再挂");
        Check((ol.Fragment(new DateTime(2026, 12, 9, 14, 0, 0)) ?? "").Contains("修自行车") && ol.Fragment(new DateTime(2026, 12, 9, 20, 0, 0)) == null, "每件最多挂 2 轮");
        File.Delete(lp);
        LoopsTalked();

        var bh = new List<Msg> { Msg.User("［实况 12-03］\n帮我看看那个脚本"), Msg.Assistant("哪个呀"), Msg.User("［实况 12-03］\n就是息屏那个，老是不灭屏") };
        string brief = ChatLog.Brief(bh);
        Check(brief == "他：帮我看看那个脚本 / 我：哪个呀 / 他：就是息屏那个，老是不灭屏", "聊天摘要一行、去实况");
        var many = new List<Msg>();
        for (int i = 0; i < 20; i++) { many.Add(Msg.User("［实况］\n第" + i + "句" + new string('长', 60))); }
        string b2 = ChatLog.Brief(many);
        Check(b2.Length <= 480 && b2.Contains("第19句") && !b2.Contains("第0句"), "超长留后面");
    }

    /// <summary>惦记的事问过一遍就算完：不隔三小时再问，也不从当天日记里换个说法又冒出来。</summary>
    private static void LoopsTalked()
    {
        static OpenLoops.Item It(string what, int from, int ask) => new OpenLoops.Item { What = what, From = new DateTime(2026, 12, from), Ask = new DateTime(2026, 12, ask) };
        static DateTime T(int d, int h, int m = 0) => new DateTime(2026, 12, d, h, m, 0);
        string p = Path.Combine(Path.GetTempPath(), "lolis_loops3_" + Guid.NewGuid().ToString("N") + ".json");
        var none = Array.Empty<string>();

        var ol = new OpenLoops(p);
        ol.Add(new[] { It("他这周的体检结果", 6, 8), It("说好的布丁什么时候带", 6, 8) }, T(7, 9));
        Check(ol.Fragment(T(8, 10)).Contains("体检结果") && ol.Heard("……外头好冷，多穿点喵。", none, T(8, 10, 1)) == 0 && ol.Items.All(x => x.Talked == default), "给她看了、她没问：还留着");
        Check(ol.Fragment(T(8, 14)).Contains("体检结果"), "没问出口的，隔一阵再给一次机会");
        Check(ol.Heard("对了主人，体检怎么样啦？", none, T(8, 14, 2)) == 1 && ol.Items.Single(x => x.Talked != default).What == "他这周的体检结果", "刚给她看的，提到一处就算问了；没提到的那件不动");
        OpenLoops locked;
        using (File.Open(p, FileMode.Open, FileAccess.Read, FileShare.None)) locked = new OpenLoops(p);
        Check(locked.Known(T(8, 15)).Contains("他这周的体检结果"), "启动时占用，解锁后第一次写日记就能取回已问事项");
        Check(new OpenLoops(p).Items.Count(x => x.Talked == T(8, 14, 2)) == 1, "划掉的存得住，重启不再问");

        // 她问的那句进了当天日记，日记又把它当成新的惦记
        Check(ol.Add(new[] { It("说好讲体检的事", 8, 9), It("想把旧相机修好", 8, 9) }, T(9, 0, 30)) == 1 && ol.Items.All(x => x.What != "说好讲体检的事"), "换个说法的同一件事不再记；别的照记");
        string next = ol.Fragment(T(9, 10));
        Check(next.Contains("旧相机") && !next.Contains("体检"), "第二天问的是别的事");
        Check(ol.Known(T(9, 10)).Contains("他这周的体检结果") && !ol.Known(T(16, 10)).Contains("他这周的体检结果"), "聊过的记七天，好告诉写日记的那一步");
        Check(ol.Add(new[] { It("他的体检结果", 16, 18) }, T(17, 9)) == 1, "过了七天又是新的一回，照记");
        File.Delete(p);

        var writing = new OpenLoops(null);
        writing.Add(new[] { It("钢琴考级", 6, 8) }, T(7, 9));
        writing.Fragment(T(8, 10)); writing.Fragment(T(8, 14));
        Check(writing.Known(T(8, 14, 1)).Contains("钢琴考级"), "第二次还在等答复，日记仍知道这件事");
        writing.Add(Array.Empty<OpenLoops.Item>(), T(8, 14, 1));
        Check(writing.Heard("钢琴考级怎么样", none, T(8, 14, 2)) == 1 &&
            writing.Add(new[] { It("钢琴考级", 8, 9) }, T(9, 1)) == 0, "补日记与第二轮交错也能记住问过的事");

        var o2 = new OpenLoops(null);
        o2.Add(new[] { It("去医院体检", 6, 9), It("说好的布丁什么时候带", 6, 9) }, T(7, 9));
        Check(o2.Heard("加油喵", new[] { "后天去医院体检，有点慌" }, T(7, 20)) == 0, "还没到日子：他说要去，不算聊完");
        Check(o2.Heard("嗯嗯", new[] { "今天医院好多人" }, T(9, 11)) == 0, "只沾一个词：不算");
        Check(o2.Heard("那就好喵", new[] { "上午去医院体检完了，没什么事" }, T(9, 12)) == 1 && !(o2.Fragment(T(9, 13)) ?? "").Contains("体检"), "他自己说起了：她不用再问");
        Check(o2.Add(new[] { It("说好一起看展", 7, 9) }, T(8, 9)) == 1, "都带「说好」两个字的不是同一件事");
        Check(o2.Heard("…", null, T(9, 14)) == 0 && o2.Heard(null, null, T(9, 14)) == 0, "没出声、没有话：不动");

        var stale = new OpenLoops(null);
        stale.Add(new[] { It("钢琴考级", 6, 8) }, T(7, 9));
        Check(stale.Heard("钢琴考级", none, T(11, 9)) == 0 &&
            stale.Add(new[] { It("钢琴考级", 11, 12) }, T(11, 10)) == 1, "顺延期已过的旧条目不再复活拦七天");
        var last = new OpenLoops(null);
        last.Add(new[] { It("钢琴考级", 6, 8) }, T(7, 9));
        last.Fragment(T(8, 10)); last.Fragment(T(8, 14));
        Check(last.Heard("钢琴考级", none, T(9, 9)) == 0, "两次都没问的过期项不能隔天复活");

        var small = new OpenLoops(null);
        Check(small.Add(new[] { It("面试顺利吗", 6, 9), It("搬家顺利吗", 6, 9) }, T(7, 9)) == 2, "两件事都问顺利吗，不能只留一件");
        small.Fragment(T(9, 10));
        Check(small.Heard("今天也要顺利呀", none, T(9, 10, 1)) == 0 &&
            small.Heard("面试怎么样", none, T(9, 10, 2)) == 1, "刚挂出来的两件事，普通祝愿一件也不划");
        var weekday = new OpenLoops(null);
        weekday.Add(new[] { It("周五的演出", 6, 9) }, T(7, 9));
        weekday.Fragment(T(9, 10));
        Check(weekday.Heard("又是周五啦", none, T(9, 10, 2)) == 0, "闲聊说到星期几不算问过演出");

        var o4 = new OpenLoops(null);
        Check(o4.Add(new[] { It("体检的结果", 6, 9), It("考试的结果", 6, 9) }, T(7, 9)) == 2, "都在等「结果」的不是同一件事，两件都记");
        o4.Fragment(T(9, 10));
        Check(o4.Heard("代码跑出结果没有呀", none, T(9, 10, 1)) == 0 && o4.Heard("考试怎么样啦", none, T(9, 10, 2)) == 1 && o4.Items.Single(x => x.Talked == default).What == "体检的结果", "说到别的「结果」不算；问了一件，另一件还留着");

        // 时钟拨回去：聊过的那笔停在以后，当作早就过了，不把它永远留着
        var o3 = new OpenLoops(null);
        o3.Add(new[] { It("体检结果", 6, 8) }, T(7, 9));
        o3.Fragment(T(8, 10)); o3.Heard("体检怎么样啦", none, T(8, 10, 1));
        Check(o3.Known(T(5, 10)).Count == 0, "时钟往回拨：聊过的那笔不算数");

        var day = new DateTime(2026, 12, 8);
        var lines = new List<string> { "09:00 他：早" };
        string bare = Diary.Material(day, lines), with = Diary.Material(day, lines, new[] { "他这周的体检结果" });
        Check(Diary.Material(day, lines, new List<string>()) == bare && with.StartsWith(bare) && with.Contains("体检结果") && with.Contains("loops"), "写日记时告诉她哪些已经记着；没有就一个字不多");
    }

    private static void Batch1()
    {
        Console.WriteLine("[第一批] 沉默轮不发给模型、凶词只算冲她的、身体记事");
        var hs = new List<Msg>
        {
            Msg.User("［实况 12-03］\n你好"), Msg.Assistant("嗨"),
            Msg.User("［实况 12-03］\n［系统·主动搭话｜静默 30 分钟，你自己开了口］"), Msg.Assistant("…"),
            Msg.User("［实况 12-03］\n［系统·主动搭话｜静默 40 分钟，你自己开了口］"), Msg.Assistant("主人在干嘛"),
            Msg.User("［实况 12-03］\n…"), Msg.Assistant("嗯？"),
        };
        Msg Sys(string k) => Msg.User("［实况 12-06 周日 20:49］\n［系统·" + k + "］");
        var dh = new List<Msg> { Sys("主动搭话"), Msg.Assistant("自己点了个学习挂着"), Sys("自言自语"), Msg.Assistant("进度条真慢"), Sys("主动搭话"), Msg.Assistant("刚才研究挂完了"), Msg.User("哼哼"), Msg.Assistant("挂着呢"),
            Sys("主动搭话"), Msg.Assistant("怕你挂科"), Sys("主动搭话"), Msg.Assistant("又挂着") };
        Check(string.Join("|", PromptAssembler.SkipSilent(dh).Where(m => m.Role == "assistant").Select(m => m.Content)) == "刚才研究挂完了|挂着呢|怕你挂科|又挂着", "活动说成「挂着」的旧话不发；他接过话的、最后一句、「挂科」照留");
        Check(LolisChat.Features.Abilities.PatternSniffer.ActivityOf("［实况 12-07 周一 11:00｜你正在忙：文案（自己想做的，快做完了）］\n在吗") == "文案", "新写法也取得出活名");
        var sk = PromptAssembler.SkipSilent(hs);
        Check(sk.Count == 6 && sk[2].Content.Contains("40 分钟") && sk[4].Content.EndsWith("…"), "沉默的主动搭话那一对不发；说了话的、他打的「…」照发");
        var noSilent = hs.Take(2).ToList();
        Check(ReferenceEquals(PromptAssembler.SkipSilent(noSilent), noSilent), "没有沉默轮就原样返回");
        var pa2 = new PromptAssembler(() => "S");
        Check(pa2.Build(hs).Count == 7, "Build 里也跳过");

        var amc = new LolisChat.Features.Companion.MoraleConfig();
        bool A(string t) => LolisChat.Features.Companion.Morale.IsAngryAtHer(t, amc);
        Check(!A("这破 bug 烦死了") && !A("那个怪吵死了") && !A("这代码写得跟废物一样"), "骂 bug、骂怪、骂代码不算");
        Check(A("烦死了") && A("闭嘴") && A("你好烦") && A("吵死了，别吵") && A("你这个废物"), "冲她的照算");

        var bl = new BodyLog();
        var t3 = new DateTime(2026, 12, 3, 19, 0, 0);
        Check(bl.Fragment(t3) == null, "没事不出片段");
        bl.Add("head", null, t3.AddMinutes(-5)); bl.Add("head", null, t3.AddMinutes(-2)); bl.Add("eat", "草莓蛋糕", t3.AddMinutes(-10)); bl.Add("raised", null, t3.AddMinutes(-40));
        string bf = bl.Fragment(t3);
        Check(bf.Contains("他摸了摸你的头 2 次（2 分钟前）") && bf.Contains("吃了「草莓蛋糕」（10 分钟前）") && !bf.Contains("拎起来") && bf.IndexOf("头") < bf.IndexOf("草莓"), "合并次数、最近的在前、过了 20 分钟不报：" + bf);

        var pm = new LolisChat.Features.Companion.Morale(50, null, t3.AddHours(-5));
        pm.Petted(t3, amc); pm.Petted(t3.AddMinutes(3), amc);
        Check(Math.Abs(pm.Value - 50 - amc.PetGain) < 0.01 && pm.LastUserTalk == t3.AddMinutes(3), "摸一下加一次、冷却内不重复加、算理她了");
    }

    private static void PaintTest()
    {
        Console.WriteLine("[学画画] 认活、拼提示词、出图地址、解析回包");
        var pc = new LolisChat.Features.Life.PaintConfig();
        Check(LolisChat.Features.Life.PaintLogic.IsPaintWork(pc, "学画画") && !LolisChat.Features.Life.PaintLogic.IsPaintWork(pc, "学书法"), "只认学画画");
        var t = new DateTime(2026, 12, 2, 21, 0, 0);
        string p = LolisChat.Features.Life.PaintLogic.BuildPrompt("# 注释\nDraw {idea} at {time} in {season}.", "窗边的猫", t);
        Check(p == "Draw 窗边的猫 at night in winter.", "去注释、填占位符：" + p);
        Check(LolisChat.Features.Life.PaintLogic.BuildPrompt("", null, t).Contains(LolisChat.Features.Life.PaintLogic.FallbackIdea), "空模板用默认，没想法用随手画");
        Check(LolisChat.Features.Life.PaintLogic.Endpoint(pc, "https://api.relay.example.com") == "https://api.relay.example.com/v1/images/generations"
            && LolisChat.Features.Life.PaintLogic.Endpoint(pc, "https://x.com/v1/") == "https://x.com/v1/images/generations", "出图地址");
        pc.Endpoint = "https://img.example/v1/images/generations";
        Check(LolisChat.Features.Life.PaintLogic.Endpoint(pc, "https://api.relay.example.com") == pc.Endpoint, "配了地址就用配的");
        string Own(string e) => LolisChat.Features.Life.PaintLogic.Endpoint(new LolisChat.Features.Life.PaintConfig { Endpoint = e }, "https://chat.example");
        Check(Own("https://img.example/") == "https://img.example/v1/images/generations" && Own("img.example/v1") == "https://img.example/v1/images/generations"
            && Own("https://ark.example/api/v3") == "https://ark.example/api/v3/images/generations" && Own("https://img.example/custom/draw") == "https://img.example/custom/draw", "只写到域名或 /v1 自动补全，带别的路径原样用");
        Check(LolisChat.Features.Life.PaintLogic.CleanIdea("「雪夜里亮着的台灯」\n多余的") == "雪夜里亮着的台灯" && LolisChat.Features.Life.PaintLogic.CleanIdea("……") == null, "整理她的想法");
        var (b64, url) = LolisChat.Features.Life.PaintLogic.ParseImage("{\"data\":[{\"b64_json\":\"QUJD\"}]}");
        var (b2, u2) = LolisChat.Features.Life.PaintLogic.ParseImage("{\"data\":[{\"url\":\"https://x/a.png\"}]}");
        Check(b64 == "QUJD" && url == null && b2 == null && u2 == "https://x/a.png", "回包两种格式");
        string dir = Path.Combine(Path.GetTempPath(), "lolis_paint_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string a = LolisChat.Features.Life.PaintLogic.OutputPath(dir, t);
        File.WriteAllText(a, "");
        Check(Path.GetFileName(a) == "画_20261202_2100.png" && Path.GetFileName(LolisChat.Features.Life.PaintLogic.OutputPath(dir, t)) == "画_20261202_2100_2.png", "文件名不重名");
        Check(Path.GetFileName(LolisChat.Features.Life.PaintLogic.OutputPath(dir, t, "试画_")) == "试画_20261202_2100.png", "试画的另起名字");
        File.WriteAllText(Path.Combine(dir, "图库_20261202_2100.jpg"), "");
        Check(Path.GetFileName(LolisChat.Features.Life.PaintLogic.OutputPath(dir, t, "图库_", ".png")) == "图库_20261202_2100_2.png", "扩展名不一样也算重名：说明文件只看主名");
        File.WriteAllText(Path.Combine(dir, "试画_20261202_1000.png"), ""); File.WriteAllText(Path.Combine(dir, "画_20261201_1000.png"), ""); File.WriteAllText(Path.Combine(dir, "画_20261202_2100.txt"), "");
        Check(LolisChat.Features.Life.PaintLogic.CountToday(dir, t) == 2 && LolisChat.Features.Life.PaintLogic.CountToday(dir + "x", t) == 0, "今天出了几张：学画画的和试画的都算，昨天的、说明不算");
        Check(LolisChat.Features.Life.PaintLogic.CleanIdea(new string('猫', 200), 120).Length == 120, "点名要的可以写长一点");
        bool Draws(string s) => new ToolGate().Begin(s).Contains("draw_picture");
        Check(Draws("给我画只猫") && Draws("来张猫猫图") && !Draws("这动画片好看") && !Draws("画面好糊") && !Draws("吃了吗"), "他说到画才挂 draw_picture");

        var relay = new LolisConfig { ApiBaseUrl = "https://relay.example", ApiKey = "k1", Profile = "中转" };
        var official = new LolisConfig { ApiBaseUrl = "https://api.deepseek.com", ApiKey = "k2", Profile = "DeepSeek 官方" };
        var profiles = new[]
        {
            new ModelProfile { Name = "DeepSeek 官方", BaseUrl = "https://api.deepseek.com", ApiKey = "k2" },
            new ModelProfile { Name = "没填完", BaseUrl = "https://empty.example" },
            new ModelProfile { Name = "中转", BaseUrl = "https://relay.example", ApiKey = "k1" },
        };
        Check(LolisChat.Features.Life.PaintLogic.FollowedBefore(relay, profiles) == relay, "认早先的绘画密钥：没单独填地址的，是给对话那份的");
        var fo = LolisChat.Features.Life.PaintLogic.FollowedBefore(official, profiles);
        Check(fo.ApiBaseUrl == "https://relay.example" && fo.ApiKey == "k1" && official.ApiKey == "k2", "…对话在 DeepSeek 官方的，早先会换成另一份能画的");
        Check(LolisChat.Features.Life.PaintLogic.FollowedBefore(official, profiles.Take(2)) == official, "…没有别的能用：还是原来那份");

        var pc2 = new LolisChat.Features.Life.PaintConfig();
        Check(LolisChat.Features.Life.PaintLogic.ModelsBase(pc2, "https://api.relay.example.com") == "https://api.relay.example.com/v1", "拉模型的根地址");
        var im = LolisChat.Features.Life.PaintLogic.ImageModels(new[] { "gemini-4-neon", "gpt-image-2.5-flare", "dall-e-3", "deepseek-flash" });
        Check(im.Count == 2 && im.Contains("gpt-image-2.5-flare") && im.Contains("dall-e-3"), "只留画图模型");
        Check(LolisChat.Features.Life.PaintLogic.ImageModels(new[] { "a", "b" }).Count == 2, "一个都不像就全给");
        var (ti, to) = LolisChat.Features.Life.PaintLogic.ParseUsage("{\"data\":[],\"usage\":{\"input_tokens\":75,\"output_tokens\":272}}");
        Check(ti == 75 && to == 272 && LolisChat.Features.Life.PaintLogic.ParseUsage("{\"data\":[]}") == (0, 0), "解析出图用量");
        double cost = LolisChat.Features.Life.PaintLogic.Cost(pc2, 75, 272);
        Check(Math.Abs(cost - (75 * 5 + 272 * 30) / 1e6) < 1e-12, "按 token 算钱");
        pc2.PricePerImage = 0.1; pc2.PriceIn = 0; pc2.PriceOut = 0;
        Check(Math.Abs(LolisChat.Features.Life.PaintLogic.Cost(pc2, 75, 272) - 0.1) < 1e-12, "按张算钱");

        string udir = Path.Combine(dir, "usage");
        var led = new UsageLedger(udir);
        led.RecordCost("gpt-image-2.5-flare", 75, 272, 0.7, "CNY", "paint-image");
        led.RecordCost("gpt-image-2.5-flare", 75, 272, 0.01, "USD", "paint-image");
        var book = new LolisChat.Features.Abilities.UsageBook(new[] { udir }, new LolisChat.Features.Abilities.Pricing(new List<DateTime>(), 7.0));
        var recs = book.Load(DateTime.Now);
        Check(recs.Count == 2 && recs[0].FixedCost == 0.7 && recs[0].FixedCurrency == "CNY", "出图记账带算好的钱");
        var bd = book.Summarize("today", DateTime.Now);
        var paintTag = bd.ByTag.FirstOrDefault(x => x.Label == "学画画·出图");
        Check(paintTag != null && paintTag.Requests == 2 && Math.Abs(paintTag.CostUsd - (0.1 + 0.01)) < 1e-9, "用量按来源分出学画画，人民币按汇率换");
        Directory.Delete(dir, true);
    }
}
