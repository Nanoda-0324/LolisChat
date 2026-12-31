using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using LolisChat.Features.Bond;
using LolisChat.Features.Companion;
using LolisChat.Features.Life;
using LolisChat.Features.Maintenance;
using LolisChat.Kernel;
using LolisChat.Kernel.Diagnostics;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.Storage;
using LolisChat.Kernel.Time;

/// <summary>给别人用之前：新装的默认值、工作区放哪、备份不带工作区。</summary>
internal static partial class Program
{
    private static async Task ReleaseTests()
    {
        Console.WriteLine("[发布] 新装默认值、工作区、备份");

        var guard = new SaveGuardConfig();
        Check(!guard.Enabled && !guard.SwapChannel, "存档自检、在线换档通道默认关（别人回档、家里人用别的账号养桌宠时不会被换掉）");
        Check(!new DebugSettings().FileChannel, "debug.cmd 文件通道默认关（别的程序也能往里写）");

        var layout = SettingsLayout.Build(new[] { SettingsCatalog.Describe<SaveGuardConfig>(), SettingsCatalog.Describe<DebugSettings>() });
        var card = layout.Card(SettingsPages.Abilities, "存档保护");
        Check(card?.Switch?.setting.Path == "enabled" && card.Settings.Any(x => x.setting.Path == "swapChannel"), "设置页：能力与安全 · 存档保护（总开关是存档自检，换档通道在细调）");
        Check(layout.Card(SettingsPages.Lab, "调试命令")?.Settings.Any(x => x.section.Key == "debug" && x.setting.Path == "fileChannel") == true, "设置页：实验室 · 调试命令里能打开 debug.cmd");

        // debug.cmd：关着时不读不删，打开以后照常执行
        string dir = KTemp("release_console");
        var clock = new ManualClock(new DateTime(2026, 12, 15, 20, 0, 0));
        var hb = new Heartbeat(clock);
        var console = new DebugConsole();
        console.Register("说", "说 <一句话>", args => "说了：" + string.Join(" ", args));
        bool open = false;
        string cmd = Path.Combine(dir, "debug.cmd"), output = Path.Combine(dir, "debug.out");
        console.AttachFile(hb, cmd, output, enabled: () => open);
        File.WriteAllText(cmd, "说 你好\n", new UTF8Encoding(false));
        await hb.RunUntilAsync(clock.Now.AddSeconds(5));
        Check(File.Exists(cmd) && !File.Exists(output), "debug.cmd 通道关着：文件留着不碰，也不执行");
        open = true;
        await hb.RunUntilAsync(clock.Now.AddSeconds(3));
        Check(!File.Exists(cmd) && File.Exists(output) && File.ReadAllText(output).Contains("说了：你好"), "打开以后：执行、删掉、结果写进 debug.out");
        hb.Dispose();
        try { Directory.Delete(dir, true); } catch { }

        // 工作区在数据目录里，备份不带它
        string root = KTemp("release_backup");
        var data = new DataLayout(root);
        Check(data.WorkspaceDir == Path.Combine(root, "workspace"), "工作区：数据目录\\workspace");
        Directory.CreateDirectory(Path.Combine(data.WorkspaceDir, "书架"));
        File.WriteAllText(Path.Combine(data.WorkspaceDir, "书架", "一本书.txt"), "很长的书");
        File.WriteAllText(Path.Combine(root, "settings.json"), "{}");
        var backup = new BackupKeeper(data.BackupsDir, clock).Snapshot(root, "测试");
        Check(File.Exists(Path.Combine(backup, "settings.json")) && !Directory.Exists(Path.Combine(backup, "workspace")), "整份备份不带工作区（他自己放的书和图，mod 不改它们）");
        try { Directory.Delete(root, true); } catch { }

        // 工作区从 mod 文件夹搬到数据目录以后，旧的又冒出来也不跟过去（传创意工坊会带上里面的存档快照）；东西只在旧的里才接着用旧的
        string wd = KTemp("release_workspace"), was = Path.Combine(wd, "旧"), now = Path.Combine(wd, "新");
        Check(DataLayout.PickWorkspace(was, now) == now, "两个工作区都没有：用数据目录的");
        Directory.CreateDirectory(was);
        Check(DataLayout.PickWorkspace(was, now) == now, "旧工作区是空的：用数据目录的");
        File.WriteAllText(Path.Combine(was, "书.txt"), "书");
        Check(DataLayout.PickWorkspace(was, now) == was, "东西只在旧工作区：接着用旧的");
        Directory.CreateDirectory(now);
        Check(DataLayout.PickWorkspace(was, now) == was, "数据目录的工作区还是空的：接着用旧的");
        File.WriteAllText(Path.Combine(now, "书.txt"), "书");
        Check(DataLayout.PickWorkspace(was, now) == now, "两边都有：用数据目录的，旧的冒出来也不跟过去");
        try { Directory.Delete(wd, true); } catch { }

        // 测试新装用的 data-dir.txt：第一行有效内容是完整路径（带环境变量、引号也行），没有这个文件或者写的不是完整路径就不换
        string rd = KTemp("release_redirect");
        string rf = Path.Combine(rd, DataLayout.RedirectFile);
        Check(DataLayout.ReadRedirect(rf) == null, "没有 data-dir.txt：数据目录不换");
        File.WriteAllText(rf, "# 试新装用\n\n\"%TEMP%\\lolis-fresh\"\n");
        Check(DataLayout.ReadRedirect(rf) == Path.GetFullPath(Path.Combine(Path.GetTempPath(), "lolis-fresh")), "跳过注释和空行，展开环境变量、去掉引号");
        File.WriteAllText(rf, "lolis-fresh\n");
        Check(DataLayout.ReadRedirect(rf) == null, "写的不是完整路径：不换");
        try { Directory.Delete(rd, true); } catch { }

        // 设置换归属：旧节里写过的键挪到新节，旧键删掉；新节已经有了就听新的
        string sd = KTemp("release_move");
        string sp = Path.Combine(sd, "settings.json");
        File.WriteAllText(sp, "{\"senses\":{\"music\":false,\"wishlist\":false,\"bookshelfDir\":\"D:\\\\Books\"}}");
        var ms = new SettingsStore(sp, new ManualClock(new DateTime(2026, 12, 16)));
        var movedW = ms.MoveKeys("senses", "wishlist", ("wishlist", "enabled"));
        var movedB = ms.MoveKeys("senses", "bookshelf", ("bookshelf", "enabled"), ("bookshelfDir", "dir"));
        var senses = ms.ReadSection("senses");
        Check(movedW.SequenceEqual(new[] { "wishlist" }) && ms.ReadSection("wishlist")["enabled"]?.GetValue<bool>() == false
            && movedB.SequenceEqual(new[] { "bookshelfDir" }) && ms.ReadSection("bookshelf")["dir"]?.GetValue<string>() == @"D:\Books"
            && !senses.ContainsKey("wishlist") && !senses.ContainsKey("bookshelfDir") && senses["music"]?.GetValue<bool>() == false,
            "设置换归属：写过的键挪到新节、旧键删掉，别的键不动；没写过的不挪");
        Check(ms.MoveKeys("senses", "wishlist", ("wishlist", "enabled")).Count == 0, "挪过一次，再挪什么都不做");
        try { Directory.Delete(sd, true); } catch { }

        // 事件簿里的奖励：写进 Data、读得回来；没写奖励的事件读出来是 null
        var reward = new LolisChat.Kernel.Journal.Reward { Morale = -3, Why = "委托过期", Hearts = 8, Mood = "比心", Remember = "记一笔", RememberSummary = "摘要", RememberTopic = "心愿单" };
        var re = new LolisChat.Kernel.Journal.JournalEntry { Kind = LolisChat.Kernel.Journal.JournalKinds.QuestDone, Text = "委托完成", Data = reward.ToData(new System.Collections.Generic.Dictionary<string, string> { ["quest"] = "q1" }) };
        var back = LolisChat.Kernel.Journal.Reward.From(re);
        Check(back != null && back.Morale == -3 && back.Why == "委托过期" && back.Hearts == 8 && back.Mood == "比心" && back.Remember == "记一笔" && back.RememberTopic == "心愿单" && re.Get("quest") == "q1",
            "奖励写进事件的 Data、原来的 Data 留着，读得回来");
        Check(LolisChat.Kernel.Journal.Reward.From(new LolisChat.Kernel.Journal.JournalEntry { Kind = "note.up", Text = "摸摸头" }) == null
            && LolisChat.Kernel.Journal.Reward.From(new LolisChat.Kernel.Journal.JournalEntry { Kind = "x", Data = new System.Collections.Generic.Dictionary<string, string> { ["a"] = "b" } }) == null
            && LolisChat.Kernel.Journal.Reward.From(new LolisChat.Kernel.Journal.JournalEntry { Kind = "x", Data = new LolisChat.Kernel.Journal.Reward { Treat = true }.ToData() })?.Treat == true,
            "没写奖励的事件读出来是 null；只写了「心愿成真」的也认");

        NetworkTests();
        PronounTests();
        DefaultDayTests();
        DiagnosisTests();
    }

    /// <summary>提示词里怎么称呼他：默认原样；换成「她」「TA」时只换我们写的字。</summary>
    private static void PronounTests()
    {
        Console.WriteLine("[发布] 称呼可设置");
        var saved = LolisChat.Core.Who.Pronoun;
        string sample = "你是萝莉斯，住在他桌面上的桌宠。他是主人，你是他养的那只。其他的事他们会管；他人的吉他别碰，他乡也别去。他说「他今天很累」，在放《他的歌》，“他来了”。";

        LolisChat.Core.Who.Pronoun = () => "他";
        Check(ReferenceEquals(LolisChat.Core.Who.T(sample), sample), "默认「他」：原样返回，提示词一个字都不差（缓存不受影响）");

        LolisChat.Core.Who.Pronoun = () => "她";
        string her = LolisChat.Core.Who.T(sample);
        Check(her.StartsWith("你是萝莉斯，住在她桌面上的桌宠。她是主人，你是她养的那只。") && her.Contains("其他的事他们会管；他人的吉他别碰，他乡也别去。"),
            "换成「她」：指他的「他」都换，其他、他们、他人、吉他、他乡不动");
        Check(her.Contains("她说「他今天很累」") && her.Contains("《他的歌》") && her.Contains("“他来了”"), "引号、书名号里的原话和歌名不动");

        LolisChat.Core.Who.Pronoun = () => "TA";
        Check(LolisChat.Core.Who.T("他 23:10 熄屏走了") == "TA 23:10 熄屏走了" && LolisChat.Core.Who.He == "TA", "换成「TA」");
        LolisChat.Core.Who.Pronoun = () => "胡写的";
        Check(LolisChat.Core.Who.He == "他" && LolisChat.Core.Who.T("他在吗") == "他在吗", "设置里写了认不得的：当「他」");

        // 旁路请求：人设、指令（我们写的）换，最近聊天的原话不换
        LolisChat.Core.Who.Pronoun = () => "她";
        var ctx = new LolisChat.Kernel.Muse.MuseContext { Persona = "你是他养的那只", StateLine = "［实况］", RecentChat = new[] { "主人：他说明天下雨" } };
        var muse = new LolisChat.Kernel.Muse.MuseService(new KModel(), new LolisChat.Kernel.Budget.BudgetBook(null, new ManualClock(new DateTime(2026, 12, 16)), () => new LolisChat.Kernel.Budget.BudgetSettings()), _ => ctx,
            new LolisChat.Kernel.Muse.MuseVoiceRules { OwnText = LolisChat.Core.Who.T });
        var msgs = muse.Build(new LolisChat.Kernel.Muse.MuseRequest("quest", "想要他摸摸头") { RecentChat = 4 }, ctx);
        Check(msgs[0].Content.Contains("你是她养的那只") && msgs[1].Content.Contains("想要她摸摸头") && msgs[1].Content.Contains("主人：他说明天下雨"),
            "旁路请求：人设和指令换称呼，最近聊天的原话不动");
        LolisChat.Core.Who.Pronoun = saved;
    }

    /// <summary>网络代理（每次请求现查设置）和服务商预设。</summary>
    private static void NetworkTests()
    {
        Console.WriteLine("[发布] 网络代理、服务商预设");
        var saved = LolisChat.Core.NetProxy.Config;
        var cfg = new LolisChat.Core.NetworkConfig();
        LolisChat.Core.NetProxy.Config = () => cfg;
        var px = LolisChat.Core.NetProxy.Instance;
        var api = new Uri("https://api.openai.com/v1/chat/completions");
        Check(cfg.Mode == "system", "默认跟系统设置走（和以前一样）");
        cfg.Mode = "none";
        Check(px.IsBypassed(api) && px.GetProxy(api) == null, "不走代理：直连");
        cfg.Mode = "custom"; cfg.Address = "127.0.0.1:7890";
        Check(!px.IsBypassed(api) && px.GetProxy(api)?.ToString() == "http://127.0.0.1:7890/", "自己填的地址：没写 http:// 的补上");
        Check(px.IsBypassed(new Uri("http://localhost:11434/v1/models")) && px.IsBypassed(new Uri("http://192.168.1.5:1234/v1")), "本机和局域网（本地模型）一律直连");
        cfg.Address = "这不是地址 ::";
        Check(px.IsBypassed(api) && px.GetProxy(api) == null, "填的地址不对：直连，不让请求全断");
        LolisChat.Core.NetProxy.Config = saved;

        var presets = LolisChat.Core.ModelPresets.All;
        Check(presets.Count >= 8 && presets.Select(p => p.Name).Distinct().Count() == presets.Count
            && presets.All(p => Uri.TryCreate(p.BaseUrl, UriKind.Absolute, out var u) && (u.Scheme == "https" || u.Host == "localhost") && !p.BaseUrl.EndsWith("/")),
            "服务商预设：名字不重、地址是完整网址（本地的才用 http）、结尾不带 /");
        var ds = presets.First(p => p.Name == "DeepSeek 官方").ToProfile("DeepSeek 官方 2");
        var ol = presets.First(p => p.Name == "本地 Ollama").ToProfile("本地 Ollama");
        Check(ds.Name == "DeepSeek 官方 2" && ds.EffortStyle == "deepseek" && ds.PriceMiss > 0 && ol.ApiKey == "ollama" && ol.PriceMiss == 0,
            "DeepSeek 预设带牌价和思考写法；本地的预填占位密钥、价格是 0");
    }

    /// <summary>诊断报告要贴进公开的反馈里：密钥、网址、用户名、聊天内容、歌名、账号号码都遮掉，看得出问题的留着。</summary>
    private static void DiagnosisTests()
    {
        Console.WriteLine("[发布] 诊断报告脱敏");
        string line = "[12-15 18:20] 线路：https://relay.example.com/v1/chat/completions 超时，换到 https://api.deepseek.com/chat/completions；密钥 sk-abcdefghijklmnop1234";
        string s = LolisChat.Core.Diagnosis.Scrub(line);
        Check(!s.Contains("relay.example.com") && !s.Contains("api.deepseek.com") && s.Contains("https://…") && !s.Contains("abcdefghijklmnop") && s.Contains("超时"),
            "网址：统一换成只留协议的占位；密钥遮掉；出了什么事照写");
        s = LolisChat.Core.Diagnosis.Scrub(@"读不到 C:\Users\阿林\Desktop\萝莉斯的画\a.png；邮件 someone@example.org；Steam 账号 2233445566；她说「今天的风好大呀主人你那边冷不冷」；在放《某首歌 - 某人》");
        Check(!s.Contains("阿林") && s.Contains(@"%USERPROFILE%\Desktop") && !s.Contains("someone@") && !s.Contains("2233445566") && !s.Contains("风好大") && s.Contains("「…") && s.Contains("《…》"),
            "用户目录、邮箱、一长串数字、引号里的长句子、歌名都遮掉");
        Check(LolisChat.Core.Diagnosis.Scrub("开口仲裁：「好」") == "开口仲裁：「好」", "短的引号（状态词）留着");
        var D = (Func<object, string>)LolisChat.Core.Diagnosis.Describe;
        Check(D(true) == "开" && D(0.25) == "0.25" && D("on") == "on" && D("23:00") == "23:00" && D(@"D:\Books") == "（路径）" && D("https://x.example") == "（网址）"
            && D("这是一大段我自己写的提示词，有好多好多字") .StartsWith("（文字") && D(new System.Collections.Generic.List<string> { "a", "b" }) == "（2 项）" && D(null) == "（空）",
            "设置值：开关、数字、短选项照写；路径、网址、长文字、列表只写是什么");
        Check(D("gpt-image-2.6-flare") == "gpt-image-2.6-flare" && D("deepseek-flash") == "deepseek-flash", "模型名这类标识照写");

        // 「最近的问题」只要真出问题的行：她说的话里带「错误」、活叫「删错误」、调试回显的「出错 0 块」都不算
        var T = (Func<string, bool>)LolisChat.Core.Diagnosis.IsTrouble;
        Check(!T("[2026-12-15 09:36:48] 开口：主动搭话：刚把错误清完顺手升了个级，这会儿正在研究一个问题")
            && !T("[2026-12-15 09:36:48] 气泡补看：记下一条未读（刚把错误清完顺手升了个级）")
            && !T("[2026-12-15 08:08:56] 自理：自己去玩耍「删错误」×21")
            && !T("[2026-12-15 09:08:57] 活动结算：记下一件事（09:08 删错误，做了 60分钟）"),
            "她说的话、活的名字里有「错误」：不算问题，整行不进报告");
        Check(!T("[2026-12-15 12:18:52] 调试：主面板自检 → 四栏都搭出来了，手搭的内容出错 0 块"), "调试命令的回显、「出错 0 块」不算");
        Check(T("[2026-12-15 12:49:02] 线路：「主线路」12:49 起连不上（超时），先用「备用」") && T("[2026-12-15 22:18:28] 小委托：开口失败 档案「DeepSeek 官方」还没填密钥。")
            && T("[2026-12-15 22:00:00] 开口失败：组句超时"), "真出问题的照样算（类别本身写着失败的也算）");
    }

    /// <summary>
    /// 第一次装上的人会遇到的一天：全用默认设置（陪伴、作息、自理、小委托），三种作息、他偶尔找她，各跑 60 个种子取平均（5 个太少：不在时开口的次数，换一组种子能从 1 次跳到 4 次）。
    /// 搭法和设置「实验室 · 一天模拟器」（插件层 DaySimulator.Run）一样，只是不读他改过的设置、心气从默认起步。
    /// </summary>
    private static void DefaultDayTests()
    {
        Console.WriteLine("[发布] 默认设置跑一天");
        var pc = new ProactiveConfig(); ProactiveConfig.Normalize(pc);
        var night = new NightSleepConfig(); NightSleepConfig.Normalize(night);
        var sc = new SelfCareConfig(); SelfCareConfig.Normalize(sc);
        var qc = new QuestConfig();
        var day = new DateTime(2026, 12, 16);
        // 不在时开口的上限：一天里只有晚上在的人，她多半的时间见不到他，放宽到 3 次（工作频率加进来之前，300 个种子的平均就有 2.7 次）
        foreach (var (name, spans, unseenMax) in new[] { ("上班族", DayScript.Office, 2), ("整天在电脑前", DayScript.AllDay, 1), ("晚上才在", DayScript.Evenings, 3) })
        {
            int runs = 60; double talk = 0, mutter = 0, quest = 0, chat = 0, unseen = 0;
            for (int seed = 1; seed <= runs; seed++)
            {
                var script = new DayScript
                {
                    Name = name, AtComputer = spans, ChatsPerHour = 0.5, ReplyChance = 0.7,
                    PetSleepFrom = 23, PetSleepTo = 8, PetActivities = sc.Enabled, RestMinutes = (sc.RestMinMinutes + sc.RestMaxMinutes) / 2, ActivityMinutes = 40,
                    QuietAt = AtNight,
                };
                var r = DaySim.Run(day, script, new ISimPart[] { new CompanionSim(pc, pc.Morale.Start, pc.Drive.WarmStart, day.AddHours(4), seed), new QuestSim(qc, seed + 1) }, seed);
                talk += r.Count("开口"); mutter += r.Count("嘀咕"); quest += r.Count("委托"); chat += r.Count("他说话");
                unseen += r.Events.Count(e => e.Kind == "开口" && e.Text.Contains("你不在") && !e.Text.StartsWith("定点"));
            }
            talk /= runs; mutter /= runs; quest /= runs; chat /= runs; unseen /= runs;
            Console.WriteLine($"        {name}：她主动找你 {talk:0.#} 次（你不在时 {unseen:0.#} 次）、嘀咕 {mutter:0.#} 次、出委托 {quest:0.#} 个；他找她 {chat:0.#} 次");
            Check(talk >= 2 && talk <= 12 && mutter <= 15 && quest <= 4, $"默认设置、{name}：她会来找你，但不吵（主动 {talk:0.#}、嘀咕 {mutter:0.#}、委托 {quest:0.#}）");
            Check(unseen <= unseenMax, $"默认设置、{name}：你不在时一天最多说 {unseenMax} 次（平均 {unseen:0.#} 次，不算定点那句；不在时说的回来补看）");
        }
    }
}
