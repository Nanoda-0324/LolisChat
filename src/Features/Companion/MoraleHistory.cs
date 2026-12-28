#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;
using LolisChat.Kernel.Storage;

namespace LolisChat.Features.Companion
{
    /// <summary>
    /// 一天的心气账：在每个整数心气值上待了多少分钟，外加最低、最高。
    /// 只记 VPet 开着的时候；按分钟加权，所以「大多时候」是她真正待得最久的那一段，不是换档那几下。
    /// </summary>
    public sealed class MoraleDay
    {
        /// <summary>哪一天（yyyy-MM-dd，一天从早上 4 点算起，和「她的一天」一致）。</summary>
        public string Day { get; set; } = "";
        public double? Min { get; set; }
        public double? Max { get; set; }
        /// <summary>心气值（取整）→ 待了多少分钟。</summary>
        public Dictionary<int, double> Minutes { get; set; } = new Dictionary<int, double>();
    }

    /// <summary>state\morale_days.json：最近几个月每天的心气账。</summary>
    public sealed class MoraleHistoryState
    {
        [JsonConverter(typeof(LenientList<MoraleDay>))]
        public List<MoraleDay> Days { get; set; } = new List<MoraleDay>();
    }

    /// <summary>一天的心气区间：最低、最高、大多时候（按时间算的中位数）、一共记了多少分钟。</summary>
    public sealed class MoraleRange
    {
        public double Min { get; init; }
        public double Max { get; init; }
        /// <summary>按待的时间算的中位数：这一天有一半时间在它以下、一半在它以上。</summary>
        public double Typical { get; init; }
        public double Minutes { get; init; }
    }

    /// <summary>
    /// 心气区间：陪伴每拍记一笔，主面板「她的一天」和回忆册「那天」读出最低、最高、大多时候。纯逻辑。
    /// 以前只记换档（「挺高兴 → 平常」），看不出她一天里大多时候在哪；这里补上区间。
    /// </summary>
    public static class MoraleHistory
    {
        /// <summary>留多少天（更早的删掉）。</summary>
        public const int KeepDays = 120;

        /// <summary>一笔最多算这么多分钟：VPet 卡住、电脑睡眠回来，中间那段不算她在这个值上待着。</summary>
        public const double MaxStepMinutes = 2;

        public static string Key(DateTime day) => day.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        /// <summary>记一笔：这一天她在 value 上又待了 minutes 分钟（超过 <see cref="MaxStepMinutes"/> 的按它算）。顺手删掉太旧的。</summary>
        public static void Record(MoraleHistoryState s, DateTime day, double value, double minutes)
        {
            if (s == null || double.IsNaN(value) || minutes <= 0) return;
            value = Math.Clamp(value, 0, 100);
            minutes = Math.Min(minutes, MaxStepMinutes);
            string key = Key(day);
            var d = s.Days.FirstOrDefault(x => x.Day == key);
            if (d == null)
            {
                d = new MoraleDay { Day = key };
                s.Days.Add(d);
                string oldest = Key(day.AddDays(-KeepDays));
                s.Days.RemoveAll(x => string.CompareOrdinal(x.Day, oldest) < 0);
            }
            d.Minutes ??= new Dictionary<int, double>();
            int v = (int)Math.Round(value, MidpointRounding.AwayFromZero);
            d.Minutes[v] = (d.Minutes.TryGetValue(v, out var m) ? m : 0) + minutes;
            d.Min = d.Min is double lo ? Math.Min(lo, value) : value;
            d.Max = d.Max is double hi ? Math.Max(hi, value) : value;
        }

        /// <summary>这一天的区间；没记过（这个功能上线以前、那天 VPet 没开）返回 null。</summary>
        public static MoraleRange? Range(MoraleHistoryState? s, DateTime day)
        {
            var d = s?.Days.FirstOrDefault(x => x.Day == Key(day));
            if (d?.Minutes == null || d.Minutes.Count == 0) return null;
            double total = d.Minutes.Values.Sum();
            if (total <= 0) return null;
            double half = total / 2, run = 0;
            int typical = d.Minutes.Keys.Min();
            foreach (var kv in d.Minutes.OrderBy(kv => kv.Key))
            {
                run += kv.Value;
                typical = kv.Key;
                if (run >= half) break;
            }
            double min = d.Min ?? d.Minutes.Keys.Min();
            double max = d.Max ?? d.Minutes.Keys.Max();
            return new MoraleRange { Min = min, Max = max, Typical = typical, Minutes = total };
        }

        /// <summary>从今天往前数 days 天，旧的在前、今天在最后；没记过的那天是 null。</summary>
        public static IReadOnlyList<(DateTime day, MoraleRange? range)> Window(Func<DateTime, MoraleRange?> range, DateTime today, int days) =>
            Enumerable.Range(0, days).Select(i => today.Date.AddDays(i - days + 1)).Select(d => (d, range(d))).ToList();

        /// <summary>小图一天占多宽：放得下就 22，窗口窄了跟着收，30 天总是排得全（今天在最右，不能被切掉）。</summary>
        public static double Slot(double width, int days) => Math.Clamp(Math.Floor(width / Math.Max(1, days) * 2) / 2, 8, 22);

        /// <summary>心气 0~100 换成小图上的高度：100 在顶上（0），0 在底下（height）。</summary>
        public static double Y(double value, double height) => height * (1 - Math.Clamp(value, 0, 100) / 100);

        /// <summary>一根竖条的上沿和高度：一整天没怎么动的也至少画 atLeast 高，不越出上下边。</summary>
        public static (double top, double height) Span(MoraleRange r, double height, double atLeast)
        {
            double top = Y(r.Max, height), h = Y(r.Min, height) - top;
            if (h < atLeast) { top = Math.Clamp(top + (h - atLeast) / 2, 0, height - atLeast); h = atLeast; }
            return (top, h);
        }
    }
}
