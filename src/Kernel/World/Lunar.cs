#nullable enable
using System;
using System.Globalization;

namespace LolisChat.Kernel.World
{
    /// <summary>
    /// 农历和冬至落在公历哪一天。农历用 .NET 自带的历表（1901～2100 年），超出范围一律当没有。纯逻辑。
    /// </summary>
    public static class Lunar
    {
        private const int First = 1901, Last = 2100;
        private static readonly ChineseLunisolarCalendar Calendar = new ChineseLunisolarCalendar();

        /// <summary>某个农历年的几月初几是公历哪天（闰月不算，5 月就是头一个五月）；没有那天、超出历表是 null。</summary>
        /// <param name="year">农历年，和春节所在的公历年同一个数。</param>
        public static DateTime? Date(int year, int month, int day)
        {
            if (year < First || year > Last) return null;
            // 历表里闰月占一个数：闰四月那年，五月排在第 6 个
            int leap = Calendar.GetLeapMonth(year), nth = leap > 0 && month >= leap ? month + 1 : month;
            return day > Calendar.GetDaysInMonth(year, nth) ? null : Calendar.ToDateTime(year, nth, day, 0, 0, 0, 0);
        }

        public static DateTime? SpringFestival(int year) => Date(year, 1, 1);

        /// <summary>除夕：春节的前一天（腊月有时没有三十）。</summary>
        public static DateTime? NewYearsEve(int year) => SpringFestival(year)?.AddDays(-1);

        /// <summary>清明（寿星公式）。</summary>
        public static DateTime? Qingming(int year)
        {
            if (year < 2000 || year > 2099) return null;
            int y = year % 100;
            return new DateTime(year, 4, (int)(y * 0.2422 + 4.81) - y / 4);
        }

        /// <summary>冬至（寿星公式，2021 年要减一天）。</summary>
        public static DateTime? Solstice(int year)
        {
            if (year < 2000 || year > 2099) return null;
            int y = year % 100;
            return new DateTime(year, 12, (int)(y * 0.2422 + 21.94) - y / 4 - (year == 2021 ? 1 : 0));
        }
    }
}
