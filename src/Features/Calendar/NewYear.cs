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
        /// <summary>小纸条上的新年祝福，提前写好。</summary>
        public string? Line { get; set; }
        /// <summary>请她写、没写成几回了。</summary>
        public int Tries { get; set; }
        /// <summary>说过「快到了」。</summary>
        public bool Called { get; set; }
        /// <summary>倒数的小卡片他点了 ×。</summary>
        public bool CardClosed { get; set; }
        /// <summary>零点那声喊出来了（或者过了几分钟才等到他，说过了）。</summary>
        public bool Blessed { get; set; }
        /// <summary>祝福的小纸条给了（或者不用给了）。</summary>
        public bool Noted { get; set; }
        /// <summary>今晚结束了：她可以去睡了，不会再熬回来。</summary>
        public bool Over { get; set; }
        /// <summary>最近一次在电脑前见到他。</summary>
        public DateTime? Seen { get; set; }
    }

    /// <summary>
    /// 元旦跨年的规矩：12 月 31 日 19 点起算这一晚。她先不睡，跟他说一声；提前把小纸条上的祝福写好，没写成的隔一会儿再写，到时候还没有就用现成的（<see cref="NewYearLines"/>）；23:55 身边出倒数的小卡片、说一声快到了；
    /// 最后十秒她一声声数出来，零点喊新年快乐，过几分钟塞给他那张小纸条。零点半之前不管他在不在都不睡，之后他在就陪着，走开半小时就结束，照平常的夜里去睡。纯逻辑。
    /// </summary>
    public static class NewYear
    {
        /// <summary>几点起算跨年夜。</summary>
        public const int FromHour = 19;
        /// <summary>他走开多久算不在了。</summary>
        public const double AwayMinutes = 30;
        /// <summary>没熄屏、没在全屏，键鼠这么久没动也算在：多半在看晚会。</summary>
        public const double WatchingMinutes = 45;
        /// <summary>小纸条最多请她写几回：23 点前几回，一共几回。线路断了一晚上，也留着几回给最后一小时。</summary>
        public const int EarlyTries = 4, MaxTries = 12;
        private static readonly TimeSpan InviteUntil = new TimeSpan(23, 30, 0), CardAt = new TimeSpan(23, 55, 0), CallUntil = new TimeSpan(23, 57, 0);

        /// <summary>这一刻在哪一年的跨年夜里（12-31 19 点到 1-1 中午，返回跨进去的那一年）；不在是 null。</summary>
        public static int? NightOf(DateTime at) =>
            at.Month == 12 && at.Day == 31 && at.Hour >= FromHour ? at.Year + 1 : at.Month == 1 && at.Day == 1 && at.Hour < 12 ? at.Year : null;

        public static DateTime Midnight(int year) => new DateTime(year, 1, 1);

        /// <summary>零点那声最晚喊到几点。</summary>
        public static DateTime OnTimeUntil(int year) => Midnight(year).AddMinutes(5);

        /// <summary>零点刚到的那几分钟里（烟花只在这时放）。</summary>
        public static bool OnTime(int year, DateTime now) => now >= Midnight(year) && now < OnTimeUntil(year);

        /// <summary>零点刚过才等到他：现写一句的，最晚说到几点；过了就等白天补一句。</summary>
        public static DateTime BlessUntil(int year) => Midnight(year).AddMinutes(30);

        /// <summary>这一刻她是不是为了跨年先不睡。</summary>
        public static bool StayUp(NewYearNight? n, DateTime at)
        {
            if (NightOf(at) is not int year) return false;
            bool same = n?.Year == year;
            return at < BlessUntil(year) ? !(same && n!.Over) : same && n!.Began && !n.Over;
        }

        /// <summary>零点过了几小时开始犯困（还是陪着）；过了几小时困得厉害。</summary>
        public const double SleepyHours = 1, DrowsyHours = 3;

        /// <summary>这一晚她还精神着：闲着时照晚上的样子，不打哈欠。</summary>
        public static bool Perky(DateTime at) => NightOf(at) is int year && at < Midnight(year).AddHours(SleepyHours);

        /// <summary>这一晚她照平常那样来找他说话，夜里的安静时段不算。零点前一刻钟到零点过五分除外：别在倒数的时候来搭话、叫他玩。</summary>
        public static bool Chatty(DateTime at) => NightOf(at) is int year && (at < Midnight(year).AddMinutes(-15) || at >= OnTimeUntil(year));

        /// <summary>过一拍：记下在陪了、见没见到他、该不该结束。返回新的一份（不在跨年夜里就原样）。</summary>
        /// <param name="here">他在（没熄屏，键鼠空闲不超过 <see cref="WatchingMinutes"/> 分钟；开着全屏也算，在打游戏、看片）。</param>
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

        /// <summary>该把小纸条写好了。</summary>
        public static bool ShouldWrite(NewYearNight n, DateTime now) => n.Line == null && n.Tries < (now.Hour >= 23 ? MaxTries : EarlyTries) && !n.Blessed && Eve(n, now);

        /// <summary>没写成的，隔多少分钟再写。</summary>
        public static double WriteAgainMinutes(DateTime now) => now.Hour >= 23 ? 7 : 20;

        /// <summary>该出倒数的小卡片了；零点以后不再新开。</summary>
        public static bool ShouldCount(NewYearNight n, DateTime now) => !n.CardClosed && Eve(n, now) && now.TimeOfDay >= CardAt;

        /// <summary>该说一声「快到了」。</summary>
        public static bool ShouldCall(NewYearNight n, DateTime now) => !n.Called && Eve(n, now) && now.TimeOfDay >= CardAt && now.TimeOfDay < CallUntil;

        /// <summary>零点那声的位置占上了（23:57 起，到零点半）：别的话先排着。</summary>
        public static bool ShouldBless(NewYearNight n, DateTime now) =>
            !n.Blessed && !n.Over && NightOf(now) == n.Year && now < BlessUntil(n.Year) && now >= Midnight(n.Year).AddMinutes(-3);

        /// <summary>该准备喊了：零点前十几秒起；那会儿在全屏、让她安静的，等到零点五分。</summary>
        public static bool ShouldCry(NewYearNight n, DateTime now) => ShouldBless(n, now) && now >= Midnight(n.Year).AddSeconds(-CryAhead) && now < OnTimeUntil(n.Year);

        /// <summary>该把小纸条给他了：喊完过一会儿。那会儿关着 VPet 的，中午之前开了再给。</summary>
        public static bool ShouldNote(NewYearNight n, DateTime now) => n.Blessed && !n.Noted && NightOf(now) == n.Year && now >= Midnight(n.Year).AddMinutes(NoteAfterMinutes);

        /// <summary>倒数的最后二十几秒和零点后那一会儿：不自己找事做，免得把她喊的那几声挡住。</summary>
        public static bool AllEyes(DateTime now) => now >= Midnight(now.AddMinutes(2).Year).AddSeconds(-25) && now < Midnight(now.AddMinutes(2).Year).AddMinutes(1);

        /// <summary>
        /// 零点前一分钟到零点过六分：小委托先停一停，不结算、不派发、不开口。委托在零点到期，照常结算的话，扣心气的飘字和泄气的动作正好撞上她喊的那几声。
        /// 停到比 <see cref="OnTimeUntil"/> 再晚一分钟：那时隔了天，又过了 5 分钟，昨天没做完的不扣心气（<see cref="LolisChat.Features.Bond.QuestBook.ExpiredReward"/>）。
        /// </summary>
        public static bool QuestsWait(DateTime at) => NightOf(at) is int year && at >= Midnight(year).AddMinutes(-1) && at < OnTimeUntil(year).AddMinutes(1);

        // 排队可以早一点，真正显示时要在原请求所属的时段内。
        internal static bool CanDeliver(NewYearNight? night, int year, DateTime now, bool late) =>
            night?.Year == year && ShouldBless(night, now) && now >= Midnight(year) && late == (now >= OnTimeUntil(year));

        private static bool Eve(NewYearNight n, DateTime now) => !n.Over && NightOf(now) == n.Year && now < Midnight(n.Year);

        /// <summary>卡片上写什么（「4:32」），最后十秒 last = true；到了点是新的一年。</summary>
        public static (string text, bool last) Countdown(DateTime to, DateTime now, int year)
        {
            int left = (int)Math.Ceiling((to - now).TotalSeconds);
            return left <= 0 ? (Num(year), true) : ($"{Num(left / 60)}:{(left % 60).ToString("00", System.Globalization.CultureInfo.InvariantCulture)}", left <= 10);
        }

        // ---------------- 她喊的 ----------------

        /// <summary>从第几秒数起；提前几秒开始看着；喊完几分钟给小纸条。</summary>
        public const int CryFrom = 10, CryAhead = 14, NoteAfterMinutes = 3;
        /// <summary>零点那声（气泡上的样子），和记下来的写法。</summary>
        public const string Cheer = "新年快乐!!", CheerSaid = "新年快乐！";

        /// <summary>零点那个动作取 VPet 升级那段的哪几张：一共 <see cref="CheerWhole"/> 张，前 <see cref="CheerSkip"/> 张在发光，不要。</summary>
        public const int CheerWhole = 29, CheerSkip = 11;
        /// <summary>动作早这么多秒起：头两张是甩手，第三张蹦出去，正好踩在零点上。</summary>
        public const double CheerLead = 0.28;

        /// <summary>从那一整段（按先后排好）里取出要用的；张数对不上，说明画改过了，不用。</summary>
        public static T[]? CheerPart<T>(T[] whole) => whole.Length == CheerWhole ? whole[CheerSkip..] : null;

        /// <summary>还剩几秒时喊什么、多使劲（0~1，零点那声是 1）：越近越使劲。不是 1~10 的是 null。半角叹号：全角的占一整格，摆在气泡里偏左。</summary>
        public static (string text, double loud)? Cry(int left) => left is < 1 or > CryFrom ? null
            : (Num(left) + new string('!', left <= 1 ? 3 : left <= 3 ? 2 : 1), 1 - left / (double)CryFrom);

        /// <summary>实况里的一句：聊天时她知道今晚在陪他跨年；不在这一晚是 null。</summary>
        public static string? Fragment(NewYearNight? n, DateTime now)
        {
            if (n == null || !StayUp(n, now)) return null;
            int left = (int)Math.Ceiling((Midnight(n.Year) - now).TotalMinutes);
            return left > 0 ? $"今晚跨年，你{(n.Invited ? "跟他说好" : "打算")}不睡、陪他等到零点，还有 {(left >= 60 ? Num(left / 60) + " 小时 " : "")}{Num(left % 60)} 分钟"
                : (left > -60 * SleepyHours ? $"刚跨进 {Num(n.Year)} 年" : $"已经是 {Num(n.Year)} 年了") + "，你还在陪他熬夜，等他走开了你再去睡"
                    + (left > -60 * SleepyHours ? "" : left > -60 * DrowsyHours ? "；有点困，硬撑着不承认，话照样好好说" : "；困得厉害，还硬撑着不承认");
        }

        // ---------------- 让她写的 ----------------

        /// <summary>祝福的口气，几个时候写的都带上。</summary>
        public const string Tone = "口气傲娇一点：嘴上不肯直说，最后还是让他听出来你很在乎他。";

        public static string InviteInstruction(DateTime now) =>
            $"今天是 12 月 31 日，今年最后一个晚上，现在 {Num(now.Hour)} 点多。你决定今晚先不睡，陪他一起等到零点，之后他熬多晚你陪多晚。主动跟他说一声，一到两句；祝福的话留到零点再说。";

        public const string InviteStub = "［系统·跨年｜今年最后一晚，你跟他说了今晚不睡、陪他等到零点］";

        /// <param name="days">认识他多少天了；不知道是 null。</param>
        public static string NoteInstruction(int year, int? days) =>
            $"【这次】给他写一张新年小纸条。现在是 {Num(year)} 年 1 月 1 日零点过几分，你们刚一起倒数完，新年快乐你已经喊过了，这张纸条是补上没说出口的祝福。"
            + (days > 1 ? $"你和他认识 {Num(days.Value)} 天了。" : "") + "像手写的便签：三到五句，祝他新的一年，再带上你自己的心意；不讨东西，不提要求。" + Tone + "最后一行落款。";

        /// <summary>小纸条记的由来。</summary>
        public static string NoteReason(int year) => $"你们一起跨进了 {Num(year)} 年";

        /// <summary>零点那会儿他不在、在全屏，过了几分钟才等到他。</summary>
        public static string LateInstruction(int year, int minutes) =>
            $"零点刚过去 {Num(minutes)} 分钟，现在是 {Num(year)} 年了。零点那会儿他没顾上你，这会儿才等到他。跟他说新年快乐，再带一句你自己的心意，一到三句，别怪他。" + Tone;

        public static string LateStub(int year) => $"［系统·跨年｜零点过了几分钟才等到他，{Num(year)} 年，你说了新年快乐］";

        public static string BlessStub(int year) => $"［系统·跨年｜零点到了，{Num(year)} 年，你和他一起倒数完，喊了新年快乐］";

        public const string CallInstruction = "离零点跨年还有五分钟，你身边摆出了倒数的小卡片。跟他说一声快到了，叫他别走开，就一句短的；祝福的话留到零点再说。";

        public const string CallStub = "［系统·跨年｜离零点还有五分钟，你叫他来一起倒数］";

        private static string Num(int n) => n.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
