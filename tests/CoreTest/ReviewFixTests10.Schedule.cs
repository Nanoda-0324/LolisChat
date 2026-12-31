#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Net;
using System.Net.Http;
using LolisChat.Plugin;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Budget;
using System.Threading;
using LolisChat.Features.Dialogue;
using LolisChat.Kernel.Settings;
using LolisChat.Features.Bond;
using LolisChat.Kernel.Journal;
using LolisChat.Features.Expression;
using LolisChat.Features.Life;
using LolisChat.Features.Calendar;
using LolisChat.Features.Companion;
using LolisChat.Features.Abilities;
using LolisChat.Kernel.World;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.Showcase;
using LolisChat.Kernel.Storage;
using LolisChat.Core;
using LolisChat.Kernel;

internal static partial class Program
{
    private static void FixRelativeDelay()
    {
        var start = new DateTime(2026, 1, 3, 10, 0, 0);
        var clock = new ManualClock(start);
        using var beat = new Heartbeat(clock);
        int soon = 0, later = 0, fixedTime = 0;
        beat.After("接续", TimeSpan.FromSeconds(2), _ => soon++);
        beat.After("自检", TimeSpan.FromSeconds(15), _ => later++);
        beat.At("日历", start.AddSeconds(15), _ => fixedTime++);
        clock.Advance(TimeSpan.FromSeconds(1));
        beat.Tick();
        clock.Set(clock.Now.AddHours(-1));
        beat.Tick();
        Check(soon == 0 && later == 0, "拨回去不提前做启动任务");
        clock.Advance(TimeSpan.FromSeconds(1));
        beat.Tick();
        Check(soon == 1 && later == 0, "拨回去后仍按两秒接续");
        clock.Advance(TimeSpan.FromSeconds(13));
        beat.Tick();
        Check(soon == 1 && later == 1 && fixedTime == 0, "十五秒自检一次，不提前执行日历任务");
        var cfg = new BubbleConfig();
        var replay = new BubbleReplayLogic();
        replay.Tick(start, 500, false, cfg, out _);
        replay.OnSay("错过", start, 500, cfg);
        Check(replay.Tick(start.AddSeconds(-1), 0, false, cfg, out _) == null
            && replay.Tick(start.AddHours(-1), 0, false, cfg, out _)?.Count == 1, "补看容忍一秒抖动，回拨一小时不再等");
        replay.NoteProactive(start);
        Check(!replay.OnSay("一般提示", start.AddHours(-1), 0, cfg), "回拨不拉长主动补看窗口");
    }

    private static void FixOldRows()
    {
        var now = new DateTime(2026, 12, 26, 8, 0, 0);
        var row = new TimetableRow { At = "12:00", Do = "练习" };
        bool Clear(TimetableState state, params TimetableRow[] rows)
        {
            new TimetableBook(state).Import(rows, now, 45, out bool copied);
            return copied;
        }
        var fresh = new TimetableState();
        Check(Clear(fresh, row) && fresh.Plans.Count == 1 && !Clear(fresh.Copy(), row), "日程只在本次确实搬好时才清旧表");
        Check(!Clear(new TimetableState { Moved = true }, row), "旧标记没有迁移凭据时保留原文");
        var edited = new TimetableState();
        new TimetableBook(edited).New(now);
        Check(!Clear(edited, row) && edited.Plans.Count == 1, "已有新日程也不清未搬的行");
        Check(!Clear(new TimetableState(), row, new TimetableRow()), "旧表没读全，保留原文");
    }

    private static void FixTravelFile()
    {
        string code = File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin/Features/Life/TravelNoteModule.cs"));
        string writing = code.Split("private async Task NoteAsync(").Last().Split("await WriteAsync(trip)").First();
        Check(writing.Contains("TravelNote.WhyNot("), "游记：当天上限对补写和直接写都有效");
        Check(code.Contains("AtomicFile.Swap(") && code.Contains("File.Move(tmp, file)") && !code.Contains("File.WriteAllText(file"),
            "游记：写同名作品不得覆盖已有文件");
    }

    private static void FixPickBudget()
    {
        string code = File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin/Features/Life/SelfCareModule.cs"));
        Check(code.Contains("askModel && opts.Any(o => o.LevelLimit <= level) && TryUseModel(now, byUser)"), "自理：时间合适且等级够的活动至少有一件才花次数");
        Check(code.Contains("TryUseModel(now, byUser)") && code.Contains("if (!_modelUse.TryReload()) return false;")
            && code.Contains("if (_modelUse.Save()) return true;"), "自理：确认当天次数读写成功，再问模型");
    }

    private static void FixPlanStill()
    {
        string Part(string file, string method)
        {
            string src = File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin/Features/Life/SelfCareModule." + file + ".cs"));
            int begin = src.IndexOf(method, StringComparison.Ordinal);
            return src[begin..src.IndexOf("StartOption(", begin, StringComparison.Ordinal)];
        }
        Check(Part("Planned", "GoPlanned(string name").Contains("!still()"), "日程排到界面线程后开工前再查一次");
        Check(Part("Ask", "void Answered(").Contains("!p.still()"), "点头当下先复查日程，不能等下一拍");
    }

    private static void FixDeliveryPhase()
    {
        const int year = 2027;
        var n = new NewYearNight { Year = year, Line = "测试" };
        var start = NewYear.Midnight(year);
        bool Valid(DateTime at, bool late) => NewYear.CanDeliver(n, year, at, late);
        var switchAt = NewYear.OnTimeUntil(year);
        Check(!Valid(start.AddSeconds(-1), true) && !Valid(start, true) && Valid(start, false), "回拨后旧请求不得跨阶段生效");
        Check(!Valid(switchAt, false) && Valid(switchAt, true) && !Valid(NewYear.BlessUntil(year), true), "两段都在截止点失效");
        n.Blessed = true;
        Check(!Valid(switchAt, true), "已完成的请求不再结算");
        n.Blessed = false;
        n.Year++;
        Check(!Valid(start, false), "旧年份的请求不结算");
    }

    private static void FixOldNudge()
    {
        var at = new DateTime(2026, 12, 26, 8, 0, 0);
        var box = new NudgeBox();
        box.Add(NudgeBox.PlanTag + ":旧", at, "旧日程");
        box.Add("timer:1", at, "普通提醒");
        box.Add(NudgeBox.PlanTag + ":新", at, "另有时限", until: at.AddDays(1));
        box.Restart();
        var end = at.AddHours(Timetable.SayLateHours);
        Check(box.ForCard(end.AddMinutes(-1)).Count == 3 && box.ForCard(end).Count == 3, "旧提醒到十二小时整仍可送达");
        Check(box.ForCard(end.AddMinutes(1)).Count == 2 && box.ForCard(end.AddHours(1)).All(n => n.Text != "旧日程")
            && box.Items.Count == 3, "过期旧日程不弹，等原模块收回，其他提醒照旧");
    }
}
