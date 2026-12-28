using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Bond;
using LolisChat.Features.Companion;
using LolisChat.Features.Life;
using LolisChat.Kernel.Journal;

/// <summary>事情带动作：哪件事认得出、谁先谁后、隔多久、低落时挑哪个；他离开多久才算回来。</summary>
internal static partial class Program
{
    private static void BodyCueTests()
    {
        Console.WriteLine("[事情带动作] 认事情、挑动作、先后和间隔、他回来了");
        var t0 = new DateTime(2026, 12, 24, 15, 0, 0);
        Func<double> low = () => 0.0, high = () => 0.99;
        BodyCue Cue(string name) => BodyCues.Find(name) ?? throw new InvalidOperationException("表里没有 " + name);
        JournalEntry Entry(string kind, params string[] pairs) => new JournalEntry
            { At = t0, Kind = kind, Text = "虚构的一条", Data = pairs.Length == 0 ? null : pairs.Chunk(2).ToDictionary(p => p[0], p => p[1]) };

        // 表本身
        Check(BodyCues.All.SelectMany(c => c.Acts).All(MoodTag.IsAction) && BodyCues.All.All(c => c.Acts.Length > 0), "表里的动作都真的有");
        Check(BodyCues.All.Select(c => c.Name).Distinct().Count() == BodyCues.All.Count, "事情不重名");
        Check(BodyCues.All.All(c => c.WhileThinking == (c.WaitSeconds == 0)), "排队的都写了等多久，想一半做的不排队");

        // 认事情
        Check(BodyCues.Of(Entry(JournalKinds.Milestone, "key", "days", "at", "100")) == Cue("到了里程碑") && BodyCues.Of(Entry(JournalKinds.Milestone)) == null, "里程碑：新到的才算，装新版时补齐的那条不算");
        JournalEntry Done(string type, string reason) => WorkLog.Ended(t0, type, "虚构的活", 30, 100, reason, null, null);
        Check(BodyCues.Of(Done("Work", "TimeFinish")) == Cue("干完活") && BodyCues.Of(Done("Study", "TimeFinish")) == Cue("干完活"), "工作、学习做满了时间：干完活");
        Check(BodyCues.Of(Done("Play", "TimeFinish")) == null && BodyCues.Of(Done("Work", "MenualStop")) == null && BodyCues.Of(Done("Work", "StateFail")) == null && BodyCues.Of(Done(null, "TimeFinish")) == null,
            "玩耍、中途停下、状态不好收工、不知道是什么活：不算");
        JournalEntry Gone(Quest q) => new JournalEntry { At = t0, Kind = JournalKinds.QuestExpired, Data = QuestBook.ExpiredReward(q)?.ToData() };
        Check(BodyCues.Of(Gone(new Quest())) == Cue("委托过期") && BodyCues.Of(Gone(new Quest { Kind = QuestKind.Water })) == null && BodyCues.Of(Gone(new Quest { Daily = true })) == null,
            "委托过期：扣了心气的才泄气，催他喝水早睡的、今日委托不算");
        Check(new[] { JournalKinds.UserSaid, JournalKinds.QuestDone, JournalKinds.Errand, JournalKinds.WishMet, JournalKinds.ActivityStarted, "note.up" }.All(k => BodyCues.Of(Entry(k, "key", "x", "reason", "TimeFinish", "type", "Work")) == null), "别的事不认");
        Check(new[] { "search_web", "read_webpage", "read_file", "list_directory" }.All(t => BodyCues.OfTool(t) == Cue("查东西")) && new[] { "remember", "note_takeaway" }.All(t => BodyCues.OfTool(t) == Cue("记下来"))
            && new[] { "recall", "draw_picture", "start_activity", "quest_done", null, "" }.All(t => BodyCues.OfTool(t) == null), "用工具：查的翻书，记的写笔记，翻记忆这些不算");
        Check(BodyCues.OfReturn(19.9) == null && BodyCues.OfReturn(20) == Cue("他回来了") && BodyCues.OfReturn(179) == Cue("他回来了") && BodyCues.OfReturn(180) == Cue("他好久才回来"), "离开 20 分钟算回来了，3 小时算好久");

        Check(BodyCues.OfScreen(19.9) == null && BodyCues.OfScreen(20) == Cue("他从全屏里出来"), "全屏打游戏、看片二十分钟以上出来了：探头看看他");

        // 挑哪个
        var late = Cue("他好久才回来");
        bool Usual(string t) => !MoodActions.Find(t).LowOnly;
        Check(BodyCues.Pick(late, Usual, low) == "抱抱" && BodyCues.Pick(late, Usual, high) == "招手", "平时：从平时做得出来的里面挑");
        bool Hurt(string t) => MoodActions.Find(t).LowOnly || t == "抱抱";
        Check(BodyCues.Pick(late, Hurt, low) == "背过身去" && BodyCues.Pick(late, Hurt, high) == "揪衣角", "低落：先挑低落专用的，抱抱也有低落的画也不抢");
        Check(BodyCues.Pick(late, t => t == "抱抱", high) == "抱抱" && BodyCues.Pick(late, _ => false, low) == null, "只有一个做得出就做它；一个都没有就不做");

        // 先后、间隔
        var desk = new BodyCueDesk(t0);
        Check(!desk.Note(Cue("委托过期"), t0.AddSeconds(30)) && desk.Note(Cue("到了里程碑"), t0.AddSeconds(30)), "刚启动的头一分钟：补记的旧事不算，里程碑算");
        Check(!desk.Note(Cue("他回来了"), t0.AddHours(2)) && desk.Waiting(t0.AddHours(11)) == Cue("到了里程碑") && desk.Waiting(t0.AddHours(13)) == null, "里程碑等他回来，不要紧的顶不掉它；12 小时还没等到就算了");
        var t1 = t0.AddHours(14);
        Check(desk.Note(Cue("委托过期"), t1) && desk.Note(Cue("干完活"), t1) && desk.Waiting(t1) == Cue("干完活") && !desk.Note(Cue("委托过期"), t1) && desk.Note(Cue("他回来了"), t1) && desk.Waiting(t1) == Cue("他回来了"), "挤在一起：留要紧的那件");
        Check(desk.Ready(t1.AddSeconds(0.5)) == null && desk.Ready(t1.AddSeconds(1)) == Cue("他回来了"), "刚发生先等一秒：让 VPet 自己那句先出来");
        Check(desk.Waiting(t1.AddSeconds(25)) != null && desk.Waiting(t1.AddSeconds(26)) == null, "等 25 秒腾不出来就算了");
        desk.Note(Cue("他回来了"), t1); desk.Settle(Cue("他回来了"), did: false, t1);
        Check(desk.Waiting(t1) == null && desk.LastDone(Cue("他回来了")) == null && desk.Note(Cue("他回来了"), t1), "没做成的不占间隔");
        desk.Settle(Cue("他回来了"), did: true, t1);
        Check(!desk.Note(Cue("他回来了"), t1.AddMinutes(29)) && desk.Note(Cue("干完活"), t1.AddMinutes(1)) && desk.Note(Cue("他回来了"), t1.AddMinutes(30)), "做过了：同一件事 30 分钟内不再来，别的事照来");
        desk.Settle(Cue("干完活"), did: true, t1.AddMinutes(30));
        Check(desk.Waiting(t1.AddMinutes(30)) == Cue("他回来了"), "办完一件时，又排上的那件还在");
        Check(!new BodyCueDesk(t0).Note(Cue("查东西"), t1), "想一半做的不进来排队");

        // 他离开了多久
        double[] Away(params (double min, double idleMin, bool full)[] beats)
        {
            var a = new Absence();
            return beats.Select(b => a.Step(t0.AddMinutes(b.min), b.idleMin * 60, b.full, 60)).ToArray();
        }
        var walk = Away((0, 0, false), (10, 10, false), (25, 25, false), (25.5, 0.1, false), (26, 0, false));
        Check(walk.Take(3).All(m => m == 0) && walk[3] is > 25 and < 26 && walk[4] == 0, "离开 25 分钟又动了键鼠：这一拍算回来，只报一次");
        Check(Away((0, 0, false), (480, 0.2, false))[1] > 479 && Away((0, 0, false), (480, 30, false), (480.5, 0.1, false))[2] > 479, "电脑睡过去 8 小时：算离开，醒来时键鼠怎么报都行");
        Check(Away((0, 0, true), (30, 30, true), (90, 90, false), (90.5, 0, false))[3] == 0 && Away((0, 0, false), (30, 30, false), (30.5, 0, true))[2] == 0, "期间全屏过、回来就全屏：不算");
        Check(Away((0, 0, true), (0.5, 0, false), (30, 29, false), (30.5, 0, false))[3] > 29, "看完片子退出来，再走开的那次照样算");
        Check(Away((0, 500, false), (0.5, 0, false))[1] > 499 && Away((0, 0, false))[0] == 0, "启动时他就不在：回来了也算");
        Check(Away((0, 0, false), (-600, 0, false), (-599.5, 0, false)).All(m => m == 0), "时钟往回拨：不算");

        // 专心计时
        string Round(FocusPhase next) => FocusTimer.Action(new FocusEvent(FocusEventKind.WorkDone, 1, 25, next, 5, 1, 25));
        Check(Round(FocusPhase.Rest) == "鼓掌" && Round(FocusPhase.LongRest) == "转圈", "番茄钟专心完一轮：给他鼓掌；进长休息转个圈");
    }
}
