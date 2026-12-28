using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Abilities;

/// <summary>主动搭话：调度、开口欲、活动结算。</summary>
internal static partial class Program
{
    private sealed class FakeEvents : LolisChat.Features.Companion.IActivityEventSource
    {
        public bool Fresh;
        public bool HasFresh(double life) => Fresh;
        public string NudgeText(double life) => "（整理）收拾桌面";
        public void MarkNudged(double life) => Fresh = false;
    }

    private static void ProactiveTests()
    {
        // 别名，免得和上面的命名冲突
        var active = new LolisChat.Features.Companion.ProactiveEnv { IsActiveApi = true, PetState = "Nomal" };
        DateTime T(int h, int m) => new DateTime(2026, 11, 30, h, m, 0);
        // 这几组测的是旧的「静默线」（开口欲只记录、不接管）；开口欲接管的在后面单独测
        LolisChat.Features.Companion.ProactiveConfig Cfg() => new LolisChat.Features.Companion.ProactiveConfig
        {
            IdleMinutes = 30, CooldownMinutes = 60, JitterMinutes = 15, DailyCap = 0, QuietFrom = 23, QuietTo = 8,
            ScheduledTime = "23:00", ProactiveMinGapMinutes = 15, AllowWhenWorking = true, ActivityNudge = true,
            Drive = { Mode = "shadow" },
        };
        LolisChat.Features.Companion.ProactiveScheduler New(DateTime start) =>
            new LolisChat.Features.Companion.ProactiveScheduler(new LolisChat.Features.Companion.ProactiveState(), start, () => 0.5);
        var K = typeof(LolisChat.Features.Companion.ProactiveKind);

        Console.WriteLine("[主动搭话·纯函数] 抖动 / 最小间隔 / 上限，与旧版语义一致");
        {
            var S = typeof(LolisChat.Features.Companion.ProactiveScheduler);
            var v = LolisChat.Features.Companion.ProactiveScheduler.JitterDecide(T(14, 0), DateTime.MinValue, 0, () => 0.5, out _);
            Check(v == LolisChat.Features.Companion.ProactiveScheduler.JitterVerdict.Speak, "jitter=0 够线就说");
            v = LolisChat.Features.Companion.ProactiveScheduler.JitterDecide(T(14, 0), DateTime.MinValue, 20, () => 1.5, out var due);
            Check(v == LolisChat.Features.Companion.ProactiveScheduler.JitterVerdict.StartWaiting && due < T(14, 20) && due > T(14, 19), "随机数越界被夹到 <1");
            Check(!LolisChat.Features.Companion.ProactiveScheduler.MinGapViolated(15, DateTime.MinValue, T(14, 0)), "从没开过口不算违反间隔");
            Check(LolisChat.Features.Companion.ProactiveScheduler.MinGapViolated(15, T(13, 50), T(14, 0)), "10 分钟 < 15 违反间隔");
            Check(!LolisChat.Features.Companion.ProactiveScheduler.QuotaExhausted(0, 99), "上限 0 = 不限");
            Check(LolisChat.Features.Companion.ProactiveScheduler.QuotaExhausted(3, 3), "上限 3 用了 3 次 = 用完");
        }

        Console.WriteLine("[主动搭话·普通线] 静默 30 → 抖动等到点 → 开口；中途有人说话就重摇");
        {
            var cfg = Cfg();
            var s = New(T(14, 0));
            Check(!s.Check(cfg, T(14, 10), active).Speak, "静默 10 分钟不开口");
            var d = s.Check(cfg, T(14, 31), active);
            Check(!d.Speak && d.Reason.Contains("随机等到 14:38"), "达标后先随机等（0.5×15 → 14:38）");
            Check(!s.Check(cfg, T(14, 35), active).Speak, "等待中不开口");
            s.NoteActivity(T(14, 36));
            Check(!s.Check(cfg, T(14, 39), active).Speak, "他中途说了话：等待作废");
            Check(!s.Check(cfg, T(15, 6), active).Speak, "重新静默满 30 → 重新摇（15:06 起等）");
            d = s.Check(cfg, T(15, 14), active);
            Check(d.Kind == LolisChat.Features.Companion.ProactiveKind.Idle && s.State.TodayCount == 1 && s.State.LastProactive == T(15, 14), "到点开口并记账");
            Check(!s.Check(cfg, T(15, 50), active).Speak, "开口后算刚聊过、冷却内不再说");
        }

        Console.WriteLine("[主动搭话·闸门] 非当前接口 / 安静时段 / 睡觉 / 上限");
        {
            var cfg = Cfg();
            var s = New(T(13, 0));
            var notActive = active; notActive.IsActiveApi = false;
            Check(s.Check(cfg, T(14, 0), notActive).Reason.Contains("不是 LolisChat"), "选了别的聊天接口时整套不动");
            var night = New(T(1, 0));
            Check(night.Check(cfg, T(2, 0), active).Reason.Contains("安静时段"), "凌晨 2 点安静时段");
            var qoff = Cfg(); qoff.QuietEnabled = false;
            Check(!qoff.InQuietHours(T(2, 0)) && qoff.QuietFrom == 23 && cfg.InQuietHours(T(2, 0)), "安静时段关掉：不算安静，时间设置保留");
            cfg.JitterMinutes = 0;
            var sleep = active; sleep.PetState = "Sleep";
            Check(s.Check(cfg, T(14, 0), sleep).Reason.Contains("睡觉"), "桌宠在睡觉不开口");
            var work = active; work.PetState = "Work"; cfg.AllowWhenWorking = false;
            Check(s.Check(cfg, T(14, 0), work).Reason.Contains("工作"), "工作中且没开 allowWhenWorking");
            cfg.AllowWhenWorking = true; cfg.DailyCap = 1;
            Check(s.Check(cfg, T(14, 0), active).Speak, "上限 1：第一次可以");
            Check(s.Check(cfg, T(16, 0), active).Reason.Contains("上限"), "上限 1：第二次被挡");
            Check(s.Check(cfg, T(16, 0).AddDays(1), active).Speak, "跨天计数清零");
        }

        Console.WriteLine("[主动搭话·定点] 23:00 被最小间隔挡住 → 欠着 → 补上；超过 30 分钟作废");
        {
            var cfg = Cfg();
            var s = New(T(20, 0));
            s.State.LastProactive = T(22, 50);
            var d = s.Check(cfg, T(23, 0), active);
            Check(!d.Speak && s.State.ScheduledPendingKey == "2026-11-30 23:00", "到点被间隔挡：记成欠着");
            d = s.Check(cfg, T(23, 6), active);
            Check(d.Kind == LolisChat.Features.Companion.ProactiveKind.Scheduled, "23:06 补上定点");
            Check(s.State.TodayCount == 0, "定点不占每日上限");
            Check(!s.Check(cfg, T(23, 7), active).Speak, "补完不再重复");

            var s2 = New(T(20, 0));
            var busy = active; busy.Busy = true;
            s2.Check(cfg, T(23, 0), busy);
            Check(!s2.Check(cfg, T(23, 31), active).Speak && s2.State.ScheduledPendingKey == null, "拖过 30 分钟作废");

            var s3 = New(T(20, 0));
            var sleep = active; sleep.PetState = "Sleep";
            Check(s3.Check(cfg, T(23, 0), sleep).Kind == LolisChat.Features.Companion.ProactiveKind.Scheduled, "定点：睡着也到点就说");
            var s4 = New(T(20, 0));
            var night = Cfg(); night.ScheduledTime = "02:30";
            Check(s4.Check(night, T(2, 30).AddDays(1), sleep).Kind == LolisChat.Features.Companion.ProactiveKind.Scheduled, "定点：设在睡觉时段中间也说得出来");
            Check(!s4.Check(night, T(2, 50).AddDays(1), sleep).Speak, "定点：睡着时也只说一次");
            var s5 = New(T(20, 0));
            Check(s5.Check(cfg, T(23, 0), active).Kind == LolisChat.Features.Companion.ProactiveKind.Scheduled, "定点：醒着时安静时段照样说");
        }

        Console.WriteLine("[主动搭话·活动线] 有新结算就给一次机会，不占普通上限");
        {
            var cfg = Cfg(); cfg.ActivityNudgeCooldownMinutes = 45; cfg.ActivityNudgeDailyCap = 2;
            var ev = new FakeEvents { Fresh = true };
            var s = New(T(14, 0)); s.Activity = ev;
            var d = s.Check(cfg, T(14, 1), active);
            Check(d.Kind == LolisChat.Features.Companion.ProactiveKind.Activity && d.Events == "（整理）收拾桌面" && !ev.Fresh, "活动搭话触发并标记已用");
            ev.Fresh = true;
            Check(!s.Check(cfg, T(14, 10), active).Speak, "最小间隔内不连说");
            Check(s.State.TodayCount == 0 && s.State.TodayActivityNudge == 1, "计数分开记");

            var ev2 = new FakeEvents { Fresh = true };
            var sn = New(T(0, 0)); sn.Activity = ev2;
            Check(sn.Check(cfg, T(0, 53), active).Kind == LolisChat.Features.Companion.ProactiveKind.Activity, "安静时段里醒着干完活：照样给一次机会");
            var sl = active; sl.PetState = "Sleep";
            var ev3 = new FakeEvents { Fresh = true };
            var sz = New(T(0, 0)); sz.Activity = ev3;
            Check(!sz.Check(cfg, T(0, 53), sl).Speak && ev3.Fresh, "睡着了不提，结算留着");
        }

        Console.WriteLine("[聊天记录] 活动结算那轮显示成备注");
        {
            var h = new List<Msg>
            {
                Msg.User("［实况 12-01］\n［系统·搭话机会｜这句话不是用户打的］现在是 00:53。\n你自己刚把一件事干完了，系统记了这么一笔：\n00:53 跳绳，做了 10分钟（1758.53 经验）\n他多半没看见"),
                Msg.Assistant("（玩耍）跳完了，腿有点软。"),
            };
            var v = ChatLog.Visible(h);
            Check(v.Count == 2 && v[0].IsNote && v[0].Text == "结算 · 00:53 跳绳，做了 10分钟（1758.53 经验）" && !v[1].IsUser && !v[1].IsNote, "结算行成备注，她的话照常");
        }

        Console.WriteLine("[活动结算] 识别、拆字段、去重、实况片段、接上搭话线、存盘");
        {
            string dir = Path.Combine(Path.GetTempPath(), "lolis-act-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string p = Path.Combine(dir, "activity_events.json");
            DateTime now = T(19, 33);
            var log = new LolisChat.Features.Companion.ActivityLog(p, () => now);
            Check(!log.Observe("今天学习完成了吗？"), "普通聊天不误认（只有完成词）");
            Check(!log.Observe("累计获得好感"), "只有结算词不认");
            Check(log.Observe("学书法完成啦, 累计获得 2274.53 经验 共计花费了20分钟"), "认出书法结算");
            var it = log.Items[0];
            Check(it.Activity == "学书法" && it.Reward == "2274.53 经验" && it.Cost == "20分钟", "拆出 活儿/收益/时长");
            Check(log.Observe("学书法完成啦, 累计获得 2274.53 经验 共计花费了20分钟") && log.Items.Count == 1, "一分钟内重复推送只记一条");
            now = T(19, 40);
            log.Observe("\\应援/完成啦, 累计赚了 179.52 金钱 共计花费了60分钟");
            Check(log.Items[1].Activity == "应援" && log.Items[1].Reward == "179.52 金钱", "去掉 \\应援/ 的花边");
            string frag = log.StateFragment(45);
            Check(frag == "你刚干完（他多半没看见，提不提随你）：19:33 学书法 20分钟、19:40 应援 60分钟", "实况片段不带收益数字");

            var cfg = Cfg(); cfg.ActivityNudgeDailyCap = 2;
            var s = New(T(19, 0)); s.Activity = log;
            var d = s.Check(cfg, T(19, 41), active);
            Check(d.Kind == LolisChat.Features.Companion.ProactiveKind.Activity && d.Events.Contains("19:33 学书法 20分钟") && !d.Events.Contains("2274"), "活动搭话拿到 {events}：不带挣了多少，写了她就照着报");
            Check(log.StateFragment(45) == null && !log.HasFresh(45), "搭过话后实况里不再摆出来");

            var reload = new LolisChat.Features.Companion.ActivityLog(p, () => T(19, 50));
            Check(reload.Items.Count == 2 && reload.Items.All(i => i.Nudged), "重启后从文件读回（含已用标记）");
            Check(reload.StateFragment(5) == null && reload.Items.Count == 0, "过期（超过 life 分钟）自动清掉");
            Directory.Delete(dir, true);
        }

        Console.WriteLine("[主动搭话·模板] 分节读取、注释跳过、空节回退、占位符");
        {
            string dir = Path.Combine(Path.GetTempPath(), "lolis-pro-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string p = Path.Combine(dir, "proactive_prompt.txt");
            File.WriteAllText(p, "# 注释\n[proactive]\n现在 {time}，静默 {idle} 分钟\n\n第二段\n[scheduled]\n# 只有注释\n[activity]\n干完了：{events}\n");
            string pro = LolisChat.Features.Companion.ProactivePrompts.Load(p, LolisChat.Features.Companion.ProactiveKind.Idle);
            Check(pro == "现在 {time}，静默 {idle} 分钟\n\n第二段".Replace("\n", Environment.NewLine), "proactive 节保留空行、去掉注释");
            Check(LolisChat.Features.Companion.ProactivePrompts.Load(p, LolisChat.Features.Companion.ProactiveKind.Scheduled) == LolisChat.Features.Companion.ProactivePrompts.Scheduled, "空节退回默认");
            string filled = LolisChat.Features.Companion.ProactivePrompts.Fill(LolisChat.Features.Companion.ProactivePrompts.Load(p, LolisChat.Features.Companion.ProactiveKind.Activity), T(9, 5), -1, "（学习）背单词");
            Check(filled == "干完了：（学习）背单词", "{events} 填充");
            Check(LolisChat.Features.Companion.ProactivePrompts.Fill("{time}/{idle}", T(9, 5), 42.9, null) == "09:05/42", "{time}{idle} 填充");
            File.WriteAllText(p, "没有分节的整份文本");
            Check(LolisChat.Features.Companion.ProactivePrompts.Load(p, LolisChat.Features.Companion.ProactiveKind.Idle) == "没有分节的整份文本", "无分节＝整份当 proactive");
            Check(LolisChat.Features.Companion.ProactivePrompts.Load(p, LolisChat.Features.Companion.ProactiveKind.Scheduled) == LolisChat.Features.Companion.ProactivePrompts.Scheduled, "无分节时 scheduled 用默认");

            string c = Path.Combine(dir, "proactive.json");
            File.WriteAllText(c, "{\"enabled\":true,\"idleMinutes\":30,\"dailyCap\":0,\"scheduledTime\":\"23:00\",\"jitterMinutes\":-5,\"allowWhenWorking\":true}");
            var cfg = LolisChat.Features.Companion.ProactiveConfig.LoadOrCreate(c);
            Check(cfg.DailyCap == 0 && cfg.AllowWhenWorking && cfg.JitterMinutes == 0 && cfg.CooldownMinutes == 60 && cfg.TryScheduled(out int hh, out _) && hh == 23,
                "旧 proactive.json 原样可读，缺省项用默认，负抖动夹成 0");
            Directory.Delete(dir, true);
        }

        Console.WriteLine("[模型档案] 从 config 建默认档案、切换写回、抓模型列表解析、挑默认、按档案价格算钱、thinking 参数可关");
        {
            string dir = Path.Combine(Path.GetTempPath(), "lolis_models_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string mp = Path.Combine(dir, "models.json");
            var seed = new LolisConfig { ApiBaseUrl = "https://api.deepseek.com/v1", ApiKey = "k-test", Model = "deepseek-v4-flash" };
            var ms = ModelProfiles.Load(mp, seed);
            var d0 = ms.CurrentProfile;
            Check(File.Exists(mp) && ms.Items.Count == 1 && d0.Name == "DeepSeek 官方" && d0.BaseUrl == "https://api.deepseek.com/v1" && d0.Model == "deepseek-v4-flash"
                && d0.ApiKey == "k-test" && d0.Currency == "USD" && d0.OffPeakFactor == 0.5 && d0.PriceMiss == 0.30, "没有 models.json：按 config 建「DeepSeek 官方」，价格同原来的 flash 牌价");
            ms.Items.Add(new ModelProfile { Name = ms.FreeName("新档案"), BaseUrl = "https://x.test/v1", ApiKey = "k2", Model = "m2", ThinkingParam = false, PriceHit = 1, PriceMiss = 2, PriceOut = 8, Currency = "CNY", OffPeakFactor = 1 });
            ms.Current = "新档案";
            ms.Save(mp);
            var re = ModelProfiles.Load(mp, null);
            Check(re.Items.Count == 2 && re.CurrentProfile.Name == "新档案" && re.FreeName("新档案") == "新档案 2", "存盘读回；新名字不重名");
            var patch = ModelProfiles.ConfigPatch(re.CurrentProfile);
            Check((string)patch["ApiBaseUrl"] == "https://x.test/v1" && (string)patch["Model"] == "m2" && (bool)patch["ThinkingParam"] == false && (string)patch["Profile"] == "新档案", "切换：写进 config 的键");

            var ids = ModelApi.ParseModelIds("{\"object\":\"list\",\"data\":[{\"id\":\"deepseek-v4-pro\"},{\"id\":\"deepseek-v4-flash\"},{\"id\":\"deepseek-v4-flash\"}]}");
            Check(ids.SequenceEqual(new[] { "deepseek-v4-flash", "deepseek-v4-pro" }), "解析 /models：去重、排序");
            Check(ModelApi.ParseModelIds("{\"models\":[{\"name\":\"a\"},\"b\"]}").SequenceEqual(new[] { "a", "b" }), "别家格式（models/name、纯字符串）也认");
            Check(ModelApi.PickDefault(ids) == "deepseek-v4-flash" && ModelApi.PickDefault(new[] { "gpt-x", "gpt-chat" }) == "gpt-chat" && ModelApi.PickDefault(new[] { "b", "a" }) == "b", "挑默认：flash > chat > 第一个");

            var pricing = new LolisChat.Features.Abilities.Pricing(null, 7.0) { ProfileLookup = n => re.Find(n) };
            DateTime peak = new DateTime(2026, 12, 1, 10, 0, 0), off = new DateTime(2026, 12, 1, 20, 0, 0);
            var r1 = new LolisChat.Features.Abilities.UsageRecord { Time = peak, Profile = "新档案", Model = "m2", CacheHit = 1_000_000, CacheMiss = 1_000_000, Completion = 1_000_000 };
            Check(Math.Abs(pricing.Cost(r1) - 11.0 / 7.0) < 1e-9, "按档案价格算（CNY 换成 USD）");
            var r2 = new LolisChat.Features.Abilities.UsageRecord { Time = off, Profile = "DeepSeek 官方", Model = "deepseek-flash", CacheHit = 0, CacheMiss = 1_000_000, Completion = 0 };
            Check(Math.Abs(pricing.Cost(r2) - 0.15) < 1e-9, "档案闲时折扣 ×0.5");
            var r3 = new LolisChat.Features.Abilities.UsageRecord { Time = peak, Model = "deepseek-flash", CacheMiss = 1_000_000 };
            Check(Math.Abs(pricing.Cost(r3) - 0.30) < 1e-9, "旧记录没有档案名：照旧按 flash 牌价");
            var r4 = new LolisChat.Features.Abilities.UsageRecord { Time = peak, Profile = "删掉了的", Model = "other", CacheMiss = 1_000_000 };
            Check(pricing.Cost(r4) == 0, "档案找不到、也不是 flash：不算钱");
            var r5 = new LolisChat.Features.Abilities.UsageRecord { Time = peak, Profile = "新档案", Model = "m2", Prompt = 1_000_000, CacheHit = 0, CacheMiss = 0, Completion = 0 };
            Check(Math.Abs(pricing.Cost(r5) - 2.0 / 7.0) < 1e-9, "中转不报缓存（命中、未命中都是 0）：整段输入按未命中算");

            var cfgOn = new LolisConfig { Model = "m", ThinkingLevel = "high", ThinkingParam = true };
            var cfgOff = new LolisConfig { Model = "m", ThinkingLevel = "high", ThinkingParam = false };
            Check(DeepSeekClient.BuildBody(cfgOn, new List<Msg> { Msg.User("x") }, null)["thinking"]?["type"]?.ToString() == "enabled"
                && !DeepSeekClient.BuildBody(cfgOff, new List<Msg> { Msg.User("x") }, null).ContainsKey("thinking"), "档案关了 thinking 参数：请求里就不带");
            var relay = ModelProfiles.Seed(new LolisConfig { ApiBaseUrl = "https://api.relay.example.com", ApiKey = "k", Model = "gemini-4-neon" });
            Check(relay.Count == 2 && relay[0].Name == "relay.example.com · gemini-4-neon" && !relay[0].HasPrice && relay[0].ApiKey == "k"
                && relay[1].Name == "DeepSeek 官方" && relay[1].ApiKey == "" && relay[1].HasPrice, "现在用的是别家接口：按域名起名、不乱套 DeepSeek 价格，另附一份空密钥的 DeepSeek 模板");
            var lvDs = new LolisConfig { Model = "m", ThinkingLevel = "medium", ThinkingParam = true, EffortStyle = "deepseek" };
            var bDs = DeepSeekClient.BuildBody(lvDs, new List<Msg> { Msg.User("x") }, null);
            Check(bDs["thinking"]?["type"]?.ToString() == "enabled" && bDs["reasoning_effort"]?.ToString() == "high", "DeepSeek 写法：中 → high（它只有 low/high/max）");
            var bDsOff = DeepSeekClient.BuildBody(new LolisConfig { Model = "m", ThinkingLevel = "off", EffortStyle = "deepseek" }, new List<Msg> { Msg.User("x") }, null);
            Check(bDsOff["thinking"]?["type"]?.ToString() == "disabled" && !bDsOff.ContainsKey("reasoning_effort"), "DeepSeek 写法：关 → thinking=disabled、不发档位");
            var bOa = DeepSeekClient.BuildBody(new LolisConfig { Model = "m", ThinkingLevel = "off", ThinkingParam = false, EffortStyle = "openai" }, new List<Msg> { Msg.User("x") }, null);
            Check(!bOa.ContainsKey("thinking") && bOa["reasoning_effort"]?.ToString() == "none", "OpenAI 写法：关 → reasoning_effort=none");
            Check(LolisConfig.EffortValue("openai", "max") == "high" && LolisConfig.EffortValue("deepseek", "max") == "max" && LolisConfig.EffortValue("none", "high") == null, "最高：OpenAI 按 high、DeepSeek 用 max；不发就是不发");
            Check(new LolisConfig().EffectiveThinkingLevel == "off" && new LolisConfig { ThinkingLevel = " High " }.EffectiveThinkingLevel == "high"
                && new LolisConfig { ThinkingLevel = "" }.EffectiveThinkingLevel == "off" && new LolisConfig { ThinkingLevel = "乱写" }.EffectiveThinkingLevel == "off", "默认关；写了就用档位（不分大小写）；空着、乱写都当关");
            var wl = new LolisConfig { ThinkingLevel = "high", WorkThinkingLevel = "max" }.ForWork();
            Check(wl.EffectiveThinkingLevel == "max" && new LolisConfig { ThinkingLevel = "high" }.NoThinking().EffectiveThinkingLevel == "off", "工作台用自己的档位；挑活强制关");
            Directory.Delete(dir, true);
        }

        Console.WriteLine("[心气] 被晾、冷落、被凶、低分往下掉；说话、回她、夸、高分往回升；倍率和实况词");
        {
            // 用「失落」那套说法核对字句（默认的照人设只是换了说法，涨跌规则一样）
            // 掉多少写死：默认的数会再调
            var mc = new LolisChat.Features.Companion.MoraleConfig { LowStyle = LolisChat.Features.Companion.MoraleStyle.Sad, IgnoredLoss = 12, LonelyLossPerHour = 5 };
            var mo = new LolisChat.Features.Companion.Morale(60, null, T(9, 0), new LolisChat.Features.Companion.HurtState { On = true });   // 伤着心：不停在低落那条线上，一路掉下去看各档的说法
            Check(mo.Word(mc) == null && mo.Rate(mc) == 1, "平常：不提、不改涨速");
            mo.Ignored(mc); mo.Ignored(mc);
            Check(mo.Value == 36 && mo.Word(mc).StartsWith("心气：有点灰心（主动说的话他没理）；还没缓过来") && mo.Rate(mc) == 0.75, "被晾两次：有点灰心，带原因，开口变少");
            mo.Step(T(11, 0), mc, false);
            mo.Step(T(11, 10), mc, false);
            Check(mo.Value == 36, "他说过话没满 3 小时：不算冷落");
            for (int i = 0; i <= 12; i++) mo.Step(T(13, 0).AddMinutes(i * 10), mc, false);
            Check(Math.Abs(mo.Value - (36 - 5.0 * 130 / 60)) < 0.01 && mo.Reason == "他好久没跟你说话了", "3 小时后每小时掉 5（一步最多算 10 分钟）");
            var quiet = new LolisChat.Features.Companion.Morale(50, null, T(9, 0));
            quiet.Step(T(23, 0), mc, true); quiet.Step(T(23, 10), mc, true);
            Check(quiet.Value == 50, "安静时段不算冷落");
            Check(mo.UserSaid("你好烦啊闭嘴", T(15, 0), mc) == "凶" && mo.Value < 20 && mo.Word(mc).StartsWith("心气：很灰心") && mo.Rate(mc) == 0.4, "被凶：很灰心，开口更少");
            double v0 = mo.Value;
            Check(mo.UserSaid("在吗", T(15, 1), mc) == null && Math.Abs(mo.Value - (v0 + 6)) < 0.01, "说话：回一点（低落时加分翻倍）");
            mo.UserSaid("在吗", T(15, 2), mc);
            Check(Math.Abs(mo.Value - (v0 + 6)) < 0.01, "说话加分 10 分钟只算一次");
            var up = new LolisChat.Features.Companion.Morale(0, null, T(9, 0));
            up.Answered(mc); up.UserSaid("谢谢你，辛苦了", T(15, 30), mc); up.Scored(9, mc);
            Check(Math.Abs(up.Value - 48) < 0.01, "回她 +8、夸 +8、高分 +8（低于 50 时都翻倍）");
            var noBoost = new LolisChat.Features.Companion.Morale(30, null, T(9, 0));
            noBoost.Answered(new LolisChat.Features.Companion.MoraleConfig { LowGainBoost = 1 });
            Check(noBoost.Value == 38, "lowGainBoost = 1：低落时不加成");
            var dc = new LolisChat.Features.Companion.DriveConfig();
            var late = new LolisChat.Features.Companion.SpeakDrive(() => 1);
            late.Step(T(18, 0), dc); late.SheSpoke(T(18, 49), true, dc);
            late.Step(T(18, 59), dc); late.Step(T(19, 9), dc); late.Step(T(19, 10), dc);
            Check(late.AwaitingSince == DateTime.MinValue && late.UserSpoke(T(19, 47), dc) && late.LastAnswerLate && late.ColdUntil == DateTime.MinValue, "判过没回，一小时后他回话：也算回了她那句（晚回），解掉懒劲");
            Check(!late.UserSpoke(T(19, 50), dc), "晚回只算一次");
            late.SheSpoke(T(20, 0), true, dc); late.Step(T(20, 10), dc); late.Step(T(20, 21), dc);
            Check(!late.UserSpoke(T(23, 30), dc), "超过 lateAnswerMinutes 才回：不算");
            var hi = new LolisChat.Features.Companion.Morale(88, null, T(9, 0));
            hi.UserSaid("摸摸，好可爱", T(9, 1), mc);
            Check(hi.Word(mc) == "心气：美滋滋（被他夸了）" && hi.Rate(mc) == 1.25, "高兴：带原因，开口多一点");
            hi.Scored(2, mc); hi.Scored(3, mc);
            Check(Math.Abs(hi.Value - 70.4) < 0.01 && hi.Word(mc) == null && hi.Level == "有点开心", "还在高兴档但刚挨了低分：实况里不提高兴");
            string lv = string.Join(",", new[] { 100.0, 85, 84.9, 75, 65, 64.9, 50, 49.9, 40, 30, 20, 19.9, 0 }.Select(v => LolisChat.Features.Companion.MoraleBand.Of(v).Name));
            Check(lv == "美滋滋,美滋滋,挺高兴,挺高兴,有点开心,平常,平常,有点闷,有点闷,有点灰心,挺失落,很灰心,很灰心", "八档边界：" + lv);
            var tr = new LolisChat.Features.Companion.Morale(60, null, T(9, 0)); tr.Treat(mc, "收到了心心念念的东西");
            Check(tr.Word(mc) == "心气：挺高兴（收到了心心念念的东西）" && new LolisChat.Features.Companion.Morale(tr.Value, tr.Reason, T(9, 0)).Word(mc) == tr.Word(mc), "收到心愿：挺高兴；重启后还记得是好事");
            Check(!new LolisChat.Features.Companion.MoraleConfig().AngerWords.Contains("滚"), "单字「滚」不算凶（会误伤「滚动」）");
            var off = new LolisChat.Features.Companion.MoraleConfig { Enabled = false };
            var lo = new LolisChat.Features.Companion.Morale(5, "x", T(9, 0));
            Check(lo.Word(off) == null && lo.Rate(off) == 1, "关掉：不影响任何东西");
        }

        Console.WriteLine("[开口欲] 时间涨、信号加减、被晾着就冷、被回了就暖、概率、接管普通搭话");
        {
            var dc = new LolisChat.Features.Companion.DriveConfig();
            var P = (Func<double, double>)(v => LolisChat.Features.Companion.SpeakDrive.Probability(v, dc));
            Check(P(30) == 0 && P(10) == 0, "门槛以下不开口");
            Check(Math.Abs(P(90) - 0.12) < 1e-9 && P(60) > 0.02 && P(60) < 0.04 && P(500) == dc.MaxPerMinute, "按平方往上长、封顶");
            Check(new LolisChat.Features.Companion.DriveConfig().On && !new LolisChat.Features.Companion.DriveConfig().Shadow, "默认由开口欲接管（攒够了想说的话才来找你）");

            double roll = 0.99;
            var drv = new LolisChat.Features.Companion.SpeakDrive(() => roll);
            drv.Step(T(10, 0), dc);
            drv.Step(T(10, 20), dc);
            Check(Math.Abs(drv.Value - 10) < 1e-9, "一步最多算 10 分钟（防睡眠后猛跳）");
            drv.Step(T(10, 30), dc);
            Check(Math.Abs(drv.Value - 20) < 1e-9, "每分钟 +1");
            drv.AddRate(() => 1.5);
            drv.Step(T(10, 40), dc);
            Check(Math.Abs(drv.Value - 35) < 1e-9, "倍率乘上去");
            drv.Bump(30, dc);
            Check(Math.Abs(drv.Value - 65) < 1e-9, "一次性加");
            Check(!drv.Roll(1, dc), "骰子没中");
            roll = 0.0;
            Check(drv.Roll(1, dc), "骰子中了");

            drv.SheSpoke(T(10, 41), true, dc);
            Check(drv.Value == 0 && drv.AwaitingSince == T(10, 41), "她主动开口：清零、等他回");
            drv.Step(T(10, 50), dc); drv.Step(T(11, 0), dc); drv.Step(T(11, 2), dc);
            Check(Math.Abs(drv.Value - 2 * 1.5 * 0.4) < 1e-9 && drv.ColdUntil == T(11, 2).AddMinutes(60) && drv.AwaitingSince == DateTime.MinValue, "20 分钟没回：清零、冷一小时");
            drv.Step(T(11, 12), dc);
            Check(Math.Abs(drv.Value - 12 * 1.5 * 0.4) < 1e-9, "冷的时候涨得慢");

            var w = new LolisChat.Features.Companion.SpeakDrive(() => 1);
            w.Step(T(12, 0), dc);
            w.SheSpoke(T(12, 0), true, dc);
            w.UserSpoke(T(12, 5), dc);
            w.SheSpoke(T(12, 6), false, dc);
            w.Step(T(12, 7), dc);
            Check(Math.Abs(w.Value - (dc.WarmStart + 7)) < 1e-9 && w.ColdUntil == DateTime.MinValue, "他回了她主动说的话：下一轮从暖起步");
            w.SheSpoke(T(12, 8), true, dc);
            w.Step(T(12, 9), dc);
            Check(Math.Abs(w.Value - 2) < 1e-9, "暖意只管一次");

            var cfg = Cfg(); cfg.Drive.Mode = "on"; cfg.QuietEnabled = false;
            var s = New(T(14, 0));
            var envNo = active; envNo.DriveWants = false;
            var envYes = active; envYes.DriveWants = true;
            Check(!s.Check(cfg, T(14, 1), envNo).Speak, "on 模式：骰子没中不开口");
            var d = s.Check(cfg, T(14, 2), envYes);
            Check(d.Kind == LolisChat.Features.Companion.ProactiveKind.Idle, "on 模式：骰子中了就开口（不管静默/冷却/抖动）");
            Check(!s.Check(cfg, T(14, 10), envYes).Speak, "最小间隔仍是硬闸");
            var sleepy = envYes; sleepy.PetState = "Sleep";
            Check(!s.Check(cfg, T(15, 0), sleepy).Speak, "睡着不开口");
            cfg.QuietEnabled = true;
            Check(s.Check(cfg, T(2, 0).AddDays(1), envYes).Reason?.Contains("安静") == true, "安静时段是硬闸");
        }
    }
}
