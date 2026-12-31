#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using LolisChat.Features.Abilities;
using LolisChat.Features.Bond;
using LolisChat.Features.Companion;
using LolisChat.Features.Life;
using LolisChat.Kernel;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Diagnostics;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.World;

/// <summary>分时段设置：什么时候归哪份档案管、几点换；停用的各拦什么；间隔、比例盖在常态上；安静时段从旧设置搬过来；搭话、手艺、模拟器跟着走。</summary>
internal static partial class Program
{
    private static async Task HoursTests()
    {
        HoursWhen();
        HoursOrder();
        HoursConfig();
        HoursMoved();
        HoursOver();
        await HoursMuse();
        HoursTalk();
        await HoursInitiative();
        await HoursCraft();
        HoursSim();
    }

    /// <summary>默认的安静时段：23 点到 8 点。</summary>
    private static bool AtNight(DateTime t) => t.Hour is >= 23 or < 8;

    private static HourSpan Span(HourDays days, string from, string to) => new HourSpan { Days = days, From = from, To = to };

    /// <summary>只有一份档案，时段是这几段，每一项都和常态一样。</summary>
    private static HoursSettings HoursOf(params HourSpan[] spans) => HoursWith(new HourProfile { Id = "a", Name = "甲", Spans = spans.ToList() });

    private static HoursSettings HoursWith(params HourProfile[] profiles) => new HoursSettings { Profiles = profiles.ToList() };

    /// <summary>自带的那份峰谷时段，开着。</summary>
    private static HourProfile Peak(Action<HourProfile>? set = null) { var p = HourProfile.PeakHours(); p.Enabled = true; set?.Invoke(p); return p; }

    private static void HoursWhen()
    {
        Console.WriteLine("[分时段·时间] 哪几天、几点到几点、几点恢复");
        var cfg = HoursWith(Peak());
        var holiday = new DateTime(2026, 12, 31);
        var hours = new SpendHours(new ManualClock(holiday), () => cfg, d => d == holiday);
        DateTime T(int day, int h, int m = 0) => new DateTime(2026, 12, day, h, m, 0);   // 12-28 是周一，12-31 当它放假
        bool At(int day, int h, int m = 0) => hours.At(T(day, h, m)) != null;
        DateTime? Next(int day, int h, int m = 0) => hours.Next(T(day, h, m));
        Check(!At(28, 8, 59) && At(28, 9) && At(28, 11, 59) && !At(28, 12) && !At(28, 13, 59) && At(28, 14) && !At(28, 18), "工作日两段：起点算、终点不算");
        Check(Next(28, 10) == T(28, 12) && Next(28, 17, 30) == T(28, 18) && Next(28, 12) == T(28, 14) && Next(30, 18) == new DateTime(2027, 1, 1, 9, 0, 0), "说得出几点恢复、下一段几点开始（隔着节假日也对）");
        Check(!At(26, 10) && !At(27, 15) && !At(31, 10), "周末、节假日不算工作日");
        cfg.Enabled = false;
        Check(!At(28, 10) && hours.Here == null, "总开关关着：什么时候都不算");
        cfg.Enabled = true; cfg.Profiles[0].Enabled = false;
        Check(!At(28, 10) && Next(28, 10) == null, "这份档案关着：也不算");

        cfg = HoursOf(Span(HourDays.Fri, "22:00", "02:00"));
        Check(At(25, 23) && At(26, 1) && !At(26, 2) && !At(25, 1) && !At(26, 23), "过零点的：哪几天看开始那天");
        Check(Next(25, 23) == T(26, 2), "…到第二天");
        cfg = HoursOf(Span(HourDays.Weekend, "0:00", "24:00"));
        Check(At(26, 0) && At(27, 23, 59) && !At(28, 0) && At(31, 12) && !At(25, 23, 59) && Next(26, 5) == T(28, 0), "周末及节假日整天：连着的两天并成一段");
        cfg = HoursOf(Span(HourDays.Daily, "0:00", "24:00"));
        Check(At(28, 3) && Next(28, 3) == null, "天天都是：没有几点恢复");
        cfg = HoursOf(Span(HourDays.Sun, "8:00", "9:00"), Span(HourDays.Mon, "8:00", "9:00"));
        Check(At(27, 8) && At(28, 8) && !At(29, 8) && !At(26, 8), "周日、周一认得对");
        cfg = HoursOf(Span(HourDays.Daily, "8:00", "11:00"), Span(HourDays.Daily, "10:00", "12:00"), Span(HourDays.Daily, "12:00", "13:00"));
        Check(At(28, 10, 30) && Next(28, 9) == T(28, 13), "叠在一起的、挨着的：连成一段");
        cfg = HoursOf(Span(HourDays.Daily, "9点", "12:00"), Span(HourDays.Daily, "9:00", "9:00"), Span(HourDays.Daily, "", ""));
        Check(!At(28, 9) && !At(28, 10) && cfg.Profiles[0].Spans.All(s => s.Wrong() != null), "写错的、起止一样的：不算，也不出错");

        cfg = new HoursSettings();
        var t0 = new DateTime(2026, 12, 21);
        Check(Enumerable.Range(0, 14 * 48).Select(i => t0.AddMinutes(i * 30)).All(t => hours.QuietAt(t) == AtNight(t)), "一开始：每天 23 点到 8 点安静，别的时候照常，和以前的安静时段一样");

        Check(new[] { "2027-01-01", "2027-02-05", "2027-02-06", "2027-02-08", "2027-04-05", "2027-05-01", "2027-06-09", "2027-09-15", "2027-10-03", "2028-04-04" }.All(d => Festivals.DayOff(DateTime.Parse(d, System.Globalization.CultureInfo.InvariantCulture)))
            && !Festivals.DayOff(new DateTime(2027, 2, 9)) && !Festivals.DayOff(new DateTime(2027, 12, 25)), "法定假日的正日子不用写 holidays.txt 也认得");
    }

    private static void HoursOrder()
    {
        Console.WriteLine("[分时段·先后] 重叠时整份听前面的；挪了位置跟着变；说得出被谁盖住");
        HourProfile One(string id, string from, string to, bool on = true) => new HourProfile { Id = id, Name = id, Enabled = on, Spans = { Span(HourDays.Daily, from, to) } };
        var a = One("甲", "20:00", "23:00"); var b = One("乙", "22:00", "02:00");
        a.Talk = false; b.TalkGapMinutes = 90;
        var cfg = HoursWith(a, b);
        var clock = new ManualClock(new DateTime(2026, 12, 28, 22, 30, 0));
        var hours = new SpendHours(clock, () => cfg);
        Check(hours.Here?.Id == "甲" && hours.Here.TalkGapMinutes == null && hours.Wait(Matter.Talk) == "甲：23:00 前停用", "重叠的那一个钟头：整份按前面的来，后面那份的数不掺进来");
        Check(hours.Status() == "「甲」，23:00 转为「乙」" && hours.Behind("乙") == "甲" && hours.Behind("甲") == null, "界面说几点换成哪一份；后面那份标着以谁为准");
        cfg = HoursWith(b, a);
        Check(hours.Here?.Id == "乙" && hours.Wait(Matter.Talk) == null && hours.Status() == "「乙」，12月29日 02:00 恢复常态" && hours.Behind("甲") == "乙" && hours.Behind("乙") == null, "挪到前面：换它管");
        b.Enabled = false;
        Check(hours.Here?.Id == "甲" && hours.Behind("甲") == null, "前面那份关着：不算");
        b.Enabled = true; b.Spans[0].From = "23:00";
        Check(hours.Behind("甲") == null, "首尾相接不算重叠");
        cfg = HoursWith(One("甲", "22:00", "06:00"), One("乙", "05:00", "07:00"));
        Check(hours.Behind("乙") == "甲", "跨过零点撞上的也认得");
        cfg = HoursWith(new HourProfile { Id = "甲", Name = "甲", Spans = { Span(HourDays.Sun, "9:00", "10:00") } }, new HourProfile { Id = "乙", Name = "乙", Spans = { Span(HourDays.Workday, "9:00", "10:00") } });
        Check(hours.Behind("乙") == null, "不在同一天的不算重叠");
        var monday = new ManualClock(new DateTime(2026, 12, 28, 10, 0, 0));
        cfg = HoursWith(One("工作日", "9:00", "12:00"), One("每天", "9:00", "12:00"));
        cfg.Profiles[0].Spans[0].Days = HourDays.Workday;
        var closed = new SpendHours(monday, () => cfg, d => d > monday.Now.Date);
        Check(closed.Behind("每天") == "工作日", "正在重叠但之后连续放假，仍要标明现在谁优先");
        cfg = new HoursSettings();
        var grid = new HoursSettings { Profiles = Enumerable.Range(0, 12).Select(i => new HourProfile
        {
            Id = i.ToString(), Name = "档" + i, Spans = Enumerable.Range(0, 24).Select(k =>
                Span(HourDays.Workday, HourSpan.Word(i * 60 + k * 2), HourSpan.Word(i * 60 + k * 2 + 1))).ToList()
        }).ToList() };
        int queries = 0;
        var measured = new SpendHours(clock, () => grid, _ => { queries++; return false; });
        Check(measured.Behind("11") == null && queries <= 12, $"一行重叠检查只按日期查休息日，实查 {queries} 次");
        Check(hours.Behind(HourProfile.PeakId) == null && hours.Behind("没有这份") == null, "自带的两份不打架");
    }

    private static readonly Matter[] Gated = { Matter.Talk, Matter.Mutter, Matter.Work, Matter.Needs, Matter.Quest, Matter.Paint, Matter.Research, Matter.Write };

    private static void HoursConfig()
    {
        Console.WriteLine("[分时段·设置] 自带两份：安静时段开着、峰谷时段关着；存得下读得回；改坏了收拾得了");
        var fresh = new HoursSettings();
        HourProfile quiet = fresh.Profiles[0], peak = fresh.Profiles[1];
        Check(fresh.Enabled && fresh.Profiles.Count == 2 && quiet is { Id: HourProfile.QuietId, Enabled: true, Quiet: true } && peak is { Id: HourProfile.PeakId, Enabled: false, Quiet: false }, "总开关开着；安静时段开、峰谷时段关");
        Check(Gated.All(quiet.Allows) && quiet.Activity && quiet.Brief() == "安静模式" && quiet.When() == "每天 23:00 至次日 08:00", "安静时段：只是不起头找他，别的和常态一样");
        Check(Gated.All(m => !peak.Allows(m)) && peak.Allows(Matter.Always) && peak is { Activity: true, ModelPickChance: 0 } && peak.Brief() == "停用 8 项，调整 1 项" && peak.When() == "工作日 09:00 至 12:00、14:00 至 18:00",
            "峰谷时段：花钱的都停用，自理照样安排活动、不问模型");
        var off = new[] { new DateTime(2026, 12, 31) };
        var only = HoursWith(Peak());
        var hours = new SpendHours(new ManualClock(off[0]), () => only, d => off.Contains(d));
        var price = new Pricing(off, 7);
        var t0 = new DateTime(2026, 12, 21);
        Check(Enumerable.Range(0, 14 * 48).Select(i => t0.AddMinutes(i * 30)).All(t => price.IsPeak(t) == (hours.At(t) != null)), "两周里每半小时对一遍：峰谷时段和算用量时的高峰一样");

        var mine = fresh.Fresh();
        Check(Gated.All(mine.Allows) && mine.Activity && !mine.Quiet && mine.Brief() == "与常态相同" && mine.Enabled && mine.Shipped() == null && mine.Spans.Count == 1, "新建的：先什么都不改");
        fresh.Profiles.Add(mine);
        var second = fresh.Fresh();
        Check(mine.Name == "自定义档案" && second.Name == "自定义档案 2" && second.Id != mine.Id, "…名字不重、各有各的编号");

        var kept = new HourProfile { Id = "x", Name = "通勤", Talk = false, TalkGapMinutes = 90, RestMinMinutes = 0, ModelPickChance = 0.1, Spans = { Span(HourDays.Sat, "1:00", "2:00") } };
        string saved = JsonSerializer.Serialize(HoursWith(kept), KernelJson.Settings);
        var back = JsonSerializer.Deserialize<HoursSettings>(saved, KernelJson.Settings)!;
        Check(back.Profiles.Count == 1 && back.Profiles[0].Spans.Count == 1 && back.Profiles[0].Spans[0] is { Days: HourDays.Sat, From: "1:00", To: "2:00" } && back.Profiles[0].Same(kept), "存了再读：照原样，不和自带的叠在一起");
        Check(back.Profiles[0] is { Name: "通勤", Talk: false, Mutter: true, TalkGapMinutes: 90, RestMinMinutes: 0, RestMaxMinutes: null, MutterGapMinutes: null, ModelPickChance: 0.1 }, "…填了的、没填的分得清");
        Check(!saved.Contains("overnight"), "…算得出来的不写进文件");
        HoursSettings.Normalize(back);
        Check(back.Profiles.Select(p => p.Id).SequenceEqual(new[] { "x", HourProfile.QuietId, HourProfile.PeakId }) && back.Profiles.Skip(1).All(p => !p.Enabled), "文件里少了自带的：补回来排在最后，关着");

        var odd = JsonSerializer.Deserialize<HoursSettings>("{\"profiles\":[null,{\"id\":\"quiet\",\"name\":\"  \",\"spans\":[null,{\"from\":null}],\"talkGapMinutes\":-5,\"questGapMinutes\":99999,\"needsGapMinutes\":0,\"modelPickChance\":7},{\"id\":\"quiet\",\"name\":\"重了\"},{\"spans\":null}]}", KernelJson.Settings)!;
        HoursSettings.Normalize(odd);
        var x = odd.Profiles[0];
        Check(x.Name == "安静时段" && x.Spans.Count == 1 && x.Spans[0].From == "" && x is { TalkGapMinutes: 0, QuestGapMinutes: 1440, NeedsGapMinutes: 5, ModelPickChance: 1 }, "手改坏了的：收拾一下，不出错");
        Check(odd.Profiles.Select(p => p.Id).Distinct().Count() == 4 && odd.Profiles[2].Name == "未命名档案" && odd.Profiles[2].When() == "未设置时段", "…编号重了的、没写的给一个，没名字的也有个叫法");
        var badDay = HoursOf(Span((HourDays)10, "09:00", "12:00"));
        HoursSettings.Normalize(badDay);
        bool ignored;
        try { ignored = badDay.Profiles[0].When() == "未设置时段" && badDay.Profiles[0].Spans[0].Range() == null; }
        catch (InvalidOperationException) { ignored = false; }
        Check(ignored, "无效的星期数字不冒充周一，也不让设置页抛异常");
        string ids = string.Join(",", odd.Profiles.Select(p => p.Id));
        HoursSettings.Normalize(odd);
        Check(ids == string.Join(",", odd.Profiles.Select(p => p.Id)), "…再收拾一遍不变");
        IEnumerable<HourProfile> Many(int n) => Enumerable.Range(1, n).Select(i => new HourProfile { Id = "x" + i, Name = "档案 " + i });
        var many = new HoursSettings { Profiles = Many(12).Concat(HoursSettings.Defaults()).ToList() };
        HoursSettings.Normalize(many);
        Check(many.Profiles.Count == HoursSettings.MostProfiles && many.Find(HourProfile.QuietId) is { Enabled: true } && many.Find(HourProfile.PeakId) != null && many.Profiles[9].Id == "x10" && many.Find("x11") == null, "手改写到 12 份以上：截掉的是多出来的自定义，自带的两份排在最后也留着，还开着");
        many = new HoursSettings { Profiles = Many(15).ToList() };
        HoursSettings.Normalize(many);
        Check(many.Profiles.Count == HoursSettings.MostProfiles && many.Profiles.Skip(10).Select(p => p.Id).SequenceEqual(new[] { HourProfile.QuietId, HourProfile.PeakId }), "…全是自定义的：给自带的两份留出位置");
        Check(HourProfile.Named("  我的  档案 ") == "我的 档案" && HourProfile.Named(" ") == null && HourProfile.Named(new string('长', 30))!.Length == HourProfile.MostName, "名字：两头空白去掉、太长截短、空的不收");
        Check(HourSpan.Minutes("9:30") == 570 && HourSpan.Minutes("09：30") == 570 && HourSpan.Minutes("24:00") == 1440 && new[] { "24:01", "25:00", "9", "9:5", "9:60", "-1:00", "", null }.All(s => HourSpan.Minutes(s) == null), "时刻的写法");
        Check(new[] { ("9", "09:00"), ("9点", "09:00"), ("9点半", "09:30"), ("930", "09:30"), ("1830", "18:30"), (" 9：30 ", "09:30"), ("24", "24:00"), ("0:00", "00:00") }.All(x => HourSpan.Tidy(x.Item1) == x.Item2)
            && new[] { "", null, "上午", "25", "960", "9:5", "12345" }.All(x => HourSpan.Tidy(x) == null), "他随手写的几点：认得的收拾成 09:30 这样，认不出的不猜");

        var p2 = HourProfile.PeakHours();
        p2.Enabled = true; p2.Spans[0].From = "9:00";
        Check(p2.Same(HourProfile.PeakHours()), "是不是预设的样子：看时刻不看写法，开没开不算");
        p2.Quest = true;
        Check(!p2.Same(HourProfile.PeakHours()), "…改了一项就不是了");
        var changed = new HoursSettings();
        Check(changed.Changed() == 0, "没动过：一项没改");
        changed.Profiles.Reverse();
        Check(changed.Changed() == 1, "只挪了先后：算一项");
        changed.Profiles[0].Enabled = true; changed.Profiles.Add(mine);
        Check(changed.Changed() == 2, "开了一份、新建了一份：两项");
        Check(HourProfile.PeakHours().Another() is { From: "18:00", To: "20:00", Days: HourDays.Workday } && new HourProfile { Spans = { Span(HourDays.Sat, "21:00", "23:00") } }.Another() is { From: "23:00", To: "01:00", Days: HourDays.Sat, Overnight: true }
            && new HourProfile().Another().Wrong() == null, "再加一段：接着最后那段往后排两个钟头");

        var cfg = HoursWith(Peak());
        string? At(int h, int day = 28) => new SpendHours(new ManualClock(new DateTime(2026, 12, day, h, 0, 0)), () => cfg).Status();
        Check(At(8) == "常态，09:00 起采用「峰谷时段」" && At(10) == "「峰谷时段」，12:00 恢复常态" && At(13) == "常态，14:00 起采用「峰谷时段」", "界面上那句：常态时说下一段，时段内说几点恢复");
        Check(At(20, 25) == "常态，12月28日 09:00 起采用「峰谷时段」", "…不在今天的带上日期（" + At(20, 25) + "）");
        cfg.Profiles[0].Spans.Clear();
        Check(At(10) == "常态，近期没有时段", "…一段都没有");
        cfg = HoursOf(Span(HourDays.Daily, "0:00", "24:00"));
        Check(At(10) == "「甲」，持续有效", "…天天整天");
        cfg.Enabled = false;
        Check(At(10) == null, "…总开关关着就没有");
        cfg = new HoursSettings();
        SpendHours Of(int h) => new SpendHours(new ManualClock(new DateTime(2026, 12, 28, h, 0, 0)), () => cfg);
        Check(Of(1).Hush == "安静时段：08:00 前不主动搭话" && Of(12).Hush == null && Of(1).Wait(Matter.Talk) == null, "安静时段里说得出为什么不开口；不拦他叫她做的");
        Check(Of(12).Morning == TimeSpan.FromHours(8), "「今晚」到明早 8 点");
        cfg.Profiles[0].Spans[0].To = "07:30";
        Check(Of(12).Morning == new TimeSpan(7, 30, 0), "…安静时段改到几点就到几点");
        cfg.Profiles[0].Spans.Clear();
        Check(Of(12).Morning == TimeSpan.FromHours(8), "…没有过夜的时段：还是 8 点");
    }

    private static void HoursMoved()
    {
        Console.WriteLine("[分时段·搬过来] 以前的安静时段照搬成档案，只搬一次；导入旧版导出的也搬");
        var clock = new ManualClock(new DateTime(2026, 12, 28, 12, 0, 0));
        string dir = KTemp("hours_move");
        string file = System.IO.Path.Combine(dir, "settings.json");
        LolisChat.Plugin.LolisSettings Open(string text)
        {
            System.IO.File.WriteAllText(file, text);
            return new LolisChat.Plugin.LolisSettings(dir, new LolisChat.Kernel.Settings.SettingsStore(file, clock));
        }
        bool Gone() => !System.IO.File.ReadAllText(file).Contains("quietFrom", StringComparison.OrdinalIgnoreCase) && !System.IO.File.ReadAllText(file).Contains("quietEnabled");
        try
        {
            var s = Open("{\"companion\":{\"idleMinutes\":20,\"quietEnabled\":true,\"QuietFrom\":0,\"quietTo\":7}}");
            var q = s.Hours.Value.Find(HourProfile.QuietId)!;
            Check(q is { Enabled: true, Quiet: true } && q.When() == "每天 00:00 至 07:00" && s.Hours.Value.Profiles.Count == 2 && !s.Hours.Value.Profiles[1].Enabled && Gone() && s.Proactive.Value.IdleMinutes == 20, "改过几点的：照他的时间搬，旧键删掉，别的设置不动");
            s = Open("{\"companion\":{\"quietEnabled\":false,\"quietFrom\":22}}");
            q = s.Hours.Value.Find(HourProfile.QuietId)!;
            Check(!q.Enabled && q.When() == "每天 22:00 至次日 08:00" && Gone(), "关掉的：搬过来还是关着，时间留着");
            s = Open("{\"companion\":{\"quietFrom\":6,\"quietTo\":6}}");
            Check(!s.Hours.Value.Find(HourProfile.QuietId)!.Enabled && Gone(), "起止一样的（以前等于没开）：搬过来是关着");
            s = Open("{\"companion\":{\"quietEnabled\":true,\"quietFrom\":23,\"quietTo\":8}}");
            Check(s.Hours.Value.Changed() == 0 && Gone() && !System.IO.File.ReadAllText(file).Contains("profiles"), "没改过的：就是自带的那份，不多写");
            s = Open("{\"companion\":{\"quietFrom\":1},\"hours\":{\"profiles\":[{\"id\":\"quiet\",\"quiet\":true,\"spans\":[{\"days\":\"Daily\",\"from\":\"21:00\",\"to\":\"06:00\"}]}]}}");
            Check(s.Hours.Value.Find(HourProfile.QuietId)!.When() == "每天 21:00 至次日 06:00" && Gone(), "已经有档案的：听新的");
            s = Open("{\"companion\":{\"QuietFrom\":1},\"hours\":{\"Profiles\":[{\"id\":\"own\",\"name\":\"通勤\"}]}}");
            Check(s.Hours.Value.Profiles[0].Name == "通勤" && s.Hours.Value.Profiles.Count == 3 && Gone(), "手写成大写开头的 Profiles：建的那份不会被旧键盖掉");
            bool Off(string old) => !Open("{\"companion\":{" + old + "}}").Hours.Value.Find(HourProfile.QuietId)!.Enabled && Gone();
            string When(string old) => Open("{\"companion\":{" + old + "}}").Hours.Value.Find(HourProfile.QuietId)! is { Enabled: true } p ? p.When() : "关";
            Check(Off("\"QUIETENABLED\":\"False\"") && Off("\"quietEnabled\":0") && !Off("\"quietEnabled\":\"看不懂\"") && !Off("\"quietEnabled\":1"), "手改成字符串 False、数字 0 的开关：以前就算关，搬过来还是关；看不懂的照旧当开着");
            Check(Off("\"quietTo\":24") && When("\"quietTo\":-3") == "每天 23:00 至 00:00", "越界的时刻照以前那样夹在 0 到 23，和开始撞上就是关");
            Check(When("\"quietFrom\":\"21\",\"quietTo\":\"7\"") == "每天 21:00 至次日 07:00" && When("\"quietFrom\":21.6") == "每天 22:00 至次日 08:00" && When("\"quietFrom\":\"晚上\"") == "每天 23:00 至次日 08:00", "时刻写成字符串、带小数的照样搬；看不懂的用原来的默认");
            const string away = "\"companion\":{\"quietEnabled\":false,\"quietFrom\":22,\"quietTo\":7}";
            s = Open("{" + away + ",\"hours\":{\"Profiles\":[{\"id\":\"x\",\"name\":\"午休\",\"quiet\":true,\"spans\":[{\"days\":\"Daily\",\"from\":\"12:00\",\"to\":\"13:00\"}]}," + System.Text.Json.JsonSerializer.Serialize(HourProfile.QuietHours(), LolisChat.Kernel.KernelJson.Settings) + "]}}");
            q = s.Hours.Value.Find(HourProfile.QuietId)!;
            Check(!q.Enabled && q.When() == "每天 22:00 至次日 07:00" && s.Hours.Value.Profiles[0].Name == "午休" && s.Hours.Value.Profiles.Count == 3 && Gone(), "上回没搬成、又建过别的档案的：安静时段还是预设的样子就照旧的补上，建的那份留着");
            string wrong = "{" + away + ",\"hours\":{\"profiles\":[{\"id\":\"quiet\",\"spans\":\"写错了\"}]}}";
            s = Open(wrong);
            var before = System.Text.Json.Nodes.JsonNode.Parse(wrong)!;
            var after = System.Text.Json.Nodes.JsonNode.Parse(System.IO.File.ReadAllText(file))!;
            Check(new[] { "companion", "hours" }.All(k => System.Text.Json.Nodes.JsonNode.DeepEquals(before[k], after[k])) && s.Hours.Section.Unread("profiles") && s.Hours.Value.Changed() == 0, "档案手改写错了的：不搬也不盖，两节原样，先用预设的");
            System.IO.File.WriteAllText(file + ".bak", "{" + away + "}");
            s = Open("{\"companion\":{ 写到一半");
            Check(System.IO.File.ReadAllText(file) == "{\"companion\":{ 写到一半" && System.IO.Directory.GetFiles(dir, "*读不懂*").Length == 0 && s.Hours.Value.Changed() == 0, "整个文件坏了、先用着备份的：不趁这时重写它");
            s = Open("{" + away + "}");
            Check(!s.Hours.Value.Find(HourProfile.QuietId)!.Enabled && Gone(), "…修好以后照样搬过来");
            s = new LolisChat.Plugin.LolisSettings(dir, new LolisChat.Kernel.Settings.SettingsStore(file, clock));
            Check(!s.Hours.Value.Find(HourProfile.QuietId)!.Enabled && s.Hours.Value.Find(HourProfile.QuietId)!.When() == "每天 22:00 至次日 07:00", "…再开一次还是那样，不重复搬");
            using (var held = new System.IO.FileStream(file, System.IO.FileMode.Create, System.IO.FileAccess.Write, System.IO.FileShare.None))
            {
                held.Write(System.Text.Encoding.UTF8.GetBytes("{" + away + "}")); held.Flush();
                s = new LolisChat.Plugin.LolisSettings(dir, new LolisChat.Kernel.Settings.SettingsStore(file, clock));
                Check(s.Hours.Value.Changed() == 0, "文件被别的程序占着：先按预设的来");
            }
            Check(System.IO.File.ReadAllText(file) == "{" + away + "}", "…旧的一个字没动");
            s = new LolisChat.Plugin.LolisSettings(dir, new LolisChat.Kernel.Settings.SettingsStore(file, clock));
            Check(!s.Hours.Value.Find(HourProfile.QuietId)!.Enabled && Gone(), "…下次启动搬过来");
            s = Open("{}");
            Check(s.Hours.Value.Changed() == 0 && !System.IO.File.ReadAllText(file).Contains("hours"), "新装的：不往文件里写时段");
            s.ReplaceSettings((System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse("{\"companion\":{\"quietFrom\":22,\"quietTo\":9}}")!);
            Check(s.Hours.Value.Find(HourProfile.QuietId)!.When() == "每天 22:00 至次日 09:00" && Gone(), "导入旧版导出的设置：一样搬");
        }
        finally { try { System.IO.Directory.Delete(dir, true); } catch (System.IO.IOException) { } }
    }

    private static void HoursOver()
    {
        Console.WriteLine("[分时段·数值] 时段内用填的，没填的跟常态，原来的设置不动");
        var h = new HourProfile();
        var talk = new ProactiveConfig { ProactiveMinGapMinutes = 15 };
        ProactiveConfig.Normalize(talk);
        Check(ReferenceEquals(talk.During(null), talk) && ReferenceEquals(talk.During(h), talk), "不在时段里、没填：就是常态那份");
        (h.TalkGapMinutes, h.MutterGapMinutes, h.NeedsGapMinutes, h.QuestGapMinutes) = (120, 45, 200, 600);
        var t = talk.During(h);
        Check(t.ProactiveMinGapMinutes == 120 && t.Monologue.MinGapMinutes == 45 && t.ScheduledGapMinutes == 15 && talk.ProactiveMinGapMinutes == 15 && talk.Monologue.MinGapMinutes == 10, "搭话、自言自语的间隔换了；定点那句仍按常态的间隔");
        Check(new NeedsConfig().During(h).AskGapMinutes == 200 && new QuestConfig().During(h).QuickMinGapMinutes == 600, "饮食与陪伴请求、限时委托的间隔换了");

        var care = new SelfCareConfig();
        Check(care.During(h) is { ModelPickChance: 0.3, RestMinMinutes: 60, RestMaxMinutes: 120 } && care.During(HourProfile.PeakHours()).ModelPickChance == 0 && care.ModelPickChance == 0.3, "自理：没填跟常态；峰谷时段不问模型");
        (h.RestMinMinutes, h.RestMaxMinutes, h.ModelPickChance) = (200, 300, 0.1);
        Check(care.During(h) is { ModelPickChance: 0.1, RestMinMinutes: 200, RestMaxMinutes: 300 }, "…填了就用填的");
        h.RestMaxMinutes = null;
        Check(care.During(h) is { RestMinMinutes: 200, RestMaxMinutes: 200 }, "…只填了一头、比常态的另一头还大：不会反过来");

        var now = new DateTime(2026, 12, 28, 10, 0, 0);
        var env = new SelfCareEnv { PetState = "Nomal", Mode = "Nomal", FoodRatio = 1, DrinkRatio = 1, HoursOff = true };
        var pre = new SelfCareConfig { ModelPickChance = 1 };
        var choosing = new SelfCareLogic();
        Check(choosing.WantModel(pre, now) && !choosing.UseModel(pre.During(HourProfile.PeakHours()), now.AddSeconds(1)) &&
            choosing.ModelUse.count == 0, "等待界面时进入不问模型的时段，不再占一次自动挑活名额");
        Check(choosing.UseModel(pre.During(HourProfile.PeakHours()), now.AddSeconds(2), byUser: true),
            "他主动指定问她仍可占一次，照旧受每日上限约束");
        var quick = new SelfCareConfig { RestMinMinutes = 0, RestMaxMinutes = 0, UserQuietMinutes = 0 };
        var logic = new SelfCareLogic();
        logic.Tick(quick, now, env);
        Check(!logic.Tick(quick, now.AddMinutes(5), env).Pick, "时段内停用自动安排活动：不挑");
        var pausedCare = quick.During(new HourProfile { Activity = false });
        Check(!logic.StillWanted(pausedCare, now, now.AddMinutes(1)) && quick.Enabled, "等模型时进了停用活动的档案，回来不自动开工，不改常态");
        env.HoursOff = false;
        logic.Tick(quick, now.AddMinutes(6), env);
        Check(logic.Tick(quick, now.AddMinutes(12), env).Pick, "…过了时段：照常挑");
    }

    private static async Task HoursMuse()
    {
        Console.WriteLine("[分时段·旁路请求] 停用的不发、不占次数；他点的、他定的照发；每类各管各的");
        var clock = new ManualClock(new DateTime(2026, 12, 28, 10, 0, 0));
        var cfg = new HoursSettings();   // 自带的安静时段开着：白天不管，也不该管他叫她做的
        var hours = new SpendHours(clock, () => cfg);
        var budget = new BudgetBook(null, clock, () => new BudgetSettings { SidePerDay = 50 });
        var model = new KModel();
        int contexts = 0;
        var muse = new MuseService(model, budget, _ => { contexts++; return new MuseContext(); }, hours: hours);
        int Used() => budget.Used(CostKind.Side);
        Task<MuseReply> Ask(Matter m, bool byUser = false) => muse.AskAsync(new MuseRequest("t", "说一句") { Matter = m, ByUser = byUser });

        Check((await Ask(Matter.Talk)).Ok && Used() == 1 && muse.RestingFor(Matter.Write) == null, "没有时段管着：和以前一样");
        cfg = HoursWith(Peak());
        int before = contexts;
        var r = await muse.AskAsync(new MuseRequest("没写类别的", "说一句"));
        Check(!r.Ok && r.Skipped && !r.Tried && r.Error == "峰谷时段：12:00 前停用" && Used() == 1 && contexts == before && model.Calls.Count == 1, "停用：不发、不占次数、一次性的实况不动，不算失败（" + r.Error + "）");
        Check(Gated.All(m => muse.RestingFor(m) != null), "峰谷时段：花钱的哪一类都停");
        Check((await Ask(Matter.Always)).Ok && (await Ask(Matter.Talk, byUser: true)).Ok && Used() == 3, "他定好的、他点的：照发");
        model.Rest = "线路不通，10:05 再试";
        Check(muse.RestingFor(Matter.Talk) == model.Rest && muse.RestingFor(Matter.Always) == model.Rest, "线路不通时说线路的事");
        model.Rest = null;
        bool Only(Matter on, Action<HourProfile> set) { cfg = HoursWith(Peak(set)); return Gated.All(m => hours.Wait(m) == null == (m == on)); }
        Check(Only(Matter.Talk, h => h.Talk = true) && Only(Matter.Mutter, h => h.Mutter = true) && Only(Matter.Work, h => h.AskToWork = true) && Only(Matter.Needs, h => h.Needs = true)
            && Only(Matter.Quest, h => h.Quest = true) && Only(Matter.Paint, h => h.Paint = true) && Only(Matter.Research, h => h.Research = true) && Only(Matter.Write, h => h.Write = true), "开哪一个，就只放行哪一类");
        cfg = HoursWith(Peak());
        clock.Set(new DateTime(2026, 12, 28, 12, 0, 0));
        var edgeClock = new ManualClock(new DateTime(2026, 12, 28, 8, 59, 59));
        var edgeModel = new KModel();
        var edgeBudget = new BudgetBook(null, edgeClock, () => new BudgetSettings { SidePerDay = 5 });
        var edgeMuse = new MuseService(edgeModel, edgeBudget, _ => { edgeClock.Advance(TimeSpan.FromSeconds(1)); return new MuseContext(); },
            hours: new SpendHours(edgeClock, () => cfg));
        var stopped = await edgeMuse.AskAsync(new MuseRequest("跨界", "写") { Matter = Matter.Write });
        Check(stopped.Skipped && !stopped.Tried && edgeModel.Calls.Count == 0 && edgeBudget.Used(CostKind.Side) == 0,
            "拼上下文时进入停写时段，不调模型并退回名额");
        Check((await Ask(Matter.Talk)).Ok && hours.Here == null, "过了点：照常");
        cfg = new HoursSettings();
        clock.Set(new DateTime(2026, 12, 28, 23, 30, 0));
        Check((await Ask(Matter.Talk)).Ok && hours.Here is { Quiet: true }, "安静时段只管她起不起头，不拦请求：轮到她说的照发，和以前一样");
    }

    private static void HoursTalk()
    {
        Console.WriteLine("[分时段·搭话] 平常的、自言自语各停各的；定点那句是他定的，照说；不算冷落她");
        var t = new DateTime(2026, 12, 28, 10, 0, 0);
        const string Off = "峰谷时段：12:00 前停用";
        var cfg = new ProactiveConfig { ScheduledTime = "10:00", ProactiveMinGapMinutes = 0, JitterMinutes = 0, IdleMinutes = 30, Drive = { Mode = "off" } };
        var rest = new ProactiveEnv { IsActiveApi = true, PetState = "Nomal", TalkRest = Off, MutterRest = Off };
        var s = new ProactiveScheduler(new ProactiveState(), t.AddHours(-3));
        Check(s.Check(cfg, t, rest).Kind == ProactiveKind.Scheduled, "定点那句照说");
        var gap = new ProactiveScheduler(new ProactiveState { LastProactive = t.AddMinutes(-20) }, t.AddHours(-3));
        Check(gap.Check(cfg.During(new HourProfile { TalkGapMinutes = 300 }), t, rest).Kind == ProactiveKind.Scheduled, "…时段内的间隔再长，也不耽误它");
        cfg.ScheduledTime = "";
        var idle = new ProactiveScheduler(new ProactiveState(), t.AddHours(-3));
        var d = idle.Check(cfg, t, rest);
        Check(!d.Speak && d.Reason == Off && idle.State.TodayCount == 0, "平常的搭话先不说，不占今天的次数");
        rest.TalkRest = null;
        Check(idle.Check(cfg, t.AddMinutes(1), rest).Speak, "过了点就说");

        var on = new ProactiveConfig { ScheduledTime = "", ProactiveMinGapMinutes = 0, Drive = { Mode = "on" } };
        ProactiveConfig.Normalize(on);
        (int talk, int mutter, double morale) Run(HourProfile? h, double dice, string? talk, string? mutter)
        {
            var used = on.During(h);
            var drive = new SpeakDrive(() => 0);
            drive.Restore(100, DateTime.MinValue);
            var loop = new CompanionLoop(new ProactiveScheduler(new ProactiveState(), t.AddHours(-3)), drive, new Morale(60, "", t), () => used, () => dice);
            int a = 0, b = 0;
            for (int i = 0; i < 6 * 120; i++)
            {
                var k = loop.Tick(new CompanionInputs { Now = t.AddSeconds(30 * i), Quiet = talk != null, TalkRest = talk, MutterRest = mutter }).Decision.Kind;
                if (k == ProactiveKind.Monologue) b++; else if (k != ProactiveKind.None) a++;
            }
            return (a, b, loop.Morale.Value);
        }
        var off = Run(null, 0, Off, Off);
        Check(off is { talk: 0, mutter: 0, morale: >= 60 }, $"都停用六个钟头：一句没有，心气也不掉（{off.morale:0.#}）");
        Check(Run(null, 0, Off, null) is { talk: 0, mutter: > 0 }, "只开自言自语：她自己嘀咕，不来找他");
        Check(Run(null, 0.99, null, Off) is { talk: > 0, mutter: 0 } && Run(null, 0, null, Off) is { mutter: 0 }, "只开主动搭话：反过来");
        int Talks(double? minutes) => Run(new HourProfile { TalkGapMinutes = minutes }, 0.99, null, null).talk;
        Check(Talks(null) > 6 && Talks(120) == 3, $"间隔填两个钟头：六个钟头里从 {Talks(null)} 次变成 {Talks(120)} 次");
    }

    private static async Task HoursInitiative()
    {
        Console.WriteLine("[分时段·真的开口] 排队时还没到点、轮到她时已经在时段里：不发请求");
        var now = new DateTime(2026, 12, 28, 8, 59, 0);
        foreach (string mode in new[] { "平常", "定点", "开启" })
        {
            var env = new Env();
            try
            {
                var m = new LolisChat.Plugin.CompanionModule(env.Agent, env.Dir, now, new GateSpeaker());
                m.HoursCfg.Profiles = new List<HourProfile> { Peak(p => p.Talk = mode == "开启") };
                env.Api.Script.Enqueue(FakeApi.Text("在吗"));
                env.Api.Script.Enqueue(FakeApi.Text("在吗"));
                if (mode == "定点") { m.Clock.Set(now.AddMinutes(61)); m.Cfg.ScheduledTime = "10:00"; m.Current = new WorldSnapshot { Now = m.Clock.Now, Activity = PetActivity.Idle }; m.Offer(); }
                else { m.OfferIdle(); m.Clock.Set(now.AddMinutes(1)); }
                if (m.Voice.Tick(m.Current) is { } tick) await tick.WaitAsync(TimeSpan.FromSeconds(10));
                Check(env.Api.Requests.Count == (mode == "平常" ? 0 : 1), mode switch { "平常" => "平常的搭话：进了时段就不发", "定点" => "定点那句：照发", _ => "时段内开着主动搭话：照发" });
            }
            finally { try { System.IO.Directory.Delete(env.Dir, true); } catch (System.IO.IOException) { } }
        }
    }

    private static async Task HoursCraft()
    {
        Console.WriteLine("[分时段·画画研究] 她自己去的不开工；他叫的、日程上的、开了工的照做；不花钱的不拦");
        var clock = new ManualClock(new DateTime(2026, 12, 28, 8, 50, 0));
        var log = new MemoryLog();
        var beat = new Heartbeat(clock, log);
        var peak = Peak();
        var cfg = HoursWith(peak);
        var bench = new CraftBench(beat, null, log) { Hours = new SpendHours(clock, () => cfg) };
        var paint = new FakeCraft("画画");
        bench.Add(paint);

        bench.WorkStarted("学画画", 30, own: true, alone: true);
        await bench.Settled();
        await CraftUntil(beat, bench, clock, 9, 20);
        bench.WorkEnded(true, "TimeFinish");
        await bench.Settled();
        Check(paint.Since().EndsWith("第1步 收工:干完:TimeFinish:雪夜:图0/图1"), "九点前开了工的：做完（" + paint.Since() + "）");

        int n = paint.Count;
        Check(bench.Held("学画画") != null && bench.Held("学书法") == null, "挑活时：停用的那件说得出为什么不去，别的不受影响");
        bench.WorkStarted("学画画", 30, own: true, alone: true);
        await bench.Settled();
        Check(paint.Count == n && bench.Current("画画") == null && log.Lines.Any(l => l.Contains("这次不真的做")), "时段内她自己去的：不开工，也不花钱");
        bench.WorkStarted("学画画", 30, resumed: true);
        await bench.Settled();
        Check(paint.Count == n, "…重启一下也不会开工");
        paint.Matter = Matter.Always;
        Check(bench.Held("学画画") == null, "从仓库拿的不花钱：不拦");
        bench.WorkStarted("学画画", 30, own: true, alone: true);
        await bench.Settled();
        Check(paint.Count > n, "…照样开工");
        paint.Matter = Matter.Paint; n = paint.Count;
        bench.WorkStarted("学画画", 30, own: true);
        await bench.Settled();
        Check(paint.Count > n, "日程上的、他点过头的：照做");
        n = paint.Count;
        bench.WorkStarted("学画画", 30);
        await bench.Settled();
        Check(paint.Count > n, "他叫她画的：照做");
        peak.Research = true;
        Check(bench.Held("学画画") != null, "只开了研究：画画还停着");
        peak.Paint = true; n = paint.Count;
        Check(bench.Held("学画画") == null, "开了绘画：可以去");
        bench.WorkStarted("学画画", 30, own: true, alone: true);
        await bench.Settled();
        Check(paint.Count > n, "…也真的开工");

        var logic = new SelfCareLogic();
        bool Alone(ActSource s) { logic.SetPendingSource(s); return logic.AloneStart; }
        Check(Alone(ActSource.Self) && Alone(ActSource.Model) && !Alone(ActSource.Planned) && !Alone(ActSource.Agreed) && !Alone(ActSource.Other), "没人点头、不在日程上的才算她自己去的");
    }

    private static void HoursSim()
    {
        Console.WriteLine("[分时段·一天模拟器] 关着和没有它一样；开着，时段里她不起头");
        var day = new DateTime(2026, 12, 28);
        var noon = day.AddHours(12);
        var askedOnly = new ProactiveConfig { Talk = TalkStyle.Asked };
        var normal = new SpendHours(new ManualClock(noon), () => new HoursSettings { Enabled = false });
        var passive = new CompanionSim(askedOnly, 20, 30, noon, hours: normal);
        void Sleep(DateTime t) => passive.Tick(new SimWorld { Now = t, Quiet = true, PetSleeping = true }, new List<SimEvent>());
        Sleep(noon);
        double startMorale = passive.Morale;
        Sleep(noon.AddMinutes(10));
        Check(passive.Morale <= startMorale, "被动应答不等于安静时段，中午睡觉不额外回心气");
        SimResult Run(HoursSettings? cfg)
        {
            var pc = new ProactiveConfig { ScheduledTime = "15:00" };
            ProactiveConfig.Normalize(pc);
            var clock = new ManualClock(day.AddHours(4));
            var hours = cfg == null ? null : new SpendHours(clock, () => cfg);
            return DaySim.Run(day, new DayScript { AtComputer = DayScript.AllDay, ChatsPerHour = 0.5, PetSleepFrom = 23, PetSleepTo = 8, QuietAt = AtNight },
                new ISimPart[] { new SimClock(clock), new CompanionSim(pc, 60, 50, day.AddHours(4), 3, hours: hours), new QuestSim(new QuestConfig(), 4, hours) }, seed: 5);
        }
        string Sum(SimResult r) => string.Join("|", r.Events.Select(e => e.At.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) + e.Kind + e.Text));
        Check(Sum(Run(null)) == Sum(Run(new HoursSettings())), "一开始（只有安静时段开着）：一整天和没有它一模一样");
        bool Paid(SimEvent e) => e.CostTag != null && e.Kind is "开口" or "嘀咕" or "委托" or "报喜";
        bool In(DateTime t) => t.Hour is >= 9 and < 12 or >= 14 and < 18;
        var plain = Run(null).Events.Where(e => Paid(e) && In(e.At)).ToList();
        var rest = Run(HoursWith(Peak())).Events.Where(Paid).ToList();
        Check(plain.Count > 1 && rest.Count(e => In(e.At)) == 1 && rest.Single(e => In(e.At)).Text.Contains("定点") && rest.Any(e => !In(e.At)), $"开着：时段里从 {plain.Count} 次变成只有定点那句，别的时候照常");
        var some = HoursWith(Peak(p => (p.Talk, p.TalkGapMinutes) = (true, 100)));
        var less = Run(some).Events.Where(e => Paid(e) && In(e.At)).ToList();
        Check(less.Count > 1 && less.Count < plain.Count && less.All(e => e.Kind == "开口"), $"只开主动搭话、间隔 100 分钟：{plain.Count} 次变成 {less.Count} 次，都是来搭话的");
    }
}
