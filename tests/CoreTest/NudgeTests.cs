#nullable enable
using System;
using System.Linq;
using LolisChat.Features.Abilities;
using LolisChat.Features.Companion;

/// <summary>到点提醒的送达（番茄钟、小助手共用）、工作台项目的文件夹不在了。</summary>
internal static partial class Program
{
    private static void NudgeTests()
    {
        Console.WriteLine("[到点提醒] 看见才算送到、没看见用卡片补一次、重启不重复；项目文件夹不在了不换目录");
        var now = new DateTime(2026, 12, 22, 21, 30, 0);
        // ---- 到点一定送到（怎么送见 NudgeDeskTests） ----
        var state = new NudgeState();
        var box = new NudgeBox(state);
        Check(box.Add("timer:1", now, "时间到啦：泡面") && box.ForCard(now).Count == 0, "刚到点、气泡还没冒：不出卡片");
        box.Finish("timer:1", now, now);
        Check(state.Items.Count == 0 && box.IsDone("timer:1", now) && !box.Add("timer:1", now, "时间到啦：泡面") && state.Items.Count == 0, "送到了：销账记一笔，同一条再交来不收");
        Check(box.Add("timer:1", now.AddMinutes(1), "x") && box.Find("timer:1", now.AddMinutes(1)) != null, "编号一样、时间不一样：是另一条");
        box.Remove("timer:1", now.AddMinutes(1));
        Check(!box.IsDone("timer:1", now.AddMinutes(1)), "取消的只是拿掉，不算送到过");
        box.Add("timer:2", now, "时间到啦：洗衣服");
        Check(!box.Add("timer:2", now, "时间到啦：洗衣服") && state.Items.Count == 1, "还没送到的又交来一次：只留一条");
        box.ToCard("timer:2", now);
        box.Add("timer:3", now.AddMinutes(-5), "时间到啦：关火", forCard: true);
        Check(box.ForCard(now).Select(n => n.Key).SequenceEqual(new[] { "timer:3", "timer:2" }), "几个一起补：一张卡片，按时间排；过了点才发现的直接进卡片");
        foreach (var n in box.ForCard(now)) box.Finish(n.Key, n.At, now);
        Check(new NudgeBox(state).Restart() == 0, "补过就销账：再开一次也不重复");
        box.Add("focus", now, "第 1 轮专心完啦"); box.ToCard("focus", now); box.Add("focus", now.AddMinutes(5), "歇好了吗"); box.ToCard("focus", now.AddMinutes(5));
        Check(box.ForCard(now).Single().Text == "歇好了吗", "番茄钟没看见的只补最近一条");
        Check(box.Add("focus", now.AddMinutes(5), "停在这儿了", forCard: true) && box.ForCard(now).Single().Text == "停在这儿了", "没送到就重开、情况变了：卡片上写新的那句");
        box.Add("timer:4", now, "x");
        Check(new NudgeBox(state).Restart() == 2 && state.Items.All(n => n.ForCard), "说到一半 VPet 关了：下次启动用卡片补");
        for (int i = 0; i < 300; i++) box.Finish("timer:" + (100 + i), now, now.AddDays(i / 10.0));
        Check(state.Done.Count <= 200 && box.IsDone("timer:399", now) && state.Done.All(d => (now.AddDays(29.9) - d.When).TotalDays <= 30), "送到过的只记一个月、最多二百条");
        Check(NudgeBox.IsNudge("focus") && NudgeBox.IsNudge("timer") && !NudgeBox.IsNudge(null) && !NudgeBox.IsNudge("proactive"), "哪些话由它管送达");

        // 番茄钟提前想好那句：看得到接下来会发生什么，自己不动
        var fc = new FocusConfig();
        var ft = new FocusTimer(); ft.StartPomodoro(now, fc);
        Check(ft.Upcoming(fc)?.Kind == FocusEventKind.WorkDone && ft.State.Phase == FocusPhase.Work && ft.State.Until == now.AddMinutes(25) && new FocusTimer().Upcoming(fc) == null, "看一眼到点会怎样：计时器原样不动");

        // ---- 工作台：项目的文件夹不在了 ----
        var wp = new WorkProjects { Items = { new WorkProject { Name = "默认", Dir = "", History = WorkProjects.DefaultHistory }, new WorkProject { Name = "甲", Dir = @"D:\甲", History = "a.json" } }, Current = "默认" };
        Check(wp.Missing(_ => false) == null, "没设文件夹的项目：用工作目录，不算不在");
        wp.Current = "甲";
        Check(wp.Missing(_ => true) == null && wp.Missing(_ => false) is { } gone && gone.Contains("甲") && gone.Contains(@"D:\甲") && gone.Contains("换文件夹"), "文件夹不在了：说得出是哪个、在哪、怎么办");
    }
}
