#nullable enable
using System;
using System.Linq;
using LolisChat.Kernel.Settings;
using LolisChat.Plugin;

/// <summary>「哪一项在什么情形下停着」那张表：写的项都真有，说明够短，几样情形叠在一起时先说全停的。</summary>
internal static partial class Program
{
    private static void LimitTests()
    {
        Console.WriteLine("[停着的功能] 菜单和设置页照着标的那张表");
        var sections = typeof(Limits).Assembly.GetTypes().Where(t => t.Namespace?.StartsWith("LolisChat.") == true && t.IsDefined(typeof(SettingsSectionAttribute), false)).Select(SettingsCatalog.Describe).ToDictionary(d => d.Key);
        var lost = Limits.All.Where(l => !sections.TryGetValue(l.Section, out var d) || d.Find(l.Path) == null).Select(l => l.Section + "." + l.Path).ToList();
        Check(lost.Count == 0, "表里写的每一项，设置里都有", string.Join("、", lost));
        var wordy = Limits.All.Where(l => l.Why.Length > 34 || l.Why.Contains('；')).Select(l => l.Why).ToList();
        Check(wordy.Count == 0, "说明一句话说完", string.Join("、", wordy));
        Check(Limits.All.GroupBy(l => (l.When, l.Section, l.Path)).All(g => g.Count() == 1) && Limits.All.All(l => l.Mark is Limits.Stopped or Limits.Partial or Limits.Idle), "一种情形下一项只写一行");
        Check(Limits.Of("quests", "enabled", Setback.None) == null && Limits.Of("night", "enabled", Setback.Passive | Setback.NoModel) == null && !Limits.Any("night", "from"), "没停的不标");
        Check(Limits.Of("codemate", "enabled", Setback.Passive) is { Partly: true, Locks: false } && Limits.Of("quests", "enabled", Setback.Passive) is { Partly: false, Locks: true }, "全停的拨不动，停一部分的照样能拨");
        Check(Limits.Of("quests", "enabled", Setback.NoModel) is { Locks: false } && Limits.Of("expression", "enabled", Setback.NoModel | Setback.OtherChat) is { When: Setback.OtherChat }, "没接模型、别的 mod 在管：能先拨好，几样叠着先说全停的");
    }
}
