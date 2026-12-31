using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Kernel;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Diagnostics;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.Showcase;
using LolisChat.Kernel.Storage;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.World;

/// <summary>2.0 内核十件套。</summary>
internal static partial class Program
{
    private static async Task KernelTests()
    {
        await KernelHeartbeat();
        KernelWorld();
        KernelJournal();
        KernelBudget();
        KernelSettings();
        KernelSettingsPage();
        KernelStorage();
        await KernelVoice();
        await KernelHush();
        await KernelMuse();
        await KernelShowcase();
        await KernelConsole();
    }

    private static string KTemp(string name)
    {
        string dir = Path.Combine(Path.GetTempPath(), "lolis_kernel_" + name + "_" + Guid.NewGuid().ToString("N").Substring(0, 6));
        Directory.CreateDirectory(dir);
        return dir;
    }

    // ---------------- 心跳 ----------------

    private static async Task KernelHeartbeat()
    {
        Console.WriteLine("[内核·心跳] 按节拍做事、一次性任务、出错隔离、异步不叠、快进");
        var t0 = new DateTime(2026, 12, 14, 10, 0, 0);
        var clock = new ManualClock(t0);
        var log = new MemoryLog();
        var hb = new Heartbeat(clock, log);
        var order = new List<string>();
        int every = 0, once = 0;
        hb.Ticking += b => order.Add("快照");
        hb.Every("每 10 秒", TimeSpan.FromSeconds(10), b => { every++; order.Add("任务"); });
        hb.At("一次", t0.AddSeconds(25), b => once++);
        var bad = hb.Every("会出错", TimeSpan.FromSeconds(5), b => throw new InvalidOperationException("坏了"));
        await hb.RunUntilAsync(t0.AddSeconds(35));
        Check(every == 3 && once == 1, "每 10 秒的跑了 3 次，一次性的只跑 1 次");
        Check(order.IndexOf("快照") < order.IndexOf("任务"), "每拍先刷快照再做任务");
        var badInfo = hb.Jobs.First(j => j.Name == "会出错");
        Check(badInfo.LastError == "坏了" && every == 3, "任务出错不影响别的任务，错误记下来");
        Check(log.Lines.Count(l => l.Contains("会出错")) == 3, "同一个任务连续出错只记前三次");
        bad.Dispose();
        Check(hb.Jobs.All(j => j.Name != "会出错") && hb.Jobs.All(j => j.Name != "一次"), "取消的和做完的一次性任务都不在列表里");

        // 电脑睡了一小时：醒来只补一次，不补一串
        int before = every;
        clock.Advance(TimeSpan.FromHours(1));
        hb.Tick();
        hb.Tick();
        Check(every == before + 1 && hb.Jobs.First(j => j.Name == "每 10 秒").NextRun == clock.Now.AddSeconds(10), "错过的不补做，从现在起按间隔排");

        // 异步任务：上一次没做完，这一次跳过
        var gate = new TaskCompletionSource<bool>();
        int started = 0;
        hb.EveryAsync("慢活", TimeSpan.FromSeconds(1), async b => { started++; await gate.Task; }, TimeSpan.FromSeconds(1));
        clock.Advance(TimeSpan.FromSeconds(1)); hb.Tick();
        clock.Advance(TimeSpan.FromSeconds(1)); hb.Tick();
        clock.Advance(TimeSpan.FromSeconds(1)); hb.Tick();
        Check(started == 1 && hb.Jobs.First(j => j.Name == "慢活").Running, "异步任务没做完时不再开新的");
        gate.SetResult(true);
        await Task.Delay(50);
        clock.Advance(TimeSpan.FromSeconds(1)); hb.Tick();
        Check(started == 2, "做完了下一拍照常");
        hb.Dispose();
        Check(hb.Jobs.Count == 0, "停掉心跳：任务全清");
    }

    // ---------------- 世界快照 ----------------

    private static void KernelWorld()
    {
        Console.WriteLine("[内核·世界] 「看得见」只有一个定义、拍快照出错沿用上一张");
        var now = new DateTime(2026, 12, 14, 10, 0, 0);
        Check(new WorldSnapshot { Presence = Presence.Here }.CanSee, "在电脑前：看得见");
        Check(!new WorldSnapshot { Presence = Presence.Here, Fullscreen = true }.CanSee, "全屏：看不见");
        Check(!new WorldSnapshot { Presence = Presence.Away }.CanSee && new WorldSnapshot { Presence = Presence.ScreenOff }.IsAway, "走开、熄屏：看不见、算不在");
        var clock = new ManualClock(now);
        var log = new MemoryLog();
        bool fail = false;
        var ws = new WorldState(t => fail ? throw new Exception("读不到 VPet") : new WorldSnapshot { Morale = 72, Presence = Presence.Away }, clock, log);
        var hb = new Heartbeat(clock);
        ws.Attach(hb);
        clock.Advance(TimeSpan.FromSeconds(1)); hb.Tick();
        Check(ws.Current.Morale == 72 && ws.Current.Now == clock.Now, "每拍刷新，时间是这一拍的");
        fail = true;
        clock.Advance(TimeSpan.FromSeconds(1)); hb.Tick();
        Check(ws.Current.Morale == 72 && ws.Current.Now == clock.Now && log.Contains("读不到 VPet"), "拍快照出错：沿用上一张，只更新时间");
    }

    // ---------------- 事件簿 ----------------

    private static void KernelJournal()
    {
        Console.WriteLine("[内核·事件簿] 按月追加、内存里留最近的、按时间段读、坏行跳过");
        string dir = KTemp("journal");
        var clock = new ManualClock(new DateTime(2026, 11, 30, 23, 50, 0));
        var book = new JournalBook(dir, clock);
        int heard = 0;
        book.Added += e => heard++;
        book.Add(JournalKinds.Patted, "摸头 · 心气 +2", new Dictionary<string, string> { ["delta"] = "2" });
        clock.Advance(TimeSpan.FromMinutes(20));   // 跨月
        book.Add(JournalKinds.ActivityStarted, "开始学习 · 学画画");
        book.Add(JournalKinds.Patted, "摸头 · 心气 +2");
        Check(File.Exists(Path.Combine(dir, "2026-11.jsonl")) && File.Exists(Path.Combine(dir, "2026-12.jsonl")), "按月分文件");
        Check(heard == 3 && book.Recent(10).Count == 3 && book.Recent(10, JournalKinds.Patted).Count == 2, "内存里有最近的，能按种类筛");
        File.AppendAllText(Path.Combine(dir, "2026-12.jsonl"), "{坏掉的一行\n", Encoding.UTF8);
        var again = new JournalBook(dir, clock);
        Check(again.Recent(10).Count == 3, "重开：读回最近的，坏行跳过");
        var range = again.Read(new DateTime(2026, 11, 30), new DateTime(2026, 12, 2));
        Check(range.Count == 3 && range[0].Get("delta") == "2" && range[1].Text == "开始学习 · 学画画", "跨月按时间段读，数据都在");
        Check(again.Read(new DateTime(2026, 12, 1), new DateTime(2026, 12, 2), e => e.Kind == JournalKinds.Patted).Count == 1, "读的时候能筛");
        try { Directory.Delete(dir, true); } catch { }
    }

    // ---------------- 账房 ----------------

    private static void KernelBudget()
    {
        Console.WriteLine("[内核·账房] 按档位的日上限、到了就拒、退回、凌晨 4 点换天、存盘");
        string dir = KTemp("budget");
        string path = Path.Combine(dir, "budget.json");
        var clock = new ManualClock(new DateTime(2026, 12, 14, 22, 0, 0));
        var settings = new BudgetSettings { Level = BudgetLevel.Thrifty };
        var log = new MemoryLog();
        var book = new BudgetBook(path, clock, () => settings, log);
        int exhausted = 0;
        book.Exhausted += k => exhausted++;
        Check(book.Cap(CostKind.Image) == 3 && BudgetBook.DefaultCap(BudgetLevel.Balanced, CostKind.Proactive) == 40 && BudgetBook.DefaultCap(BudgetLevel.Generous, CostKind.Side) == 0, "各档默认上限（尽兴档大多不限）");
        for (int i = 0; i < 3; i++) Check(book.TryUse(CostKind.Image, "学画画", out _), i == 0 ? "没到上限：放行" : null);
        Check(!book.TryUse(CostKind.Image, "学画画", out var why) && why.Contains("3 次") && exhausted == 1, "到上限：拒绝，说明原因");
        Check(!book.TryUse(CostKind.Image, "学画画", out _) && exhausted == 1 && log.Lines.Count(l => l.Contains("降级")) == 1, "同一天只提醒一次");
        book.Refund(CostKind.Image);
        Check(book.Remaining(CostKind.Image) == 1 && book.TryUse(CostKind.Image, "学画画", out _), "退回一次就又能用一次");
        settings.ImagePerDay = 5;
        Check(book.Cap(CostKind.Image) == 5 && book.Remaining(CostKind.Image) == 2, "细调里单独写的上限优先");
        book.Use(CostKind.Image, "学画画");
        book.Use(CostKind.Image, "学画画");
        OverBudgetException overEx = null;
        try { book.Use(CostKind.Image, "学画画"); } catch (OverBudgetException ex) { overEx = ex; }
        Check(overEx != null && overEx.Kind == CostKind.Image && overEx.Message.Contains("5 次") && book.Used(CostKind.Image) == 5, "Use：有额度就记上，没额度抛 OverBudgetException（不多记）");
        book.Refund(CostKind.Image); book.Refund(CostKind.Image);   // 还回去两次，后面接着测存盘
        var reopened = new BudgetBook(path, clock, () => settings);
        Check(reopened.Used(CostKind.Image) == 3, "计数存盘，重开还在");
        clock.Set(new DateTime(2026, 12, 15, 3, 30, 0));
        Check(reopened.Used(CostKind.Image) == 3, "凌晨 3 点半还算昨天");
        clock.Set(new DateTime(2026, 12, 15, 4, 1, 0));
        Check(reopened.Used(CostKind.Image) == 0, "过了 4 点换新的一天");
        settings.Level = BudgetLevel.Generous;
        Check(reopened.Remaining(CostKind.Side) == int.MaxValue, "不限的类别：剩余无限");
        try { Directory.Delete(dir, true); } catch { }
    }

    // ---------------- 设置 ----------------

    [SettingsSection("demo", "测试页", "测试卡", Summary = "测试用的一节")]
    [SettingPreset("频率", "少|适中|多", "gapMinutes=240,180,120; chance=0.3,0.35,0.5")]
    public sealed class KDemoSettings
    {
        [Setting("开关")] public bool Enabled { get; set; } = true;
        [Setting("间隔", Unit = "分钟", Min = 15, Max = 1440, Level = SettingLevel.Tune)] public double GapMinutes { get; set; } = 180;
        [Setting("几率", Min = 0, Max = 1, Level = SettingLevel.Tune)] public double Chance { get; set; } = 0.35;
        [Setting("每天最多", Min = 0, Max = 30, Order = -1)] public int MaxPerDay { get; set; } = 3;
        [Setting("来源", Options = "auto=能画就画|api=只用接口")] public string Source { get; set; } = "auto";
        [Setting("题材", Rows = 4, Level = SettingLevel.Lab)] public List<string> Themes { get; set; } = new List<string> { "窗外", "季节" };
        [Setting("档位", Options = "Thrifty=省钱|Balanced=平衡|Generous=尽兴")] public BudgetLevel Level { get; set; } = BudgetLevel.Balanced;
        [SettingGroup(Card = "子卡", Summary = "嵌套那组单独一张卡")] public KDemoInner Inner { get; set; } = new KDemoInner();
        public string NotASetting { get; set; } = "x";
    }

    public sealed class KDemoInner
    {
        [Setting("门槛", Min = 0, Max = 100)] public double Threshold { get; set; } = 30;
    }

    [SettingsSection("broken", "测试页", "坏卡")]
    [SettingPreset("坏档", "一|二", "noSuchKey=1,2")]
    public sealed class KBrokenSettings
    {
        [Setting("开关")] public bool Enabled { get; set; }
    }

    [SettingsSection("demo", "测试页", "抢键名")]
    public sealed class KClashSettings
    {
        [Setting("开关")] public bool Enabled { get; set; }
    }

    private static void KernelSettings()
    {
        Console.WriteLine("[内核·设置] 配置类自带说明、档位、默认值、上下限、热更新、只改认识的键");
        var d = SettingsCatalog.Describe<KDemoSettings>();
        Check(d.Key == "demo" && d.Page == "测试页" && d.Card == "测试卡" && d.Settings.Count == 8, "读出节和 8 项（没标的属性不算，嵌套的展开）");
        Check(d.Settings[0].Path == "maxPerDay" && d.Find("inner.threshold")?.Label == "门槛", "按 Order 排；嵌套键名点分");
        Check(d.Cards.Count == 2 && d.Cards[1].card == "子卡" && d.Find("inner.threshold")!.Card == "子卡" && d.Find("gapMinutes")!.Card == "测试卡" && d.Presets[0].Card == "测试卡", "嵌套组可以放到另一张卡上，档位默认在节自己的卡上");
        Check(d.Find("enabled")!.Kind == SettingKind.Bool && d.Find("gapMinutes")!.Kind == SettingKind.Number && d.Find("maxPerDay")!.Kind == SettingKind.Integer
            && d.Find("source")!.Kind == SettingKind.Choice && d.Find("themes")!.Kind == SettingKind.Lines && d.Find("level")!.Kind == SettingKind.Choice, "控件类型按属性类型认");
        Check(Equals(d.Find("gapMinutes")!.DefaultValue, 180.0) && d.Find("source")!.Options.Count == 2 && d.Find("source")!.Options[1].label == "只用接口", "默认值、下拉选项");
        var p = d.Presets.Single();
        var v = new KDemoSettings();
        Check(p.Levels.Length == 3 && p.Detect(v) == 2, "档位：代码默认是中间那档");
        p.Apply(v, 3);
        Check(v.GapMinutes == 120 && v.Chance == 0.5 && p.Detect(v) == 3, "拖到第 3 档：两项一起改");
        v.Chance = 0.42;
        Check(p.Detect(v) == 0, "改过细项、对不上任何一档：自定");
        bool threw = false;
        try { SettingsCatalog.Describe<KBrokenSettings>(); } catch (InvalidOperationException ex) { threw = ex.Message.Contains("noSuchKey"); }
        Check(threw, "档位里写了不存在的项：直接报错（在测试里就暴露）");

        // 守门：项目里所有标了 [SettingsSection] 的配置类都要能读出说明（档位里的键对得上、类型都支持），节名不能撞
        var real = typeof(Program).Assembly.GetTypes()
            .Where(ty => ty.GetCustomAttributes(typeof(SettingsSectionAttribute), false).Length > 0 && !ty.Name.StartsWith("K"))
            .ToList();
        var described = new List<SectionDescriptor>();
        foreach (var ty in real)
        {
            try { described.Add(SettingsCatalog.Describe(ty)); }
            catch (Exception ex) { Check(false, $"{ty.Name} 的设置说明有错：{ex.Message}"); }
        }
        Check(described.Count == real.Count && described.Count >= 4, $"项目里 {real.Count} 个配置类的设置说明都读得出来");
        Check(described.GroupBy(x => x.Key).All(g => g.Count() == 1), "各配置类的节名不重复");
        Check(described.SelectMany(x => x.Settings).All(x => !string.IsNullOrWhiteSpace(x.Label)), "每一项都有中文名");
        var companion = described.FirstOrDefault(x => x.Key == "companion");
        if (companion != null)
        {
            var defaults = Activator.CreateInstance(companion.Type);
            Check(companion.Presets.Count == 2 && companion.Presets.All(p => p.Detect(defaults) == 3), "陪伴的两根档位（黏人、敏感）：代码默认值正好是「平常」那档");
            Check(companion.Cards.Select(c => c.card).SequenceEqual(new[] { "主动搭话", "作息", "心气" }) && companion.Presets[1].Card == "心气", "陪伴一节分三张卡：找你说话、作息、心气");
        }
        var quests = described.FirstOrDefault(x => x.Key == "quests");
        if (quests != null)
            Check(quests.Presets.Count == 1 && quests.Presets[0].Detect(Activator.CreateInstance(quests.Type)) == 3, "委托频率五档：代码默认值正好是「适中」（和旧设置页一样）");
        var selfcare = SettingsCatalog.Describe(typeof(LolisChat.Features.Life.SelfCareConfig));
        Check(selfcare.Presets.Count == 1 && selfcare.Presets[0].Detect(new LolisChat.Features.Life.SelfCareConfig()) == 3
            && selfcare.Presets[0].Detect(new LolisChat.Features.Life.SelfCareConfig { RestMinMinutes = 2, RestMaxMinutes = 10 }) == 5, "工作频率五档：默认是「适中」，以前存下的 2~10 分钟正好是「很多」");

        string dir = KTemp("settings");
        string path = Path.Combine(dir, "settings.json");
        var clock = new ManualClock(new DateTime(2026, 12, 14, 10, 0, 0));
        var log = new MemoryLog();
        var store = new SettingsStore(path, clock, log);
        var demo = store.Section<KDemoSettings>();
        Check(demo.Value.GapMinutes == 180 && demo.Value.Themes.Count == 2 && demo.Value.Inner.Threshold == 30 && !File.Exists(path), "文件不存在：全是默认值，不急着写文件");
        threw = false;
        try { store.Section<KClashSettings>(); } catch (InvalidOperationException) { threw = true; }
        Check(threw, "两个类抢同一个节名：报错");

        File.WriteAllText(path, "{\n  // 手写的注释\n  \"demo\": { \"gapMinutes\": 99999, \"chance\": 0.5, \"unknownKey\": 7, \"Level\": \"Thrifty\", \"themes\": [\"雨\"], \"inner\": { \"threshold\": 80 } },\n  \"other\": { \"keep\": true },\n}", Encoding.UTF8);
        clock.Advance(TimeSpan.FromSeconds(3));
        KDemoSettings changed = null;
        demo.Changed += x => changed = x;
        var val = demo.Value;
        Check(val.GapMinutes == 1440 && log.Contains("超出范围"), "超出上限的值夹住并记日志");
        Check(val.Chance == 0.5 && val.Level == BudgetLevel.Thrifty && val.Themes.SequenceEqual(new[] { "雨" }) && val.Inner.Threshold == 80 && val.Enabled, "文件里写了的覆盖默认，没写的还是默认（键名不挑大小写、能带注释和多余逗号）");

        demo.Update(x => { x.MaxPerDay = 5; x.Level = BudgetLevel.Generous; });
        Check(changed != null && changed.MaxPerDay == 5 && demo.Value.MaxPerDay == 5, "Update：写回并通知");
        var json = JsonDocument.Parse(File.ReadAllText(path)).RootElement;
        Check(json.GetProperty("demo").GetProperty("unknownKey").GetInt32() == 7 && json.GetProperty("other").GetProperty("keep").GetBoolean()
            && json.GetProperty("demo").GetProperty("maxPerDay").GetInt32() == 5 && json.GetProperty("demo").GetProperty("level").GetString() == "Generous" && !json.GetProperty("demo").TryGetProperty("enabled", out _), "写回时只写变了的，不认识的键原样保留，枚举写成字符串");

        // 别人改了文件：隔一会儿就读到
        var text = File.ReadAllText(path).Replace("\"maxPerDay\": 5", "\"maxPerDay\": 9");
        File.WriteAllText(path, text, Encoding.UTF8);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(5));
        Check(demo.Value.MaxPerDay == 5, "两秒内不重读");
        clock.Advance(TimeSpan.FromSeconds(3));
        Check(demo.Value.MaxPerDay == 9 && changed.MaxPerDay == 9, "过一会儿重读，并通知");

        File.WriteAllText(path, "{ 坏掉了", Encoding.UTF8);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(10));
        clock.Advance(TimeSpan.FromSeconds(3));
        Check(demo.Value.MaxPerDay == 9 && log.Lines.Count(l => l.Contains("读不懂")) == 1, "文件坏了：沿用上一份，只记一次");
        clock.Advance(TimeSpan.FromSeconds(3));
        _ = demo.Value;
        Check(log.Lines.Count(l => l.Contains("读不懂")) == 1, "同一份坏文件不反复报");

        File.WriteAllText(path, "{ \"demo\": { \"gapMinutes\": 60, \"chance\": 0.9, \"enabled\": false } }", Encoding.UTF8);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(20));
        clock.Advance(TimeSpan.FromSeconds(3));
        demo.ResetToDefaults(SettingLevel.Tune);
        Check(demo.Value.GapMinutes == 180 && demo.Value.Chance == 0.35 && !demo.Value.Enabled, "只恢复细调这一层的默认值");

        // 迁移：旧配置文件整段收进一节（连没写设置说明的键）；已经有的不覆盖；大写键名可以改成驼峰
        string path2 = Path.Combine(dir, "settings2.json");
        var store2 = new SettingsStore(path2, clock, log);
        var demo2 = store2.Section<KDemoSettings>();
        int notified = 0;
        demo2.Changed += _ => notified++;
        Check(!store2.Has("demo"), "还没导入：没有这一节");
        var legacy = (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse("{\"gapMinutes\": 60, \"notASetting\": \"旧值\", \"inner\": {\"threshold\": 70}}");
        Check(store2.ImportSection("demo", legacy) && store2.Has("demo") && notified == 1, "导入：写进这一节，通知订阅的");
        Check(demo2.Value.GapMinutes == 60 && demo2.Value.NotASetting == "旧值" && demo2.Value.Inner.Threshold == 70, "导入后读得到，没写设置说明的键也在");
        Check(!store2.ImportSection("demo", (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse("{\"gapMinutes\": 999}")) && demo2.Value.GapMinutes == 60, "已经有这一节：不覆盖");
        demo2.Update(x => x.MaxPerDay = 7);
        Check(demo2.Value.NotASetting == "旧值" && demo2.Value.MaxPerDay == 7, "设置页改认识的键：没写说明的键照样留着");
        store2.PatchSection("demo", new Dictionary<string, System.Text.Json.Nodes.JsonNode> { ["notASetting"] = "新值", ["inner.threshold"] = 40 });
        Check(demo2.Value.NotASetting == "新值" && demo2.Value.Inner.Threshold == 40 && demo2.Value.MaxPerDay == 7, "按路径改几项（没写说明的键也能改），别的不动");
        var raw = store2.ReadSection("demo");
        raw["gapMinutes"] = 1;
        Check(demo2.Value.GapMinutes == 60, "读出来的原始 JSON 是副本，改了不影响");
        store2.ImportSection("inner", (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse("{\"CoreChars\": 3000, \"Nested\": {\"InnerKey\": 1}}"), camelCaseKeys: true);
        var imported = store2.ReadSection("inner");
        Check(imported["coreChars"]?.GetValue<int>() == 3000 && imported["nested"]?["innerKey"]?.GetValue<int>() == 1 && imported["CoreChars"] == null, "大写开头的键名改成驼峰（旧 config.json）");
        try { Directory.Delete(dir, true); } catch { }
    }

    // ---------------- 数据仓 ----------------

    private static void KernelStorage()
    {
        Console.WriteLine("[内核·数据仓] 布局、版本、备份轮换、旧布局迁移（计划、报告、照做）");
        string root = KTemp("data");
        var clock = new ManualClock(new DateTime(2026, 12, 14, 10, 0, 0));
        var layout = new DataLayout(root);
        Check(layout.DetectVersion() == 0, "空目录：版本 0");
        void Put(string rel, string text) { string p = Path.Combine(root, rel); Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllText(p, text, Encoding.UTF8); }
        Put("config.json", "{}");
        Put("history.json", "[1,2,3]");
        Put("persona.txt", "人设");
        Put("proactive.json", "{\"enabled\":true}");
        Put("quests.json", "{\"quick\":false}");
        Put("bubble.json.bak1213", "旧");
        Put("memory_patch.json.20261202-173911.applied", "用过的补丁");
        Put("say.flag", "调试");
        Put("timeline.json", "[{\"at\":\"2026-12-13T15:06:07+08:00\",\"kind\":\"up\",\"text\":\"摸身体 · 心气 +2\",\"image\":null},{\"at\":\"2026-12-13T16:00:00+08:00\",\"kind\":\"paint\",\"text\":\"画作完成\",\"image\":\"C:\\\\x.png\"}]");
        Put(@"chat_archive\chat_2026-12.jsonl", "{}");
        Put(@"usage\usage-20261214.jsonl", "{}");
        Put(@"settings_preview\a.png", "png");
        Put("log.txt", "日志");
        Put("weird.dat", "?");
        Check(layout.DetectVersion() == 1, "根目录有 config.json：旧布局（版本 1）");

        var plan = LegacyLayout.Plan(root);
        LegacyAction A(string name) => plan.First(i => i.Source == name).Action;
        Check(A("persona.txt") == LegacyAction.Move && A("config.json") == LegacyAction.Move && A("proactive.json") == LegacyAction.Settings
            && A("timeline.json") == LegacyAction.Journal && A("bubble.json.bak1213") == LegacyAction.Archive && A("memory_patch.json.20261202-173911.applied") == LegacyAction.Archive
            && A("say.flag") == LegacyAction.Drop && A("settings_preview") == LegacyAction.Drop && A("chat_archive") == LegacyAction.Move && A("weird.dat") == LegacyAction.Unknown, "迁移计划：每个文件的去处");
        string report = LegacyLayout.Report(plan);
        Check(report.Contains("不认识，留在原处") && report.Contains("weird.dat") && report.Contains("转成事件簿"), "报告列出每一项，不认识的单独标出");

        var log = new MemoryLog();
        var backups = new BackupKeeper(layout.BackupsDir, clock, log, keep: 2);
        string converted = null;
        var backup = LegacyLayout.Apply(root, plan, layout, backups, clock, log, new Dictionary<string, Action<string>> { ["quests"] = text => converted = text });
        Check(File.Exists(Path.Combine(backup, "history.json")) && File.Exists(Path.Combine(backup, "persona.txt")) && !File.Exists(Path.Combine(backup, "log.txt")), "先整份备份（日志不备）");
        Check(File.ReadAllText(Path.Combine(root, @"persona\persona.txt")) == "人设" && File.Exists(Path.Combine(root, @"chats\history.json"))
            && File.Exists(Path.Combine(root, @"chats\archive\chat_2026-12.jsonl")) && File.Exists(Path.Combine(root, @"logs\usage\usage-20261214.jsonl"))
            && File.Exists(Path.Combine(root, @"connections\config.json")) && File.Exists(Path.Combine(root, @"logs\log.txt")), "文件和文件夹搬到新位置");
        Check(converted == "{\"quick\":false}" && File.Exists(Path.Combine(root, @"backups\legacy-v1\settings\quests.json")) && File.Exists(Path.Combine(root, @"backups\legacy-v1\settings\proactive.json")),
            "有转换器的旧配置转进设置，没有的先收进备份区等功能搬家");
        var journal = new JournalBook(layout.JournalDir, clock);
        var chips = journal.Read(new DateTime(2026, 12, 1), new DateTime(2026, 12, 31));
        Check(chips.Count == 2 && chips[0].Kind == "note.up" && chips[1].Kind == "note.paint" && chips[1].Get("image") == "C:\\x.png", "聊天记录小标签转成事件簿（note.样式）");
        Check(!File.Exists(Path.Combine(root, "say.flag")) && !Directory.Exists(Path.Combine(root, "settings_preview")) && File.Exists(Path.Combine(root, "weird.dat"))
            && File.Exists(Path.Combine(root, @"backups\legacy-v1\bubble.json.bak1213")), "调试残留删掉、旧备份收起来、不认识的原地不动");
        Check(layout.DetectVersion() == 2 && LegacyLayout.Plan(root).All(i => i.Action == LegacyAction.Unknown), "迁移完是版本 2，再看一遍只剩不认识的");

        clock.Advance(TimeSpan.FromMinutes(1)); backups.Snapshot(root, "第二份");
        clock.Advance(TimeSpan.FromMinutes(1)); backups.Snapshot(root, "第三份");
        clock.Advance(TimeSpan.FromMinutes(1)); backups.Snapshot(root, "第四份");
        var kept = backups.List();
        Check(kept.Count == 3 && kept[0].Contains("第四份") && kept[1].Contains("第三份") && kept.Any(k => k.EndsWith("-keep")), "备份只留最新的几份；迁移前那份钉住不删");
        Check(Directory.Exists(Path.Combine(root, @"backups\legacy-v1")), "收进备份区的旧文件不参与轮换");
        try { Directory.Delete(root, true); } catch { }
    }

    // ---------------- 开口仲裁 ----------------

    private sealed class KSpeaker : ISpeaker
    {
        public readonly List<SpokenLine> Lines = new List<SpokenLine>();
        public SpeakResult Speak(SpokenLine line) { lock (Lines) Lines.Add(line); return SpeakResult.Ok; }
    }

    private static Utterance KSay(string source, string text, int priority = VoicePriority.Normal, Action<string> dropped = null, bool quiet = false, bool busy = false, bool needsPresence = true, DateTime? expires = null, string key = null, bool dropOnUser = false) =>
        new Utterance(source, _ => Task.FromResult<SpokenLine>(text == null ? null : new SpokenLine(text)))
        {
            Key = key ?? source, Priority = priority, Dropped = dropped, AllowInQuiet = quiet, AllowWhileBusy = busy, NeedsPresence = needsPresence, Expires = expires, DropWhenUserSpeaks = dropOnUser,
        };

    private static async Task KernelVoice()
    {
        Console.WriteLine("[内核·开口仲裁] 一次一句、优先级、全局间隔、看不见先等、安静时段、过期作废、去重");
        var t0 = new DateTime(2026, 12, 14, 10, 0, 0);
        var clock = new ManualClock(t0);
        var speaker = new KSpeaker();
        var rules = new VoiceRules();
        var log = new MemoryLog();
        var voice = new VoiceArbiter(speaker, clock, () => rules, log);
        WorldSnapshot W(Action<WorldSnapshot> _ = null) => new WorldSnapshot { Now = clock.Now };
        async Task Step(WorldSnapshot w) { var t = voice.Tick(w); if (t != null) await t; }

        voice.Offer(KSay("嘀咕", "哼哼", VoicePriority.Mutter));
        voice.Offer(KSay("报喜", "做到啦", VoicePriority.High));
        await Step(W());
        Check(speaker.Lines.Count == 1 && speaker.Lines[0].Text == "做到啦", "优先级高的先说，一拍只说一句");
        await Step(W());
        Check(speaker.Lines.Count == 1 && voice.Pending(W()).Single().Waiting == "离上一句太近", "离上一句太近：先等");
        clock.Advance(TimeSpan.FromSeconds(46));
        await Step(W());
        Check(speaker.Lines.Count == 2 && speaker.Lines[1].Text == "哼哼", "过了间隔就说");

        voice.Offer(KSay("委托", "摸摸我嘛"));
        clock.Advance(TimeSpan.FromSeconds(60));
        await Step(new WorldSnapshot { Now = clock.Now, Fullscreen = true });
        Check(speaker.Lines.Count == 2 && voice.Pending(new WorldSnapshot { Now = clock.Now, Fullscreen = true }).Single().Waiting == "他在全屏", "他全屏：先等，并说明在等什么");
        await Step(new WorldSnapshot { Now = clock.Now, QuietHours = true });
        Check(speaker.Lines.Count == 2, "安静时段：先等");
        await Step(new WorldSnapshot { Now = clock.Now, UserEngaged = true });
        Check(speaker.Lines.Count == 2, "他正在跟她说话：先等");
        await Step(W());
        Check(speaker.Lines.Count == 3 && speaker.Lines[2].Text == "摸摸我嘛", "条件都满足了就说");

        voice.Offer(KSay("线路", "断网了", VoicePriority.Urgent, quiet: true, busy: true));
        await Step(new WorldSnapshot { Now = clock.Now, QuietHours = true, UserEngaged = true });
        Check(speaker.Lines.Count == 4 && speaker.Lines[3].Text == "断网了", "紧急的不等间隔、可以在安静时段和他说话时插进来");

        string why = null;
        voice.Offer(KSay("随口", "过期了", dropped: r => why = r, expires: clock.Now.AddMinutes(1)));
        clock.Advance(TimeSpan.FromMinutes(2));
        await Step(new WorldSnapshot { Now = clock.Now, Presence = Presence.Away });
        Check(why != null && why.Contains("过期") && voice.Pending(W()).Count == 0, "过期了还没说：作废并告诉来源");

        voice.Offer(KSay("委托", "第一版", key: "quest:1"));
        voice.Offer(KSay("委托", "第二版", key: "quest:1"));
        Check(voice.Pending(W()).Count == 1, "同一个键只留最新的");
        await Step(W());
        Check(speaker.Lines.Last().Text == "第二版", "说的是最新那版");

        clock.Advance(TimeSpan.FromMinutes(1));
        string silent = null;
        voice.Offer(KSay("嘀咕", null, dropped: r => silent = r));
        await Step(W());
        Check(silent != null && silent.Contains("没说出口") && voice.Composing == null, "想了想不说：作废，让出发言权");

        voice.Offer(KSay("搭话", "在吗", dropOnUser: true));
        voice.UserSpoke();
        Check(voice.Pending(W()).Count == 0, "他开口了：这类候选作废");
        Check(log.Lines.Count(l => l.StartsWith("开口：")) >= 6, "每次说了、没说都写进开口日志");
    }

    // ---------------- 灵感服务 ----------------

    private sealed class KModel : IChatModel
    {
        public readonly List<IReadOnlyList<ChatMessage>> Calls = new List<IReadOnlyList<ChatMessage>>();
        public readonly List<ModelOptions> Options = new List<ModelOptions>();
        public Func<ModelReply> Next = () => new ModelReply { Ok = true, Text = "[闪亮]「好呀，我们去散步吧」" };
        public string Rest;
        public bool Sent = true;
        public string Resting => Rest;
        public Task<ModelReply> CompleteAsync(IReadOnlyList<ChatMessage> messages, ModelOptions options, CancellationToken ct)
        {
            Calls.Add(messages);
            Options.Add(options);
            if (Sent && !ct.IsCancellationRequested) options.OnSent?.Invoke();
            return Task.FromResult(Next());
        }
    }

    private static async Task KernelMuse()
    {
        Console.WriteLine("[内核·灵感] 拼上下文（默认不带聊天）、先问账房、拆表情、认不出声");
        var clock = new ManualClock(new DateTime(2026, 12, 14, 10, 0, 0));
        var settings = new BudgetSettings { SidePerDay = 3 };
        var budget = new BudgetBook(null, clock, () => settings);
        var model = new KModel();
        var ctx = new MuseContext { Persona = "人设全文", StateLine = "［实况 12-14 10:00］", RecentChat = new[] { "主人：今天吃了火锅", "我：好馋" } };
        var rules = new MuseVoiceRules
        {
            MoodRule = _ => "（表情规则）",
            ParseMood = s => s.StartsWith("[闪亮]") ? ("闪亮", s.Substring(4)) : ((string)null, s),
            IsSilent = s => s == "嗯" || s == "……",
        };
        var muse = new MuseService(model, budget, _ => ctx, rules);

        var r = await muse.AskAsync(new MuseRequest("quest", "想要他摸摸头"));
        var sys = model.Calls[0][0].Content;
        var user = model.Calls[0][1].Content;
        Check(r.Ok && r.Mood == "闪亮" && r.Text == "好呀，我们去散步吧" && !r.Silent, "拆出表情、去掉整段引号");
        Check(sys.StartsWith("人设全文") && sys.Contains("【这一句】") && sys.Contains("（表情规则）"), "system：人设 + 交什么样子 + 表情规则");
        Check(user.Contains("［实况") && user.EndsWith("想要他摸摸头") && !user.Contains("火锅"), "user：实况 + 指令，默认不带最近聊天（免得被带偏）");

        await muse.AskAsync(new MuseRequest("chat-reply", "接一句") { RecentChat = 1, Shape = MuseShape.Text, AllowMood = false, WithPersona = false });
        var second = model.Calls[1];
        Check(second[1].Content.Contains("我：好馋") && !second[1].Content.Contains("火锅") && second[0].Content.StartsWith(MuseService.DefaultPersona)
            && !second[0].Content.Contains("（表情规则）") && second[0].Content.Contains("正文"), "要带几句就带最近几句；不带人设用默认一句；不让用表情就不给规则");

        model.Next = () => new ModelReply { Ok = true, Text = "嗯" };
        var quiet = await muse.AskAsync(new MuseRequest("monologue", "嘀咕一句"));
        Check(quiet.Ok && quiet.Silent, "她回「嗯」：算不出声");

        var over = await muse.AskAsync(new MuseRequest("quest", "再来一句"));
        Check(!over.Ok && over.OverBudget && model.Calls.Count == 3, "预算用完：不调模型，告诉调用方");

        settings.SidePerDay = 10;
        model.Next = () => ModelReply.Fail("接口 500");
        var failed = await muse.AskAsync(new MuseRequest("quest", "又一句"));
        Check(!failed.Ok && failed.Error == "接口 500" && !failed.OverBudget, "接口出错：放进返回值，不抛异常");
        model.Next = () => throw new OperationCanceledException();
        int usedBefore = budget.Used(CostKind.Side);
        var slow = await muse.AskAsync(new MuseRequest("quest", "又一句"));
        var gone = await muse.AskAsync(new MuseRequest("quest", "又一句"), new CancellationToken(true));
        Check(slow.Error == "接口超时没回" && gone.Error == "取消了" && budget.Used(CostKind.Side) == usedBefore + 1, "接口超时和自己取消分得开：超时算用过一次，取消的还回去");
        model.Next = () => ModelReply.Fail("接口 500");
        Check(model.Options.All(o => !o.Thinking) && model.Options[0].Tag == "quest", "旁路请求一律不开思考，记账标签是用途");
        Check(r.StateLine == "［实况 12-14 10:00］", "回给调用方这次带的实况行（补进历史时用同一行）");
        // 嘀咕：不带工具、不带整段历史和记忆，只给人设、最近几句、实况、提示
        var realMuse = new MuseService(model, budget, _ => ctx, new MuseVoiceRules { MoodRule = _ => LolisChat.Core.MoodTag.Rule });
        var mutter = realMuse.Build(new MuseRequest("monologue", "（嘀咕提示）") { Shape = MuseShape.Mutter, RecentChat = 8 }, ctx);
        var (muSystem, muUser) = SidePlain("人设全文", "\n\n【这一句】你在自己嘀咕，不是对他说话。只输出那一句话本身，不加引号、不解释。" + LolisChat.Core.MoodTag.Rule, ctx.StateLine, ctx.RecentChat, "（嘀咕提示）");
        Check(mutter[0].Content == muSystem && mutter[1].Content.Replace("\r", "") == muUser, "嘀咕的请求逐字是什么样");
        Check(MuseService.Unquote("「A」和「B」") == "「A」和「B」" && MuseService.Unquote("\"好\"") == "好" && MuseService.Unquote("“好”") == "好", "只去掉整段外面包着的引号");

        // 办事：自己的规矩原样放、指令不修剪、回复原样给；照样记账、过预算
        int before = model.Calls.Count;
        model.Next = () => new ModelReply { Ok = true, Text = " [闪亮]「学书法」 " };
        var errand = await muse.AskAsync(MuseRequest.Errand("selfcare", "（挑活规矩）", "（时间和心情）\n", 200));
        var em = model.Calls[before];
        Check(errand.Ok && errand.Text == "[闪亮]「学书法」" && errand.Mood == null && !errand.Silent, "办事的回复原样给（只去首尾空白，不拆表情、不去引号）");
        Check(em[0].Content == "（挑活规矩）" && em[1].Content == "（时间和心情）\n" && model.Options[before].MaxTokens == 200 && model.Options[before].Tag == "selfcare",
            "办事的请求：system 就是自己写的规矩，user 就是指令原样，不带人设、实况、聊天");
        var withPersona = muse.Build(MuseRequest.Errand("research", "\n\n【这一次】做功课", "选个题", 200, withPersona: true), ctx);
        Check(withPersona[0].Content == "人设全文\n\n【这一次】做功课", "要人设的办事：规矩接在人设后面");
        var noPersona = muse.Build(MuseRequest.Errand("research", "\n\n【这一次】做功课", "选个题", 200, withPersona: true), new MuseContext());
        Check(noPersona[0].Content == MuseService.DefaultPersona + "\n\n【这一次】做功课", "人设文件读不到：用默认一句");
        settings.SidePerDay = budget.Used(CostKind.Side);
        var errandOver = await muse.AskAsync(MuseRequest.Errand("paint", "（构思规矩）", "想画什么", 400));
        Check(!errandOver.Ok && errandOver.OverBudget, "办事也过预算");
        settings.SidePerDay = 0;
        int k = model.Options.Count;
        await muse.AskAsync(new MuseRequest("diary", "写日记") { System = "（日记规矩）", WithPersona = false, WithState = false, AllowMood = false, Thinking = true, MaxTokens = 0 });
        Check(model.Options[k].Thinking && model.Options[k].MaxTokens == 0 && model.Options[k].Tag == "diary", "个别请求可以要「想一想」、输出上限跟聊天走（日记）");
    }

    // ---------------- 展台 ----------------

    private static async Task KernelShowcase()
    {
        Console.WriteLine("[内核·展台] 作品排队存盘、他看得见才举、举过就拿掉、等太久不举");
        string dir = KTemp("showcase");
        string path = Path.Combine(dir, "showcase.json");
        var clock = new ManualClock(new DateTime(2026, 12, 14, 10, 0, 0));
        var speaker = new KSpeaker();
        var voice = new VoiceArbiter(speaker, clock, () => new VoiceRules { MinGapSeconds = 0 });
        var show = new ShowcaseQueue(path, clock);
        Exhibit shown = null;
        show.Shown += e => shown = e;
        show.Add(new Exhibit { Kind = "picture", Title = "雪夜", Caption = "画好啦～雪夜", File = @"C:\画\雪夜.png" });
        var reopened = new ShowcaseQueue(path, clock);
        Check(reopened.Waiting.Count == 1 && reopened.Waiting[0].ExpiresAt == clock.Now.AddHours(6), "队列存盘：重启还在，默认等 6 小时");

        SpokenLine ToLine(Exhibit e) => new SpokenLine(e.Caption) { ImagePath = e.IsPicture ? e.File : null, Mood = "闪亮" };
        show.OfferTo(voice, ToLine);
        show.OfferTo(voice, ToLine);
        var away = new WorldSnapshot { Now = clock.Now, Presence = Presence.Away };
        Check(voice.Pending(away).Count == 1 && voice.Pending(away)[0].Waiting == "他不在电脑前", "交给仲裁一次（不重复交），他不在就等");
        Check(voice.Pending(new WorldSnapshot { Now = clock.Now, QuietHours = true })[0].Waiting == null, "安静时段也举（作品是等着他看的）");
        var t = voice.Tick(new WorldSnapshot { Now = clock.Now });
        if (t != null) await t;
        Check(speaker.Lines.Single().ImagePath == @"C:\画\雪夜.png" && shown?.Title == "雪夜" && show.Waiting.Count == 0, "他在了：带图举出来，从队列拿掉");
        Check(new ShowcaseQueue(path, clock).Waiting.Count == 0, "举过的不会重启后再举");

        var spaced = new VoiceArbiter(speaker, clock, () => new VoiceRules { MinGapSeconds = 45 });
        async Task<bool> Say(DateTime at)
        {
            clock.Set(at);
            spaced.Offer(new Utterance("试", _ => Task.FromResult<SpokenLine>(new SpokenLine("嗯"))) { Key = "t" });
            if (spaced.Tick(new WorldSnapshot { Now = at }) is not { } speaking) return false;
            await speaking;
            return true;
        }
        var noon = clock.Now;
        Check(await Say(noon) && !await Say(noon.AddSeconds(30)) && await Say(noon.AddHours(-3)), "离上一句太近先等；时钟往回拨过的不算近，不会一直不出声");
        clock.Set(noon);

        show.Add(new Exhibit { Kind = "research", Title = "被子的味道", Caption = "研究完啦" });
        clock.Advance(TimeSpan.FromHours(7));
        show.OfferTo(voice, ToLine);
        Check(show.Waiting.Count == 0, "等太久他没回来：不举了");
        try { Directory.Delete(dir, true); } catch { }
    }

    // ---------------- 调试台 ----------------

    private static async Task KernelConsole()
    {
        Console.WriteLine("[内核·调试台] 登记命令、引号参数、出错不崩、命令文件");
        var log = new MemoryLog();
        var console = new DebugConsole(log);
        console.Register("说", "说 <一句话>：让她说一句", args => "说了：" + string.Join(" ", args));
        console.Register("坏", "坏：总是出错", _ => throw new InvalidOperationException("故意的"));
        Check(await console.RunAsync("说 \"你好 呀\" 喵") == "说了：你好 呀 喵", "双引号里的空格算一个参数");
        Check((await console.RunAsync("飞")).Contains("没有「飞」") && (await console.RunAsync("飞")).Contains("说 <一句话>"), "不认识的命令：列出所有命令");
        Check((await console.RunAsync("坏")).Contains("故意的") && log.Contains("出错"), "命令出错：写进结果和日志，不崩");
        Check(DebugConsole.Split("  a  \"b c\"  ").SequenceEqual(new[] { "a", "b c" }), "切参数");

        string dir = KTemp("console");
        var clock = new ManualClock(new DateTime(2026, 12, 14, 10, 0, 0));
        var hb = new Heartbeat(clock);
        string cmd = Path.Combine(dir, "debug.cmd"), output = Path.Combine(dir, "debug.out");
        console.AttachFile(hb, cmd, output);
        File.WriteAllText(cmd, "# 注释不执行\n说 早上好\n", new UTF8Encoding(false));
        await hb.RunUntilAsync(clock.Now.AddSeconds(3));
        string result = File.Exists(output) ? File.ReadAllText(output) : "";
        Check(!File.Exists(cmd) && result.Contains("说了：早上好") && !result.Contains("注释"), "命令文件：执行完删掉，结果追加到 debug.out");
        hb.Dispose();
        try { Directory.Delete(dir, true); } catch { }
    }
}
