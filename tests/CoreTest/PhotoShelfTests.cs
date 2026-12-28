#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Features.Life;

/// <summary>相册：解锁的照片按哪天解锁的分堆。</summary>
internal static partial class Program
{
    private static void PhotoShelfTests()
    {
        Console.WriteLine("[相册] 按解锁的日子分堆");
        var today = new DateTime(2026, 12, 25);
        ShelfPhoto P(string name, DateTime? at) => new ShelfPhoto(name, "", "包", name + ".png", at, false);
        var all = new List<ShelfPhoto> { P("旧", today.AddDays(-400)), P("甲", today.AddHours(9)), P("没记", null), P("乙", today.AddHours(20)), P("昨", today.AddMinutes(-1)), P("同时一", today.AddDays(-20)), P("同时二", today.AddDays(-20)) };
        var days = PhotoShelf.ByDay(all);
        Check(string.Join("｜", days.Select(d => string.Join("、", d.photos.Select(p => p.Name)))) == "乙、甲｜昨｜同时一、同时二｜旧｜没记", "新的在前，没记日子的在最后", string.Join("｜", days.Select(d => string.Join("、", d.photos.Select(p => p.Name)))));
        Check(string.Join("｜", days.Select(d => PhotoShelf.Head(d.day, today))) == "12-25 周五 · 今天｜12-24 周四 · 昨天｜12-05 周六 · 20 天前｜2025-11-20 周四｜更早解锁的", "标题：今天、昨天、几天前；去年的带年份", string.Join("｜", days.Select(d => PhotoShelf.Head(d.day, today))));
        Check(string.Join("、", PhotoShelf.Months(all).Select(m => $"{m.Year}-{m.Month}")) == "2026-12、2025-11" && PhotoShelf.ByDay(all, new DateTime(2025, 11, 1)).Single().photos.Single().Name == "旧", "按月挑");
        Check(PhotoShelf.ByDay(new List<ShelfPhoto>()).Count == 0, "一张都没有：空的");
    }
}
