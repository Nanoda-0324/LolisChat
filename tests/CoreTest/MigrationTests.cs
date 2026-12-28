using System;
using System.IO;
using System.Linq;
using System.Text;
using LolisChat.Kernel;
using LolisChat.Kernel.Storage;
using LolisChat.Kernel.Time;

/// <summary>阶段五：搬到 2.0 布局——演练、指纹核对、按新布局找文件、退回（搬完新写的不丢）。</summary>
internal static partial class Program
{
    private static void MigrationTests()
    {
        Console.WriteLine("[迁移] 演练、搬、逐个核对、按新布局找文件、退回");
        string root = KTemp("migrate");
        void Put(string rel, string text) { var p = Path.Combine(root, rel); Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllText(p, text, Encoding.UTF8); }
        Put("persona.txt", "你是萝莉斯");
        Put("history.json", "[{\"Role\":\"user\",\"Content\":\"早安\"}]");
        Put("memory.json", "{\"entries\":[1,2,3]}");
        Put("config.json", "{\"Model\":\"m\"}");
        Put("paint.key", "加密的密钥");
        Put(@"usage\2026-12-14.jsonl", "{\"a\":1}\n");
        Put(@"usage\2026-12-15.jsonl", "{\"a\":2}\n");
        Put(@"chat_archive\chat_2026-12.md", "归档");
        Put("persona.txt.bak-v4-20261202", "旧人设");
        Put("proactive.json.imported", "{}");
        Put("说不清是什么.dat", "别动我");
        Put("settings.json", "{}");
        Put(@"state\budget.json", "{}");
        var clock = new ManualClock(new DateTime(2026, 12, 15, 12, 0, 0));
        var log = new MemoryLog();
        var layout = new DataLayout(root);
        Check(layout.DetectVersion() == 1 && layout.FileOf("history.json") == Path.Combine(root, "history.json"), "还是 1.x：老文件就在根目录");

        var plan = LegacyLayout.Plan(root);
        Check(plan.Single(i => i.Source == "history.json").Action == LegacyAction.Move && plan.Single(i => i.Source == "说不清是什么.dat").Action == LegacyAction.Unknown
            && plan.Single(i => i.Source == "persona.txt.bak-v4-20261202").Action == LegacyAction.Archive && plan.All(i => i.Source != "settings.json" && i.Source != "state"), "演练：认得的搬、旧备份收进备份区、不认识的留着；2.0 自己的东西不算");
        var before = LegacyLayout.Fingerprint(root, plan);
        Check(before.Count == plan.Count(i => i.Action == LegacyAction.Move) && before["usage"].StartsWith("文件夹 2 个文件"), "搬之前每一项都记了指纹（文件夹记文件数和大小）");

        var backups = new BackupKeeper(Path.Combine(root, "backups"), clock, log);
        string backup = LegacyLayout.Apply(root, plan, layout, backups, clock, log);
        layout.ForgetVersion();
        Check(Directory.Exists(backup) && File.Exists(Path.Combine(backup, "history.json")), "搬之前整份备份了一份");
        Check(LegacyLayout.Verify(root, plan, before).Count == 0, "搬完逐个核对：都在新位置、内容一个字节没变、旧位置没了");
        Check(layout.DetectVersion() == 2 && layout.FileOf("history.json") == Path.Combine(root, @"chats\history.json") && layout.FileOf("paint.key") == Path.Combine(root, @"connections\keys\paint.key")
            && layout.FileOf("usage") == Path.Combine(root, @"logs\usage") && layout.FileOf("说不清是什么.dat") == Path.Combine(root, "说不清是什么.dat"), "2.0：老文件名按迁移表找新位置，表里没有的还在根目录");
        Check(File.Exists(Path.Combine(root, "说不清是什么.dat")) && File.Exists(Path.Combine(root, @"backups\legacy-v1\persona.txt.bak-v4-20261202")), "不认识的原地不动；旧备份收进备份区");

        // 搬完以后又聊了几句：退回时新内容要跟着回去
        File.WriteAllText(layout.FileOf("history.json"), "[{\"Role\":\"user\",\"Content\":\"早安\"},{\"Role\":\"user\",\"Content\":\"搬完以后说的\"}]", Encoding.UTF8);
        File.Delete(Path.Combine(root, @"connections\keys\paint.key"));
        File.WriteAllText(Path.Combine(root, "paint.key"), "根目录又冒出来一个", Encoding.UTF8);
        File.WriteAllText(Path.Combine(root, @"connections\keys\paint.key"), "新位置的", Encoding.UTF8);
        int n = LegacyLayout.Rollback(root, layout, log);
        Check(layout.DetectVersion() == 1 && !File.Exists(layout.VersionFile) && layout.FileOf("history.json") == Path.Combine(root, "history.json"), "退回：删掉 layout.json，又是 1.x");
        Check(File.ReadAllText(Path.Combine(root, "history.json")).Contains("搬完以后说的") && Directory.GetFiles(Path.Combine(root, "usage")).Length == 2, "搬完以后新写的内容跟着回来了");
        Check(File.ReadAllText(Path.Combine(root, "paint.key")) == "根目录又冒出来一个" && File.Exists(Path.Combine(root, @"connections\keys\paint.key")) && log.Contains("留在原地"),
            "根目录已经有同名的：不覆盖，新位置那份留着、记一笔");
        Check(n >= 6, $"搬回 {n} 项");

        // 退回期过了：迁移前钉住的那份清掉，别的钉住的、没钉的都不动
        var keep = new BackupKeeper(Path.Combine(root, "backups"), clock, log);
        string other = Path.Combine(root, "backups", "20261215-130000-手动-keep");
        Directory.CreateDirectory(other);
        Check(keep.Expire(TimeSpan.FromDays(30), name => name.Contains("迁移到2.0前")) == 0 && Directory.Exists(backup), "还没满 30 天：不清");
        clock.Advance(TimeSpan.FromDays(31));
        Check(keep.Expire(TimeSpan.FromDays(30), name => name.Contains("迁移到2.0前")) == 1 && !Directory.Exists(backup) && Directory.Exists(other) && log.Contains("留满 30 天"),
            "满 30 天：迁移前那份清掉，别的钉住的不动");
        // 全新安装：空的数据目录直接用 2.0 布局，没有可退回的
        string fresh = KTemp("fresh");
        var fl = new DataLayout(fresh);
        Check(fl.DetectVersion() == 0 && fl.InitFresh(clock.Now) && fl.DetectVersion() == DataLayout.CurrentVersion && fl.VersionNote() == DataLayout.FreshNote
            && fl.FileOf("persona.txt") == Path.Combine(fresh, @"persona\persona.txt") && Directory.Exists(fl.StateDir) && Directory.Exists(fl.LogsDir),
            "新装：空的数据目录直接是 2.0 布局（子目录建好、记下是新装），老文件名照新位置找");
        Check(!fl.InitFresh(clock.Now) && !new DataLayout(root).InitFresh(clock.Now) && new DataLayout(root).VersionNote() == null, "已经有东西的不算新装；迁移来的没有「新装」说明");
        try { Directory.Delete(fresh, true); } catch { }
        Check(BackupKeeper.StampOf("20261215-121823-迁移到2.0前-keep") == new DateTime(2026, 12, 15, 12, 18, 23) && BackupKeeper.StampOf("legacy-v1") == null, "备份名开头的时间");
        try { Directory.Delete(root, true); } catch { }
    }
}
