#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Bond;
using LolisChat.Features.Senses;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.Time;

/// <summary>戊_小问题合集：9 项已核实小问题的回归测试。</summary>
internal static partial class Program
{
    private static async Task MaintenanceRegressionTests()
    {
        Console.WriteLine("[修复·戊] 小问题合集（9 项）");
        string dir = Path.Combine(Path.GetTempPath(), "lolis-fix-wu-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // 1. 正在下雨时实况不再说「马上要下雨」
            var t0 = new DateTime(2026, 12, 20, 12, 0, 0);
            Check(new WeatherInfo { Now = "小雨", Temp = 5, WetNow = true, RainInMinutes = 0, FetchedAt = t0 }.Fragment(t0) == "天气（他那儿）：小雨 5°C",
                "天气：正在下雨（WetNow=true、RainInMinutes=0）不说马上要下雨");
            Check(new WeatherInfo { Now = "中雨", Temp = 12, WetNow = true, RainInMinutes = 20, FetchedAt = t0 }.Fragment(t0) == "天气（他那儿）：中雨 12°C",
                "天气：正在下雨（WetNow=true、RainInMinutes=20）不说 N 分钟后下雨");
            Check(new WeatherInfo { Now = "阴", Temp = 12, WetNow = false, RainInMinutes = 3, FetchedAt = t0 }.Fragment(t0) == "天气（他那儿）：阴 12°C，马上要下雨",
                "天气：还没下且 3 分钟后下雨时照常提醒马上要下雨");
            Check(new WeatherInfo { Now = "阴", Temp = 12, WetNow = false, RainInMinutes = 20, FetchedAt = t0 }.Fragment(t0) == "天气（他那儿）：阴 12°C，大约 20 分钟后下雨",
                "天气：还没下且 20 分钟后下雨时照常写分钟数");

            // 2. 听歌时长先对总分钟四舍五入再拆
            Check(SongBook.Duration(119.6) == "2 小时"
                && SongBook.Duration(119.4) == "1 小时 59 分"
                && SongBook.Duration(59.6) == "1 小时"
                && SongBook.Duration(179.9) == "3 小时"
                && SongBook.Duration(0.2) == "1 分钟"
                && SongBook.Duration(60.4) == "1 小时",
                "听歌时长：不会出现 1 小时 60 分或 60 分钟");

            // 3. 第 200 枚之后按 nickname / catchphrase / topic 轮换
            Check(QuestBook.UnlockKindAt(200) == "topic"
                && QuestBook.UnlockKindAt(300) == "nickname"
                && QuestBook.UnlockKindAt(400) == "catchphrase"
                && QuestBook.UnlockKindAt(500) == "topic"
                && QuestBook.UnlockKindAt(600) == "nickname"
                && QuestBook.UnlockKindAt(250) == null
                && QuestBook.UnlockKindAt(350) == null,
                "贴纸解锁：200 之后依次接专属称呼、口头禅、话题");

            // 4. 导入设置时 kind 不是字符串也不抛异常；正常导出信封照常导入
            foreach (var badKind in new[] { "123", "true", "[]", "{}", "null" })
            {
                try
                {
                    var res = SettingsTransfer.Import("{\"kind\":" + badKind + ",\"settings\":{\"vision\":{\"enabled\":true}}}", out string err);
                    Check(res == null && err.Contains("不是 LolisChat"), "设置导入：kind=" + badKind + " 拒绝并写明原因");
                }
                catch { Check(false, "设置导入：kind=" + badKind + " 不抛异常"); }
            }
            var goodEnv = SettingsTransfer.Export(new System.Text.Json.Nodes.JsonObject { ["vision"] = new System.Text.Json.Nodes.JsonObject { ["enabled"] = true } }, "2.0.0", t0);
            var imported = SettingsTransfer.Import(goodEnv.ToJsonString(), out string goodErr);
            Check(imported != null && imported.ContainsKey("vision") && goodErr == "", "设置导入：正常导出信封照常导入");

            // 5. config.json 不是对象时 Read / Patch 报错且不写回
            string jf = Path.Combine(dir, "config_bad.json");
            foreach (var badJson in new[] { "null", "[1,2]", "\"hi\"" })
            {
                File.WriteAllText(jf, badJson);
                bool readThrew = false, patchThrew = false;
                try { JsonFile.Read(jf); } catch (JsonException) { readThrew = true; }
                try { JsonFile.Patch(jf, new Dictionary<string, object> { ["Model"] = "new-model" }); } catch (JsonException) { patchThrew = true; }
                Check(readThrew && patchThrew && File.ReadAllText(jf) == badJson, "JsonFile：内容为 " + badJson + " 时报错且不写回");
            }
            string jfNew = Path.Combine(dir, "config_new.json");
            Check(JsonFile.Read(jfNew).Count == 0, "JsonFile：文件不存在时仍返回空对象");
            JsonFile.Patch(jfNew, new Dictionary<string, object> { ["Model"] = "m" });
            Check(JsonFile.Get(JsonFile.Read(jfNew), "Model") == "m", "JsonFile：文件不存在时 Patch 正常创建");

            // 6. 搜索服务出非网络异常时退回网页搜索；调用方取消仍抛出
            var bingOk = new LambdaHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("<li class=\"b_algo\"><h2><a href=\"https://x.example\">备胎</a></h2><p>摘要</p></li>"),
            });
            var badUrlTarget = new SearchTarget { Provider = SearchProviders.Tavily, Url = "https://bad host/search", Key = "test-key" };
            string r1 = await new SearchWebTool(new HttpClient(bingOk), () => badUrlTarget).ExecuteAsync(Args("{\"query\":\"q\"}"), CancellationToken.None);
            Check(r1.StartsWith("（Tavily 没连上：") && r1.Contains("1. 备胎") && bingOk.Seen.Count == 1, "搜索：网址非法抛 UriFormatException 时退回网页搜索");

            var boomHandler = new LambdaHandler(req => req.RequestUri!.Host == "www.bing.com"
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<li class=\"b_algo\"><h2><a href=\"https://x.example\">备胎</a></h2><p>摘要</p></li>") }
                : throw new InvalidOperationException("坏掉 token=ExampleValueForTestOnly"));
            var bochaTarget = SearchProviders.Target(new SearchConfig { Provider = SearchProviders.Bocha, Endpoint = "https://bocha.example/v1/web-search" }, "test-key");
            string r2 = await new SearchWebTool(new HttpClient(boomHandler), () => bochaTarget).ExecuteAsync(Args("{\"query\":\"q\"}"), CancellationToken.None);
            Check(r2.StartsWith("（博查 没连上：坏掉") && r2.Contains("1. 备胎") && boomHandler.Seen.Count == 2, "搜索：非网络异常（InvalidOperationException）时退回网页搜索");

            Check(!r2.Contains("ExampleValueForTestOnly"), "搜索：回给模型的错误已脱敏");
            var cancelHandler = new LambdaHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();
                bool canceled = false;
                try { await new SearchWebTool(new HttpClient(cancelHandler), () => bochaTarget).ExecuteAsync(Args("{\"query\":\"q\"}"), cts.Token); }
                catch (OperationCanceledException) { canceled = true; }
                Check(canceled && !cancelHandler.Seen.Any(req => req.RequestUri!.Host == "www.bing.com"), "搜索：调用方取消时照常抛出且不退回网页搜索");
            }

            // 7. 尽兴档 BudgetBook.Cap 返回 0，设置页两处按 <= 0 判不限
            var budget = new BudgetBook(null, new ManualClock(t0), () => new BudgetSettings { Level = BudgetLevel.Generous });
            Check(budget.Cap(CostKind.Proactive) == 0 && budget.Cap(CostKind.Side) == 0 && budget.Cap(CostKind.Vision) == 0
                && budget.Cap(CostKind.Search) == 0 && budget.Cap(CostKind.Image) == 40 && budget.Remaining(CostKind.Proactive) == int.MaxValue,
                "预算：尽兴档用 0 表示不限（出图 40），Remaining 返回 int.MaxValue");
            foreach (var rel in new[] { @"src\Plugin\Settings\SettingsBlocks.Connection.cs", @"src\Plugin\Settings\SettingsBlocks.Overview.cs" })
            {
                string src = File.ReadAllText(Path.Combine(RepoRoot(), rel));
                Check(!src.Contains("cap == int.MaxValue") && src.Contains("cap <= 0"), "预算界面：" + rel + " 按 cap <= 0 判不限");
            }

            // 8. models.json 坏了（null / {} / 语法坏）先试 .bak，不重写、不冲掉 .bak
            var seed = new LolisConfig { ApiBaseUrl = "https://seed.example", ApiKey = "sk-seed", Model = "m-seed" };
            void SaveGood(string mp, string name)
            {
                new ModelProfiles
                {
                    Items = new List<ModelProfile> { new ModelProfile { Name = name, BaseUrl = "https://a.example", ApiKey = "sk-a", Model = "m-a" } },
                    Current = name,
                }.Save(mp);
            }

            foreach (var (sub, brokenContent) in new[] { ("null-bak", "null"), ("empty-bak", "{}"), ("syntax-bak", "{坏") })
            {
                string sd = Path.Combine(dir, sub);
                Directory.CreateDirectory(sd);
                string mp = Path.Combine(sd, "models.json");
                SaveGood(mp, "备份甲");
                SaveGood(mp, "新版乙");   // 生成 .bak（内容为「备份甲」）
                File.WriteAllText(mp, brokenContent);
                var loaded = ModelProfiles.Load(mp, seed);
                Check(loaded.Find("备份甲") != null
                    && File.ReadAllText(mp + ".bak").Contains("备份甲")
                    && File.ReadAllText(mp).Contains("备份甲")
                    && Directory.GetFiles(sd, "models.json.bad-*").Length == 1,
                    "models.json：" + brokenContent + " 有好 .bak 时恢复并保住 .bak、另存 .bad-*");
            }

            foreach (var (sub, brokenContent) in new[] { ("null-nobak", "null"), ("empty-nobak", "{}") })
            {
                string sd = Path.Combine(dir, sub);
                Directory.CreateDirectory(sd);
                string mp = Path.Combine(sd, "models.json");
                File.WriteAllText(mp, brokenContent);
                var loaded = ModelProfiles.Load(mp, seed);
                Check(loaded.Items.Count > 0 && loaded.Find("seed.example · m-seed") != null && File.ReadAllText(mp) == brokenContent && !File.Exists(mp + ".bak"),
                    "models.json：" + brokenContent + " 无 .bak 时按 seed 顶着、不重写原文件");
            }

            {
                string sd = Path.Combine(dir, "lastgood");
                Directory.CreateDirectory(sd);
                string mp = Path.Combine(sd, "models.json");
                SaveGood(mp, "上次好的");
                Check(ModelProfiles.Load(mp, seed).Find("上次好的") != null, "（测试）先读入 LastGood");
                File.WriteAllText(mp, "{\"items\":[]}");
                var loaded = ModelProfiles.Load(mp, seed);
                Check(loaded.Find("上次好的") != null && File.ReadAllText(mp) == "{\"items\":[]}",
                    "models.json：无 .bak 且变成空 items 时回退 LastGood、不重写原文件");
            }

            {
                string sd = Path.Combine(dir, "both-bad");
                Directory.CreateDirectory(sd);
                string mp = Path.Combine(sd, "models.json");
                File.WriteAllText(mp, "{}");
                File.WriteAllText(mp + ".bak", "null");
                ModelProfiles.Load(mp, seed);
                Check(File.ReadAllText(mp) == "{}" && File.ReadAllText(mp + ".bak") == "null",
                    "models.json：主文件和 .bak 都无效时不重写任何一份");
            }

            {
                string sd = Path.Combine(dir, "locked");
                Directory.CreateDirectory(sd);
                string mp = Path.Combine(sd, "models.json");
                SaveGood(mp, "占住前的");
                Check(ModelProfiles.Load(mp, seed).Find("占住前的") != null, "（测试）先读入 LastGood");
                using (Hold(mp, FileShare.None))
                {
                    var loaded = ModelProfiles.Load(mp, seed);
                    Check(loaded.Find("占住前的") != null, "models.json：被占用时回退 LastGood");
                }
                Check(File.ReadAllText(mp).Contains("占住前的"), "models.json：被占用时原文件未动");
            }

            var stateLog = new List<string>();
            void DreamLog(string m) => stateLog.Add(Diagnosis.StateMessage("梦", m));
            string badDream = Path.Combine(dir, "dream.json");
            File.WriteAllText(badDream, "{");
            _ = new LolisChat.Kernel.StateFile<LolisChat.Features.Expression.DreamState>(badDream, JsonOptions.Data, DreamLog);
            Check(stateLog.Any(x => x.StartsWith("梦失败：dream.json") && Diagnosis.IsTrouble(x)), "梦：损坏的状态文件实际触发读失败回调");
            stateLog.Clear();
            string blocked = Path.Combine(dir, "blocked");
            File.WriteAllText(blocked, "占位");
            var dreamState = new LolisChat.Kernel.StateFile<LolisChat.Features.Expression.DreamState>(Path.Combine(blocked, "dream.json"), JsonOptions.Data, DreamLog);
            Check(!dreamState.Save() && stateLog.Any(x => x.StartsWith("梦失败：dream.json 存不进去") && Diagnosis.IsTrouble(x)), "梦：不能写入时实际触发存盘失败回调");
            const string stamp = "[2026-12-15 03:00:00] ";
            foreach (string category in new[] { "日记", "梦", "记忆" })
            {
                foreach (string reason in new[] { "401", "500", "没填密钥" })
                {
                    string entry = stamp + category + "失败：" + reason + " 私密内容";
                    string safe = Diagnosis.Scrub(entry);
                    Check(Diagnosis.IsProblemEntry(entry) && safe.Contains(reason == "没填密钥" ? "密钥" : reason)
                        && !safe.Contains("私密内容"), category + "：报告只记录失败类别 " + reason);
                }
                Check(!Diagnosis.IsProblemEntry(stamp + category + "：正文里写着失败：401")
                    && !Diagnosis.IsProblemEntry("换行后的正文：异常"), category + "：正文与续行不进入诊断");
            }
            foreach (var msg in new[] { "暂时读不到", "坏了，改用上一版备份", "存不进去" })
            {
                string entry = stamp + Diagnosis.StateMessage("梦", "dream.json " + msg);
                Check(Diagnosis.IsProblemEntry(entry) && Diagnosis.Scrub(entry).Contains("dream.json"), "梦状态：" + msg);
            }
            Check(!Diagnosis.IsProblemEntry(stamp + Diagnosis.StateMessage("梦", "dream.json 这次读到了")), "恢复读取不是报错");
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }
}
