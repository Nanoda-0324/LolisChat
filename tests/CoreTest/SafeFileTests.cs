using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Kernel;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.Time;

/// <summary>存档丢不起：主文件坏了、写不回去、写到一半，好的那份备份都得在。</summary>
internal static partial class Program
{
    private static void SafeFileTests()
    {
        Console.WriteLine("[存档] 好备份不被坏文件盖掉");
        string dir = Path.Combine(Path.GetTempPath(), "lolis-safefile-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // 主文件坏了、.bak 好，恢复时写不回主文件（被占着，只许读）
            string p = Path.Combine(dir, "a.json");
            File.WriteAllText(p, "{坏");
            File.WriteAllText(p + ".bak", "{\"N\":1}");
            StateFile<Counter> s;
            using (Hold(p, FileShare.ReadWrite))
            {
                s = new StateFile<Counter>(p, JsonOptions.Data, keepBackup: true);
                Check(s.State == ReadState.FromBackup && s.Value.N == 1 && File.ReadAllText(p) == "{坏", "主文件写不回去：先用备份里的，主文件还是坏的");
                s.Value.N = 2;
                Check(!s.Save() && File.ReadAllText(p + ".bak") == "{\"N\":1}", "接着又写不进去：备份没动");
            }
            Check(s.Save() && File.ReadAllText(p + ".bak") == "{\"N\":1}", "能写了：第一次存盘不拿坏的主文件当上一版，好备份还在");
            Check(new StateFile<Counter>(p, JsonOptions.Data).Value.N == 2, "存的是新的那份");
            s.Value.N = 3;
            Check(s.Save() && File.ReadAllText(p + ".bak").Contains("2"), "再往后照常留上一版");
            Check(!Directory.GetFiles(dir, "*.tmp").Any(), "临时文件都收掉了");

            // 重启两次：第一次恢复写不回去就退出了，第二次启动照样能从备份恢复
            string twice = Path.Combine(dir, "twice.json");
            File.WriteAllText(twice, "{坏");
            File.WriteAllText(twice + ".bak", "{\"N\":4}");
            using (Hold(twice, FileShare.ReadWrite)) _ = new StateFile<Counter>(twice, JsonOptions.Data, keepBackup: true);
            var second = new StateFile<Counter>(twice, JsonOptions.Data, keepBackup: true);
            Check(second.State == ReadState.FromBackup && second.Value.N == 4 && File.ReadAllText(twice) == "{\"N\":4}", "第二次启动：照样从备份恢复，这回写回去了");
            second.Value.N = 5;
            Check(second.Save() && File.ReadAllText(twice + ".bak") == "{\"N\":4}", "恢复成功以后照常留上一版（就是恢复出来的那份）");
            Check(Directory.GetFiles(dir, "twice.json.bad-*").Length == 1, "同一份坏文件只另存一次");

            // 两份都坏：都留底，从空的开始
            string both = Path.Combine(dir, "both.json");
            File.WriteAllText(both, "{坏一");
            File.WriteAllText(both + ".bak", "{坏二");
            var none = new StateFile<Counter>(both, JsonOptions.Data, keepBackup: true);
            Check(none.State == ReadState.Damaged && Directory.GetFiles(dir, "both.json.bad-*").Length == 1 && Directory.GetFiles(dir, "both.json.bak.bad-*").Length == 1, "主文件和备份都坏：两份都另存了");

            // 同一秒里坏了两种样子：都留着
            string same = Path.Combine(dir, "same.json");
            var at = new DateTime(2026, 12, 23, 4, 0, 0);
            foreach (string text in new[] { "{坏一", "{坏一", "{坏二" })
            {
                File.WriteAllText(same, text);
                File.SetLastWriteTime(same, at);
                AtomicFile.ReadJson<Counter>(same, JsonOptions.Data);
            }
            Check(Directory.GetFiles(dir, "same.json.bad-*").Length == 2, "同一秒撞名：内容一样只存一次，不一样的另起名字");

            // 坏的那份没法另存：不许覆盖，但备份里的先拿来用
            string stuck = Path.Combine(dir, "stuck.json");
            File.WriteAllText(stuck, "{坏");
            File.SetLastWriteTime(stuck, at);
            File.WriteAllText(stuck + ".bak", "{\"N\":6}");
            Directory.CreateDirectory(stuck + ".bad-" + at.ToString("yyyyMMdd-HHmmss"));
            for (int n = 2; n < 4; n++) Directory.CreateDirectory(stuck + ".bad-" + at.ToString("yyyyMMdd-HHmmss") + "-" + n);
            var kept = AtomicFile.ReadJson<Counter>(stuck, JsonOptions.Data);
            Check(kept.State == ReadState.Unavailable && !kept.CanOverwrite && kept.Value?.N == 6 && File.ReadAllText(stuck) == "{坏", "坏的没能另存：不许覆盖，先用备份里的");

            // 别的程序正写到一半：等一下再看，不当成坏了
            string half = Path.Combine(dir, "half.json");
            File.WriteAllText(half, "{\"N\":");
            int looks = 0;
            var late = AtomicFile.ReadChecked(half, text =>
            {
                try { return JsonSerializer.Deserialize<Counter>(text, JsonOptions.Data); }
                finally { if (looks++ == 0) File.WriteAllText(half, "{\"N\":8}"); }   // 头一眼看完，那边才写完：不靠掐时间，电脑忙的时候也准
            });
            Check(looks == 2 && late.State == ReadState.Ok && late.Value.N == 8 && Directory.GetFiles(dir, "half.json.bad-*").Length == 0, "正写到一半：隔一会儿再读一次，读好了就不算坏");

            Check(ReferenceEquals(AtomicFile.LockOf(p), AtomicFile.LockOf(Path.Combine(dir, "x", "..", "A.JSON"))), "同一个文件不管路径怎么写都是同一把锁");

            // 模型档案（密钥）也走这一套：恢复写不回去，之后存盘不冲掉好备份
            string mo = Path.Combine(dir, "models.json");
            var seed = new LolisConfig { ApiBaseUrl = "https://seed.example", ApiKey = "sk-seed", Model = "m" };
            void Put(string name) => new ModelProfiles { Items = { new ModelProfile { Name = name, BaseUrl = "https://a.example", ApiKey = "sk-a", Model = "m" } }, Current = name }.Save(mo);
            Put("甲"); Put("乙");
            File.WriteAllText(mo, "{坏");
            ModelProfiles got;
            using (Hold(mo, FileShare.ReadWrite)) got = ModelProfiles.Load(mo, seed);
            Check(got.Find("甲") != null && !got.IsReadOnly, "模型档案：坏了写不回去，先用备份里的");
            got.SaveChange(mo, m => m.Items[0].Model = "m2");
            Check(File.ReadAllText(mo).Contains("m2") && File.ReadAllText(mo + ".bak").Contains("甲"), "模型档案：之后存盘，好备份还在");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}

/// <summary>settings.json：清空了不当成没设置过，读不懂用上一版顶着，两处同时改不互相盖。</summary>
internal static partial class Program
{
    private static void SafeSettingsTests()
    {
        Console.WriteLine("[设置] 空文件、读不懂、同时改");
        string dir = Path.Combine(Path.GetTempPath(), "lolis-safesettings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var clock = new ManualClock(new DateTime(2026, 12, 23, 5, 0, 0));
            SettingsStore Open(string file) => new SettingsStore(Path.Combine(dir, file), clock);

            // 他在用着的时候文件被清空：沿用内存里的，第一次存盘先给那份留底
            var a = Open("a.json");
            var ad = a.Section<KDemoSettings>();
            ad.Update(x => x.MaxPerDay = 5);
            ad.Update(x => x.GapMinutes = 60);
            Check(File.ReadAllText(a.Path + ".bak").Contains("5") && !File.ReadAllText(a.Path + ".bak").Contains("60"), "设置也留上一版（.bak）");
            File.WriteAllText(a.Path, "  \n");
            File.SetLastWriteTimeUtc(a.Path, DateTime.UtcNow.AddSeconds(5));
            clock.Advance(TimeSpan.FromSeconds(3));
            Check(ad.Value.MaxPerDay == 5 && ad.Value.GapMinutes == 60, "用着的时候文件被清空：沿用现在的设置，不退回默认");
            ad.Update(x => x.Enabled = false);
            Check(Directory.GetFiles(dir, "a.json.读不懂-*").Length == 1 && ad.Value.MaxPerDay == 5 && File.ReadAllText(a.Path).Contains("60"), "再改一项：空的那份另存了，原来的设置都写回去");
            Check(File.ReadAllText(a.Path + ".bak").Contains("5"), "空的那份没有盖掉上一版");

            // 启动时读不懂：用上一版顶着；第一次存盘不拿坏的盖掉上一版
            File.WriteAllText(a.Path, "{坏");
            string bak = File.ReadAllText(a.Path + ".bak");
            var b = Open("a.json");
            var bd = b.Section<KDemoSettings>();
            Check(bd.Value.MaxPerDay == 5, "启动时读不懂：先用上一版备份");
            Check(!b.ImportSection("old", new System.Text.Json.Nodes.JsonObject { ["x"] = 1 }), "读不懂的时候不自动导入旧配置");
            bd.Update(x => x.Chance = 0.7);
            Check(File.ReadAllText(b.Path + ".bak") == bak && Directory.GetFiles(dir, "a.json.读不懂-*").Any(f => File.ReadAllText(f) == "{坏") && Open("a.json").Section<KDemoSettings>().Value.MaxPerDay == 5, "存盘：坏的另存，上一版没被它盖掉");

            // 启动时空文件、也没有备份：不当成没设置过，改一项前先留底
            File.WriteAllText(Path.Combine(dir, "c.json"), "");
            var c = Open("c.json");
            c.Section<KDemoSettings>().Update(x => x.MaxPerDay = 2);
            Check(Directory.GetFiles(dir, "c.json.读不懂-*").Length == 1, "启动时是空文件：算读不懂，先留底再写");

            // 刚手改过就在设置页改别的：两边都在（不用等两秒）
            var d = Open("d.json");
            var dd = d.Section<KDemoSettings>();
            dd.Update(x => x.MaxPerDay = 5);
            File.WriteAllText(d.Path, File.ReadAllText(d.Path).Replace("5", "8"));
            File.SetLastWriteTimeUtc(d.Path, DateTime.UtcNow.AddSeconds(5));
            d.PatchSection("demo", new Dictionary<string, System.Text.Json.Nodes.JsonNode> { ["chance"] = 0.6 });
            Check(dd.Value.MaxPerDay == 8 && dd.Value.Chance == 0.6, "刚手改过文件，又在设置页改别的：两边的都在");
            // Update 期间别处改了另一项：不拿旧值盖回去
            dd.Update(x => { d.PatchSection("demo", new Dictionary<string, System.Text.Json.Nodes.JsonNode> { ["chance"] = 0.2 }); x.MaxPerDay = 9; });
            Check(dd.Value.MaxPerDay == 9 && dd.Value.Chance == 0.2, "改到一半别处改了另一项：只写自己改的那项");
            int told = 0;
            dd.Changed += _ => told++;
            dd.Update(x => x.MaxPerDay = 9);
            Check(told == 0, "什么都没变：不写、不通知");

            // 通知在锁外：订阅者等着另一个线程读设置，不能互相等死
            dd.Changed += _ => { if (!Task.Run(() => d.Section<KDemoSettings>().Value).Wait(3000)) told = -100; };
            told = 0;
            File.WriteAllText(d.Path, File.ReadAllText(d.Path).Replace("9", "3"));
            File.SetLastWriteTimeUtc(d.Path, DateTime.UtcNow.AddSeconds(9));
            d.ImportSection("other", new System.Text.Json.Nodes.JsonObject { ["x"] = 1 });
            Check(told > 0 && dd.Value.MaxPerDay == 3, "导入时顺带读到别人的改动：通知发在锁外");

            // 搬键：没搬成就不删旧的
            string mp = Path.Combine(dir, "m.json");
            File.WriteAllText(mp + ".bak", "{\"from\":{\"old\":true}}");
            File.WriteAllText(mp, "{坏");
            var m = Open("m.json");
            Check(m.MoveKeys("from", "to", ("old", "new")).Count == 0 && m.ReadSection("from")["old"]?.GetValue<bool>() == true, "搬键：文件读不懂时没搬成，旧键留着");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
