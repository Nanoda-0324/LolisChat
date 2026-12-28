using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Dialogue;
using LolisChat.Features.Expression;
using LolisChat.Features.Senses;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.Storage;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.World;

/// <summary>专项复查（ba5d21c）找出来、修过的问题：每条守一个回归。</summary>
internal static partial class Program
{
    /// <summary>冒气泡时卡住（等测试放行），或者干脆不冒。</summary>
    private sealed class GateSpeaker : ISpeaker
    {
        public readonly List<SpokenLine> Lines = new List<SpokenLine>();
        public ManualResetEventSlim Entered = new ManualResetEventSlim(false);
        public ManualResetEventSlim Go = new ManualResetEventSlim(true);
        public string Skip;
        public SpeakResult Speak(SpokenLine line)
        {
            Entered.Set();
            Go.Wait(TimeSpan.FromSeconds(10));
            if (Skip != null) return SpeakResult.Skip(Skip);
            lock (Lines) Lines.Add(line);
            return SpeakResult.Ok;
        }
    }

    private static void NumFormatTest()
    {
        Console.WriteLine("[界面数字] 按中文写法，不跟系统语言走");
        var was = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
            double rate = 0.633, cost = 1.5;
            Check(Num.Format($"命中率 {rate:P1}，约 ¥{cost:0.00}，{1234567:N0} tokens") == "命中率 63.3%，约 ¥1.50，1,234,567 tokens", "德语系统上界面数字也是 63.3%、1.50、1,234,567");
            Check(2.5.ToString("0.0", Num.Culture) == "2.5", "单个数字：小数点");
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = was; }
    }

    private static async Task ReviewFixTests4Voice()
    {
        Console.WriteLine("[专项复查] 开口仲裁、没说出口的那轮");
        var clock = new ManualClock(new DateTime(2026, 12, 17, 10, 0, 0));
        WorldSnapshot W() => new WorldSnapshot { Now = clock.Now };

        // 05：第一句正在冒气泡时他开口，后来才排进来的紧急提醒不能被误作废
        {
            var sp = new GateSpeaker();
            sp.Go.Reset();
            var voice = new VoiceArbiter(sp, clock, () => new VoiceRules(), new LolisChat.Kernel.MemoryLog());
            voice.Offer(new Utterance("嘀咕", _ => Task.FromResult(new SpokenLine("第一句"))) { DropWhenUserSpeaks = true, NeedsPresence = false });
            var t1 = voice.Tick(W());
            Check(sp.Entered.Wait(TimeSpan.FromSeconds(5)), "（测试）第一句进了冒气泡");
            voice.UserSpoke();
            sp.Go.Set();
            await t1;
            string dropped = null;
            voice.Offer(new Utterance("线路提示", _ => Task.FromResult(new SpokenLine("线路恢复了"))) { Priority = VoicePriority.Urgent, NeedsPresence = false, Dropped = w => dropped = w });
            var t2 = voice.Tick(W());
            if (t2 != null) await t2;
            Check(sp.Lines.Count == 2 && dropped == null, "仲裁：冒气泡期间他开口，不会把下一句紧急提醒当成被作废");
        }

        // 06：宿主没冒气泡（嘀咕补不进历史）就不算说过，不进冷却、不回调说完
        {
            var sp = new GateSpeaker { Skip = "他正在说话" };
            var voice = new VoiceArbiter(sp, clock, () => new VoiceRules(), new LolisChat.Kernel.MemoryLog());
            bool spoken = false; string dropped = null; bool? settled = null;
            voice.Offer(new Utterance("嘀咕", _ => Task.FromResult(new SpokenLine("哼") { Settle = s => settled = s })) { NeedsPresence = false, Spoken = _ => spoken = true, Dropped = w => dropped = w });
            var t = voice.Tick(W());
            if (t != null) await t;
            Check(!spoken && dropped == "他正在说话" && voice.LastSpoke == DateTime.MinValue && settled == false, "仲裁：气泡没冒就走作废，不进冷却");
        }

        // 主动搭话：想的时候他开口了，生成完的那句交回去撤回（Settle(false)）
        {
            var sp = new GateSpeaker();
            var voice = new VoiceArbiter(sp, clock, () => new VoiceRules(), new LolisChat.Kernel.MemoryLog());
            var gate = new TaskCompletionSource<SpokenLine>();
            bool? settled = null;
            bool cancelled = false;
            voice.Offer(new Utterance("主动搭话", ct => { ct.Register(() => cancelled = true); return gate.Task; }) { DropWhenUserSpeaks = true, NeedsPresence = false });
            var t = voice.Tick(W());
            voice.UserSpoke();
            gate.SetResult(new SpokenLine("在干嘛") { Settle = s => settled = s });
            if (t != null) await t;
            Check(cancelled && settled == false && sp.Lines.Count == 0, "仲裁：他开口了会取消正在想的那句，想完的结果撤回");
        }

        // 对话层：等结局的那一轮先不进共享历史（不进下一轮请求、不落盘）；说出口才接上、发 TurnCompleted，没说出口就扔掉
        {
            var e = new Env();
            var turns = new List<TurnInfo>();
            e.Events.TurnCompleted += turns.Add;
            e.Api.Script.Enqueue(FakeApi.Text("在干嘛呀"));
            var r1 = new TurnReceipt();
            await e.Agent.RunTurnAsync("系统提示", "［实况］", CancellationToken.None, "proactive-proactive", "［系统·主动搭话｜短版］", receipt: r1);
            Check(turns.Count == 0 && r1.Pending && e.History.Messages.Count == 0 && !File.ReadAllText(Path.Combine(e.Dir, "history.json")).Contains("在干嘛呀"), "对话层：等结局的那一轮不进历史、不落盘、先不发 TurnCompleted");
            e.Agent.Settle(r1, false);
            Check(e.History.Messages.Count == 0 && turns.Count == 1 && turns[0].Failed, "对话层：没说出口的那一轮扔掉，记为没成");

            // 异常恢复 16：他的那一轮先跑：请求里不带还没说出口的那句；之后作废，历史和备份里都没有
            e.Api.Script.Enqueue(FakeApi.Text("嗯"));
            e.Api.Script.Enqueue(FakeApi.Text("好呀"));
            var r2 = new TurnReceipt();
            await e.Agent.RunTurnAsync("系统提示", "［实况］", CancellationToken.None, "proactive-proactive", "［系统·主动搭话｜短版］", receipt: r2);
            await e.Agent.RunTurnAsync("你好", null, CancellationToken.None);
            Check(!e.Api.Requests.Last()["messages"].ToJsonString().Contains("\"嗯\""), "对话层：他那一轮的请求里没有还没说出口的那句");
            e.Agent.Settle(r2, false);
            e.Agent.Settle(r2, true);   // 只认第一次
            await e.Agent.IdleAsync();
            string bak = Path.Combine(e.Dir, "history.json.bak");
            Check(e.History.Messages.Count == 2 && e.History.Messages[1].Content == "好呀" && (!File.Exists(bak) || !File.ReadAllText(bak).Contains("\"嗯\"")), "对话层：作废的那句历史、备份里都没有");

            e.Api.Script.Enqueue(FakeApi.Text("今天好冷"));
            var r3 = new TurnReceipt();
            int before = turns.Count;
            await e.Agent.RunTurnAsync("系统提示", "［实况］", CancellationToken.None, "proactive-proactive", "［系统·主动搭话｜短版］", receipt: r3);
            e.Agent.Settle(r3, true);
            for (int i = 0; i < 50 && turns.Count == before; i++) await Task.Delay(20);
            Check(turns.Count == before + 1 && !turns.Last().Failed && turns.Last().Reply == "今天好冷" && e.History.Messages.Count == 4 && e.History.Messages[3].Content == "今天好冷", "对话层：说出口了接到历史最后、照常记账");
        }
    }

    private static async Task ReviewFixTests4Rest()
    {
        Console.WriteLine("[专项复查] 自动请求上限、收尾、用量、mod 工具、天气、文本版本");
        string dir = Path.Combine(Path.GetTempPath(), "lolis-review4-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // 01：自动做梦一天只试一次（没做成也算试过）；09：做梦时间最晚 3 点，旧设置的 5 点按 3 点算
            var dc = new DreamConfig { Hour = 3 };
            var night = new DateTime(2026, 12, 17, 3, 30, 0);
            Check(Dream.Due(dc, new DreamState(), night, sleeping: true), "做梦：3 点半睡着了，该做");
            Check(!Dream.Due(dc, new DreamState { Tried = "2026-12-16" }, night, sleeping: true), "做梦：今天（按早上 4 点分天）试过了就不再试");
            Check(!Dream.Due(dc, new DreamState(), night, sleeping: false), "做梦：醒着不做");
            string sp = Path.Combine(dir, "settings.json");
            File.WriteAllText(sp, "{\"dream\":{\"hour\":5}}");
            Check(new SettingsStore(sp, new ManualClock(night)).Section<DreamConfig>().Value.Hour == 3, "做梦：旧设置里的 5 点按 3 点算（4 点以后永远等不到）");

            // 07：收尾时发出信号、等在途的异步任务；灵感服务停了就不再发请求
            var hb = new Heartbeat(new ManualClock(night));
            bool sawStop = false;
            hb.EveryAsync("等模型", TimeSpan.FromMinutes(1), async _ => { try { await Task.Delay(Timeout.Infinite, hb.Stopping); } catch (OperationCanceledException) { sawStop = true; } }, TimeSpan.Zero);
            hb.Tick();
            hb.Dispose();
            Check(sawStop && hb.Stopping.IsCancellationRequested, "收尾：心跳发出停止信号，并等在途任务收手");
            var km = new KModel();
            var muse = new MuseService(km, new BudgetBook(null, new ManualClock(night), () => new BudgetSettings()), _ => new MuseContext());
            muse.Stop();
            var mr = await muse.AskAsync(new MuseRequest("dream", "编个梦"));
            Check(!mr.Ok && km.Calls.Count == 0, "收尾：灵感服务停了，之后的请求不发");

            // 10：关掉夜间睡眠时，他手动让她睡下的不叫醒（只叫醒夜间睡眠自己按下去的）
            var ns = new LolisChat.Features.Companion.NightSleepLogic(new DateTime(2026, 12, 17, 20, 0, 0));
            var off = new LolisChat.Features.Companion.NightSleepConfig { Enabled = false };
            Check(ns.Tick(off, new DateTime(2026, 12, 17, 21, 0, 0), "Sleep", true).Action == LolisChat.Features.Companion.NightAction.None, "夜间睡眠关掉：他让她睡的不叫醒");

            // 13：只报了命中数，未命中按总输入补
            using (var doc = System.Text.Json.JsonDocument.Parse("{\"prompt_tokens\":1000000,\"completion_tokens\":0,\"prompt_cache_hit_tokens\":200000}"))
            {
                var u = DeepSeekClient.ParseUsage(doc.RootElement);
                Check(u.CacheMiss == 800000 && u.CacheHit == 200000, "用量：只报命中数时，未命中按总输入补出来");
            }
            var rateSum = new UsageSummary();
            var price = new Pricing(null, 7) { ProfileLookup = n => n == "p" ? new ModelProfile { Name = "p", PriceHit = 1, PriceMiss = 5, Currency = "USD" } : n == "zero" ? new ModelProfile { Name = "zero" } : null };
            var old = new UsageRecord { Time = new DateTime(2026, 12, 19, 10, 0, 0), Model = "m", Profile = "p", Prompt = 1000000, CacheHit = 200000, CacheMiss = 0 };
            rateSum.Add(old, price);
            Check(Math.Abs(rateSum.CacheRate - 20) < 0.01 && Math.Abs(price.Cost(old) - 4.2) < 1e-9, "用量：旧账里未命中记成 0 的，命中率 20%、花费 4.20 美元（不是 100% 和 0.20）");

            // 14：找到档案、价格全填 0 = 不算钱（模型名带 flash 也不按牌价估）
            Check(price.Cost(new UsageRecord { Time = new DateTime(2026, 12, 17, 9, 0, 0), Model = "example-flash", Profile = "zero", Prompt = 1000000 }) == 0, "用量：价格全 0 的档案不算钱");

            // 17：峰谷按北京时间：UTC 01:30 的电脑（周四）= 北京 09:30，算峰时
            var utcRec = new UsageRecord { Time = new DateTime(2026, 12, 17, 1, 30, 0), Model = "deepseek-flash", Prompt = 1000000, CacheMiss = 1000000, UtcOffsetMinutes = 0 };
            Check(Math.Abs(price.Cost(utcRec) - 0.30) < 1e-9 && Math.Abs(price.Cost(new UsageRecord { Time = utcRec.Time, Model = "deepseek-flash", Prompt = 1000000, CacheMiss = 1000000 }) - 0.15) < 1e-9, "用量：按记账时的时区换成北京时间判峰谷（旧账没记时区按北京时间）");

            // 15：「全部」把一年多以前的账也算上；16：泰国系统（佛历）上刚记的账当天读得回来
            string ud = Path.Combine(dir, "usage");
            Directory.CreateDirectory(ud);
            var today = DateTime.Now;
            File.WriteAllText(Path.Combine(ud, "usage-20250101.jsonl"), "{\"t\":\"10:00:00\",\"m\":\"x\",\"p\":1,\"c\":0,\"cost\":1,\"cur\":\"USD\"}\n");
            var was = System.Globalization.CultureInfo.CurrentCulture;
            try
            {
                System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("th-TH");
                new UsageLedger(ud).RecordCost("x", 1, 0, 1, "USD", "test");
                var book = new UsageBook(new[] { ud }, new Pricing(null, 7));
                Check(book.Load(today).Count == 1, "用量：泰国系统上刚记的账，按今天读得回来");
                var all = book.Summarize("all", today);
                Check(all.Total.Requests == 2 && Math.Abs(all.Total.CostUsd - 2) < 1e-9 && all.Total.Label.Contains("2025-01-01"), "用量：「全部」一年多以前的账也算上");
            }
            finally { System.Globalization.CultureInfo.CurrentCulture = was; }

            // 18、20：运行中登记的工具，按需挂载的清单里看得到，用途不是空括号；26：撤回后同名重登不接着挂
            var reg = new ToolRegistry().Add(new HookTool("a", _ => Task.FromResult("ok")));
            var want = new HashSet<string> { "a" };
            reg.DefinitionsFor(want, ToolGate.MetaDefinition(reg.Tools));
            reg.Add(new ModTool("书架", "forecast", "查询明天的天气", null, _ => "晴"));
            var defs = reg.DefinitionsFor(want, ToolGate.MetaDefinition(reg.Tools));
            string meta = defs.Last()["function"]["description"].GetValue<string>();
            Check(meta.Contains("mod_forecast（查询明天的天气）"), "mod 工具：运行中登记的，下一轮按需清单里就有，用途写得出来");
            var gate = new ToolGate();
            gate.SetKeywords("mod_x", new[] { "晴天" });
            gate.Begin("今天是晴天");
            gate.Forget("mod_x");
            gate.SetKeywords("mod_x", new[] { "下雨" });
            Check(!gate.Begin("你好").Contains("mod_x"), "mod 工具：撤回后同名重登，不接着挂旧的那几轮");

            // 21：过了半夜，昨天查的「明天」才是今天；3 小时没刷新上就不当现在的天气
            var w = new WeatherInfo { Now = "晴", Today = "晴", TodayMax = 20, TodayMin = 10, Tomorrow = "大雨", TomorrowMax = 8, TomorrowMin = 3, FetchedAt = new DateTime(2026, 12, 16, 23, 50, 0) };
            var after = w.At(new DateTime(2026, 12, 17, 0, 5, 0));
            Check(after.Today == "大雨" && after.TodayMax == 8 && after.Tomorrow == "", "天气：过了半夜换成今天的预报");
            Check(!w.Fresh(new DateTime(2026, 12, 17, 3, 0, 0)) && w.Fresh(new DateTime(2026, 12, 17, 0, 5, 0)), "天气：3 小时没刷新上就算旧了");
            Check(new WeatherInfo { Now = "晴", Temp = -0.3, FetchedAt = night }.Fragment(night).Contains("晴 0°C"), "天气：-0.3 度写成 0°C，不是 -0°C");

            // 22：看到这场雨下起来了，下一场（3 小时后）照样提醒
            var rw = new RainWatch();
            var t0 = new DateTime(2026, 12, 17, 9, 0, 0);
            var soon = new WeatherInfo { Now = "阴", RainInMinutes = 30, FetchedAt = t0 };
            Check(rw.Check(soon, t0) == 30, "（测试）第一场提醒");
            rw.Check(new WeatherInfo { Now = "小雨", WetNow = true, FetchedAt = t0.AddMinutes(45) }, t0.AddMinutes(45));
            Check(rw.Check(soon with { FetchedAt = t0.AddHours(4) }, t0.AddHours(4)) == 30, "天气：下过一场，4 小时后的下一场还提醒");

            // 附录 A：同一秒存两次，两份旧文本都留着
            string td = Path.Combine(dir, "backups");
            string file = Path.Combine(dir, "persona.txt");
            var tv = new TextVersions(td, new ManualClock(night));
            File.WriteAllText(file, "A");
            tv.Keep(file, "persona.txt");
            File.WriteAllText(file, "B");
            tv.Keep(file, "persona.txt");
            var vs = tv.List("persona.txt");
            Check(vs.Count == 2 && File.ReadAllText(vs[0].Path) == "B" && File.ReadAllText(vs[1].Path) == "A", "文本版本：同一秒存两次不覆盖，新的在前");

            // 04：两份文件对不上时，以真正生效的 config.json 为准
            string mp = Path.Combine(dir, "models.json");
            new ModelProfiles { Items = new List<ModelProfile> { new ModelProfile { Name = "A" }, new ModelProfile { Name = "B" } }, Current = "A" }.Save(mp);
            Check(ModelProfiles.Load(mp, new LolisConfig { Profile = "B" }).Current == "B", "模型档案：档案表的「当前」和 config.json 对不上时按 config.json");
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }
}
