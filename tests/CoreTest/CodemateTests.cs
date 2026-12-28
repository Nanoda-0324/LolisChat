using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Companion;
using LolisChat.Features.Senses;
using LolisChat.Kernel.Diagnostics;

/// <summary>陪写代码：写了多久怎么算、两道门、打开项目的顺序、「/项目」关着时当没有这条。</summary>
internal static partial class Program
{
    private static void CodemateTests()
    {
        Console.WriteLine("[陪写代码]");
        var t0 = new DateTime(2026, 12, 23, 14, 0, 0);
        const CodingSight C = CodingSight.Coding, W = CodingSight.Elsewhere, G = CodingSight.Play, U = CodingSight.Unknown;
        // 每分钟一次，返回最后那一刻累计了几分钟
        static double Feed(CodingSpan s, DateTime from, params (CodingSight sight, int minutes)[] plan)
        {
            var t = from;
            s.Sample(plan[0].sight, false, t);
            foreach (var (sight, minutes) in plan) for (int i = 0; i < minutes; i++) s.Sample(sight, false, t = t.AddMinutes(1));
            return s.Minutes(t);
        }

        // ---- 写了多久 ----
        Check(Feed(new CodingSpan(), t0, (C, 8), (W, 3), (C, 8)) is >= 15 and <= 16, "编辑器 8 分钟、浏览器 3 分钟、编辑器 8 分钟：接着算");
        Check(Feed(new CodingSpan(), t0, (C, 14), (G, 1), (C, 2)) is >= 1 and <= 2, "中间打了一分钟游戏：从头算");
        Check(Feed(new CodingSpan(), t0, (C, 14), (W, 7), (C, 2)) is >= 1 and <= 2, "离开编辑器 7 分钟：从头算");
        Check(Feed(new CodingSpan(), t0, (C, 6), (U, 4), (C, 6)) is >= 11 and <= 12, "读不到前台：不累计，也不算断");
        var span = new CodingSpan();
        Feed(span, t0, (C, 10));
        Check(span.Alive(t0.AddMinutes(14)) && !span.Alive(t0.AddMinutes(16)) && span.Minutes(t0.AddMinutes(16)) == 0, "停采样超过 5 分钟：断了");
        span = new CodingSpan();
        span.Sample(C, false, t0); span.Sample(C, false, t0.AddMinutes(4));
        Check(span.Minutes(t0.AddMinutes(4)) == 1.5, "两次采样隔得久：最多算一分半");
        span.Sample(C, true, t0.AddMinutes(5));
        Check(span.Minutes(t0.AddMinutes(5)) == 1.5, "他不在：不累计");
        Check(span.Minutes(t0.AddHours(-1)) == 0, "时钟往回跳：重新算");
        var late = new CodingSpan(); for (int i = 0; i <= 20; i++) late.Sample(C, false, t0.AddMinutes(i));
        double wrote = late.Minutes(t0.AddMinutes(20)); late.Sample(C, false, t0.AddMinutes(18));
        Check(wrote == 20 && late.Minutes(t0.AddMinutes(20).AddMilliseconds(-30)) == 20 && late.Minutes(t0.AddMinutes(20)) == 20, "电脑忙，先采的那份后到、先拍的「现在」晚看：不当成时钟往回跳，也不重复算");

        late.Sample(G, false, t0.AddMinutes(17));
        Check(late.Minutes(t0.AddMinutes(20)) == 0, "时钟往回拨了几分钟、这时去打游戏：照样马上断");

        // ---- 写的是哪个项目 ----
        span = new CodingSpan();
        span.Opened("虚构项目", t0);
        Feed(span, t0.AddMinutes(1), (C, 20));
        Check(span.Label(t0.AddMinutes(21)) == "虚构项目" && span.Label(t0.AddMinutes(30)) == null, "打开项目后接着写：知道是哪个；断了就不再提");
        span.Opened("又一个", t0.AddMinutes(40));
        Check(span.Label(t0.AddMinutes(44)) == "又一个" && span.Label(t0.AddMinutes(46)) == null, "打开了迟迟没写：不算");
        span = new CodingSpan();
        Feed(span, t0, (C, 5)); span.Opened("中途换的", t0.AddMinutes(5)); span.Sample(G, false, t0.AddMinutes(6));
        Check(span.Label(t0.AddMinutes(6)) == "中途换的", "刚打开、还没开始写：去别处一下不丢");

        // ---- 第一道门 ----
        CodingNow Now(double minutes = 20, bool at = true, double idle = 40, double talk = 60, bool full = false, bool focus = false, string project = null) =>
            new CodingNow { Minutes = minutes, AtEditor = at, IdleSeconds = idle, SinceTalkMinutes = talk, Fullscreen = full, Focusing = focus, Project = project };
        Check(Codemate.WhyNot(Now()) == null && Codemate.WhyNot(Now(minutes: 15, idle: 20, talk: 30)) == null && Codemate.WhyNot(Now(idle: 180)) == null, "都满足：能说（边界也算）");
        Check(new[] { Now(minutes: 14.9), Now(at: false), Now(idle: 19), Now(idle: 181), Now(talk: 29), Now(full: true), Now(focus: true) }.All(n => Codemate.WhyNot(n) != null), "差一样都不说");

        var cfg = new ProactiveConfig { QuietEnabled = false };
        ProactiveEnv Env(CodingNow c, bool mutter = false) => new ProactiveEnv { IsActiveApi = true, PetState = "Nomal", DriveWants = true, MonologueWants = mutter, Coding = c };
        (ProactiveDecision d, ProactiveState s) Ask(CodingNow c, bool mutter = false, ProactiveConfig with = null)
        {
            var s = new ProactiveState();
            return (new ProactiveScheduler(s, t0.AddHours(-3), () => 0).Check(with ?? cfg, t0, Env(c, mutter)), s);
        }
        var (yes, state) = Ask(Now());
        Check(yes.Kind == ProactiveKind.Coding && yes.Coding != null && state.TodayCount == 1 && state.LastProactive == t0, "掷中、门开着：换成陪写那句，照样计一次");
        var (no, state2) = Ask(Now(idle: 3));
        Check(!no.Speak && no.Reason.Contains("手上没停") && state2.TodayCount == 0 && state2.LastProactive == DateTime.MinValue, "掷中、他在打字：不说，也不改说闲聊，不计次");
        Check(Ask(null).d.Kind == ProactiveKind.Idle, "不在写代码：平常的搭话");
        Check(Ask(Now(), mutter: true).d is { Kind: ProactiveKind.Monologue, Coding: not null } && Ask(Now(talk: 5), mutter: true) is var (m, ms) && !m.Speak && ms.TodayMonologue == 0, "自言自语也过这道门");
        var idleMode = new ProactiveConfig { QuietEnabled = false, JitterMinutes = 0 };
        idleMode.Drive.Mode = "off";
        Check(Ask(Now(), with: idleMode).d.Kind == ProactiveKind.Coding && !Ask(Now(minutes: 3), with: idleMode).d.Speak, "开口欲关着、按静默时长来：一样");
        var timed = new ProactiveConfig { QuietEnabled = false, ScheduledTime = "14:00" };
        Check(Ask(Now(idle: 1), with: timed).d.Kind == ProactiveKind.Scheduled, "定点到了：正在打字也照常说");

        // ---- 提示词 ----
        string prompt = ProactivePrompts.Fill(ProactivePrompts.Default(ProactiveKind.Coding), t0, 0, "", coding: Now(minutes: 42.4));
        Check(prompt.Contains("14:00") && prompt.Contains("写了 42 分钟，刚停下手") && !prompt.Contains("{") && !prompt.Contains("项目"), "提示词：几点、写了多久；不让说项目名就不提");
        Check(ProactivePrompts.Fill(ProactivePrompts.Default(ProactiveKind.Coding), t0, 0, "", coding: Now(project: "虚构项目")).Contains("20 分钟，项目叫「虚构项目」，刚停下手"), "让说就带上");
        string dir = Path.Combine(Path.GetTempPath(), "lolis-codemate-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string file = Path.Combine(dir, "proactive_prompt.txt");
            File.WriteAllText(file, "[proactive]\n老文件\n");
            Check(ProactivePrompts.Load(file, ProactiveKind.Coding) == ProactivePrompts.CodingText, "老的提示词文件没有这一节：用内置的");
            File.WriteAllText(file, "[proactive]\n老文件\n[coding]\n他自己写的 {minutes}\n");
            Check(ProactivePrompts.Load(file, ProactiveKind.Coding) == "他自己写的 {minutes}", "写了就用他的");

            // ---- 打开项目 ----
            string here = Directory.CreateDirectory(Path.Combine(dir, "甲项目")).FullName;
            var items = new List<WorkProject> { new WorkProject { Name = "默认", History = "h" }, new WorkProject { Name = "甲项目", Dir = here, History = "a" }, new WorkProject { Name = "Alpha", Dir = here, History = "b" }, new WorkProject { Name = "Alpha 2", Dir = here, History = "c" }, new WorkProject { Name = "没了的", Dir = Path.Combine(dir, "没有"), History = "d" } };
            Check(ProjectOpening.Find(items, "alpha", "默认").hit?.Name == "Alpha" && ProjectOpening.Find(items, "甲", "默认").hit?.Name == "甲项目", "找项目：一字不差的优先，只有一个沾边的就是它");
            Check(ProjectOpening.Find(items, "alph", "默认") is (null, var many) && many.Contains("Alpha、Alpha 2") && ProjectOpening.Find(items, "", "默认").say.Contains("默认（现在的）") && ProjectOpening.Find(items, "乙", null).say.StartsWith("没有叫「乙」"), "对得上几个、没写、找不到：列出来");

            var hands = new FakeHands();
            var r = ProjectOpening.Run(items[1], "默认", hands);
            Check(r.Done && r.Text == "工作台在「甲项目」了，编辑器也打开了" && hands.Did == "切甲项目 开", "都好：先切再开编辑器：" + hands.Did);
            hands = new FakeHands();
            Check(ProjectOpening.Run(items[1], "甲项目", hands).Done && hands.Did == "开", "已经是这个项目：直接开编辑器，在忙也行");
            hands = new FakeHands();
            Check(!ProjectOpening.Run(items[4], "默认", hands).Done && hands.Did == "" && !ProjectOpening.Run(items[0], "甲项目", hands).Done && hands.Did == "", "文件夹没了、没设文件夹：什么都不动");
            hands = new FakeHands { Busy = "正在干活" };
            Check(ProjectOpening.Run(items[1], "默认", hands) is { Done: false } busy && busy.Text.Contains("正在干活") && hands.Did == "切甲项目", "工作台在忙：不切，也不开编辑器");
            hands = new FakeHands { How = new OpenedFolder(false, true, "不在那个位置") };
            Check(ProjectOpening.Run(items[1], "默认", hands) is { Done: true } folder && folder.Text.Contains("编辑器没打开（不在那个位置），打开了文件夹"), "编辑器打不开：开文件夹，说清楚");
            hands = new FakeHands { How = new OpenedFolder(false, false, "坏了") };
            Check(!ProjectOpening.Run(items[1], "默认", hands).Done, "都打不开：不说成办好了");

            // ---- 编辑器 ----
            string exe = Path.Combine(dir, "ed.exe"), code = Path.Combine(dir, "Code.exe");
            var there = new HashSet<string> { exe, code };
            Check(ProjectOpening.PickEditor("", new[] { @"C:\没有\Code.exe", code }, there.Contains).exe == code && ProjectOpening.PickEditor(null, Array.Empty<string>(), there.Contains) is (null, not null), "没填：找 VS Code，找不到就说");
            Check(ProjectOpening.PickEditor("\"" + exe + "\"", new[] { code }, there.Contains).exe == exe, "填了（带引号也行）：用他的");
            Check(new[] { @"C:\没有\ed.exe", "code", @"C:\Windows\a.cmd" }.All(p => ProjectOpening.PickEditor(p, new[] { code }, x => there.Contains(x) || x.EndsWith(".cmd")) is (null, not null)), "填错了、不是 .exe：说为什么，不偷偷换成 VS Code");
        }
        finally { Directory.Delete(dir, true); }

        // ---- 「/项目」 ----
        var slash = SlashConfig.Default();
        bool Off(string a) => a == SlashActions.Project;
        Check(slash.Match("/项目 甲项目", out string rest) != null && rest == "甲项目" && slash.Match("/项目")?.Id == "project", "「/项目 名字」认得");
        Check(slash.Match("/项目 甲项目", out _, Off) == null && slash.Match("/项目", Off) == null && !slash.Help(Off).Contains("/项目") && slash.Help().Contains("/项目 打开项目"), "陪写代码关着：当没有这条，帮助里也不提");
        slash.Commands.Add(new SlashCommand { Names = new List<string> { "/开工" }, Steps = new List<SlashStep> { new SlashStep(SlashActions.Project, "甲项目") } });
        Check(slash.Match("/开工", Off) != null, "他自己写的指令用了这个动作：照样认，跑的时候再说没打开");

        // ---- 场景：离开的时间不算 ----
        var scene = new SceneTracker();
        scene.Feed(Scene.Code, t0, false, out _);
        for (int i = 1; i <= 440; i++) scene.Feed(Scene.Code, t0.AddMinutes(i), true, out _);
        Check(scene.Feed(Scene.Code, t0.AddMinutes(441), false, out _) == null && scene.Since == t0.AddMinutes(441), "离开 7 小时回来：不说「连续写代码 7 小时」，重新起头");
        for (int i = 442; i <= 500; i++) scene.Feed(Scene.Code, t0.AddMinutes(i), false, out _);
        for (int i = 501; i <= 520; i++) scene.Feed(Scene.Code, t0.AddMinutes(i), true, out _);
        for (int i = 521; i < 541; i++) scene.Feed(Scene.Code, t0.AddMinutes(i), false, out _);
        string note = scene.Feed(Scene.Web, t0.AddMinutes(541), false, out _);
        Check(note == "他刚从「写代码」（1 小时20 分）切到「上网」", "离开 20 分钟：这 20 分钟不算进去：" + note);

        CodingDay();
    }

    /// <summary>模拟一整天：下午一直在写代码，停手的空当每小时有几次。</summary>
    private static void CodingDay()
    {
        var day = new DateTime(2026, 12, 23);
        var cfg = new ProactiveConfig { QuietEnabled = false, AllowWhenWorking = true };
        cfg.Monologue.Enabled = false;
        // 14 到 18 点写代码，每 10 分钟停手一分钟；别的时间在做别的
        static (bool, double) Desk(DateTime t) => t.Hour is >= 14 and < 18 ? (true, t.Minute % 10 == 5 ? 30 + t.Second : 2) : (false, 2);
        SimResult Run(bool codemate, int seed, Func<DateTime, (bool, double)> desk) => DaySim.Run(day,
            new DayScript { AtComputer = DayScript.Office, ChatsPerHour = 0, ReplyChance = 0, PetSleepFrom = 23, PetSleepTo = 8, Desk = desk },
            new ISimPart[] { new CompanionSim(cfg, 60, 20, day.AddHours(4), seed, codemate) }, seed);
        static bool InCoding(SimEvent e) => e.At.Hour is >= 14 and < 18;
        int beside = 0, chatty = 0, typing = 0, close = 0, plain = 0;
        for (int seed = 1; seed <= 40; seed++)
        {
            var on = Run(true, seed, Desk);
            var spoke = on.Events.Where(e => e.Kind == "开口").ToList();
            beside += spoke.Count(e => e.CostTag == "陪写代码");
            chatty += spoke.Count(e => InCoding(e) && e.CostTag != "陪写代码");
            typing += spoke.Count(e => e.CostTag == "陪写代码" && e.At.Minute % 10 != 5);
            close += spoke.Zip(spoke.Skip(1)).Count(p => p.Second.CostTag == "陪写代码" && (p.Second.At - p.First.At).TotalMinutes < 30);
            plain += Run(false, seed, Desk).Events.Count(e => e.Kind == "开口" && InCoding(e));
        }
        Check(beside > 0 && chatty == 0 && typing == 0 && close == 0, $"一整个下午写代码：只在停手的空当说（40 天 {beside} 句），不说闲聊，两句至少隔 30 分钟");
        Check(beside < plain, $"比不开时少（同样 40 天，不开 {plain} 句）");
        static string Line(SimResult r) => string.Join("|", r.Events.Select(e => $"{e.At:HHmmss}{e.Kind}{e.Text}"));
        Check(Enumerable.Range(1, 10).All(s => Line(Run(true, s, null)) == Line(Run(false, s, null))), "没在写代码的一天：开不开这个开关，一件事都不差");
    }

    private sealed class FakeHands : IProjectHands
    {
        public string Busy, Did = "";
        public OpenedFolder How = new OpenedFolder(Editor: true);
        private void Note(string s) => Did += (Did.Length > 0 ? " " : "") + s;
        public bool FolderExists(string dir) => Directory.Exists(dir);
        public Func<string, string, string> OnSwitch;
        public string Switch(string name, string dir) { Note("切" + name); return OnSwitch == null ? Busy : OnSwitch(name, dir); }
        public OpenedFolder Open(string dir) { Note("开"); return How; }
    }
}
