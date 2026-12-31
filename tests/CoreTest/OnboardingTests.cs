#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Features.Life;

/// <summary>乙_内测新手 四个修复的回归测试（全部只调用 Core / Features 纯逻辑）。</summary>
internal static partial class Program
{
    private static void OnboardingTests()
    {
        Console.WriteLine("[修复乙-1] 定点默认关、睡着照说、睡着/安静时段不进入等回不扣心气");
        {
            var def = new ProactiveConfig();
            Check(def.ScheduledTime == "" && !def.TryScheduled(out _, out _), "定点那句默认为空（关闭）");
            var kept = new ProactiveConfig { ScheduledTime = "23:00" };
            ProactiveConfig.Normalize(kept);
            Check(kept.TryScheduled(out int kh, out int km) && kh == 23 && km == 0, "用户已设成 23:00 时 Normalize 不改动");

            DateTime T(int h, int m) => new DateTime(2026, 12, 20, h, m, 0);
            var cfg = new ProactiveConfig { ScheduledTime = "23:00", Drive = { Mode = "on" } };
            var sleep = new ProactiveEnv { IsActiveApi = true, PetState = "Sleep", QuietRest = "安静时段" };
            var sched = new ProactiveScheduler(new ProactiveState(), T(20, 0), () => 0.5);
            Check(sched.Check(cfg, T(23, 0), sleep).Kind == ProactiveKind.Scheduled, "安静时段里、睡着时定点照说（时间是他定的）");

            // 睡着 / 安静时段开口：不进入 AwaitingSince，不扣心气、不冷
            var dc = new DriveConfig();
            var dDirect = new SpeakDrive(() => 1);
            dDirect.SheSpoke(T(23, 0), true, dc, expectReply: false);
            Check(dDirect.AwaitingSince == DateTime.MinValue, "SpeakDrive.SheSpoke(expectReply: false) 不进入等回");

            void CheckNoPenalty(string name, bool quiet, string petState, DateTime at)
            {
                var drive = new SpeakDrive(() => 1);
                var morale = new Morale(60, null, at.AddMinutes(-10));
                var s = new ProactiveScheduler(new ProactiveState(), at.AddHours(-1), () => 0.5);
                var loop = new CompanionLoop(s, drive, morale, () => cfg, () => 0.5);
                bool ignored = false;
                loop.Ignored += _ => ignored = true;
                loop.Tick(new CompanionInputs { Now = at, PetState = petState, Quiet = quiet });
                loop.SheSpoke(at, proactive: true, canSee: true);
                loop.Tick(new CompanionInputs { Now = at.AddMinutes(10), PetState = petState, Quiet = quiet });
                loop.Tick(new CompanionInputs { Now = at.AddMinutes(20), PetState = petState, Quiet = quiet });
                loop.Tick(new CompanionInputs { Now = at.AddMinutes(25), PetState = petState, Quiet = quiet });
                Check(drive.AwaitingSince == DateTime.MinValue && !ignored && morale.Value == 60 && drive.ColdUntil == DateTime.MinValue, name);
            }
            CheckNoPenalty("安静时段开口：不进入等回、不扣心气、不冷", quiet: true, petState: "Nomal", T(23, 0));
            CheckNoPenalty("睡着时开口：不进入等回、不扣心气、不冷", quiet: false, petState: "Sleep", T(14, 0));

            // 醒着说完进入等回，随后进安静时段或睡着：判未看见，不扣心气、不冷
            var driveLate = new SpeakDrive(() => 1);
            var moraleLate = new Morale(60, null, T(22, 40));
            var loopLate = new CompanionLoop(new ProactiveScheduler(new ProactiveState(), T(21, 0), () => 0.5), driveLate, moraleLate, () => cfg, () => 0.5);
            loopLate.Tick(new CompanionInputs { Now = T(22, 50), PetState = "Nomal", Quiet = false });
            loopLate.SheSpoke(T(22, 50), proactive: true, canSee: true);
            Check(driveLate.AwaitingSince == T(22, 50), "醒着且非安静时段开口会进入等回");
            loopLate.Tick(new CompanionInputs { Now = T(23, 0), PetState = "Nomal", Quiet = true });
            loopLate.Tick(new CompanionInputs { Now = T(23, 10), PetState = "Nomal", Quiet = true });
            loopLate.Tick(new CompanionInputs { Now = T(23, 12), PetState = "Nomal", Quiet = true });
            Check(moraleLate.Value == 60 && driveLate.ColdUntil == DateTime.MinValue, "等回期间进入安静时段：不扣心气、不冷");
        }

        Console.WriteLine("[修复乙-2] 不支持出图地址判断与失败状态存盘");
        {
            Check(PaintLogic.IsNoImageHost("https://api.deepseek.com") && PaintLogic.IsNoImageHost("api.deepseek.com")
                && !PaintLogic.IsNoImageHost("https://deepseek-proxy.example.com/v1") && !PaintLogic.IsNoImageHost("https://relay.example.com/v1"),
                "IsNoImageHost 只拦 DeepSeek 官方域名，不误伤名字带 deepseek 的中转站");

            string dir = Path.Combine(Path.GetTempPath(), "lolis-fixb-paint-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string p = Path.Combine(dir, "paint_state.json");
                File.WriteAllText(p, "{\"Count\":2}");
                var sf = PaintState.Open(p);
                Check(sf.Value.Count == 2 && sf.Value.LastError == null && !sf.Value.ErrorNotified, "旧 paint_state 缺新字段时保留原计数且默认未失败、未提示");
                sf.Value.LastError = "接口 404";
                sf.Value.ErrorNotified = true;
                sf.Save();
                var back = PaintState.Open(p).Value;
                Check(back.LastError == "接口 404" && back.ErrorNotified, "失败提示状态能存盘读回");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        Console.WriteLine("[修复乙-3] 服务商预设直接填表、不带旧密钥、地址一致校验");
        {
            var dsPreset = ModelPresets.All.First(p => p.Name == "DeepSeek 官方");
            var qwenPreset = ModelPresets.All.First(p => p.Name == "阿里云百炼");
            var ollamaPreset = ModelPresets.All.First(p => p.Name == "本地 Ollama");

            var emptyDs = dsPreset.ToProfile("DeepSeek 官方");
            var r1 = ModelPresets.ApplyPreset(qwenPreset, emptyDs, new[] { "DeepSeek 官方" });
            Check(r1.Name == "阿里云百炼" && r1.BaseUrl == qwenPreset.BaseUrl
                && r1.Model == "qwen-plus" && r1.ApiKey == "" && r1.PriceMiss == 0
                && r1.OffPeakFactor == 1 && !r1.ThinkingParam, "空密钥默认档案选预设：直接填好地址/模型/参数/价格");

            var keyedDs = dsPreset.ToProfile("DeepSeek 官方");
            keyedDs.ApiKey = "sk-real-ds";
            var r2 = ModelPresets.ApplyPreset(qwenPreset, keyedDs, new[] { "DeepSeek 官方" });
            Check(r2.Name == "阿里云百炼" && r2.BaseUrl == qwenPreset.BaseUrl && r2.ApiKey == "" && keyedDs.ApiKey == "sk-real-ds", "已有密钥的档案选预设：就改这一份，旧密钥绝不带过去");
            Check(ModelPresets.ApplyPreset(qwenPreset, new ModelProfile { Name = "我的线路", ApiKey = "k" }, new[] { "我的线路" }).Name == "我的线路", "他自己起的名字不动");
            Check(ModelPresets.SameOrigin("https://API.deepseek.com/v1", dsPreset.BaseUrl) && !ModelPresets.SameOrigin(qwenPreset.BaseUrl, dsPreset.BaseUrl) && !ModelPresets.SameOrigin("", "") && !ModelPresets.SameOrigin("http://api.deepseek.com", dsPreset.BaseUrl), "存着的密钥只算原来那个地址的：换了协议、域名都不算");

            var r3 = ModelPresets.ApplyPreset(qwenPreset, new ModelProfile { Name = "新档案", ApiKey = "" }, new[] { "新档案", "阿里云百炼" });
            Check(r3.Name == "阿里云百炼 2", "重名时自动避开");

            var r4 = ModelPresets.ApplyPreset(dsPreset, emptyDs, new[] { "DeepSeek 官方" });
            Check(r4.Name == "DeepSeek 官方" && r4.PriceMiss > 0, "空密钥同名档案重选自己不加序号 2");

            Check(ModelPresets.HostMatchesPreset(qwenPreset, "https://dashscope.aliyuncs.com/compatible-mode/v1")
                && !ModelPresets.HostMatchesPreset(qwenPreset, "https://api.deepseek.com")
                && ModelPresets.HostMatchesPreset(ollamaPreset, "http://localhost:11434/v1")
                && !ModelPresets.HostMatchesPreset(ollamaPreset, "http://localhost:1234/v1")
                && ModelPresets.HostMatchesPreset(null, "https://anything.example"), "HostMatchesPreset 按协议+域名+端口严格比对（区分 Ollama/LM Studio）");
        }

        Console.WriteLine("[修复乙-4] 新手引导打招呼失败归类");
        {
            Check(ConnectTrouble.Greeting(false, false, "", false).kind == "还没有接入模型", "没填密钥 → 没接模型");
            Check(ConnectTrouble.Greeting(true, false, "档案「DeepSeek 官方」还没填密钥。", false).kind == "还没有接入模型", "报错含还没填密钥 → 没接模型");
            Check(ConnectTrouble.Greeting(true, true, "今天的旁路请求额度用完了", false).kind == "今天的预算已用完", "预算用完优先于额度词");
            Check(ConnectTrouble.Greeting(true, false, "「DeepSeek 官方」无法连接（接口报 401）", false).kind == "密钥无效", "401 → 密钥不对");
            Check(ConnectTrouble.Greeting(true, false, "「DeepSeek 官方」无法连接（接口报 402）", false).kind == "余额或额度不足", "402 → 余额或额度不足");
            Check(ConnectTrouble.Greeting(true, false, "API 429：insufficient_quota", false).kind == "余额或额度不足", "429 且含 quota → 余额或额度不足");
            Check(ConnectTrouble.Greeting(true, false, "「DeepSeek 官方」无法连接（接口报 429）", false).kind == "请求太频繁", "429 → 请求太频繁");
            Check(ConnectTrouble.Greeting(true, false, "API 404：model not found", false).kind == "地址或模型不正确", "404/模型 → 地址或模型不对");
            Check(ConnectTrouble.Greeting(true, false, "connect failed after 4000ms (timeout)", false).kind == "无法连接网络", "4000ms 超时不误判为 400");
            Check(ConnectTrouble.Greeting(true, false, "「中转」无法连接（超时）", false).kind == "无法连接网络", "超时 → 网络连不上");
            Check(ConnectTrouble.Greeting(true, false, null, true).kind == "她这次没有回复", "silent → 她这次没出声");
            Check(ConnectTrouble.Greeting(true, false, "未知错误", false).where.Contains("对话线路"), "兜底提示给出设置入口");
        }
    }
}
