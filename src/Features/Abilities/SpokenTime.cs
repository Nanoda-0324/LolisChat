#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace LolisChat.Features.Abilities
{
    /// <summary>
    /// 从他的原话里认时间：「二十分钟后」「一个半小时」「1小时20分钟」是多久，「八点半」「晚上10:20」是几点。
    /// 随手写的（「差五分四点」「1h后」）先由 <see cref="SpokenWords"/> 换成规矩写法。只认写得明白的；「待会儿」「过一阵」认不出，由调用方决定怎么办。
    /// </summary>
    public static class SpokenTime
    {
        private const string N = @"(?:\d+(?:\.\d+)?|[零〇一二两三四五六七八九十百]+)";

        /// <summary>「两小时前」说的是过去，不算。</summary>
        private const string NotPast = @"(?!\s*(?:之|以)?前)";

        private static readonly Regex Span = new Regex(
            $@"(?:(?<h>{N})\s*个?\s*(?<hh>半)?\s*(?:小时|钟头)(?<ht>半)?(?:\s*零?\s*(?<hm>{N})\s*分钟?)?{NotPast})|(?<half>半\s*个?\s*(?:小时|钟头)){NotPast}|(?:(?<qn>[一两三])\s*刻钟){NotPast}|(?:(?<m>{N})\s*分(?:钟|(?=\s*(?:之|以)?后))){NotPast}",
            RegexOptions.Compiled);

        /// <summary>哪一天：明天、大后天、下周一、24号、12/26、元旦。</summary>
        private const string Date = @"大后天|后天|明天|今天|(?<next>下)?(?:这|本)?个?(?:周|星期|礼拜)(?<week>[一二三四五六日天])|(?:(?<mon>\d{1,2}|[一二三四五六七八九十]+)\s*月\s*)?(?<dom>\d{1,2}|[一二三四五六七八九十]+)\s*[号日]|(?<![\d./-])(?<mon>\d{1,2})[-/](?<dom>\d{1,2})(?=\s)|(?<fest>平安夜|圣诞节?|跨年夜?|元旦)";
        private static readonly (string name, int month, int day)[] Fests = { ("平安夜", 12, 24), ("圣诞", 12, 25), ("跨年", 12, 31), ("元旦", 1, 1) };

        private static readonly Regex Clock = new Regex(
            $@"(?<date>{Date})?\s*的?\s*(?<day>早上|早晨|凌晨|上午|中午|下午|傍晚|晚上|今早|今晚|明早|明晚|夜里|半夜)?\s*(?:(?<h>\d{{1,2}})\s*[:：]\s*(?<m>\d{{2}})|(?<h>\d{{1,2}}|[零一二两三四五六七八九十]+)\s*点(?!\s*(?:了|钟头))(?<sharp>钟|整)?(?:(?<half>半)|(?<q>[一三])刻|\s*(?<m>\d{{1,2}}|[零一二三四五六七八九十]+)\s*分?)?)",
            RegexOptions.Compiled);

        /// <summary>话里写到的每一段时长（分钟），按先后。</summary>
        public static List<double> Durations(string? text)
        {
            var list = new List<double>();
            foreach (Match m in Span.Matches(SpokenWords.Plainly(text)))
            {
                double Of(string group) => m.Groups[group].Success ? Number(m.Groups[group].Value) ?? 0 : 0;
                double min = m.Groups["half"].Success ? 30
                    : m.Groups["qn"].Success ? 15 * Of("qn")
                    : m.Groups["h"].Success ? Of("h") * 60 + (m.Groups["hh"].Success || m.Groups["ht"].Success ? 30 : 0) + Of("hm")
                    : Of("m");
                if (min > 0) list.Add(min);
            }
            return list;
        }

        /// <summary>话里写到的每个钟点，换成从现在起的那一次。没说清上午下午的取最近的；说了「明天」「明早」的至少是明天，说了哪一天的就是那天。</summary>
        public static List<DateTime> Clocks(string? text, DateTime now)
        {
            var list = new List<DateTime>();
            foreach (Match m in Clock.Matches(SpokenWords.Plainly(text)))
            {
                string day = m.Groups["day"].Value;
                bool half = m.Groups["half"].Success, quarter = m.Groups["q"].Success, minutes = m.Groups["m"].Success;
                // 「早一点」「快一点叫我」不是一点钟
                if (m.Groups["h"].Value == "一" && day.Length == 0 && !m.Groups["sharp"].Success && !half && !quarter && !minutes) continue;
                if (Number(m.Groups["h"].Value) is not double h || h > 24) continue;
                double min = half ? 30 : quarter ? 15 * (Number(m.Groups["q"].Value) ?? 0) : minutes ? Number(m.Groups["m"].Value) ?? 0 : 0;
                if (min >= 60) continue;
                int hour = (int)h % 24;
                bool night = day is "晚上" or "今晚" or "明晚" or "夜里" or "半夜" or "凌晨";
                if (night && hour == 12) hour = 0;
                else if (day is "下午" or "傍晚" && hour < 12 || day is "晚上" or "今晚" or "明晚" && hour is >= 5 and < 12 || day == "中午" && hour < 11) hour += 12;
                // 「06:45」「08:00」是二十四小时的写法
                bool isFixed = day.Length > 0 || h > 12 || h == 0 || m.Groups["h"].Value is ['0', _];
                if (On(m, now) is DateTime date)
                {
                    list.Add(date.AddHours(hour).AddMinutes(min));
                    if (!isFixed) list.Add(date.AddHours((hour + 12) % 24).AddMinutes(min));   // 没说上午下午：两个都列出来，用和她填的对得上的
                    continue;
                }
                var due = Next(now, hour, (int)min, isFixed);
                if ((m.Groups["date"].Value == "明天" || day.StartsWith('明')) && due.Date == now.Date && now.Hour >= 5) due = due.AddDays(1);
                list.Add(due);
            }
            return list;
        }

        /// <summary>他说的是哪一天；没说、说的是今天明天（各有各的算法）返回 null。</summary>
        private static DateTime? On(Match m, DateTime now)
        {
            string date = m.Groups["date"].Value;
            if (date is "" or "今天" or "明天") return null;
            if (date == "后天") return now.Date.AddDays(2);
            if (date == "大后天") return now.Date.AddDays(3);
            if (m.Groups["week"].Success)
            {
                int monday = -(((int)now.DayOfWeek + 6) % 7), at = "一二三四五六日".IndexOf(m.Groups["week"].Value == "天" ? '日' : m.Groups["week"].Value[0]);
                var that = now.Date.AddDays(monday + at + (m.Groups["next"].Success ? 7 : 0));
                return that < now.Date ? that.AddDays(7) : that;
            }
            int month = 0, day;
            if (m.Groups["fest"].Success) (_, month, day) = Array.Find(Fests, f => date.StartsWith(f.name, StringComparison.Ordinal));
            else
            {
                if (m.Groups["mon"].Success) month = (int)(Number(m.Groups["mon"].Value) ?? 0);
                day = (int)(Number(m.Groups["dom"].Value) ?? 0);
            }
            // 没写月份：这个月的，过了就下个月；写了月份：今年的，过了就明年
            for (int i = 0; i <= 12; i++)
            {
                var first = new DateTime(now.Year, now.Month, 1).AddMonths(i);
                if (month != 0 && first.Month != month || day < 1 || day > DateTime.DaysInMonth(first.Year, first.Month)) continue;
                var that = first.AddDays(day - 1);
                if (that >= now.Date) return that;
            }
            return null;
        }

        /// <summary>从现在起，下一次到这个钟点是什么时候；isFixed 为 false 时上午下午都算，取最近的那一次。</summary>
        public static DateTime Next(DateTime now, int hour, int minute, bool isFixed)
        {
            DateTime At(int h) { var t = now.Date.AddHours(h).AddMinutes(minute); return t > now ? t : t.AddDays(1); }
            var first = At(hour);
            if (isFixed) return first;
            var other = At((hour + 12) % 24);
            return other < first ? other : first;
        }

        /// <summary>阿拉伯数字，或者一百以内的中文数字（再大的也认「一百二十」）；不是数返回 null。</summary>
        public static double? Number(string s)
        {
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) return d;
            double total = 0, one = 0;
            bool any = false;
            foreach (char c in s)
            {
                int digit = "零一二三四五六七八九".IndexOf(c);
                if (c == '〇') digit = 0;
                if (c == '两') digit = 2;
                if (digit >= 0) { one = digit; any = true; }
                else if (c == '十') { total += (any && one > 0 ? one : 1) * 10; one = 0; any = true; }
                else if (c == '百') { total += (one > 0 ? one : 1) * 100; one = 0; any = true; }
                else return null;
            }
            return any ? total + one : null;
        }
    }
}
