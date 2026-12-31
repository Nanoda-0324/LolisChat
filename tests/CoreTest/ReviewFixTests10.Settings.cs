#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Net;
using System.Net.Http;
using LolisChat.Plugin;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Budget;
using System.Threading;
using LolisChat.Features.Dialogue;
using LolisChat.Kernel.Settings;
using LolisChat.Features.Bond;
using LolisChat.Kernel.Journal;
using LolisChat.Features.Expression;
using LolisChat.Features.Life;
using LolisChat.Features.Calendar;
using LolisChat.Features.Companion;
using LolisChat.Features.Abilities;
using LolisChat.Kernel.World;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.Showcase;
using LolisChat.Kernel.Storage;
using LolisChat.Features.Memory;
using Api = LolisChat.LolisChatApi;
using LolisChat.Kernel.Muse;
using LolisChat.Core;
using LolisChat.Kernel;

internal static partial class Program
{
    private static void FixPanelConfig()
    {
        using var sandbox = new PaintSandbox();
        var old = LolisChatPlugin.Root;
        try
        {
            LolisChatPlugin.Root = sandbox.Next();
            var host = new LolisChatPlugin();
            string path = LolisChatPlugin.ConfigPath;
            var source = new ConfigFileSource(host, path);
            var history = new SettingsHistory();
            var field = source.Descriptor.Find("maxTokens")!;
            foreach (string bad in new[] { "null", """[{"ApiKey":"sample"}]""", "123" })
            {
                File.WriteAllText(path, bad);
                bool blocked = false;
                try { history.Set(source, field, 4096); } catch (JsonException) { blocked = true; }
                Check(blocked && history.Count == 0 && File.ReadAllText(path) == bad, "设置页：改对话参数不覆盖非对象配置 " + bad[0]);
            }
            File.WriteAllText(path, """{"ApiKey":"dpapi:!locked!","MaxTokens":2048,}""");
            history.Set(source, field, 4096);
            JsonFile.Patch(path, new System.Collections.Generic.Dictionary<string, object> { ["Profile"] = "新线路" });
            history.Undo();
            var after = JsonFile.Read(path);
            Check((int)after["MaxTokens"]! == 2048 && (string?)after["ApiKey"] == "dpapi:!locked!" && (string?)after["Profile"] == "新线路",
                "设置页：撤销只还原对话参数，保留原密文和新线路");
            Check(File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin/Settings/ConfigFileSource.cs")).Contains("AtomicFile.LockOf("),
                "设置页：对话参数和切线路共用路径锁");
        }
        finally { LolisChatPlugin.Root = old; }
    }

    private static void FixSettingsBackup()
    {
        using var sandbox = new PaintSandbox();
        var now = new DateTime(2026, 1, 2, 3, 4, 5);
        string stem = Path.Combine(sandbox.Next(), "设置-恢复默认前-20260102-030405");
        string Keep(int n) => LolisSettings.KeepBeforeReplace(stem,
            SettingsTransfer.Export(new JsonObject { ["vision"] = new JsonObject { ["maxTokens"] = n } }, "test", now));
        var first = Keep(1000);
        var second = Keep(2000);
        Check(first == stem + ".json" && second == stem + "-2.json", "导入和重置：同秒不同名，第一份沿用原名");
        Check(new[] { first, second }.Select(p => (int)SettingsTransfer.Import(File.ReadAllText(p), out _)!["vision"]!["maxTokens"]!)
            .SequenceEqual(new[] { 1000, 2000 }), "导入和重置：两份备份都能分别导回");
    }

    private static void FixDuplicateImport()
    {
        using var sandbox = new PaintSandbox();
        string path = Path.Combine(sandbox.Next(), "settings.json");
        const string good = """{"vision":{"enabled":false}}""";
        File.WriteAllText(path, good);
        var store = new SettingsStore(path, new ManualClock(new DateTime(2026, 1, 2)));
        var vision = store.Section<VisionConfig>();
        foreach (string bad in new[] { """{"vision":{"enabled":true,"enabled":false}}""",
            """{"kind":"LolisChat 设置","settings":{"vision":{"extra":[{"a":1,"a":2}]}}}""" })
        {
            var import = SettingsTransfer.Import(bad, out string error);
            Check(import == null && error.Contains("重复"), "导入设置：打开文件时拒绝嵌套的重复键");
        }
        bool refused = false;
        try { store.ReplaceAll(JsonNode.Parse("""{"vision":{"enabled":true,"enabled":false}}""")!.AsObject()); }
        catch (Exception ex) when (ex is JsonException or ArgumentException) { refused = true; }
        Check(refused, "导入设置：整份换掉也必须拒绝重复键");
        Check(File.ReadAllText(path) == good, "导入设置：不能先写坏主档再报错");
        Check(!File.Exists(path + ".bak"), "导入设置：失败不轮换备份");
        Check(!vision.Value.Enabled, "导入设置：原开关仍然生效");
        var ok = SettingsTransfer.Import("""{"vision":{/* 正常 */"enabled":true,},}""", out _);
        Check(ok != null, "导入设置：仍接受注释和末尾逗号");
    }

    private static void FixSameStampSettings()
    {
        using var sandbox = new PaintSandbox();
        string path = Path.Combine(sandbox.Next(), "settings.json");
        File.WriteAllText(path, """{"vision":{"maxTokens":1000}}""");
        var store = new SettingsStore(path, new ManualClock(new DateTime(2026, 1, 2)));
        var vision = store.Section<VisionConfig>();
        void External(int n)
        {
            var stamp = File.GetLastWriteTimeUtc(path);
            File.WriteAllText(path, File.ReadAllText(path).Replace(vision.Value.MaxTokens.ToString(), n.ToString()));
            File.SetLastWriteTimeUtc(path, stamp);
        }
        External(1234);
        store.PatchSection("vision", new System.Collections.Generic.Dictionary<string, JsonNode?> { ["enabled"] = false });
        Check(vision.Value.MaxTokens == 1234 && !vision.Value.Enabled, "同时间戳：手改设置后写其他项，两边都在");
        External(2345);
        Check((int)store.Snapshot()["vision"]!["maxTokens"]! == 2345, "同时间戳：重置前快照必须保留手改值");
        var history = new SettingsHistory();
        history.Set(vision, vision.Descriptor.Find("maxTokens")!, 3000);
        External(3456);
        history.Undo();
        Check(vision.Value.MaxTokens == 3456 && File.ReadAllText(path).Contains("3456"), "同时间戳：撤销不盖掉别处后改的同一项");
        File.WriteAllText(path, "{bad");
        store.Refresh(now: true);
        string why = "";
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            try { store.ReplaceAll(new JsonObject()); }
            catch (IOException ex) { why = ex.Message; }
        }
        Check(why.Contains("暂时无法读取") && why.Contains("未能备份") && File.ReadAllText(path) == "{bad",
            "重读时坏档被占用：提示没能留底，保留原件");
    }
}
