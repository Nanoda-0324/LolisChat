#nullable enable
using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
using LolisChat.Core;
using LolisChat.Features.Life;

internal static partial class Program
{
    private static void ConsistencyTests()
    {
        var failed = new PaintState { LastError = "失败原因", ErrorNotified = true, Count = 2 };
        var ok = new PaintState { Count = 3 };
        var withError = PaintState.Merge(failed, ok);
        var cleared = PaintState.Merge(ok, failed);
        Check(withError.LastError == failed.LastError && withError.ErrorNotified && withError.Count == 5,
            "11 合并保留较新失败原因与已通知状态");
        Check(cleared.LastError == null && !cleared.ErrorNotified && cleared.Count == 5,
            "11 较新成功覆盖过期失败");

        string dir = Directory.CreateTempSubdirectory("lolis-config-").FullName;
        try
        {
            string path = Path.Combine(dir, "config.json");
            Check(LolisConfig.LoadOrCreate(path) != null && File.Exists(path), "12 缺失配置才新建");
            foreach (string bad in new[] { "null", "[]", "{坏" })
            {
                File.WriteAllText(path, bad);
                bool loadRejected = false, editRejected = false;
                try { LolisConfig.LoadOrCreate(path); } catch (JsonException) { loadRejected = true; }
                try { JsonFile.Read(path); } catch (JsonException) { editRejected = true; }
                Check(loadRejected && editRejected && File.ReadAllText(path) == bad, "12 启动和编辑一致拒绝且保留原件：" + bad);
            }
            File.WriteAllText(path, "{}");
            Check(LolisConfig.LoadOrCreate(path) != null && JsonFile.Read(path).Count == 0, "12 空对象沿用默认值");
            using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                bool busy = false;
                try { LolisConfig.LoadOrCreate(path); } catch (IOException) { busy = true; }
                Check(busy, "12 配置暂时被占用不当成新装");
            }
        }
        finally { Directory.Delete(dir, true); }

        foreach (string url in new[] { "https://relay.example/api.deepseek.com", "https://api.deepseek.com.example/v1" })
        {
            var profiles = ModelProfiles.Seed(new LolisConfig { ApiBaseUrl = url, Model = "示例" });
            Check(profiles.Count == 2 && !profiles[0].HasPrice && profiles[0].BaseUrl == url,
                "13 只按完整主机识别官方服务：" + url);
        }
        Check(ModelProfiles.Seed(new LolisConfig { ApiBaseUrl = "https://API.DEEPSEEK.COM/v1" }).Count == 1,
            "13 官方主机大小写不敏感");
        var was = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var profile = new ModelProfile { PriceHit = 1.25, PriceMiss = 2.375, PriceOut = 3.5, OffPeakFactor = 0.5 };
            Check(profile.PriceText() == "命中 1.25 / 未命中 2.375 / 输出 3.5 CNY 每百万 token，闲时 ×0.5",
                "14 档案价格和闲时折扣不随系统语言变化");
        }
        finally { CultureInfo.CurrentCulture = was; }

        string pack = File.ReadAllText(Path.Combine(RepoRoot(), "pack.ps1"));
        Check(!pack.Contains("$dllVer.StartsWith") && pack.Contains("Test-LolisPackageVersion $ver $dllVer"),
            "15 发包脚本调用严格版本比较");
    }
}
