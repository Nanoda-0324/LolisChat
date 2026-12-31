#nullable enable
using System;
using System.IO;
using System.Text.Json.Nodes;
using LolisChat.Core;
using LolisChat.Features.Life;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.Time;

internal static partial class Program
{
    private static void RecoveryTests()
    {
        string dir = Directory.CreateTempSubdirectory("lolis-recovery-").FullName;
        try
        {
            string old = Path.Combine(dir, "paint_state.Value.json");
            string target = Path.Combine(dir, "paint_state.json");
            var a = PaintState.Open(old);
            a.Value.Count = 3;
            a.Save();
            var b = PaintState.Open(target);
            b.Value.Count = 5;
            b.Save();
            // 用同名空目录稳定模拟留底改名失败，不依赖操作系统文件共享语义。
            Directory.CreateDirectory(old + ".bak");
            Check(!PaintState.MigrateStray(old, target) && File.Exists(old) && PaintState.Open(target).Value.Count == 8,
                "01 已合并但旧件不能改名");
            Directory.Delete(old + ".bak");
            var active = PaintState.Open(target);
            active.Value.Count++;
            active.Save();
            Check(PaintState.MigrateStray(old, target) && File.Exists(old + ".bak")
                && !PaintState.MigrateStray(old, target) && PaintState.Open(target).Value.Count == 9,
                "01 重启只补留底，保留后来新增的一张");

            string models = Path.Combine(dir, "models.json");
            var seed = new LolisConfig();
            new ModelProfiles { Items = new() { new() { Name = "甲" }, new() { Name = "乙" } } }.Save(models);
            ModelProfiles temp;
            using (File.Open(models, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                temp = ModelProfiles.Load(models, seed);
            temp.Items.Add(new ModelProfile { Name = "丙" });
            bool blocked = false;
            try { temp.Save(models); } catch (IOException) { blocked = true; }
            var fresh = ModelProfiles.Load(models, seed);
            Check(blocked && fresh.Find("乙") != null && !File.Exists(models + ".bak"), "02 临时模型档案不能覆盖原件或轮换备份");
            fresh.Items.Add(new ModelProfile { Name = "丁" });
            fresh.Save(models);
            Check(ModelProfiles.Load(models, seed).Find("丁") != null, "02 重新读取成功可以保存");

            string path = Path.Combine(dir, "settings.json");
            File.WriteAllText(path, "{broken");
            string keep = path + ".读不懂-20260102-030405";
            File.WriteAllText(keep, "上一次");
            var store = new SettingsStore(path, new ManualClock(new DateTime(2026, 1, 2, 3, 4, 5)));
            bool copyStopped = false;
            using (Hold(path, FileShare.None))
            {
                try { store.ReplaceAll(new JsonObject()); }
                catch (IOException ex) { copyStopped = ex.Message.Contains("未能备份"); }
            }
            Check(copyStopped && File.ReadAllText(path) == "{broken" && File.ReadAllText(keep) == "上一次",
                "03 留底复制失败时原件和已有留底均不改变");
            store.ReplaceAll(new JsonObject());
            Check(File.ReadAllText(keep) == "上一次" && File.ReadAllText(keep + "-2") == "{broken"
                && JsonNode.Parse(File.ReadAllText(path)) is JsonObject { Count: 0 }, "03 重名另存原文，成功重写主文件");

            var cfg = new PaintConfig { Source = PaintSource.Model, Stages = true };
            Check(AutoPaint.Allowed(cfg, true) && AutoPaint.Allowed(cfg, false), "04 自动绘画正常执行");
            cfg.Source = PaintSource.Own;
            Check(!AutoPaint.Allowed(cfg, true) && AutoPaint.Allowed(cfg, false), "04 改用仓库只允许收工时拿");
            cfg.Source = PaintSource.None;
            Check(!AutoPaint.Allowed(cfg, true) && !AutoPaint.Allowed(cfg, false), "04 改成不产出后自动任务停止");
            string craft = File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin/Features/Life/PaintModule.Craft.cs"));
            foreach (string method in new[] { "StepAsync", "FinishAsync" })
            {
                int wait = craft.IndexOf("await _brush.WaitAsync", craft.IndexOf("Task " + method, StringComparison.Ordinal), StringComparison.Ordinal);
                int send = craft.IndexOf(method == "StepAsync" ? "await GenerateAsync" : "await PaintAsync", wait, StringComparison.Ordinal);
                Check(craft[wait..send].Contains("AutoPaint", StringComparison.Ordinal)
                    && craft[wait..send].Contains("Cfg", StringComparison.Ordinal), "04 " + method + " 取得画笔后复核自动绘画设置");
            }
        }
        finally { Directory.Delete(dir, true); }
    }
}
