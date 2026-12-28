using System;
using System.IO;
using System.Linq;
using LolisChat.Kernel;
using LolisChat.Kernel.Storage;
using LolisChat.Kernel.Time;

/// <summary>大段文字的旧版本：保存前留一份、最多 20 份、1.x 的旧备份也列着；逐行对比、大段相同的折起来。</summary>
internal static partial class Program
{
    private static void TextVersionTests()
    {
        Console.WriteLine("[旧版本] 保存前留一份、最多 20 份、1.x 旧备份也列着、逐行对比、折叠");
        string root = KTemp("versions");
        string backups = Path.Combine(root, "backups");
        var clock = new ManualClock(new DateTime(2026, 12, 15, 14, 0, 0));
        var store = new TextVersions(backups, clock);
        string persona = Path.Combine(root, "persona", "persona.txt");
        Check(store.Keep(persona, "persona.txt") == null && store.List("persona.txt").Count == 0, "文件还不在：不留");
        Directory.CreateDirectory(Path.GetDirectoryName(persona)!);
        File.WriteAllText(persona, "第一版");
        Directory.CreateDirectory(Path.Combine(backups, "legacy-v1"));
        File.WriteAllText(Path.Combine(backups, "legacy-v1", "persona.txt.bak-v4-20261202"), "1.x 的第四版\r\n第二行");
        File.WriteAllText(Path.Combine(backups, "legacy-v1", "proactive_prompt.txt.bak-monologue"), "别的文件");
        for (int i = 0; i < 22; i++) { store.Keep(persona, "persona.txt"); clock.Advance(TimeSpan.FromMinutes(1)); }
        var list = store.List("persona.txt");
        Check(list.Count(x => !x.Legacy) == TextVersions.KeepCount && list[0].When == new DateTime(2026, 12, 15, 14, 21, 0) && !list[0].Legacy, "留了 22 次只剩最新的 20 份，新的在前");
        Check(list.Count(x => x.Legacy) == 1 && list[list.Count - 1].Legacy && list[list.Count - 1].Note == "v4-20261202" && list[list.Count - 1].Read() == "1.x 的第四版\n第二行",
            "1.x 的旧备份列在最后，读出来换行统一");
        Check(store.List("proactive_prompt.txt").Single().Note == "monologue" && store.List("core_memory.md").Count == 0, "按文件名归类，别的文件的不混进来");

        var d = TextDiff.Lines("一\n二\n三\n四", "一\n二改\n三\n四\n五");
        Check(string.Join("|", d.Select(x => x.ToString())) == "  一|- 二|+ 二改|  三|  四|+ 五", "逐行比：改了一行、加了一行");
        Check(TextDiff.Count(d) == (2, 1), "多 2 行、少 1 行");
        Check(TextDiff.Lines("a\r\nb\r\n", "a\nb").All(x => x.Kind == DiffKind.Same), "换行写法不同不算改");
        Check(TextDiff.Lines("", "x").Single().Kind == DiffKind.Added && TextDiff.Lines("x", "").Single().Kind == DiffKind.Removed, "从无到有、从有到无");
        string big = string.Join("\n", Enumerable.Range(1, 30).Select(i => "行" + i));
        var folded = TextDiff.Fold(TextDiff.Lines(big, big.Replace("行15", "行十五")));
        Check(folded.Count == 8 && folded[0].Kind == DiffKind.Folded && folded[0].Count == 12 && folded[7].Count == 13, "大段相同的折起来，改动前后各留 2 行");
        Check(TextDiff.Fold(TextDiff.Lines(big, big)).Single().Count == 30, "一模一样：整段折成一行");
        try { Directory.Delete(root, true); } catch { }
    }
}
