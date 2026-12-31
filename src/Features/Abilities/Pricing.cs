using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LolisChat.Core;

namespace LolisChat.Features.Abilities
{
    /// <summary>
    /// deepseek-flash 牌价（USD/百万 token，2026-11-27 查）：
    /// 命中 0.006 / 未命中 0.30 / 输出 1.20；峰时 = 北京时间工作日 09–12、14–18（即 UTC 01–04、06–10），其余半价；
    /// 法定节假日全天半价（holidays.txt）。思考 token 已含在输出里，不另计。汇率见 cny_rate.txt。
    /// </summary>
    public sealed class Pricing
    {
        public const double HitPeak = 0.006, MissPeak = 0.30, OutPeak = 1.20, DefaultCnyRate = 7.10;
        private readonly HashSet<DateTime> _holidays;
        public double CnyRate { get; }

        public Pricing(IEnumerable<DateTime> holidays, double cnyRate)
        {
            _holidays = new HashSet<DateTime>((holidays ?? Array.Empty<DateTime>()).Select(d => d.Date));
            CnyRate = cnyRate > 0 && cnyRate < 100 ? cnyRate : DefaultCnyRate;
        }

        public static bool IsFlash(string model) => string.IsNullOrEmpty(model) || model.IndexOf("flash", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>按档案名找价格（models.json）。找到档案就按它的价格（全 0 = 不算钱）；找不到（旧账、删了）flash 模型按牌价估。</summary>
        public Func<string, ModelProfile> ProfileLookup { get; set; }

        private static readonly ModelProfile NoPrice = new ModelProfile { PriceHit = 0, PriceMiss = 0, PriceOut = 0 };

        /// <summary>返回 USD。</summary>
        public double Cost(UsageRecord r)
        {
            if (r == null) return 0;
            if (r.FixedCost.HasValue)
                return string.Equals(r.FixedCurrency, "CNY", StringComparison.OrdinalIgnoreCase) ? r.FixedCost.Value / CnyRate : r.FixedCost.Value;
            int hit = r.CacheHit ?? 0;
            int miss = r.CacheMiss ?? Math.Max(0, r.Prompt - hit);
            if (hit + miss < r.Prompt) miss = r.Prompt - hit;   // 没报全（只报命中、或者都给 0）：没报到的那部分按未命中算
            bool peak = IsPeak(r.Beijing);
            ModelProfile pf = null;
            if (!string.IsNullOrEmpty(r.Profile)) { try { pf = ProfileLookup?.Invoke(r.Profile); } catch { } }
            // 那份档案已经换成别家、改名或者删了：按当时的价格。还是同一家的照旧按现在填的算，填错了改回来，以前的也跟着对
            if (r.At != null && (pf == null || !ModelPresets.SameOrigin(pf.BaseUrl, r.At))) pf = r.Then ?? NoPrice;
            if (pf != null)
            {
                if (!pf.HasPrice) return 0;   // 找到档案、三项价格都是 0：界面上说的「不算钱」
                double v = hit / 1e6 * pf.PriceHit + miss / 1e6 * pf.PriceMiss + r.Completion / 1e6 * pf.PriceOut;
                if (!peak && pf.OffPeakFactor > 0 && pf.OffPeakFactor < 1) v *= pf.OffPeakFactor;
                return string.Equals(pf.Currency, "CNY", StringComparison.OrdinalIgnoreCase) ? v / CnyRate : v;
            }
            // 没记档案（旧账）或者档案已经删了：flash 模型按牌价估，别的不估
            if (!IsFlash(r.Model)) return 0;
            double usd = hit / 1e6 * HitPeak + miss / 1e6 * MissPeak + r.Completion / 1e6 * OutPeak;
            return peak ? usd : usd * 0.5;
        }

        /// <summary>按北京时间判断（不依赖本机时区）。</summary>
        public bool IsPeak(DateTime beijing)
        {
            if (beijing.DayOfWeek == DayOfWeek.Saturday || beijing.DayOfWeek == DayOfWeek.Sunday) return false;
            if (_holidays.Contains(beijing.Date)) return false;
            int m = beijing.Hour * 60 + beijing.Minute;
            return (m >= 9 * 60 && m < 12 * 60) || (m >= 14 * 60 && m < 18 * 60);
        }

        public static List<DateTime> ParseHolidays(string text)
        {
            var list = new List<DateTime>();
            foreach (string raw in (text ?? "").Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length < 10 || line[0] == '#') continue;
                if (DateTime.TryParseExact(line.Substring(0, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) list.Add(d);
            }
            return list;
        }

        public static double ParseRate(string text)
        {
            foreach (string raw in (text ?? "").Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                if (double.TryParse(line.Split(' ', '\t')[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 && v < 100) return v;
            }
            return DefaultCnyRate;
        }
    }
}
