#nullable enable
using System;

namespace LolisChat.Features.Calendar
{
    /// <summary>某一次跨年夜走到哪了（存在 state\days.json）。</summary>
    public sealed class NewYearNight
    {
        /// <summary>跨进哪一年。</summary>
        public int Year { get; set; }
        /// <summary>零点半以前就在陪他了。零点半以后才开机的，当平常的夜里。</summary>
        public bool Began { get; set; }
        /// <summary>说过今晚不睡、陪他等。</summary>
        public bool Invited { get; set; }
        /// <summary>零点要说的那句，提前写好。</summary>
        public string? Line { get; set; }
        public string? Mood { get; set; }
        public int Tries { get; set; }
        /// <summary>说过「快到了」。</summary>
        public bool Called { get; set; }
        /// <summary>倒数的小卡片他点了 ×。</summary>
        public bool CardClosed { get; set; }
        /// <summary>零点那句说出口了。</summary>
        public bool Blessed { get; set; }
        /// <summary>今晚结束了：她可以去睡了，不会再熬回来。</summary>
        public bool Over { get; set; }
        /// <summary>最近一次在电脑前见到他。</summary>
        public DateTime? Seen { get; set; }
    }

    /// <summary>
    /// 元旦跨年的规矩：12 月 31 日 19 点起算这一晚。她先不睡，跟他说一声；提前把零点那句写好；23:55 身边出倒数的小卡片、说一声快到了；
    /// 零点说新年快乐。零点半之前不管他在不在都不睡，之后他在就陪着，走开半小时就结束，照平常的夜里去睡。纯逻辑。
    /// </summary>
    public static class NewYear
    {
        /// <summary>几点起算跨年夜。</summary>
        public const int FromHour = 19;
        /// <summary>他走开多久算不在了。</summary>
        public const double AwayMinutes = 30;
        /// <summary>没熄屏、没在全屏，键鼠这么久没动也算在：多半在看晚会。</summary>
        public const double WatchingMinutes = 45;
        public const int MaxTries = 6;
        private static readonly TimeSpan InviteUntil = new TimeSpan(23, 30, 0), CardAt = new TimeSpan(23, 55, 0), CallUntil = new TimeSpan(23, 57, 0);

        /// <summary>这一刻在哪一年的跨年夜里（12-31 19 点到 1-1 中午，返回跨进去的那一年）；不在是 null。</summary>
        public static int? NightOf(DateTime at) =>
            at.Month == 12 && at.Day == 31 && at.Hour >= FromHour ? at.Year + 1 : at.Month == 1 && at.Day == 1 && at.Hour < 12 ? at.Year : null;

        public static DateTime Midnight(int year) => new DateTime(year, 1, 1);

        /// <summary>提前写好的那句最晚说到几点：它说的是「零点整」。</summary>
        public static DateTime OnTimeUntil(int year) => Midnight(year).AddMinutes(5);

        /// <summary>零点刚过才等到他：现写一句的，最晚说到几点；过了就等白天补一句。</summary>
        public static DateTime BlessUntil(int year) => Midnight(year).AddMinutes(30);

        /// <summary>这一刻她是不是为了跨年先不睡。</summary>
        public static bool StayUp(NewYearNight? n, DateTime at)
        {
            if (NightOf(at) is not int year) return false;
            bool same = n?.Year == year;
            return at < BlessUntil(year) ? !(same && n!.Over) : same && n!.Began && !n.Over;
        }

        /// <summary>过一拍：记下在陪了、见没见到他、该不该结束。返回新的一份（不在跨年夜里就原样）。</summary>
        /// <param name="here">他在（没熄屏、没全屏，键鼠空闲不超过 <see cref="WatchingMinutes"/> 分钟）。</param>
        public static bool Beat(ref NewYearNight? n, DateTime now, bool here)
        {
            if (NightOf(now) is not int year) return false;
            bool changed = false;
            if (n?.Year != year)
            {
                if (now >= BlessUntil(year)) return false;   // 零点半以后才开机：平常的夜里
                n = new NewYearNight { Year = year, Began = true };
                changed = true;
            }
            if (n.Over && now < BlessUntil(year)) { n.Over = false; changed = true; }   // 零点半以后才会结束：时钟拨过去又拨回来了
            if (n.Over) return changed;
            if (here && (n.Seen is not DateTime seen || now < seen || now - seen >= TimeSpan.FromMinutes(2))) { n.Seen = now; changed = true; }
            var since = n.Seen > Midnight(year) ? n.Seen.Value : Midnight(year);
            if (now >= BlessUntil(year) && now - since >= TimeSpan.FromMinutes(AwayMinutes)) { n.Over = true; changed = true; }
            return changed;
        }

        /// <summary>该跟他说今晚不睡了。</summary>
        public static bool ShouldInvite(NewYearNight n, DateTime now) => !n.Invited && Eve(n, now) && now.TimeOfDay < InviteUntil;

        /// <summary>该把零点那句写好了。</summary>
        public static bool ShouldWrite(NewYearNight n, DateTime now) => n.Line == null && n.Tries < MaxTries && !n.Blessed && Eve(n, now);

        /// <summary>该出倒数的小卡片了；零点以后不再新开。</summary>
        public static bool ShouldCount(NewYearNight n, DateTime now) => !n.CardClosed && Eve(n, now) && now.TimeOfDay >= CardAt;

        /// <summary>该说一声「快到了」。</summary>
        public static bool ShouldCall(NewYearNight n, DateTime now) => !n.Called && Eve(n, now) && now.TimeOfDay >= CardAt && now.TimeOfDay < CallUntil;

        /// <summary>零点那句可以交上去了（23:57 起，到零点半）。</summary>
        public static bool ShouldBless(NewYearNight n, DateTime now) =>
            !n.Blessed && !n.Over && (n.Line != null || now >= OnTimeUntil(n.Year)) && NightOf(now) == n.Year && now < BlessUntil(n.Year) && now >= Midnight(n.Year).AddMinutes(-3);

        /// <summary>倒数的最后一分多钟和零点后那一会儿：她只看着钟，不自己找事做（闲时的小动作会把零点那句的动作挡住）。</summary>
        public static bool AllEyes(DateTime now) => now >= Midnight(now.AddMinutes(2).Year).AddSeconds(-90) && now < Midnight(now.AddMinutes(2).Year).AddMinutes(1);

        // 排队可以早一点，真正显示时要在原请求所属的时段内。
        internal static bool CanDeliver(NewYearNight? night, int year, DateTime now, bool late) =>
            night?.Year == year && ShouldBless(night, now) && now >= Midnight(year) && late == (now >= OnTimeUntil(year));

        private static bool Eve(NewYearNight n, DateTime now) => !n.Over && NightOf(now) == n.Year && now < Midnight(n.Year);

        /// <summary>倒数写什么；big = 最后十秒的大数字。到了点是「新年快乐」。</summary>
        public static (string text, bool big) Countdown(DateTime to, DateTime now)
        {
            int left = (int)Math.Ceiling((to - now).TotalSeconds);
            return left <= 0 ? ("新年快乐", true) : left <= 10 ? (Num(left), true) : left < 60 ? ($"还有 {Num(left)} 秒", false) : ($"还有 {Num(left / 60)} 分 {Num(left % 60)} 秒", false);
        }

        /// <summary>实况里的一句：聊天时她知道今晚在陪他跨年；不在这一晚是 null。</summary>
        public static string? Fragment(NewYearNight? n, DateTime now)
        {
            if (n == null || !StayUp(n, now)) return null;
            int left = (int)Math.Ceiling((Midnight(n.Year) - now).TotalMinutes);
            return left > 0 ? $"今晚跨年，你{(n.Invited ? "跟他说好" : "打算")}不睡、陪他等到零点，还有 {(left >= 60 ? Num(left / 60) + " 小时 " : "")}{Num(left % 60)} 分钟" : $"刚跨进 {Num(n.Year)} 年，你还在陪他，等他走开了你再去睡";
        }

        // ---------------- 让她写的 ----------------

        public static string InviteInstruction(DateTime now) =>
            $"今天是 12 月 31 日，今年最后一个晚上，现在 {Num(now.Hour)} 点多。你决定今晚先不睡，陪他一起等到零点。主动跟他说一声，一到两句；祝福的话留到零点再说。";

        public const string InviteStub = "［系统·跨年｜今年最后一晚，你跟他说了今晚不睡、陪他等到零点］";

        /// <param name="days">认识他多少天了；不知道是 null。</param>
        public static string BlessInstruction(int year, int? days) =>
            $"现在是 {Num(year)} 年 1 月 1 日零点整，你们刚一起倒数完。"
            + (days > 1 ? $"你和他认识 {Num(days.Value)} 天了。" : "") + "跟他说新年快乐，再带一句你自己的心意，一到三句。";

        /// <summary>零点那会儿他不在、在全屏，过了几分钟才等到他。</summary>
        public static string LateInstruction(int year, int minutes) =>
            $"零点刚过去 {Num(minutes)} 分钟，现在是 {Num(year)} 年了。零点那会儿他没顾上你，这会儿才等到他。跟他说新年快乐，再带一句你自己的心意，一到三句，别怪他。";

        public static string LateStub(int year) => $"［系统·跨年｜零点过了几分钟才等到他，{Num(year)} 年，你说了新年快乐］";

        public static string BlessStub(int year) => $"［系统·跨年｜零点到了，{Num(year)} 年，你和他一起倒数完，说了新年快乐］";

        public const string CallInstruction = "离零点跨年还有五分钟，你身边摆出了倒数的小卡片。跟他说一声快到了，叫他别走开，就一句短的；祝福的话留到零点再说。";

        public const string CallStub = "［系统·跨年｜离零点还有五分钟，你叫他来一起倒数］";

        private static string Num(int n) => n.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
