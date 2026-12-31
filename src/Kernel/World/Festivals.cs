#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace LolisChat.Kernel.World
{
    /// <summary>
    /// 节日：固定日子的（元旦、情人节、愚人节、儿童节、万圣节、平安夜、圣诞、跨年夜……）、按农历的（除夕、春节、中秋……）和冬至，
    /// 加上数据目录 holidays.txt 里写了名字的（法定假日、你们自己的日子都可以加一行「2027-02-06 春节」）。
    /// 世界快照里带着今天的节日，她就知道今天是什么日子：实况里提一句、画画偏节日题材、委托说得应景一点。纯逻辑。
    /// </summary>
    public static class Festivals
    {
        /// <summary>每年同一天的节日（公历）。</summary>
        public static readonly (int month, int day, string name)[] Fixed =
        {
            (1, 1, "元旦"), (2, 14, "情人节"), (3, 8, "妇女节"), (3, 14, "白色情人节"), (4, 1, "愚人节"), (5, 1, "劳动节"),
            (6, 1, "儿童节"), (9, 10, "教师节"), (10, 1, "国庆节"), (10, 31, "万圣节"), (12, 24, "平安夜"), (12, 25, "圣诞节"), (12, 31, "跨年夜"),
        };

        /// <summary>每年跟着农历、节气走的：那一年是公历哪天。</summary>
        public static readonly (Func<int, DateTime?> on, string name)[] Moving =
        {
            (Lunar.NewYearsEve, "除夕"), (Lunar.SpringFestival, "春节"), (y => Lunar.Date(y, 1, 15), "元宵节"), (y => Lunar.Date(y, 5, 5), "端午节"),
            (y => Lunar.Date(y, 7, 7), "七夕"), (y => Lunar.Date(y, 8, 15), "中秋节"), (Lunar.Solstice, "冬至"),
        };

        /// <summary>
        /// 是不是法定节假日的正日子（元旦、除夕到初三、清明、五一两天、端午、中秋、国庆三天）。调休连着放的那几天每年现定，这里没有，
        /// 写在 holidays.txt 里的才知道。
        /// </summary>
        public static bool DayOff(DateTime day)
        {
            var d = day.Date;
            if ((d.Month, d.Day) is (1, 1) or (5, 1) or (5, 2) or (10, 1) or (10, 2) or (10, 3)) return true;
            if (Lunar.SpringFestival(d.Year) is { } spring && d >= spring.AddDays(-1) && d <= spring.AddDays(2)) return true;
            return d == Lunar.Qingming(d.Year) || d == Lunar.Date(d.Year, 5, 5) || d == Lunar.Date(d.Year, 8, 15);
        }

        /// <summary>同一个节的两种写法归成一种（「中秋」=「中秋节」）；不认识的原样。</summary>
        public static string Canonical(string name)
        {
            bool Same(string known) => known == name || known == name + "节" || known + "节" == name;
            foreach (var f in Fixed) if (Same(f.name)) return f.name;
            foreach (var m in Moving) if (Same(m.name)) return m.name;
            return name;
        }

        /// <summary>
        /// holidays.txt：一行一个「yyyy-MM-dd 名字」，# 开头是注释；名字取日期后面第一段（「2026-02-15 春节」→ 春节）。
        /// 只有日期没写名字的不算节日（那是给算钱用的谷时日子）。
        /// </summary>
        public static Dictionary<DateTime, string> Parse(string? text)
        {
            var map = new Dictionary<DateTime, string>();
            foreach (var raw in (text ?? "").Replace("\r", "").Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                var parts = line.Split(new[] { ' ', '\t', '　' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2 || !DateTime.TryParseExact(parts[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) continue;
                string name = parts[1].Trim('（', '）', '(', ')');
                if (name.Length == 0 || name.StartsWith("#")) continue;
                map[d.Date] = name;
            }
            return map;
        }

        /// <summary>某天是什么节：holidays.txt 里写的、固定日子的、按农历的都算，同一天两个就用「、」连起来；不是节日返回 null。</summary>
        public static string? Of(DateTime day, IReadOnlyDictionary<DateTime, string>? extra = null) => Names(day, extra) is { Count: > 0 } n ? string.Join("、", n) : null;

        /// <summary>某天的节，一个一个的（名字归过一）。</summary>
        public static IReadOnlyList<string> Names(DateTime day, IReadOnlyDictionary<DateTime, string>? extra = null)
        {
            var names = new List<string>();
            if (extra != null && extra.TryGetValue(day.Date, out var e)) names.Add(Canonical(e));
            foreach (var f in Fixed)
                if (f.month == day.Month && f.day == day.Day && !names.Contains(f.name)) names.Add(f.name);
            foreach (var m in Moving)
                if (m.on(day.Year) == day.Date && !names.Contains(m.name)) names.Add(m.name);
            return names;
        }
    }
}
