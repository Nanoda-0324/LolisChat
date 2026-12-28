#nullable enable
using System;
using System.Linq;
using LolisChat.Features.Abilities;

/// <summary>到点提醒 · 真人随手打的时间：差几分几点、英文单位、哪一天。现在是 12 月 23 日星期三 14:30。</summary>
internal static partial class Program
{
    private static void SpokenTimeTests()
    {
        Console.WriteLine("[小助手 · 认时间] 随手打的说法");
        var now = new DateTime(2026, 12, 23, 14, 30, 0);
        foreach (var (said, min) in new[]
        {
            ("四分之一小时后叫我", 15.0), ("3/4小时后提醒我", 45), ("一小时一刻后叫我", 75), ("一小时三刻后提醒我", 105), ("三刻后提醒我", 45), ("半分钟后叫我", 0.5), ("90秒后叫我来看锅", 1.5),
            ("1分30秒后提醒我", 1.5), ("两分半后喊我翻面", 2.5), ("10m后叫我", 10), ("15mins后叫我", 15), ("110 mins 后叫我", 110), ("1h后叫我", 60), ("1h30m后叫我", 90), ("1.5h后喊我", 90), ("2hr10mins后叫我", 130),
            ("半个钟叫我", 30), ("1个钟后提醒我", 60), ("俩小时后叫我", 120), ("仨小时后喊我", 180), ("拾伍分钟后提醒我", 15), ("廿分钟后提醒我", 20), ("二十分终后提醒我", 20), ("收拾一分钟后叫我", 1),
        })
            Check(SpokenTime.Durations(said) is [var got] && Math.Abs(got - min) < 0.01 && SpokenTime.Clocks(said, now).Count == 0, $"「{said}」= {min} 分钟" + $"（{string.Join("、", SpokenTime.Durations(said))}）");

        foreach (var (said, day, hh, mm) in new[]
        {
            ("差十分三点提醒我", 23, 14, 50), ("差五分四点喊我", 23, 15, 55), ("五点差十分喊我", 23, 16, 50), ("差一刻六点提醒我", 23, 17, 45), ("六点过一刻叫我", 23, 18, 15), ("十点少两分提醒我", 23, 21, 58),
            ("差两分零点提醒我抢券", 23, 23, 58), ("差五分中午十二点喊我", 24, 11, 55), ("差三分钟八点叫我", 23, 19, 57), ("差五分一点叫我", 24, 0, 55), ("今天下午5点零5叫我", 23, 17, 5),
            ("06:45叫我起床", 24, 6, 45), ("08:00叫我", 24, 8, 0), ("大清早6点喊我", 24, 6, 0), ("9:45am喊我", 24, 9, 45), ("5pm喊我取快递", 23, 17, 0), ("18.45喊我出门", 23, 18, 45), ("晚上8;30提醒我", 23, 20, 30), ("五点办提醒我", 23, 17, 30),
            ("明儿下午四点喊我", 24, 16, 0), ("12月24号下午4点叫我", 24, 16, 0), ("廿四号晚上八点提醒我", 24, 20, 0), ("周四下午三点半提醒我", 24, 15, 30), ("25号凌晨1点提醒我", 25, 1, 0), ("后天上午十点一刻叫我", 25, 10, 15),
            ("大后天下午两点半喊我", 26, 14, 30), ("12/26 早上9点叫我", 26, 9, 0), ("这周六下午两点提醒我", 26, 14, 0), ("礼拜天上午11点叫我", 27, 11, 0), ("下周一早上8:50提醒我", 28, 8, 50), ("跨年夜23:55喊我", 31, 23, 55),
            ("周三下午五点叫我", 23, 17, 0), ("今天下午五点叫我", 23, 17, 0),
        })
            Check(SpokenTime.Clocks(said, now) is [var at] && at == new DateTime(2026, 12, day, hh, mm, 0) && SpokenTime.Durations(said).Count == 0, $"「{said}」= {day} 日 {hh}:{mm:00}" + $"（{string.Join("、", SpokenTime.Clocks(said, now).Select(d => d.ToString("MM-dd HH:mm", null)))}）");
        Check(SpokenTime.Clocks("元旦上午十点叫我", now).Single() == new DateTime(2027, 1, 1, 10, 0, 0) && SpokenTime.Clocks("3号下午三点叫我", now).Single() == new DateTime(2027, 1, 3, 15, 0, 0), "过了的日子算到下一次：元旦、下个月 3 号");

        foreach (string plain in new[] { "手机还剩15%的电", "我考了92分", "这个耳机卖299", "买了3斤橘子花了20元", "版本2.30更新了", "他差一点就赢了", "31号" }) Check(SpokenTime.Durations(plain).Count == 0 && SpokenTime.Clocks(plain, now).Count == 0, $"「{plain}」：没说时间");

        // ---- 太远的：不悄悄定成今天明天 ----
        (DateTime? due, bool his, string? why) W(string said, double minutes, string? at) => ReminderBook.When(now, new[] { said }, minutes, at, false);
        Check(W("周六下午两点叫我", 0, "14:00") is (var far, true, null) && new ReminderBook().Add(now, far!.Value, "").why!.Contains("二十四小时"), "「周六下午两点」：说定不了，不会定成明天");
        Check(W("周六两点叫我", 0, "14:00") is (var far2, true, null) && new ReminderBook().Add(now, far2!.Value, "").made == null, "没说上午下午的也一样");
        Check(W("24号八点叫我", 0, "08:00") is (var eight, true, null) && eight == new DateTime(2026, 12, 24, 8, 0, 0), "明天那个日子、没说上午下午：用和她填的对得上的");
        Check(W("差五分四点喊我", 0, "15:55") is (var five, true, null) && five == new DateTime(2026, 12, 23, 15, 55, 0), "差五分四点：不再算成四点整");
        Check(W("先等5分钟，不对，10分钟后叫我", 10, null) is (var ten, true, null) && ten == now.AddMinutes(10), "说了两个、后面改口的：用和她填的对得上的");
    }
}
