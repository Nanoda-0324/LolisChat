#nullable enable
using System;
using System.Globalization;
using System.Text;

namespace LolisChat.Features.Senses
{
    /// <summary>
    /// 他那儿的天气：LolisChat 自己查的（<see cref="OpenMeteo"/>，设置里设了城市才查）。
    /// 温度是摄氏度；读不到的数用 NaN / -1 / null。
    /// </summary>
    public sealed record WeatherInfo
    {
        public string City { get; init; } = "";
        /// <summary>现在的天气，比如「小雨」。</summary>
        public string Now { get; init; } = "";
        public double Temp { get; init; } = double.NaN;
        public double FeelsLike { get; init; } = double.NaN;
        public string Today { get; init; } = "";
        public double TodayMax { get; init; } = double.NaN;
        public double TodayMin { get; init; } = double.NaN;
        /// <summary>今天的降水概率（%），读不到是 -1。</summary>
        public int PopToday { get; init; } = -1;
        /// <summary>多少分钟后开始下雨（3 小时内），不下是 -1。</summary>
        public int RainInMinutes { get; init; } = -1;
        public string Tomorrow { get; init; } = "";
        public double TomorrowMax { get; init; } = double.NaN;
        public double TomorrowMin { get; init; } = double.NaN;
        public DateTime FetchedAt { get; init; }
        /// <summary>现在是不是在下雨、下雪（天气代码看的）。</summary>
        public bool WetNow { get; init; }

        /// <summary>
        /// 过了一会儿再看：「多少分钟后下雨」按查完到现在过去的时间扣掉，扣过头了当不知道；
        /// 过了半夜，查的时候的「明天」就是今天（再过一天就都不知道了），不把昨天的预报说成今天。
        /// </summary>
        public WeatherInfo At(DateTime now)
        {
            if (FetchedAt == default) return this;
            var w = this;
            int days = (now.Date - FetchedAt.Date).Days;
            if (days == 1)
                w = w with { Today = Tomorrow, TodayMax = TomorrowMax, TodayMin = TomorrowMin, PopToday = -1, Tomorrow = "", TomorrowMax = double.NaN, TomorrowMin = double.NaN };
            else if (days > 1)
                w = w with { Today = "", TodayMax = double.NaN, TodayMin = double.NaN, PopToday = -1, Tomorrow = "", TomorrowMax = double.NaN, TomorrowMin = double.NaN };
            if (w.RainInMinutes < 0) return w;
            int left = w.RainInMinutes - (int)Math.Max(0, (now - FetchedAt).TotalMinutes);
            return w with { RainInMinutes = left >= 0 ? left : -1 };
        }

        /// <summary>还新不新（<see cref="Stale"/> 以内）：旧了就不拿出来说、不在卡片和小报上当现在的天气。</summary>
        public bool Fresh(DateTime now) => FetchedAt != default && now - FetchedAt <= Stale;

        /// <summary>多旧的数据就不拿出来说了（半小时查一次，3 小时还没查上多半是断网了）。</summary>
        public static readonly TimeSpan Stale = TimeSpan.FromHours(3);

        /// <summary>
        /// 实况里的一句，比如「天气（他那儿）：小雪 -12°C（体感 -18°C），今天 -15~-8°C；明天 中雪 -16~-9°C」。
        /// 不带城市名：实况会发给模型接口，地名对她没什么用，就不往外送。
        /// 数据太旧或没有现在的天气时返回 null（不说错的天气）。
        /// </summary>
        public string? Fragment(DateTime now)
        {
            if (string.IsNullOrWhiteSpace(Now) || FetchedAt == default || now - FetchedAt > Stale) return null;
            var sb = new StringBuilder("天气（他那儿）：").Append(Now.Trim());
            if (!double.IsNaN(Temp)) sb.Append(' ').Append(Deg(Temp));
            if (!double.IsNaN(FeelsLike) && !double.IsNaN(Temp) && Math.Abs(FeelsLike - Temp) >= 3) sb.Append("（体感 ").Append(Deg(FeelsLike)).Append('）');
            if (RainInMinutes >= 0 && !WetNow) sb.Append(RainInMinutes <= 5 ? "，马上要下雨" : $"，大约 {RainInMinutes} 分钟后下雨");
            if (!double.IsNaN(TodayMax) && !double.IsNaN(TodayMin)) sb.Append("，今天 ").Append(Range(TodayMin, TodayMax));
            if (PopToday >= 50 && RainInMinutes < 0) sb.Append($"，降水概率 {PopToday}%");
            // 晚上才提明天（白天说明天的天气有点早）
            if (now.Hour >= 18 && !string.IsNullOrWhiteSpace(Tomorrow))
            {
                sb.Append("；明天 ").Append(Tomorrow.Trim());
                if (!double.IsNaN(TomorrowMax) && !double.IsNaN(TomorrowMin)) sb.Append(' ').Append(Range(TomorrowMin, TomorrowMax));
            }
            return sb.ToString();
        }

        /// <summary>天气卡片上的几行（给他看的，城市名在卡片标题上）：现在、快下雨、今天、明天。</summary>
        public System.Collections.Generic.List<string> CardLines()
        {
            var lines = new System.Collections.Generic.List<string>();
            var now = new StringBuilder("现在 ").Append(string.IsNullOrWhiteSpace(Now) ? "天气不明" : Now.Trim());
            if (!double.IsNaN(Temp)) now.Append(' ').Append(Deg(Temp));
            if (!double.IsNaN(FeelsLike) && !double.IsNaN(Temp) && Math.Abs(FeelsLike - Temp) >= 2) now.Append("，体感 ").Append(Deg(FeelsLike));
            lines.Add(now.ToString());
            if (RainInMinutes >= 0 && !WetNow) lines.Add(RainInMinutes <= 5 ? "马上要下雨了" : $"大约 {RainInMinutes} 分钟后下雨");
            if (TodayLine() is string today) lines.Add(today);
            if (!string.IsNullOrWhiteSpace(Tomorrow) || !double.IsNaN(TomorrowMax))
            {
                var t = new StringBuilder("明天");
                if (!string.IsNullOrWhiteSpace(Tomorrow)) t.Append(' ').Append(Tomorrow.Trim());
                if (!double.IsNaN(TomorrowMax) && !double.IsNaN(TomorrowMin)) t.Append(' ').Append(Range(TomorrowMin, TomorrowMax));
                lines.Add(t.ToString());
            }
            return lines;
        }

        /// <summary>早上小报里那行：「今天 阴 -14~-7°C，降水概率 70%」；没有今天的数据返回 null。</summary>
        public string? TodayLine()
        {
            if (string.IsNullOrWhiteSpace(Today) && double.IsNaN(TodayMax)) return null;
            var sb = new StringBuilder("今天");
            if (!string.IsNullOrWhiteSpace(Today)) sb.Append(' ').Append(Today.Trim());
            if (!double.IsNaN(TodayMax) && !double.IsNaN(TodayMin)) sb.Append(' ').Append(Range(TodayMin, TodayMax));
            if (PopToday >= 30) sb.Append($"，降水概率 {PopToday}%");
            return sb.ToString();
        }

        private static string Deg(double t) => Whole(t) + "°C";
        private static string Range(double lo, double hi) => Whole(lo) + "~" + Deg(hi);
        /// <summary>取整写出来；-0.3 取整是「-0」，写成 0。</summary>
        private static string Whole(double t) { double r = Math.Round(t); return (r == 0 ? 0 : r).ToString("0", CultureInfo.InvariantCulture); }
    }
}
