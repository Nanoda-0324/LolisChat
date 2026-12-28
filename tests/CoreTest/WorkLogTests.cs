using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Features.Expression;
using LolisChat.Features.Life;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Time;

/// <summary>工作日志并进事件簿：开工 / 收工照 1.x 的写法排、应援合成一场、导入 1.x 的 worklog.txt（导两次不重）、工具和「她的一天」从事件簿读。</summary>
internal static partial class Program
{
    private static async Task WorkLogTests()
    {
        Console.WriteLine("[工作日志] 记进事件簿：写法和 1.x 一样、应援合成一场、导入旧日志不重、工具和她的一天从事件簿读");
        var t0 = new DateTime(2026, 11, 30, 19, 33, 0);
        var s = WorkLog.Started(t0, "Study", "学书法", "calligraphy", 20, 0, 12.5, 3);
        Check(s.Kind == JournalKinds.ActivityStarted && s.Text == "开始学习 · 学书法（预计 20 分钟）", "开工一条：给人看的一句");
        Check(WorkLog.Line(s) == "[2026-11-30 19:33:00] 开始 学习：学书法（内部名 calligraphy） 预计 20 分钟 等级限制 0 基础收益 12.5 完成加成 3", "开工排成文字：和 1.x 的 worklog.txt 一字不差");
        var e = WorkLog.Ended(t0.AddMinutes(20), "Study", "学书法", 20, 33.333, "TimeFinish", t0, "状态 等级3 金钱10");
        Check(e.Kind == JournalKinds.ActivityEnded && e.Text == "学习 · 学书法 · 用时 20 分钟（时间到）", "收工一条");
        Check(WorkLog.Line(e) == "[2026-11-30 19:53:00] 结束 学书法 实际用时 20.0 分钟 收获 33.33 结束原因 时间到 挂钟经过 20.0 分钟\n        状态 等级3 金钱10", "收工排成文字：和 1.x 一样，下面跟数值快照");

        // 应援：一秒喂一次；停了不到 2 分钟又起来算同一场
        var mw = new MusicWatch();
        Check(mw.Feed(t0, false, null, 0.1) == null, "没音乐什么都不交");
        Check(mw.Feed(t0, true, "跟唱", 0.5) == null && mw.On && mw.Kind == "跟唱", "开始应援：眼下这一段");
        Check(mw.Feed(t0.AddSeconds(1), true, "跟唱", 0.7) == null, "持续中不交");
        Check(mw.Feed(t0.AddSeconds(2), true, "循环摇摆", 0.3) == null && mw.Kind == "循环摇摆", "切换只改眼下的种类");
        Check(mw.Feed(t0.AddMinutes(3), false, null, 0) == null && !mw.On, "停了先攒着，不马上交");
        Check(mw.Feed(t0.AddMinutes(4), false, null, 0) == null, "停了 1 分钟：还在攒");
        Check(mw.Feed(t0.AddMinutes(4).AddSeconds(1), true, "跟唱", 0.9) == null && mw.On, "又起来了：并进同一场");
        mw.Feed(t0.AddMinutes(6), false, null, 0);
        var done = mw.Feed(t0.AddMinutes(8), false, null, 0);
        Check(done != null && done.Segments == 2 && Math.Abs(done.Minutes - (3 + 119 / 60.0)) < 0.01 && done.Kinds.SequenceEqual(new[] { "跟唱", "循环摇摆" }) && done.Peak == 0.9,
            "停够 2 分钟交出这一场：两段、真应援的分钟数（中间停的不算）、种类、峰值");
        var m = WorkLog.Music(done!);
        Check(m.Kind == JournalKinds.Music && m.At == t0.AddMinutes(6) && m.Text == "跟着音乐应援 · 5 分钟（跟唱、循环摇摆）", "一场一条，记在这一场结束的时刻");
        Check(WorkLog.Line(m).StartsWith("[2026-11-30 19:33:00] 应援 跟唱、循环摇摆 到 19:39:00 共 5.0 分钟（2 段） 平均 ") && WorkLog.Line(m).EndsWith("峰值 0.90"), "应援排成一行");
        mw.Feed(t0.AddMinutes(10), true, "跟唱", 0.4);
        var flushed = mw.Flush(t0.AddMinutes(11));
        Check(flushed.Count == 1 && flushed[0].Segments == 1 && !mw.On, "退出时眼下这一段也收起来");

        // 导入 1.x 的 worklog.txt
        string[] legacy =
        {
            "========================================",
            "== 萝莉斯工作日志挂载 2026-12-14 11:00:00（LolisChat）==",
            "========================================",
            "[2026-12-14 11:24:11] 开始 工作：清屏（内部名 清屏） 预计 90 分钟 等级限制 340 基础收益 220.5 完成加成 0.2",
            "[2026-12-14 12:04:24] 开始 应援 循环摇摆 音量 0.72",
            "[2026-12-14 12:04:27] 结束 应援 循环摇摆 持续 0.0 分钟 平均 0.33 峰值 0.72",
            "[2026-12-14 12:04:54] 开始 应援 循环摇摆 音量 0.87",
            "[2026-12-14 12:05:28] 结束 应援 循环摇摆 持续 0.6 分钟 平均 0.67 峰值 0.87",
            "[2026-12-14 12:05:54] 开始 应援 跟唱 音量 0.93",
            "[2026-12-14 12:05:59] 应援 切换 循环摇摆 音量 1.00",
            "[2026-12-14 12:06:15] 结束 应援 循环摇摆 持续 0.4 分钟 平均 0.85 峰值 1.00",
            "[2026-12-14 12:54:11] 结束 清屏 实际用时 90.0 分钟 收获 220.5 结束原因 时间到 挂钟经过 90.0 分钟",
            "        状态 等级12 金钱100 经验5",
            "[2026-12-14 13:00:00] 开始 应援 跟唱 音量 0.5",
            "========================================",
            "[2026-12-14 13:30:00] 开始 应援 跟唱 音量 0.6",
            "[2026-12-14 13:40:00] 结束 应援 跟唱 持续 10.0 分钟 平均 0.60 峰值 0.80",
            "[2026-09-26 00:49:01] 最早几天的另一种写法",
        };
        var parsed = WorkLog.ParseLegacy(legacy);
        Check(parsed.Count(x => x.Kind == JournalKinds.ActivityStarted) == 1 && parsed.Count(x => x.Kind == JournalKinds.ActivityEnded) == 1 && parsed.Count(x => x.Kind == JournalKinds.Music) == 2,
            "旧日志：开工 1、收工 1、应援 2 场（12:04 起的三段合成一场；重启打断的半段不算；认不出的行跳过）");
        var end = parsed.Single(x => x.Kind == JournalKinds.ActivityEnded);
        Check(end.Get("type") == "Work" && end.Get("snapshot") == "状态 等级12 金钱100 经验5"
            && WorkLog.Line(end) == "[2026-12-14 12:54:11] 结束 清屏 实际用时 90.0 分钟 收获 220.5 结束原因 时间到 挂钟经过 90.0 分钟\n        状态 等级12 金钱100 经验5",
            "收工：类型从开工那条补上、数值快照并进来，排回文字和原来一样");
        Check(WorkLog.Line(parsed.Single(x => x.Kind == JournalKinds.ActivityStarted)) == legacy[3], "开工排回文字和原来一样");
        var first = parsed.Where(x => x.Kind == JournalKinds.Music).OrderBy(x => x.At).First();
        Check(first.Get("segments") == "3" && first.Get("kinds") == "循环摇摆、跟唱" && first.At == new DateTime(2026, 12, 14, 12, 6, 15), "三段合成一场，记在最后一段结束的时刻");

        string root = KTemp("worklog");
        var clock = new ManualClock(new DateTime(2026, 12, 15, 12, 0, 0));
        var book = new JournalBook(Path.Combine(root, "journal"), clock);
        book.Add(JournalKinds.HerInitiative, "今天的一句");
        int fired = 0;
        book.Added += _ => fired++;
        int n1 = book.Import(parsed), n2 = book.Import(parsed);
        Check(n1 == parsed.Count && n2 == 0 && fired == 0, $"导入 {n1} 条；再导一次 0 条（不重）；不惊动订阅者");
        Check(book.Recent(1)[0].Text == "今天的一句", "导进来的旧事按时间排在前面，最近一条还是今天的");
        Check(book.Read(new DateTime(2026, 12, 14), new DateTime(2026, 12, 15), WorkLog.Is).Count == parsed.Count, "按时间段读得到导进来的");

        var tool = new WorkLogTool(k => book.Read(new DateTime(2026, 12, 1), clock.Now, WorkLog.Is).TakeLast(k).ToList());
        string got = await tool.ExecuteAsync(Args("{\"lines\":2}"), CancellationToken.None);
        Check(got.Split('\n')[0].StartsWith("[2026-12-14 12:54:11] 结束 清屏", StringComparison.Ordinal) && got.Contains("应援 跟唱 到 13:40:00"), "get_work_log 从事件簿读最近几条，排成文字");
        Check(await new WorkLogTool(_ => Array.Empty<JournalEntry>()).ExecuteAsync(Args("{}"), CancellationToken.None) == "工作日志还是空的。", "空的时候照旧说一句");

        book.Add("note.life", "开始工作 · 清屏", at: new DateTime(2026, 12, 14, 11, 24, 11));
        book.Add("note.life", "完成 · 清屏", at: new DateTime(2026, 12, 14, 12, 54, 11));
        var day = DayTimeline.Build(book.Read(new DateTime(2026, 12, 14, 4, 0, 0), new DateTime(2026, 12, 15, 4, 0, 0)));
        Check(day.Count(i => i.Source == JournalKinds.Music) == 1 && day.All(i => i.Source != JournalKinds.ActivityStarted && i.Source != JournalKinds.ActivityEnded)
            && day.Count(i => i.Text.Contains("清屏")) == 2 && DayTimeline.Summarize(day).Activities == 1,
            "她的一天：开工收工只出现小标签那两条（工作日志的不重复上），应援只上够 2 分钟的那场，小结数出干完 1 件活");
        Check(WorkLog.Export(book.Read(new DateTime(2026, 12, 1), clock.Now), clock.Now).Split('\n').Count(l => l.StartsWith("[")) == 4, "导出：只排工作日志那几种，一条一行（快照另起一行）");
        try { Directory.Delete(root, true); } catch { }
    }
}
