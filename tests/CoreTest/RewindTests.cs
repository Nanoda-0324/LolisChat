using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Features.Dialogue;
using LolisChat.Features.Life;
using LolisChat.Features.Memory;
using LolisChat.Kernel;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Voice;

/// <summary>时钟往回拨过、断了电、读不到文件以后：别傻等，也别丢东西。</summary>
internal static partial class Program
{
    private static void RewindTests()
    {
        Console.WriteLine("[拨钟和断电] 冷却不傻等，聊天记录接得上，哄好了不挂旧账");
        var t = new DateTime(2026, 12, 26, 20, 0, 0);
        var hour = TimeSpan.FromHours(1);
        Check(Later.Within(t, t.AddMinutes(59), hour) && !Later.Within(t, t.AddHours(1), hour), "不到一小时算刚刚，满了就不算");
        Check(Later.Within(t.AddSeconds(5), t, hour) && !Later.Within(t.AddMinutes(5), t, hour), "晚几秒是同一拍里的事；晚五分钟是钟拨过，不等");
        Check(!Later.Within(DateTime.MinValue, t, hour), "从没有过：不算刚刚");

        // 存不上以后时钟往回拨：不等到旧的「下次再试」
        var clock = new ManualClock(t);
        bool can = false;
        int tried = 0;
        var save = new SaveRetry(() => { tried++; return can; }, clock);
        save.Mark();
        Check(!save.Flush() && !save.Flush() && tried == 1, "没存上：隔一会儿再试");
        clock.Set(t.AddHours(-3));
        can = true;
        Check(save.Flush() && !save.Dirty, "钟往回拨了三小时：马上再试，不等三小时");

        // 心气：摸头的冷却
        var c = new MoraleConfig();
        var m = new Morale(50, null, t);
        m.Petted(t, c);
        double once = m.Value;
        m.Petted(t.AddSeconds(30), c);
        Check(m.Value == once, "刚摸过：只算一次");
        m.Petted(t.AddDays(-2), c);
        Check(m.Value > once, "日期往回拨了两天：照样算，不等两天");
        var up = new Morale(50, null, t);
        up.Petted(t.AddHours(2), c, MoraleWhy.Raised);
        Check(up.LastUserTalk == t, "拎起来不算理过她");

        var hurt = new Morale(60, null, t);
        hurt.Force(true, c);
        Check(hurt.IsHurt && hurt.Word(c).Contains("没理你"), "伤着心：说得出为什么");
        hurt.Force(false, c);
        Check(!hurt.IsHurt && !hurt.Word(c).Contains("没理你"), "哄好了：不再挂着「他好几天没理你了」");

        // 定点那句：安静一会儿时到点，只记下，安静完了补说
        var env = new ProactiveEnv { IsActiveApi = true, PetState = "Nomal" };
        var cfg = new ProactiveConfig { ScheduledTime = "21:00", QuietFrom = 23, QuietTo = 8, Drive = { Mode = "shadow" } };
        var s = new ProactiveScheduler(new ProactiveState(), t, () => 0.5);
        s.NoteDue(cfg, t.AddMinutes(60), env);
        Check(s.State.ScheduledPendingAt == t.AddMinutes(60) && s.Check(cfg, t.AddMinutes(70), env).Kind == ProactiveKind.Scheduled, "让她安静时到点的定点搭话：先记下，之后补说");
        var idle = new ProactiveScheduler(new ProactiveState(), t, () => 0.5);
        idle.NoteActivity(t.AddDays(-1));
        Check(idle.LastActivity == t.AddDays(-1), "钟往回拨过：上次说话的时刻跟着回来");

        // 开口欲关了又开：关着时说的那句不再等他回
        var d = new SpeakDrive(() => 0.5);
        d.SheSpoke(t, proactive: true, cfg.Drive);
        bool waited = d.AwaitingSince == t;
        d.Resume(t.AddHours(5));
        Check(waited && d.AwaitingSince == DateTime.MinValue, "开口欲拨回来：不会第一拍就判成被晾着");

        // 说不能说的时候掉了档：不占两小时的冷却
        var band = new Moments();
        var mc = new MomentsConfig();
        band.BandDropped(t, 60, null, mc);
        Check(band.BandDropped(t.AddMinutes(1), 45, null, mc, () => false) == null && band.BandDropped(t.AddMinutes(9), 25, null, mc, () => true) != null, "睡着时掉的那一档没说成：醒来再掉照样嘀咕");

        foreach (var kind in new[] { "你不笨", "你一点都不蠢", "你没那么笨", "你从来不傻", "你可一点都不笨" })
            Check(HeardCues.Of(kind).Name != "凶她", $"「{kind}」不是在凶她");
        Check(HeardCues.Of("你好笨").Name == "凶她" && HeardCues.Of("你真没用").Name == "凶她" && HeardCues.Of("你坏，我不管你了").Name == "凶她", "「你好笨」「你真没用」「你坏，我不管你了」还是凶她");

        // 心跳：时钟往回拨，周期任务跟着往回挪；定死时刻的不动
        var hc = new ManualClock(t);
        using (var beat = new Heartbeat(hc))
        {
            int every = 0, once2 = 0;
            beat.Every("虚构的活", TimeSpan.FromMinutes(5), _ => every++, TimeSpan.FromMinutes(5));
            beat.At("虚构的一次", t.AddMinutes(3), _ => once2++);
            beat.Tick();
            hc.Set(t.AddDays(-1));
            beat.Tick();
            hc.Advance(TimeSpan.FromMinutes(6));
            beat.Tick();
            Check(every == 1 && once2 == 0, "拨回昨天：五分钟一次的照样五分钟后做，定在今天的还是今天", every + " " + once2);
        }
        // 预算：刚过四点换了新的一天，钟又往回校了几秒，不白送一天的量
        var bc = new ManualClock(new DateTime(2026, 12, 26, 4, 0, 5));
        var budget = new BudgetBook(null, bc, () => new BudgetSettings());
        budget.TryUse(CostKind.Proactive, "虚构", out _);
        bc.Set(new DateTime(2026, 12, 26, 3, 59, 55));
        Check(budget.Used(CostKind.Proactive) == 1, "钟往回校过四点：账还在");
        bc.Set(new DateTime(2026, 12, 27, 5, 0, 0));
        Check(budget.Used(CostKind.Proactive) == 0, "真到了第二天：从零开始");
        // 安静：钟拨错时定的一小时，拨回来不会安静好几天
        var qc = new ManualClock(t.AddYears(1));
        var hush = new Hush(null, qc);
        hush.For(hour);
        qc.Set(t);
        Check(!hush.Active, "钟调快一年时说安静一小时，调回来：不会一直不出声");
        // 她自己找事做：说话的时刻落在以后，不当他一直在说
        var care = new SelfCareLogic();
        care.NoteUserSpoke(t);
        Check(!care.Quiet(new SelfCareConfig(), t.AddMinutes(1)) && care.Quiet(new SelfCareConfig(), t.AddHours(-2)) && care.StillWanted(new SelfCareConfig(), t.AddHours(-2), t.AddHours(-2).AddSeconds(5)), "钟往回拨过：挑好的活照样去做");

        // 熄屏的记号写着以后的时间
        Check(StateExtras.Away(t.AddHours(3).ToString("yyyy-MM-dd HH:mm:ss"), t, 0).Delete, "熄屏记号的时间在以后：作废，不当他一直不在");

        string dir = Path.Combine(Path.GetTempPath(), "lolis_rewind_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // 提示词文件：没改过的旧默认按现在的用；正文里单独一行的方括号不是小节
            string prompts = Path.Combine(dir, "proactive.txt");
            File.WriteAllText(prompts, "[monologue]\n［系统｜你在自己嘀咕，不是说给他听的｜这句不是他打的］就着手上的事或此刻的心情念叨一句，十几个字，不喊主人、不问他问题、不写动作括号，很少带喵。心情：{mood}。不想出声只回「…」。\n[proactive]\n第一行\n[要紧]\n第二行\n");
            Check(ProactivePrompts.Load(prompts, ProactiveKind.Monologue) == ProactivePrompts.MonologueText, "他没改过的旧默认：按现在的用");
            string mine = ProactivePrompts.Load(prompts, ProactiveKind.Idle);
            Check(mine.Contains("第一行") && mine.Contains("[要紧]") && mine.Contains("第二行"), "他自己写的照用，正文里的方括号不会把后半截丢掉");

            File.WriteAllText(prompts, "[proactive]\n现在的\n[old]\n以前的\n");
            Check(ProactivePrompts.Load(prompts, ProactiveKind.Idle) == "现在的", "他留着备份的英文小节：不混进上一节");

            // 记忆文件这次没读出来：说不存，不拿空的盖掉
            string mem = Path.Combine(dir, "memory.json");
            File.WriteAllText(mem, "[{\"Id\":1,\"Content\":\"虚构的一条\",\"Tier\":\"core\"}]");
            var store = new MemoryStore(mem);
            bool threw = false, refused = false;
            using (File.Open(mem, FileMode.Open, FileAccess.Read, FileShare.None)) { try { store.Load(); } catch (IOException) { threw = true; } }
            try { store.Add("core", "fact", "新的一条"); } catch (IOException) { refused = true; }
            Check(threw && refused && File.ReadAllText(mem).Contains("虚构的一条"), "记忆文件被占着没读出来：之后不让存，原来的都在");

            // 历史里混进空的一条：读得进来，也存得回去
            string path = Path.Combine(dir, "history.json");
            File.WriteAllText(path, "[{\"role\":\"user\",\"content\":\"在吗\"},null,{\"role\":\"assistant\",\"content\":\"在\"}]");
            var h = new HistoryStore(path);
            h.LoadOrEmpty();
            Check(h.Messages.Count == 2 && h.Messages.All(x => x != null), "历史里混进空的一条：跳过，别的都在");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
