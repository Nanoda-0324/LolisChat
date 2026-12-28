#nullable enable
using System;
using System.IO;
using System.Text.Json.Nodes;
using LolisChat.Features.Life;
using LolisChat.Core;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.Time;
using LolisChat.Plugin;

namespace LolisChat.Plugin
{
    /// <summary>用临时目录代替宿主数据目录，实际执行切换线路和旧设置迁移。</summary>
    public partial class LolisChatPlugin
    {
        internal static string? Root;
        internal static string DataFile(string file) => Path.Combine(Root ?? throw new InvalidOperationException(), file);
        internal static string ConfigPath => DataFile("config.json");
        internal LolisConfig Config = new();
        internal void ReloadConfig() => Config = LolisConfig.LoadOrCreate(ConfigPath);
    }
}

internal static partial class Program
{
    private static void ProfileAndResetTests()
    {
        var clock = new ManualClock(new DateTime(2026, 1, 2, 10, 0, 0));
        using var temp = new PaintSandbox();
        var proxy = NetProxy.Config;
        var pronoun = Who.Pronoun;
        try
        {
            LolisChatPlugin.Root = temp.Next();
            string path = LolisChatPlugin.ModelsPath;
            string config = LolisChatPlugin.ConfigPath;
            File.WriteAllText(config, """{"Profile":"甲","Model":"原线路"}""");
            var host = new LolisChatPlugin { Config = LolisConfig.LoadOrCreate(config) };
            var list = new ModelProfiles { Current = "甲", Items = new()
            {
                new ModelProfile { Name = "甲", Model = "原线路" },
                new ModelProfile { Name = "乙", Model = "旧缓存" }
            } };
            list.Save(path);
            var panel = host.Models();
            list.Items[1].Model = "新线路";
            list.Save(path);
            string before = File.ReadAllText(config);
            using (Hold(path, FileShare.None))
            {
                bool rejected = false;
                try { rejected = !host.ApplyProfile("乙"); } catch (IOException) { rejected = true; }
                Check(rejected && File.ReadAllText(config) == before && host.Config.Model == "原线路", "临时缓存不能改变实际线路");
                before = File.ReadAllText(config);
                rejected = false;
                try { host.SetBackup("乙"); } catch (IOException) { rejected = true; }
                Check(rejected && File.ReadAllText(config) == before, "临时缓存不能写入备用线路");
                var readOnly = host.Models();
                rejected = false;
                try { readOnly.SaveChange(path, p => p.Items.RemoveAt(1)); } catch (IOException) { rejected = true; }
                Check(rejected && readOnly.Items.Count == 2, "只读档案删除失败不改变界面列表");
                rejected = false;
                try { panel.SaveChange(path, p => { p.Current = "改名"; p.Items[0].Name = p.Current; }); }
                catch (IOException) { rejected = true; }
                Check(rejected && panel.Current == "甲" && panel.Find("甲") != null, "写盘失败不改变界面档案和选中项");
            }
            Check(host.ApplyProfile("乙") && host.Config.Model == "新线路" && host.Models().Current == "乙", "解锁重读后按磁盘最新档案切换");
            var editable = host.Models();
            editable.SaveChange(path, p => p.Items.Add(new ModelProfile { Name = "丙" }));
            Check(editable.Find("丙") != null && host.Models().Find("丙") != null, "保存成功才发布新增档案");
            editable.SaveChange(path, p => p.Items.RemoveAll(item => item.Name == "丙"));
            Check(editable.Find("丙") == null && host.Models().Find("丙") == null && editable.Current == "乙",
                "删除成功同步界面与磁盘，保留当前线路");
            host.SetBackup("甲");
            Check(host.Config.BackupProfile == "甲", "解锁后可以选择备用线路");

            foreach (bool import in new[] { false, true })
            {
                string dir = LolisChatPlugin.Root = temp.Next();
                string file = Path.Combine(dir, "settings.json");
                string legacy = Path.Combine(dir, "paint.json");
                File.WriteAllText(legacy, """{"source":"api"}""");
                File.WriteAllText(Path.Combine(dir, "proactive.json"), """{"enabled":false}""");
                File.WriteAllText(Path.Combine(dir, "tavily.key"), "offline");
                File.WriteAllText(Path.Combine(dir, "config.json"), """{"MemoryBudget":{"CoreChars":410}}""");
                File.WriteAllText(file, """{"paint":{"source":"api"},"companion":{"enabled":false}}""");
                LolisSettings Start() => new LolisSettings(dir, new SettingsStore(file, clock));
                var settings = Start();
                var root = import ? SettingsTransfer.Import("""{"vision":{},"extra":{"kept":true}}""", out _,
                    key => settings.Store.Find(key) != null) : null;
                if (import) Check(root != null, "按实际注册节导入");
                settings.ReplaceSettings(root);
                for (int i = 1; i <= 2; i++)
                {
                    var after = Start();
                    Check(after.Paint.Value.Source == PaintSource.None && after.Proactive.Value.Enabled && File.Exists(legacy)
                        && after.Store.ReadSection("search").Count == 0 && after.Store.ReadSection("memory").Count == 0
                        && (!import || after.Store.Has("extra")), $"{(import ? "导入" : "重置")}后第 {i} 次启动不捡回旧设置");
                }
            }
            string sample = LolisChatPlugin.Root = temp.Next();
            var user = new LolisSettings(sample, new SettingsStore(Path.Combine(sample, "settings.json"), clock));
            user.ReplaceSettings(new JsonObject { ["paint"] = new JsonObject { ["source"] = "api" } });
            Check(user.Paint.Value.Source == PaintSource.Model, "导入保留显式选择，不用默认覆盖");
            string fresh = LolisChatPlugin.Root = temp.Next();
            File.WriteAllText(Path.Combine(fresh, "paint.json"), """{"source":"own"}""");
            var upgrade = new LolisSettings(fresh, new SettingsStore(Path.Combine(fresh, "settings.json"), clock));
            Check(upgrade.Paint.Value.Source == PaintSource.Own && File.Exists(Path.Combine(fresh, "paint.json.imported")), "首次升级仍迁移旧配置");

            // 学画画早先另有总开关：并进「她的画」，关着的不会因为升级突然开始花钱
            foreach (var (was, now) in new[] { ("""{"enabled":false,"source":"api","askIdea":false}""", PaintSource.None), ("""{"enabled":true,"source":"api","askIdea":false}""", PaintSource.Model), ("""{"enabled":true,"source":"gallery","askIdea":false}""", PaintSource.None) })
            {
                string old = LolisChatPlugin.Root = temp.Next();
                File.WriteAllText(Path.Combine(old, "settings.json"), "{\"paint\":" + was + "}");
                var folded = new LolisSettings(old, new SettingsStore(Path.Combine(old, "settings.json"), clock));
                Check(folded.Paint.Value.Source == now && !folded.Paint.Value.AskIdea && !folded.Store.ReadSection("paint").ContainsKey("enabled"), "学画画的旧开关并进「她的画」：" + was);
                folded.ReplaceSettings(new JsonObject { ["paint"] = JsonNode.Parse(was) });
                Check(folded.Paint.Value.Source == now, "…导入旧的一份也一样");
            }
        }
        finally
        {
            Who.Pronoun = pronoun;
            NetProxy.Config = proxy;
            LolisChatPlugin.Root = null;
        }
    }
}
