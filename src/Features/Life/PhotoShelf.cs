#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LolisChat.Core;

namespace LolisChat.Features.Life
{
    /// <summary>相册里的一张：VPet 照片图库里已经解锁的。</summary>
    /// <param name="Name">VPet 显示的名字（拿它去原版图库里找）。</param>
    /// <param name="Pack">相册包的完整路径。</param>
    /// <param name="Entry">包里的路径。</param>
    /// <param name="At">什么时候解锁的；VPet 没记的是 null。</param>
    /// <param name="Small">表情包、头像这些小图：整张摆，不裁。</param>
    public sealed record ShelfPhoto(string Name, string Desc, string Pack, string Entry, DateTime? At, bool Small);

    /// <summary>解锁的照片按哪天解锁的分堆，新的在前；没记日子的归在最后（纯逻辑）。</summary>
    public static class PhotoShelf
    {
        /// <summary>一堆先摆多少张，剩下的点了再摆。</summary>
        public const int First = 24;

        public static List<(DateTime? day, List<ShelfPhoto> photos)> ByDay(IEnumerable<ShelfPhoto> all, DateTime? month = null) =>
            all.Where(p => month == null || p.At is { } t && t.Year == month.Value.Year && t.Month == month.Value.Month)
                .GroupBy(p => p.At?.Date).OrderByDescending(g => g.Key ?? DateTime.MinValue)
                .Select(g => (g.Key, g.OrderByDescending(p => p.At).ThenBy(p => p.Name, StringComparer.Ordinal).ToList())).ToList();

        public static List<DateTime> Months(IEnumerable<ShelfPhoto> all) =>
            all.Where(p => p.At != null).Select(p => new DateTime(p.At!.Value.Year, p.At.Value.Month, 1)).Distinct().OrderByDescending(m => m).ToList();

        /// <summary>一堆的标题：「12-25 周五 · 今天」，去年的带年份，没记日子的写「更早」。</summary>
        public static string Head(DateTime? day, DateTime today)
        {
            if (day is not { } d) return "更早解锁的";
            string date = d.ToString(d.Year == today.Year ? "MM-dd" : "yyyy-MM-dd", CultureInfo.InvariantCulture) + " " + Txt.WeekDay(d);
            int ago = (today.Date - d).Days;
            return date + (ago == 0 ? " · 今天" : ago == 1 ? " · 昨天" : ago is > 1 and < 31 ? $" · {ago} 天前" : "");
        }
    }
}
