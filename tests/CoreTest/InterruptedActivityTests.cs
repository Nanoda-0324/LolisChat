#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Features.Dialogue;
using LolisChat.Features.Life;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.World;
using LolisChat.Plugin;

namespace LolisChat.Plugin
{
    /// <summary>主动搭话的离线宿主。测试能在模型返回之前改变世界快照。</summary>
    internal sealed partial class CompanionModule
    {
        private CompanionModule _host => this;
        private CompanionModule _k => this;
        private CompanionModule State => this;
        private CompanionModule World => this;
        private CompanionModule Muse => this;
        internal string? RestingFor(Matter matter) => Hours.Wait(matter);
        internal readonly SpendHours Hours;
        internal readonly HoursSettings HoursCfg = new();
        private readonly string _promptPath = "";
        private readonly Func<string>[] ProactiveHints = Array.Empty<Func<string>>();
        private readonly ProactiveScheduler Scheduler;
        private readonly JournalBook Journal;
        private readonly BudgetBook Budget;
        private readonly AgentLoop Agent;
        internal readonly ProactiveConfig Cfg = new() { Enabled = true, ScheduledTime = "10:00" };
        internal readonly ManualClock Clock;
        internal readonly VoiceArbiter Voice;
        internal WorldSnapshot Current;
        private void ReloadConfig() { }
        private string Line(bool foreground) => "测试";
        internal CompanionModule(AgentLoop agent, string dir, DateTime now, ISpeaker speaker)
        {
            Agent = agent;
            Clock = new ManualClock(now);
            Hours = new SpendHours(Clock, () => HoursCfg);
            Journal = new JournalBook(dir, Clock);
            Budget = new BudgetBook(null, Clock, () => new BudgetSettings());
            Voice = new VoiceArbiter(speaker, Clock, () => new VoiceRules());
            Current = new WorldSnapshot { Now = now, Activity = PetActivity.Idle };
            Scheduler = new ProactiveScheduler(new ProactiveState(), now.AddHours(-1));
        }
        internal void Offer() => OfferInitiative(Scheduler.Check(Cfg, Clock.Now,
            new ProactiveEnv { IsActiveApi = true, PetState = Current.Activity == PetActivity.Sleeping ? "Sleep" : "Nomal" }), Clock.Now);
        internal void OfferIdle() => OfferInitiative(new ProactiveDecision { Kind = ProactiveKind.Idle }, Clock.Now);
    }
}

internal static partial class Program
{
    private static async Task InterruptedActivityTests()
    {
        var now = new DateTime(2026, 1, 2, 10, 0, 0);
        foreach (string mode in new[] { "醒着", "入睡", "正常答复后入睡", "早就睡下", "平常搭话入睡", "改时", "过期" })
        {
            var env = new Env();
            try
            {
                var speaker = new GateSpeaker();
                var m = new CompanionModule(env.Agent, env.Dir, now, speaker);
                env.Api.Script.Enqueue(() =>
                {
                    if (mode.EndsWith("入睡", StringComparison.Ordinal))
                        m.Current = new WorldSnapshot { Now = now, Activity = PetActivity.Sleeping };
                    if (mode == "改时") m.Cfg.ScheduledTime = "11:00";
                    if (mode == "过期") m.Clock.Set(now.AddMinutes(31));
                    return FakeApi.Text(mode is "正常答复后入睡" or "早就睡下" or "平常搭话入睡" ? "起床了" : "……")();
                });
                if (mode == "早就睡下") m.Current = new WorldSnapshot { Now = now, Activity = PetActivity.Sleeping };
                if (mode == "平常搭话入睡") m.OfferIdle(); else m.Offer();
                var tick = m.Voice.Tick(m.Current);
                if (tick != null) await tick.WaitAsync(TimeSpan.FromSeconds(10));
                var disk = new HistoryStore(Path.Combine(env.Dir, "history.json"));
                disk.LoadOrEmpty();
                // 定点是他定的时间：睡着了也算数；平常的搭话、改了时间、过了时限的都不留痕迹
                int expected = mode is "平常搭话入睡" or "改时" or "过期" ? 0 : 2;
                int said = mode is "正常答复后入睡" or "早就睡下" ? 1 : 0;
                Check(env.Api.Requests.Count == 1 && speaker.Lines.Count == said && env.History.Messages.Count == expected
                    && disk.Messages.Count == expected, "定点生成后复核，历史与磁盘一致 " + mode);
                Check(env.Api.Requests[0]["messages"]!.AsArray().Any(x => x!["content"]?.ToString().Contains(ProactivePrompts.Asleep) == true) == (mode == "早就睡下"), "只有已经睡下时才说明是半梦半醒 " + mode);
            }
            finally { Directory.Delete(env.Dir, true); }
        }

        using var temp = new PaintSandbox();
        foreach (string phase in new[] { "刚开工", "构思", "过程", "收工" })
        {
            string dir = temp.Next();
            var clock = new ManualClock(now);
            using var beat = new Heartbeat(clock);
            string state = Path.Combine(dir, "paint_state.json");
            File.WriteAllText(state, """{"Count":8}""");
            string progress = Path.Combine(dir, "crafts.json");
            if (phase != "刚开工")
            {
                using var prior = new PaintModule(dir, beat, new GateSpeaker());
                prior.Crafts.WorkStarted("学画画", 60);
                await prior.Crafts.Settled();
                var job = prior.Crafts.Current("画画")!;
                job.Begun = phase != "构思";
                job.Ended = job.Finished = phase == "收工";
                prior.Crafts.Checkpoint();
            }
            using var restart = new Heartbeat(clock);
            PaintModule m;
            using (Hold(state, FileShare.None))
            {
                m = new PaintModule(dir, restart, new GateSpeaker());
                m.Api.Reply.SetResult(HttpStatusCode.OK);
                if (phase == "收工") m.Crafts.NoWorkAtStartup();
                else m.Crafts.WorkStarted("学画画", 60, resumed: phase != "刚开工");
                if (phase == "过程") { clock.Set(now.AddMinutes(30)); restart.Tick(); }
                await m.Crafts.Settled().WaitAsync(TimeSpan.FromSeconds(10));
                Check(m.Api.Paths.Count == 0 && File.Exists(progress) && File.ReadAllText(progress).Contains("学画画")
                    && (m.Crafts.Current("画画")?.StepsDone ?? 0) == 0, "状态锁定时保留进度 " + phase);
            }
            using (m)
            {
                await CraftUntil(restart, m.Crafts, clock, 10, 31);
                bool final = phase == "收工";
                Check(m.Api.Paths.Count == 1 && (final ? m.Shown == 1 && PaintState.Open(state).Value.Count == 9
                    : m.Crafts.Current("画画")?.Get("sketch") != null), "状态解锁后只续做一次 " + phase);
            }
        }
    }
}
