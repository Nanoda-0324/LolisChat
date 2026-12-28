using System;
using System.Linq;
using LolisChat.Features.Abilities;
using LolisChat.Features.Companion;

/// <summary>番茄钟：专心 → 歇 → 专心，第几轮歇长的，错过了点怎么办，只专心一次，/专心 怎么写。</summary>
internal static partial class Program
{
    private static void FocusTests()
    {
        Console.WriteLine("[专心计时] 番茄钟、长休息、错过了点、只专心一次、/专心");
        var c = new FocusConfig();
        var t0 = new DateTime(2026, 12, 16, 20, 0, 0);
        var f = new FocusTimer();

        f.StartPomodoro(t0, c);
        Check(f.State.Phase == FocusPhase.Work && f.State.Round == 1 && f.State.Until == t0.AddMinutes(25) && f.State.Focusing, "开番茄钟：第 1 轮专心 25 分钟");
        Check(f.Tick(t0.AddMinutes(24), c) == null && f.Describe(t0.AddMinutes(24)) == "专心中 · 第 1 轮，还剩 1 分钟", "没到点：不动；还剩多久往上取整");
        var e1 = f.Tick(t0.AddMinutes(25), c);
        Check(e1?.Kind == FocusEventKind.WorkDone && e1.Round == 1 && e1.Next == FocusPhase.Rest && e1.NextMinutes == 5 && e1.DoneRounds == 1
            && f.State.Phase == FocusPhase.Rest && f.State.Until == t0.AddMinutes(30) && !f.State.Focusing, "第 1 轮到点：歇 5 分钟");
        var e2 = f.Tick(t0.AddMinutes(30), c);
        Check(e2?.Kind == FocusEventKind.RestDone && e2.Round == 2 && f.State.Phase == FocusPhase.Work && f.State.Round == 2, "歇完：第 2 轮开始");
        var now = t0.AddMinutes(30);
        for (int i = 0; i < 2; i++) { now = now.AddMinutes(25); f.Tick(now, c); now = now.AddMinutes(5); f.Tick(now, c); }
        now = now.AddMinutes(25);
        var e4 = f.Tick(now, c);
        Check(e4?.Kind == FocusEventKind.WorkDone && e4.Round == 4 && e4.Next == FocusPhase.LongRest && e4.NextMinutes == 15 && e4.DoneRounds == 4 && e4.DoneMinutes == 100,
            "第 4 轮专心完：歇长的 15 分钟（一共 4 轮 100 分钟）");
        Check(f.Describe(now)!.StartsWith("长休息") && f.Fragment(now)!.Contains("长休息") && f.Fragment(now)!.Contains("4 轮"), "长休息时：她知道他专心完 4 轮了");

        // 错过了点（VPet 关着）
        var g = new FocusTimer();
        g.StartPomodoro(t0, c);
        Check(g.Tick(t0.AddMinutes(28), c)?.Kind == FocusEventKind.WorkDone && g.State.Until == t0.AddMinutes(33), "晚了 3 分钟（比歇的时间短）：照常切，歇的时间从现在算");
        var h = new FocusTimer();
        h.StartPomodoro(t0, c);
        var late = h.Tick(t0.AddHours(3), c);
        Check(late?.Kind == FocusEventKind.Expired && !h.State.Running && late.DoneRounds == 1, "晚了好几个小时：这次番茄钟算结束，不补说一串");

        // 只专心一次
        var s = new FocusTimer();
        s.StartSingle(t0, 45);
        Check(s.State.Phase == FocusPhase.Single && s.Describe(t0.AddMinutes(1)) == "专心中 · 还剩 44 分钟" && s.Fragment(t0)!.Contains("接着专心"), "只专心一次 45 分钟");
        var sd = s.Tick(t0.AddMinutes(45), c);
        Check(sd?.Kind == FocusEventKind.SingleDone && sd.Minutes == 45 && !s.State.Running, "到点：结束");
        var s2 = new FocusTimer(); s2.StartSingle(t0, 45);
        Check(s2.Tick(t0.AddMinutes(90), c)?.Kind == FocusEventKind.Expired, "单次也一样：错过太久就不说了");
        var st = new FocusTimer(); st.StartPomodoro(t0, c);
        Check(st.Stop() && !st.Stop() && st.Describe(t0) == null && st.Fragment(t0) == null, "停下：再停一次返回没在跑；不在跑时不提");

        // 她说的话
        foreach (var e in new[] { e1, e2, e4, sd })
            Check(FocusTimer.Instruction(e!).Length > 0 && FocusTimer.Fallback(e!).Length > 0 && MoodTagHas(FocusTimer.Action(e!)), $"{e!.Kind}：有给她的说明、有现成的话、配的动作在动作表里");
        Check(FocusTimer.Fallback(e1!).Contains("第 1 轮") && FocusTimer.Fallback(e4!).Contains("15 分钟") && FocusTimer.Instruction(e4!).Contains("好好歇"), "说明和现成的话带上轮次、歇多久");

        // /专心 怎么写
        Check(FocusTimer.ParseArg("") == ("pomodoro", 0) && FocusTimer.ParseArg("番茄") == ("pomodoro", 0) && FocusTimer.ParseArg("停") == ("stop", 0)
            && FocusTimer.ParseArg("45") == ("single", 45) && FocusTimer.ParseArg("30分钟") == ("single", 30) && FocusTimer.ParseArg("3") == null && FocusTimer.ParseArg("一会儿") == null,
            "/专心 后面：不写 = 番茄钟，停，分钟数（5~180）");
        var cfg = SlashConfig.Default();
        Check(cfg.Match("/专心")?.Plan()[0].Action == "focus" && cfg.Match("/专心 45", out string rest)?.Plan()[0].Action == "focus" && rest == "45", "内置 /专心，后面能跟分钟数");
        Check(cfg.Check(new SlashCommand { Names = new() { "/学习" }, Steps = new() { new SlashStep("focus", "50") } }).errors.Count == 0
            && cfg.Check(new SlashCommand { Names = new() { "/学习" }, Steps = new() { new SlashStep("focus", "一会儿") } }).errors.Count > 0, "自己写的指令也能用专心计时，参数写错不让存");
        Check(SlashTemplates.All.All(t => !t.Command.Names.Contains("/专心")), "模板不再占 /专心 这个名字");
    }

    private static bool MoodTagHas(string action) => action == null || LolisChat.Core.MoodTag.IsAction(action);
}
