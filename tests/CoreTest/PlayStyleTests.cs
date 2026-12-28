using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using LolisChat.Plugin;
using LolisChat.Features.Bond;
using LolisChat.Features.Companion;
using LolisChat.Features.Life;
using LolisChat.Kernel;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.Time;

/// <summary>一键换玩法：省钱 / 陪伴 / 热闹。改的是哪几项、写不进去时一项都不变、撤销回原样。界面在 PluginRig panel 里看。</summary>
internal static partial class Program
{
    private const int Thrifty = 0, Company = 1, Lively = 2;

    private static void PlayStyleTests()
    {
        var table = PlayStyles.All;
        string dir = KTemp("playstyle");
        string path = Path.Combine(dir, "settings.json");
        var clock = new ManualClock(new DateTime(2026, 12, 23, 18, 0, 0));
        SettingsStore Open() => new SettingsStore(path, clock, new MemoryLog());
        void Put(string json) { File.WriteAllText(path, json, new UTF8Encoding(false)); File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(-5)); }
        void Wear(SettingsStore s, SettingsHistory h, int style) => h.Apply("玩法 → " + table.Styles[style].Name, table.Changes(style, s.Section).Select(c => (c.Source, c.Values)).ToArray());
        string List(IEnumerable<PlayStyleChange> c) => string.Join("；", c.Select(x => $"{x.Label} {x.From}→{x.To}"));

        Console.WriteLine("[玩法] 表和要改的清单");
        var store = Open();
        Check(string.Join("|", table.Styles.Select(s => s.Name)) == "省钱|陪伴|热闹" && table.Current(store.Section) == Company, "刚装上就是「陪伴」");
        Check(table.Changes(Company, store.Section).Count == 0, "…换成它一项都不用改");
        Check(!table.Changes(Thrifty, store.Section).Any(c => c.Label == "她的画"), "她的画没让模型画：省钱不用管它");
        store.Section<PaintConfig>().Update(c => c.Source = PaintSource.Own);
        Check(!table.Changes(Thrifty, store.Section).Any(c => c.Label == "她的画"), "…用仓库里的不花钱，也不动");
        store.Section<PaintConfig>().Update(c => c.Source = PaintSource.Model);
        var list = table.Changes(Thrifty, store.Section);
        Check(list.Select(c => c.Label).SequenceEqual(new[] { "预算档位", "黏人程度", "委托频率", "自理程度", "问她想干什么的比例", "她的画", "你点名就画" }), "省钱：预算、黏人、委托、自理、三样会花钱的（研究本来就关着，不列）：" + List(list));
        Check(list.Single(c => c.Label == "黏人程度") is { From: "平常", To: "有点独立" } && list.Single(c => c.Label == "委托频率") is { From: "适中", To: "少" }
            && list.Single(c => c.Label == "预算档位") is { From: "平衡", To: "省钱" }, "档位写档名，不写一串数");
        Check(!list.Any(c => c.Label.Contains("嘀咕")), "省钱不降嘀咕：降了搭话变多，反而更贵");

        Console.WriteLine("[玩法] 套用、来回换");
        Put("{ \"paint\": { \"source\": \"api\" }, \"quests\": { \"enabled\": true, \"quickMaxPerDay\": 4 }, \"companion\": { \"monologue\": { \"minGapMinutes\": 77 } } }");
        store = Open();
        Check(table.Current(store.Section) == -1 && table.Changes(Company, store.Section).Single(c => c.Label == "委托频率").From == "自定", "细调过：哪套都不是，档位写「自定」");
        string original = File.ReadAllText(path);
        var history = new SettingsHistory();
        int told = 0;
        store.Section(typeof(QuestConfig)).Changed += () => told++;
        Wear(store, history, Thrifty);
        Check(table.Current(store.Section) == Thrifty && File.ReadAllText(path + ".bak") == original && told == 1, "五节一起改，只写了一次盘（上一版备份就是改之前那份），每节通知一次");
        Check(store.Section<BudgetSettings>().Value.Level == BudgetLevel.Thrifty && store.Section<PaintConfig>().Value.Source == PaintSource.None && !store.Section<PaintConfig>().Value.OnRequest
            && store.Section<SelfCareConfig>().Value.ModelPickChance == 0 && store.Section<ProactiveConfig>().Value.Drive.Threshold == 42, "值都对");
        Check(store.Section<ProactiveConfig>().Value.Monologue.MinGapMinutes == 77, "没提到的键不碰");
        Check(table.StillOff(Thrifty, store.Section).Count == 0 && table.StillOff(Lively, store.Section).Count == 4, "换到别的之前：说得出哪四样会花钱的还关着");
        Wear(store, history, Lively);
        Check(table.Current(store.Section) == Lively && store.Section<PaintConfig>().Value.Source == PaintSource.None && store.Section<SelfCareConfig>().Value.ModelPickChance == 0 && !store.Section<OutputsConfig>().Value.Enabled,
            "热闹：会花钱的开关不替他打开");
        Check(store.Section<ProactiveConfig>().Value.Monologue.ChanceHigh == 0.8 && store.Section<ProactiveConfig>().Value.Drive.Threshold == 22, "…黏人一档，嘀咕多些");
        Wear(store, history, Company);
        var left = store.ReadSection("companion");
        Check(table.Current(store.Section) == Company && left["drive"]?["threshold"] == null && left["monologue"]?["chanceHigh"] == null && left["monologue"]?["minGapMinutes"] != null
            && store.ReadSection("quests")["quickMaxPerDay"] == null && store.ReadSection("budget")["level"] == null, "回到陪伴：和默认一样的不写死在文件里，不留上一套的尾巴");
        Check(history.Undo() == "玩法 → 陪伴" && table.Current(store.Section) == Lively && history.Undo() == "玩法 → 热闹" && table.Current(store.Section) == Thrifty, "一步一步撤销");
        history.Undo();
        Check(JsonNode.DeepEquals(Trim(store.Snapshot()), Trim(JsonNode.Parse(original))), "撤销到头：和原来写的一样：" + store.Snapshot().ToJsonString());

        Console.WriteLine("[玩法] 文件被占着");
        Put(original);
        store = Open();
        history = new SettingsHistory();
        history.Set(store.Section(typeof(BudgetSettings)), SettingsCatalog.Describe<BudgetSettings>().Find("level"), BudgetLevel.Generous);
        string before = File.ReadAllText(path);
        bool Refused(Action go) { using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { try { go(); return false; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; } } }
        Check(Refused(() => Wear(store, history, Thrifty)) && File.ReadAllText(path) == before && history.Count == 1 && history.Last == "预算档位 → 尽兴", "写不进去：一节都没变，也不多一条撤销记录");
        Check(store.Section<BudgetSettings>().Value.Level == BudgetLevel.Generous && store.Section<ProactiveConfig>().Value.Drive.Threshold == 30 && store.Section<PaintConfig>().Value.Source == PaintSource.Model, "…内存里也没变");
        store.Section<PaintConfig>().Update(c => c.AskIdea = false);
        var again = Open();
        Check(again.Section<ProactiveConfig>().Value.Drive.Threshold == 30 && again.Section<PaintConfig>().Value.Source == PaintSource.Model && !again.Section<PaintConfig>().Value.AskIdea, "…接着存别的、重启：没写成的那次不会冒出来");
        Wear(store, history, Thrifty);
        Check(Refused(() => history.Undo()) && history.Count == 2 && table.Current(store.Section) == Thrifty, "撤销写不进去：还是省钱，记录还在");
        Check(history.Undo() == "玩法 → 省钱" && store.Section<BudgetSettings>().Value.Level == BudgetLevel.Generous && store.Section<PaintConfig>().Value.Source == PaintSource.Model, "…再点一次就撤销了（没写成的那次不算「后来又改过」）");
        try { Directory.Delete(dir, true); } catch { }

        Console.WriteLine("[玩法] 表写错了当场就知道");
        bool Throws(Action go) { try { go(); return false; } catch (ArgumentException) { return true; } }
        var two = new[] { new PlayStyle("甲", ""), new PlayStyle("乙", "") };
        Check(Throws(() => new PlayStyleTable(two).Value<BudgetSettings>("没有这项", null, null)) && Throws(() => new PlayStyleTable(two).Level<ProactiveConfig>("黏人程度", 1, 6))
            && Throws(() => new PlayStyleTable(two).Level<ProactiveConfig>("没有这根", 1, 1)) && Throws(() => new PlayStyleTable(two).Value<BudgetSettings>("level", (object)null))
            && Throws(() => new PlayStyleTable(two).OffIn<PaintConfig>("丙", "onRequest")) && Throws(() => new PlayStyleTable(two).OffIn<PaintConfig>("甲", "source"))
            && Throws(() => new PlayStyleTable(two).Level<ProactiveConfig>("黏人程度", 1, 2).Value<ProactiveConfig>("drive.threshold", 1, 2)), "没有的键、档位、名字，少给一套，同一项写两遍：都不让建");
    }

    /// <summary>空的节不算差别（撤销后会留一个空壳）。</summary>
    private static JsonNode Trim(JsonNode n)
    {
        if (n is not JsonObject o) return n?.DeepClone();
        var r = new JsonObject();
        foreach (var kv in o) { var v = Trim(kv.Value); if (v is not JsonObject { Count: 0 }) r[kv.Key] = v; }
        return r;
    }
}
