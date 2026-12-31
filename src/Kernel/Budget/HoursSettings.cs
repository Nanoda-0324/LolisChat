#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using LolisChat.Kernel;
using LolisChat.Kernel.Settings;

namespace LolisChat.Kernel.Budget
{
    /// <summary>一段时间落在哪几天。</summary>
    public enum HourDays
    {
        Daily,
        /// <summary>周一到周五，法定节假日不算。</summary>
        Workday,
        /// <summary>周末和法定节假日。</summary>
        Weekend,
        Mon, Tue, Wed, Thu, Fri, Sat, Sun,
    }

    /// <summary>她自己花钱的事分成几类，每份档案里各有一个开关（见 <see cref="HourProfile.Allows"/>）。</summary>
    public enum Matter
    {
        /// <summary>主动搭话、快下雨提醒、陪写代码。没写明类别的都算这一类。</summary>
        Talk,
        /// <summary>自言自语、心气掉档那句。</summary>
        Mutter,
        /// <summary>没签套餐时来问能不能去工作、学习。</summary>
        Work,
        /// <summary>饿了、渴了、闷了来找他。</summary>
        Needs,
        /// <summary>小委托、小纸条、约定。</summary>
        Quest,
        /// <summary>用绘画模型画：在开工那一下拦，开了工的做完。</summary>
        Paint,
        /// <summary>研究、翻资料：也是开工那一下拦。</summary>
        Research,
        /// <summary>日记、梦、游记、回顾、小报那句。</summary>
        Write,
        /// <summary>他定好的（到点提醒、定点那句、日程）、手上做到一半的、不花钱的：什么时段都照常。</summary>
        Always,
    }

    /// <summary>一段：哪几天、从几点到几点（照电脑的时间）。到的时刻不晚于从的时刻，就是过了零点；「哪几天」看开始的那天。</summary>
    public sealed class HourSpan
    {
        public HourDays Days { get; set; } = HourDays.Workday;
        public string From { get; set; } = "";
        public string To { get; set; } = "";

        /// <summary>零点起的分钟数：「9:30」→ 570，「24:00」→ 1440；写错了是 null。</summary>
        public static int? Minutes(string? time)
        {
            var parts = (time ?? "").Trim().Replace('：', ':').Split(':');
            if (parts.Length != 2 || parts[0].Length is 0 or > 2 || parts[1].Length != 2) return null;
            if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int h) || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int m)) return null;
            return h <= 23 && m <= 59 || h == 24 && m == 0 ? h * 60 + m : null;
        }

        /// <summary>他随手写的收拾成「09:30」：9、9点、930、9:30 都认；认不出是 null。</summary>
        public static string? Tidy(string? text)
        {
            string t = (text ?? "").Trim().Replace('：', ':').Replace("点半", ":30").Replace("点", ":00");
            if (t.Length is 1 or 2 && t.All(char.IsAsciiDigit)) t += ":00";
            else if (t.Length is 3 or 4 && t.All(char.IsAsciiDigit)) t = t.Insert(t.Length - 2, ":");
            return Minutes(t) is int m ? Word(m) : null;
        }

        /// <summary>写成「09:30」。</summary>
        public static string Word(int minutes) => $"{minutes / 60:00}:{minutes % 60:00}";

        /// <summary>这一段为什么用不上；没问题是 null。</summary>
        public string? Wrong()
        {
            if (!Enum.IsDefined(Days)) return "星期设置无效";
            if (Minutes(From) is not int from || Minutes(To) is not int to) return "时间格式应为 09:00";
            if (from == 1440) return "开始时间不能为 24:00，请填写 00:00";
            return from == to ? "开始时间与结束时间相同" : null;
        }

        /// <summary>从某天零点起，第几分钟到第几分钟（过零点的超过 1440）；写错了是 null。</summary>
        internal (int from, int to)? Range()
        {
            if (Wrong() != null) return null;
            int from = Minutes(From)!.Value, to = Minutes(To)!.Value;
            return (from, to <= from ? to + 1440 : to);
        }

        /// <summary>界面上「哪几天」的叫法，按下拉框里的先后。</summary>
        public static readonly IReadOnlyList<(HourDays days, string label)> Labels = new[]
        {
            (HourDays.Daily, "每天"), (HourDays.Workday, "工作日"), (HourDays.Weekend, "周末及节假日"),
            (HourDays.Mon, "周一"), (HourDays.Tue, "周二"), (HourDays.Wed, "周三"), (HourDays.Thu, "周四"), (HourDays.Fri, "周五"), (HourDays.Sat, "周六"), (HourDays.Sun, "周日"),
        };

        /// <summary>写成「23:00 至次日 08:00」。</summary>
        public string Words() => $"{From} 至{(Overnight ? "次日" : "")} {To}";

        public HourSpan Copy() => new HourSpan { Days = Days, From = From, To = To };

        /// <summary>到第二天的那种（22:00 到 02:00）。</summary>
        [JsonIgnore]
        public bool Overnight => Range() is { to: > 1440 };

        public bool Same(HourSpan o) => Days == o.Days && Minutes(From) == Minutes(o.From) && Minutes(To) == Minutes(o.To);
    }

    /// <summary>
    /// 一份档案：哪些时段、时段里每一项用什么值。没填的（null）、开着的都和常态一样，所以新建的一份什么都不改。
    /// 开关只能在常态的基础上再关：常态关着的，这里开着也不会做。
    /// </summary>
    public sealed class HourProfile
    {
        /// <summary>自带的两份：安静时段、峰谷时段。只能关，不能删。</summary>
        public const string QuietId = "quiet", PeakId = "peak";
        public const int MostSpans = 24, MostName = 20;
        /// <summary>间隔最长一天。</summary>
        public const double MostMinutes = 1440;
        /// <summary>饮食与陪伴请求、限时委托的间隔最短多少：和常态那两项的下限一样，填 0 会连着来。</summary>
        public const double LeastNeeds = 5, LeastQuest = 15;

        /// <summary>认得出是哪一份：改名、挪位置都不变。</summary>
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public bool Enabled { get; set; } = true;
        /// <summary>重叠的合起来算。</summary>
        public List<HourSpan> Spans { get; set; } = new List<HourSpan>();

        /// <summary>安静：不起头找他，也不出新委托；排着想说的先等着。他定好的、到点的照说。和「让她安静一会儿」走同一条路。</summary>
        public bool Quiet { get; set; }

        public bool Talk { get; set; } = true;
        public double? TalkGapMinutes { get; set; }
        public bool Mutter { get; set; } = true;
        public double? MutterGapMinutes { get; set; }

        /// <summary>自理：闲着自己找事做。本身不花钱；挑活要不要问模型看 <see cref="ModelPickChance"/>。</summary>
        public bool Activity { get; set; } = true;
        public double? RestMinMinutes { get; set; }
        public double? RestMaxMinutes { get; set; }
        public double? ModelPickChance { get; set; }
        public bool AskToWork { get; set; } = true;
        public bool Needs { get; set; } = true;
        public double? NeedsGapMinutes { get; set; }

        public bool Paint { get; set; } = true;
        public bool Research { get; set; } = true;

        public bool Quest { get; set; } = true;
        public double? QuestGapMinutes { get; set; }
        public bool Write { get; set; } = true;

        /// <summary>以前的「安静时段」：夜里 23 点到 8 点不起头找他，别的照常。</summary>
        public static HourProfile QuietHours() => new HourProfile
        {
            Id = QuietId, Name = "安静时段", Quiet = true,
            Spans = { new HourSpan { Days = HourDays.Daily, From = "23:00", To = "08:00" } },
        };

        /// <summary>
        /// 分时计价的接口：高峰里花钱的事都停，自理照样自己安排、只是不问模型。
        /// 时段是 DeepSeek 现在的高峰：工作日 9～12 点、14～18 点（2026-12 查的）。只当初始值，它以后改了这里不会跟着变。
        /// </summary>
        public static HourProfile PeakHours() => new HourProfile
        {
            Id = PeakId, Name = "峰谷时段", Enabled = false,
            Spans =
            {
                new HourSpan { Days = HourDays.Workday, From = "09:00", To = "12:00" },
                new HourSpan { Days = HourDays.Workday, From = "14:00", To = "18:00" },
            },
            Talk = false, Mutter = false, ModelPickChance = 0, AskToWork = false, Needs = false, Paint = false, Research = false, Quest = false, Write = false,
        };

        /// <summary>自带的那份原来的样子；自己建的是 null。</summary>
        public HourProfile? Shipped() => Id switch { QuietId => QuietHours(), PeakId => PeakHours(), _ => null };

        /// <summary>这一类做不做。</summary>
        public bool Allows(Matter m) => m switch
        {
            Matter.Talk => Talk,
            Matter.Mutter => Mutter,
            Matter.Work => AskToWork,
            Matter.Needs => Needs,
            Matter.Quest => Quest,
            Matter.Paint => Paint,
            Matter.Research => Research,
            Matter.Write => Write,
            _ => true,
        };

        public HourProfile Copy()
        {
            var c = (HourProfile)MemberwiseClone();
            c.Spans = Spans.Select(x => x.Copy()).ToList();
            return c;
        }

        /// <summary>内容一不一样：时刻看几点，不看写法；开没开不算。</summary>
        public bool Same(HourProfile o)
        {
            static string Key(HourProfile p)
            {
                var c = p.Copy();
                c.Enabled = true;
                foreach (var x in c.Spans) (x.From, x.To) = (HourSpan.Tidy(x.From) ?? x.From, HourSpan.Tidy(x.To) ?? x.To);
                return JsonSerializer.Serialize(c, KernelJson.Settings);
            }
            return Key(this) == Key(o);
        }

        /// <summary>再加一段：接着最后那段往后排两个钟头，别的照它。</summary>
        public HourSpan Another()
        {
            var last = Spans.LastOrDefault(x => x.Range() != null) ?? new HourSpan { Days = HourDays.Daily, From = "10:00", To = "12:00" };
            int from = last.Range()!.Value.to % 1440;
            return new HourSpan { Days = last.Days, From = HourSpan.Word(from), To = HourSpan.Word((from + 120) % 1440) };
        }

        /// <summary>「工作日 09:00 至 12:00、14:00 至 18:00」；写错的不算，一段都没有是「未设置时段」。</summary>
        public string When()
        {
            var said = new List<string>();
            HourDays? days = null;
            foreach (var x in Spans.Where(x => x.Wrong() == null))
            {
                said.Add((x.Days == days ? "" : HourSpan.Labels.First(l => l.days == x.Days).label + " ") + x.Words());
                days = x.Days;
            }
            return said.Count == 0 ? "未设置时段" : string.Join("、", said);
        }

        /// <summary>一句话说改了什么：「安静模式」「停用 8 项，调整 1 项」「与常态相同」。</summary>
        public string Brief()
        {
            int off = new[] { Talk, Mutter, Activity, AskToWork, Needs, Paint, Research, Quest, Write }.Count(on => !on);
            int set = new[] { TalkGapMinutes, MutterGapMinutes, RestMinMinutes ?? RestMaxMinutes, ModelPickChance, NeedsGapMinutes, QuestGapMinutes }.Count(v => v != null);
            var said = new[] { Quiet ? "安静模式" : null, off > 0 ? $"停用 {off} 项" : null, set > 0 ? $"调整 {set} 项" : null }.Where(x => x != null).ToList();
            return said.Count == 0 ? "与常态相同" : string.Join("，", said);
        }

        /// <summary>手改设置文件写出来的空行、太多行、离谱的数收拾一下。时刻写错的留着，界面上标出来。</summary>
        internal void Tidy()
        {
            Spans = (Spans ?? new List<HourSpan>()).Where(x => x != null).Take(MostSpans).ToList();
            foreach (var x in Spans) { x.From ??= ""; x.To ??= ""; }
            Name = Named(Name) ?? Shipped()?.Name ?? "未命名档案";
            static double? Fit(double? v, double most = MostMinutes, double least = 0) => v is { } n && double.IsFinite(n) ? Math.Clamp(n, least, most) : null;
            (TalkGapMinutes, MutterGapMinutes, NeedsGapMinutes, QuestGapMinutes) = (Fit(TalkGapMinutes), Fit(MutterGapMinutes), Fit(NeedsGapMinutes, least: LeastNeeds), Fit(QuestGapMinutes, least: LeastQuest));
            (RestMinMinutes, RestMaxMinutes, ModelPickChance) = (Fit(RestMinMinutes), Fit(RestMaxMinutes), Fit(ModelPickChance, 1));
        }

        /// <summary>档案名收拾一下：去掉两头的空白，太长的截短；空的是 null。</summary>
        public static string? Named(string? name)
        {
            string t = string.Join(" ", (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return t.Length == 0 ? null : t.Length > MostName ? t[..MostName].TrimEnd() : t;
        }
    }

    /// <summary>
    /// 分时段设置：时段内改用档案里的值，时段外用各处原来的设置（界面上叫「常态」）。同一时刻只有一份档案管事，重叠时听排在前面的。
    /// 除了总开关，都由设置页的「分时段设置」卡片自己画（插件层 HoursEditor、HoursProfileRow、HoursTable），旁边标着常态的值。
    /// </summary>
    [SettingsSection("hours", "连接与花费", "分时段设置", Order = 3.5, Summary = "在指定时段内采用单独的设置，适用于夜间安静、分时计价等场景。")]
    public sealed class HoursSettings
    {
        public const int MostProfiles = 12;

        [Setting("分时段设置", Switch = true, Hint = "时段内采用档案中的设置，其余时间保持常态", Keywords = "安静时段 夜间 几点 不打扰 峰谷 谷价 峰价 高峰 低谷 半价 省钱 时间 便宜 自理 档案")]
        public bool Enabled { get; set; } = true;

        /// <summary>排在前面的先算。</summary>
        public List<HourProfile> Profiles { get; set; } = Defaults();

        public static List<HourProfile> Defaults() => new List<HourProfile> { HourProfile.QuietHours(), HourProfile.PeakHours() };

        public HourProfile? Find(string id) => Profiles.FirstOrDefault(p => p.Id == id);

        /// <summary>和一开始比，几份不一样（开没开、先后也算）；一样是 0。</summary>
        public int Changed()
        {
            var fresh = Defaults();
            int n = Profiles.Count(p => fresh.FirstOrDefault(x => x.Id == p.Id) is not { } x || x.Enabled != p.Enabled || !x.Same(p));
            return n > 0 ? n : Profiles.Select(p => p.Id).SequenceEqual(fresh.Select(p => p.Id)) ? 0 : 1;
        }

        /// <summary>新建一份：排在最后，先什么都不改。</summary>
        public HourProfile Fresh()
        {
            const string name = "自定义档案";
            var p = new HourProfile { Id = Guid.NewGuid().ToString("N")[..8], Name = name, Spans = { new HourSpan { Days = HourDays.Daily, From = "12:00", To = "14:00" } } };
            for (int n = 2; Profiles.Any(x => x.Name == p.Name); n++) p.Name = $"{name} {n}";
            return p;
        }

        /// <summary>读进来以后收拾一下。自带的两份被删掉了就补回来、关着；没有编号的（手写的）按位置给一个；太多时只截自己加的，自带的两份排在多后面都留着。</summary>
        public static void Normalize(HoursSettings s)
        {
            s.Profiles = (s.Profiles ?? Defaults()).Where(p => p != null).ToList();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < s.Profiles.Count; i++)
            {
                var p = s.Profiles[i];
                for (int n = i + 1; string.IsNullOrWhiteSpace(p.Id) || !seen.Add(p.Id); n++) p.Id = "档案" + n;
                p.Tidy();
            }
            var shipped = Defaults();
            int spare = MostProfiles - shipped.Count;
            s.Profiles = s.Profiles.Where(p => p.Shipped() != null || spare-- > 0).ToList();
            foreach (var p in shipped.Where(p => !seen.Contains(p.Id))) { p.Enabled = false; s.Profiles.Add(p); }
        }
    }
}
