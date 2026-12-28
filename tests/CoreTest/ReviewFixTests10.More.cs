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
using LolisChat.Features.Memory;
using Api = LolisChat.LolisChatApi;
using LolisChat.Kernel.Muse;
using LolisChat.Core;
using LolisChat.Kernel;

internal static partial class Program
{
    private static void FixKeyPort()
    {
        using var temp = new PaintSandbox();
        string key = Path.Combine(temp.Next(), "test.key");
        foreach (var (source, target, allow) in new[]
        {
            ("https://same.invalid:11434/v1", "https://same.invalid:1234/v1", false),
            ("https://same.invalid:11434/v1", "https://SAME.invalid:11434/v2", true),
            ("https://same.invalid/v1", "https://same.invalid:443/v2", true),
            ("https://same.invalid:443/v1", "https://same.invalid/v2", true),
            ("http://same.invalid:443/v1", "https://same.invalid/v1", false),
        })
        {
            const string value = "fake";
            string expected = allow ? value : "";
            OwnKeys.Save(key, value, source);
            var chat = new LolisConfig { ApiBaseUrl = source, ApiKey = value };
            Check(OwnKeys.For(key, target, out var other) == expected, "独立密钥按有效端口取出 " + target);
            if (source.Contains(":11434") && !allow) Check(other == "same.invalid:11434", "密钥归属提示带非默认端口");
            Check(SeeImageTool.Route(chat, new VisionConfig { Endpoint = target }, "", null).ApiKey == expected, "看图借用核对端口 " + target);
            Check(PaintLogic.Route(new PaintConfig { Endpoint = target }, chat, null, _ => ("", "")).Key == expected, "绘画借用核对端口 " + target);
            Check(SearchProviders.Target(new SearchConfig { Provider = SearchProviders.Tavily, Endpoint = target }, "", value, source).Key == expected, "旧搜索密钥核对端口 " + target);
        }
    }

    private static void FixQuestComment()
    {
        const string stamp = "[2026-12-26 11:00:00] 小委托：";
        foreach (string detail in new[] { "她判定完成「任务」：虚构短评里有失败", "报喜「虚构短评出错」" })
            Check(!Diagnosis.IsProblemEntry(stamp + detail) && !Diagnosis.Scrub(stamp + detail).Contains("虚构短评"), "旧评语不进入公开诊断");
        Check(Diagnosis.IsProblemEntry(stamp + "开口失败 HTTP 429"), "普通委托故障仍进入诊断");
        string source = File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin/Features/Bond/QuestModule.cs"));
        Check(!source.Contains("Txt.Brief(comment,") && !source.Contains("Txt.Brief(line.Text,"), "判定与报喜不把贴纸评语写进日志");
    }

    private static void FixQuestTiming()
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot(), "src/Plugin/Features/Bond/QuestModule.cs"));
        string line = text[text.IndexOf("void OfferLine(", StringComparison.Ordinal)..text.IndexOf("void OfferUnlock(", StringComparison.Ordinal)];
        Check(line.Contains("NeedsAwake = !report") && line.Contains("AllowInQuiet = report")
            && line.Contains("QuietHours: false") && line.Contains("not PetActivity.Sleeping"), "委托出题排队和请求返回都复查睡眠与安静时段");
        var clock = new ManualClock(new DateTime(2026, 12, 26, 12, 0, 0));
        foreach (bool report in new[] { true, false })
        {
            var voice = new VoiceArbiter(new KSpeaker(), clock, () => new VoiceRules(), new MemoryLog());
            voice.Offer(new Utterance("委托", _ => Task.FromResult<SpokenLine?>(null))
                { NeedsAwake = !report, AllowInQuiet = report, NeedsPresence = false });
            bool Ready(bool quiet, PetActivity act) => voice.Pending(new WorldSnapshot { Now = clock.Now,
                Activity = act, QuietHours = quiet }).Single().Waiting == null;
            Check(Ready(false, PetActivity.Idle) && Ready(true, PetActivity.Idle) == report
                && Ready(false, PetActivity.Sleeping) == report, report ? "报喜保留原规则" : "安静和睡眠都挡住在排队的题");
        }
    }

    private static void FixQuestCalendar()
    {
        using var temp = new PaintSandbox();
        var path = Path.Combine(temp.Next(), "quests.json");
        var b = new QuestBook(path);
        var cfg = new QuestConfig { Enabled = true, Daily = true, DailyFromHour = 0 };
        var start = new DateTime(2026, 12, 30, 12, 0, 0);
        void Done(DateTime at)
        {
            var q = new Quest { Kind = QuestKind.Ask, IssuedAt = at, Daily = true, Deadline = at.AddHours(1), Announced = true };
            b.Issue(q);
            b.Judge(q.Id, "好", at, out _);
        }
        for (int day = 0; day < 3; day++) Done(start.AddDays(day));
        b = new QuestBook(path);
        var back = start.AddDays(1).AddHours(11);
        Check(!b.DailyDue(back, cfg) && b.CurrentStreak(back) == 3 && !b.DailyDue(start.AddDays(2).AddHours(1), cfg), "跨年往返不重出题，连续三天仍在");
        b.State.History.Clear();
        Check(!b.DailyDue(start, cfg) && b.State.Stickers.Count == 3, "历史裁掉后仍按每日贴纸认得完成日");
        Done(start.AddYears(1));
        Check(b.DailyDue(start.AddDays(3), cfg), "快一年再校正，不锁住未做过的那天");
        Done(start.AddDays(3));
        Check(b.State.Streak == 4, "校正后接上已有的连续天数");
        var leap = new DateTime(2028, 2, 29, 4, 0, 0);
        Done(leap.AddDays(-1));
        Check(!b.DailyDue(leap.AddMinutes(-1), cfg) && b.DailyDue(leap, cfg), "闰日凌晨四点换日");
    }

    private static void FixShowcaseRetry()
    {
        using var temp = new PaintSandbox();
        string file = Path.Combine(temp.Next(), "showcase.json");
        var clock = new ManualClock(new DateTime(2026, 12, 26, 15, 0, 0));
        var voice = new VoiceArbiter(new KSpeaker(), clock, () => new VoiceRules());
        var show = new ShowcaseQueue(file, clock);
        show.Add(new Exhibit { Id = "a" });
        using (Hold(file, FileShare.Read)) show.Add(new Exhibit { Id = "b" });
        clock.Advance(TimeSpan.FromSeconds(5));
        show.OfferTo(voice, e => new SpokenLine(e.Id));
        Check(new ShowcaseQueue(file, clock).Waiting.Count == 2, "展台新增失败后无人回来也会补存");
        using (Hold(file, FileShare.Read)) show.MarkShown("a");
        clock.Advance(TimeSpan.FromSeconds(5));
        show.OfferTo(voice, e => new SpokenLine(e.Id));
        Check(new ShowcaseQueue(file, clock).Waiting.Single().Id == "b", "展台移除失败后不再变更也会补存");
        using (Hold(file, FileShare.Read)) show.MarkShown("b");
        show.Flush();
        Check(new ShowcaseQueue(file, clock).Waiting.Count == 0, "退出前不等倒计时就补存最新队列");
    }

    private static void FixArchivePartial()
    {
        using var temp = new PaintSandbox();
        var arc = new ChatArchive(temp.Next());
        var at = new DateTime(2026, 11, 30, 23, 59, 0);
        Msg Line(int sec, string text) => new Msg { Role = "user", Content = text, At = at.AddSeconds(sec) };
        var batch = new[] { Line(0, "甲"), Line(1, "乙\n第二行"), Line(1, "乙\n第二行"), Line(60, "丙") };
        arc.Append(new[] { Line(-1, "前文") });
        arc.Append(batch);
        string json = Path.Combine(arc.Dir, "chat_2026-11.jsonl"), txt = Path.ChangeExtension(json, ".txt");
        byte[] raw = File.ReadAllBytes(json), shown = File.ReadAllBytes(txt);
        int AfterFirst(byte[] bytes) => Array.IndexOf(bytes, (byte)'\n', Array.IndexOf(bytes, (byte)'\n') + 1) + 1;
        foreach (int extra in new[] { 0, 3, -1 })
        {
            int size = extra == -1 ? raw.Length - 1 : AfterFirst(raw) + extra;
            File.WriteAllBytes(json, raw[..size]);
            arc.Append(batch);
            Check(File.ReadAllBytes(json).SequenceEqual(raw), "归档断在一行后、半行或末尾换行前只补缺口", size.ToString());
        }
        File.WriteAllBytes(txt, shown[..(AfterFirst(shown) + 2)]);
        arc.Append(batch);
        arc.Append(batch);
        Check(File.ReadAllBytes(txt).SequenceEqual(shown) && arc.ReadMonth("2026-11").Count == 4 &&
            arc.ReadMonth("2026-12").Count == 1, "归档跨月重试修好可读版，保留批内相同行");
    }

    private static void FixEndedOnly()
    {
        var start = new DateTime(2026, 12, 31, 23, 0, 0);
        var entries = new[] {
            new JournalEntry { At = start, Kind = JournalKinds.ActivityStarted },
            new JournalEntry { At = start.AddMinutes(90), Kind = JournalKinds.ActivityEnded, Data = new() { ["spend"] = "90" } }
        };
        RecapStats Count(RecapPeriod p) => Recap.Count(p, entries, Array.Empty<(DateTime, string)>(), Array.Empty<AlbumItem>(), Array.Empty<DateTime>());
        foreach (var (first, second) in new[] { (RecapPeriod.Month(2026, 12), RecapPeriod.Month(2027, 1)),
            (RecapPeriod.Year(2026), RecapPeriod.Year(2027)) })
        {
            var a = Count(first);
            var b = Count(second);
            Check(a.Activities == 1 && a.ActivityHours == 0 && b.Activities == 0 && b.ActivityHours == 1.5 &&
                !b.IsEmpty && Recap.Lines(b).Any(x => x.Contains("1.5 小时") && !x.Contains("0 次")), "只有收工的当期也列用时，开工只计上期", second.Key);
        }
        Check(Recap.Lines(new RecapStats { ActivityHours = 0.5 }).Any(l => l.Contains("30 分钟")), "只收工且不足一小时也列分钟");
    }
}
