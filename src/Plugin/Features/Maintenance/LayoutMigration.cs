using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LolisChat.Kernel;
using LolisChat.Kernel.Storage;
using LolisChat.Kernel.Time;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 数据目录从 1.x 平铺布局搬到 2.0（persona\、connections\、chats\、memory\、logs\……），以及 30 天内退回。
    /// 都在启动的最早一步做（任何模块读文件之前）：
    /// · 迁移：数据目录里有 migrate_layout.flag（调试命令「迁移 确认」写的）、还是 1.x → 整份备份（钉住，不会被轮换掉）→ 照迁移表搬
    ///   → 每一项按搬之前的指纹核对（内容一个字节都不能变）→ 对不上、或者中途出错，马上原路搬回去。报告写在 backups\ 里。
    /// · 退回：有 rollback_layout.flag（「迁移 回退」写的）→ 照迁移表把东西搬回根目录（搬完以后新写的内容也一起带回去）、删 layout.json。
    /// 这一步还没有日志可写（日志文件自己也要搬），先记在内存里，返回给启动流程，等日志就位再写进去。
    /// </summary>
    internal static class LayoutMigration
    {
        public const string MigrateFlag = "migrate_layout.flag";
        public const string RollbackFlag = "rollback_layout.flag";
        /// <summary>搬到 2.0 以后多少天内能退回（整份备份也钉住这么久）。</summary>
        public const int RollbackDays = 30;

        private static string Root => LolisChatPlugin.DataDir;

        /// <summary>启动最早调：要迁就迁、要退就退。返回要写进日志的话。</summary>
        public static List<string> RunAtStartup()
        {
            var log = new MemoryLog();
            var layout = LolisChatPlugin.Layout;
            string migrate = Path.Combine(Root, MigrateFlag), rollback = Path.Combine(Root, RollbackFlag);
            try
            {
                if (layout.InitFresh(DateTime.Now))
                {
                    log.Write("迁移", "新装：数据目录直接用 2.0 布局");
                }
                else if (File.Exists(rollback))
                {
                    File.Delete(rollback);
                    if (layout.DetectVersion() >= DataLayout.CurrentVersion) LegacyLayout.Rollback(Root, layout, log);
                    else log.Write("迁移", "要退回，但现在本来就是 1.x 布局");
                }
                else if (File.Exists(migrate))
                {
                    File.Delete(migrate);
                    if (layout.DetectVersion() >= DataLayout.CurrentVersion) log.Write("迁移", "已经是 2.0 布局，不用搬");
                    else Migrate(layout, log);
                }
            }
            catch (Exception ex) { log.Write("迁移", "出错：" + ex.Message); }
            layout.ForgetVersion();
            // 退回期过了：迁移前、导入设置前钉住的整份备份清掉（东西都在新布局里了）；backups\legacy-v1 里 1.x 的旧备份不动
            try { if (layout.DetectVersion() >= DataLayout.CurrentVersion) new BackupKeeper(layout.BackupsDir, SystemClock.Instance, log).Expire(TimeSpan.FromDays(RollbackDays), IsMigrationBackup); }
            catch (Exception ex) { log.Write("迁移", "清迁移前的备份出错：" + ex.Message); }
            return log.Lines.Select(l => l).ToList();
        }

        private static void Migrate(DataLayout layout, MemoryLog log)
        {
            var clock = SystemClock.Instance;
            var plan = LegacyLayout.Plan(Root);
            var before = LegacyLayout.Fingerprint(Root, plan);
            string report = Path.Combine(layout.BackupsDir, $"迁移报告-{clock.Now:yyyyMMdd-HHmmss}.txt");
            try
            {
                var backups = new BackupKeeper(layout.BackupsDir, clock, log);
                string backup = LegacyLayout.Apply(Root, plan, layout, backups, clock, log);
                layout.ForgetVersion();
                var bad = LegacyLayout.Verify(Root, plan, before);
                Directory.CreateDirectory(layout.BackupsDir);
                File.WriteAllText(report, LegacyLayout.Report(plan) + "\n\n核对：" + (bad.Count == 0 ? "每一项都核对一致" : string.Join("\n", bad)) + "\n整份备份：" + backup);
                if (bad.Count > 0)
                {
                    log.Write("迁移", "核对对不上，马上退回 1.x：" + string.Join("；", bad));
                    LegacyLayout.Rollback(Root, layout, log);
                    return;
                }
                log.Write("迁移", $"搬到 2.0 布局了，{plan.Count(i => i.Action == LegacyAction.Move)} 项逐个核对都对上；整份备份在 {Path.GetFileName(backup)}，报告在 {Path.GetFileName(report)}；{RollbackDays} 天内可以退回（调试命令「迁移 回退」）");
            }
            catch (Exception ex)
            {
                // 搬到一半出错：已经搬过去的原路搬回来（layout.json 还没写，退回只是把东西挪回根目录）
                log.Write("迁移", "搬到一半出错，原路退回：" + ex.Message);
                try { LegacyLayout.Rollback(Root, layout, log); } catch (Exception ex2) { log.Write("迁移", "退回也出错了（整份备份在 backups\\ 里，可以手动拷回来）：" + ex2.Message); }
            }
        }

        /// <summary>迁移、导入设置之前那几份钉住的整份备份（退回期过了就清）。</summary>
        public static bool IsMigrationBackup(string name) => name.Contains("迁移到2.0前") || name.Contains("before-settings-import");

        /// <summary>演练：只看不动，列出每一项要怎么处理，算一算多少。</summary>
        public static string DryRun()
        {
            var layout = LolisChatPlugin.Layout;
            int v = layout.DetectVersion();
            if (v >= DataLayout.CurrentVersion) return "已经是 2.0 布局了。" + RollbackLine();
            var plan = LegacyLayout.Plan(Root);
            return LegacyLayout.Report(plan)
                + $"\n\n要迁移 {plan.Count(i => i.Action == LegacyAction.Move)} 项（先完整备份，迁移后逐个核对，对不上就自动退回）；"
                + $"旧备份 {plan.Count(i => i.Action == LegacyAction.Archive)} 项移到 backups\\legacy-v1；不认识的 {plan.Count(i => i.Action == LegacyAction.Unknown)} 项留在原处。"
                + "\n要迁移请发送「迁移 确认」，下次启动 VPet 时开始迁移。";
        }

        /// <summary>搬到 2.0 是哪天、还能不能退回。</summary>
        public static string RollbackLine()
        {
            var at = MigratedAt();
            if (at == null) return "";
            int left = RollbackDays - (int)(DateTime.Now - at.Value).TotalDays;
            return left > 0 ? $"{at:MM-dd} 迁移的，还有 {left} 天可以退回（发送「迁移 回退」，下次启动时生效）；{at.Value.AddDays(RollbackDays):MM-dd} 以后，迁移前的完整备份会自动删除。" : $"{at:MM-dd} 迁移的，已经过了 {RollbackDays} 天的退回期。";
        }

        /// <summary>layout.json 里记的搬家时间；没搬过是 null。</summary>
        public static DateTime? MigratedAt()
        {
            try
            {
                var layout = LolisChatPlugin.Layout;
                if (!File.Exists(layout.VersionFile) || layout.VersionNote() == DataLayout.FreshNote) return null;
                using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(layout.VersionFile));
                return doc.RootElement.TryGetProperty("at", out var at) && at.TryGetDateTime(out var t) ? t : null;
            }
            catch { return null; }
        }

        /// <summary>调试命令「迁移 确认 / 回退」：写标记，下次启动时做。</summary>
        public static string Request(bool rollback)
        {
            var layout = LolisChatPlugin.Layout;
            int v = layout.DetectVersion();
            if (rollback)
            {
                if (v < DataLayout.CurrentVersion) return "现在就是 1.x 布局，不用退回";
                if (layout.VersionNote() == DataLayout.FreshNote) return "这份数据一开始就是 2.0 布局（新装的），没有 1.x 可退回";
                var at = MigratedAt();
                if (at != null && (DateTime.Now - at.Value).TotalDays > RollbackDays) return $"已经过了 {RollbackDays} 天的退回期。仍要退回的话，请从 backups\\ 里的完整备份手动复制回来";
                File.WriteAllText(Path.Combine(Root, RollbackFlag), DateTime.Now.ToString("s"));
                return "下次启动 VPet 时退回 1.x 布局（文件移回根目录，迁移以后新写的也一起带回）。要取消，请删除数据目录里的 " + RollbackFlag;
            }
            if (v >= DataLayout.CurrentVersion) return "已经是 2.0 布局了";
            File.WriteAllText(Path.Combine(Root, MigrateFlag), DateTime.Now.ToString("s"));
            return "下次启动 VPet 时迁移到 2.0 布局（先完整备份，迁移后逐个核对，对不上就自动退回）。要取消，请删除数据目录里的 " + MigrateFlag;
        }
    }
}
