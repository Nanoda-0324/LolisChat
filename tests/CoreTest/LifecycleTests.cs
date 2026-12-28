#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using LolisChat.Features.Abilities;
using LolisChat.Features.Companion;
using LolisChat.Features.Life;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.World;

internal static partial class Program
{
    private static async Task LifecycleTests()
    {
        string Plugin(string path) => File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin", path + ".cs"));
        string craft = Plugin("Features/Life/PaintModule.Craft");
        string requests = Plugin("Features/Life/PaintModule.Requests");
        foreach (var code in new[] { craft, requests })
        {
            int start = code.IndexOf("AutoPaint.TryReserve", StringComparison.Ordinal);
            Check(start >= 0 && start < code.IndexOf("await GenerateAsync", StringComparison.Ordinal),
                "05 出图前先持久化任务阶段：" + (code == craft ? "过程" : "成品"));
        }
        var now = new DateTime(2026, 1, 2, 3, 4, 0);
        var bad = SettingsTransfer.Import("{\"unrelated\":{\"title\":\"example\"}}", out string err);
        Check(bad == null && err.Length > 0, "06 拒绝没有已知设置节的外部文件");
        var env = SettingsTransfer.Export(new JsonObject(), "2.0.0", now);
        Check(SettingsTransfer.Import(env.ToJsonString(), out _)?.Count == 0, "06 有标记的空设置能往返");
        var mix = SettingsTransfer.Import("{\"vision\":{},\"future\":{}}", out _);
        Check(mix?.ContainsKey("future") == true, "06 保留同文件里的扩展节");

        string dir = Directory.CreateTempSubdirectory("lolis-lifecycle-").FullName;
        try
        {
            var clock = new ManualClock(now);
            var log = new MemoryLog();
            var benchPath = Path.Combine(dir, "bench.json");
            CraftBench Start(bool resume)
            {
                var bench = new CraftBench(new Heartbeat(clock, log), benchPath, log);
                bench.Add(new FakeCraft("画画"));
                bench.WorkStarted("学画画", 60, resumed: resume);
                return bench;
            }
            int calls = 0;
            var first = Start(false);
            await first.Settled();
            var job = first.Current("画画")!;
            if (AutoPaint.TryReserve(first, job, "final", out _)) calls++;
            Check(calls == 1, "05 第一次请求前保存阶段");
            // 模拟已发出但来不及记录结果就退出。下一进程只能看见磁盘上的标记。
            var second = Start(true);
            await second.Settled();
            var continued = second.Current("画画")!;
            if (AutoPaint.TryReserve(second, continued, "final", out var why)) calls++;
            Check(calls == 1 && why.Contains("未确认"), "05 重启后不再发相同付费请求");
            using (new FileStream(benchPath, FileMode.Open, FileAccess.Read, FileShare.Read))   // 被别的程序占着，换不过去
                Check(!AutoPaint.TryReserve(second, continued, "sketch", out _), "05 无法保存则不发送");
            Check(AutoPaint.TryReserve(second, continued, "sketch", out _), "05 确实没有发送的步骤可再次登记");
            var store = new SettingsStore(Path.Combine(dir, "settings.json"), clock);
            store.ReplaceAll(new JsonObject { ["search"] = new JsonObject(), ["memory"] = new JsonObject() });
            var restart = new SettingsStore(store.Path, clock);
            Check(!restart.ImportSection("search", new JsonObject { ["provider"] = "tavily" })
                && !restart.ImportSection("memory", new JsonObject { ["coreChars"] = 400 }), "10 空节在重启后阻止再次迁移");
            string path = Path.Combine(dir, "recent.json");
            new RecentOpenings(path).Add("第一句");
            RecentOpenings recent;
            using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                recent = new RecentOpenings(path);
            recent.Add("第二句");
            Check(new RecentOpenings(path).Items.SequenceEqual(new[] { "第一句", "第二句" }), "07 解除占用后首次新增不丢失");
            Check(craft.Contains("_state.TryReload()") && Plugin("Features/Life/ResearchModule").Contains("_state.TryReload()"),
                "07 绘画和研究依赖旧值前尝试重读");
        }
        finally { Directory.Delete(dir, true); }

        foreach (string changed in new[] { "18:00", "" })
        {
            var scheduler = new ProactiveScheduler(new ProactiveState(), now.AddHours(-1));
            var config = new ProactiveConfig { ScheduledTime = "03:04" };
            scheduler.Check(config, now, new ProactiveEnv { IsActiveApi = true, PetState = "Nomal", Busy = true });
            config.ScheduledTime = changed;
            var decision = scheduler.Check(config, now.AddMinutes(1), new ProactiveEnv { IsActiveApi = true, PetState = "Nomal" });
            Check(decision.Kind != ProactiveKind.Scheduled && scheduler.State.ScheduledPendingKey == null,
                "08 改时间或关闭后清掉旧定点：" + changed);
        }

        var late = new ProactiveScheduler(new ProactiveState(), now.AddHours(-1));
        var cfg = new ProactiveConfig { ScheduledTime = "03:04" };
        late.Check(cfg, now, new ProactiveEnv { IsActiveApi = true, PetState = "Nomal", Busy = true });
        var waking = late.Check(cfg, now.AddMinutes(29), new ProactiveEnv { IsActiveApi = true, PetState = "Nomal" });
        Check(waking.ScheduledUntil == now.AddMinutes(30), "09 被挡住再补只剩原窗口，不再加三十分钟");
        string companion = Plugin("Features/Companion/CompanionModule.Initiative");
        string offer = companion[companion.IndexOf("private void OfferInitiative", StringComparison.Ordinal)..];
        offer = offer[..offer.IndexOf("});", offer.IndexOf("Key = \"companion:initiative\"", StringComparison.Ordinal), StringComparison.Ordinal)];
        Check(offer.Contains("NeedsAwake = scheduled == null") && offer.Contains("StillValid ="), "09 平常的搭话排队和生成后都检查睡眠，定点不看");
        string reset = Plugin("LolisSettings");
        string defaults = reset[reset.IndexOf("JsonObject Defaults()", StringComparison.Ordinal)..];
        defaults = defaults[..defaults.IndexOf("};", StringComparison.Ordinal)];
        Check(defaults.Contains("[\"search\"]") && defaults.Contains("[\"memory\"]"), "10 重置后旧搜索和记忆配置不会再被导入");
        var voiceClock = new ManualClock(now);
        var speaker = new GateSpeaker();
        var voice = new VoiceArbiter(speaker, voiceClock, () => new VoiceRules(), new MemoryLog());
        int composed = 0;
        bool awake = true;
        bool? settled = null;
        voice.Offer(new Utterance("主动搭话", async _ =>
        {
            composed++;
            await Task.Yield();
            awake = false;
            return new SpokenLine("测试") { Settle = said => settled = said };
        }) { NeedsPresence = false, NeedsAwake = true, StillValid = () => awake });
        Check(voice.Tick(new WorldSnapshot { Now = now, Activity = PetActivity.Sleeping }) == null
            && composed == 0, "09 睡眠中不开始生成");
        var task = voice.Tick(new WorldSnapshot { Now = now });
        if (task != null) await task;
        Check(composed == 1 && speaker.Lines.Count == 0 && settled == false, "09 生成中入睡不说出口，不提交历史");
    }
}
