#nullable enable
using System;
using System.Globalization;

namespace LolisChat.Features.Play
{
    /// <summary>她主动来问的账（存在 play.json 里）。</summary>
    public sealed class AskLedger
    {
        /// <summary>哪一天的；换了一天，下面三项重来。</summary>
        public string Day { get; set; } = "";
        /// <summary>今天等到几点以后才问（那天第一次什么都合适的时候定的，免得每天同一个点）。</summary>
        public DateTime After { get; set; }
        /// <summary>今天想问了几次（排了队就算，没说出口的也算）。</summary>
        public int Tries { get; set; }
        public DateTime LastTry { get; set; }
        /// <summary>今天真的问出口了。</summary>
        public bool Said { get; set; }
        /// <summary>连着几次没玩成。</summary>
        public int Misses { get; set; }
        /// <summary>停到什么时候再问。</summary>
        public DateTime PausedUntil { get; set; }

        public string Describe(DateTime now) =>
            now < PausedUntil ? $"主动来问：停到 {PausedUntil.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture)}"
            : Day.Length == 0 ? "主动来问：还没有过"
            : $"主动来问：{Day} {(Said ? "问过了" : $"还没问（{After.ToString("HH:mm", CultureInfo.InvariantCulture)} 以后）")}，试过 {Tries} 次，连着没玩成 {Misses} 次";
    }

    /// <summary>要不要主动来问，得看的那些（真的由插件现取，一天模拟器从剧本里取）。每一项的名字都是「是这样才能问」。</summary>
    public sealed record PlayMoment
    {
        public DateTime Now { get; init; }
        /// <summary>小游戏、「她会主动找你玩」、「主动找你说话」都开着，VPet 选的聊天接口是我们。</summary>
        public bool Allowed { get; init; }
        /// <summary>他和她玩过。</summary>
        public bool Played { get; init; }
        /// <summary>她那几句话写好了。</summary>
        public bool HasLines { get; init; }
        /// <summary>她闲着：没在干活、睡觉、旅行、被拎着。</summary>
        public bool PetIdle { get; init; }
        /// <summary>他在电脑前，没全屏。</summary>
        public bool CanSee { get; init; }
        /// <summary>他没在专心计时，也没在写代码。</summary>
        public bool HeIsFree { get; init; }
        /// <summary>不在安静时段，他也没让她安静一会儿。</summary>
        public bool MayTalk { get; init; }
        /// <summary>没在跟她说话，也没有正开着的一局。</summary>
        public bool NothingOpen { get; init; }
        /// <summary>她心气不低于「平常」那档。</summary>
        public bool InMood { get; init; }
        /// <summary>离上一次说话（谁说的都算）过了几分钟。</summary>
        public double SinceTalkMinutes { get; init; }
        /// <summary>离上一次一起玩过了几分钟（玩到一半收了的也算）；没玩过是无穷大。</summary>
        public double SincePlayMinutes { get; init; } = double.PositiveInfinity;
    }

    /// <summary>
    /// 她主动叫他玩的规矩。真的和一天模拟器用同一份。排队时、轮到她说时、播起手时、出第一个字时都要再过一遍 <see cref="Why"/>：
    /// 随机等的那几个小时、排队、起手中间，什么都可能变。
    /// </summary>
    public static class PlayAsk
    {
        public const double SinceTalkMinutes = 20, SpreadMinutes = 180, RetryMinutes = 10, PauseDays = 7;
        public const int TriesPerDay = 2, MissesToPause = 2;
        /// <summary>问出口以后，卡片等他多久。</summary>
        public const double WaitMinutes = 2;

        /// <summary>现在为什么不该问；可以问是 null。不看今天问没问过（那是 <see cref="Next"/> 的事）。</summary>
        public static string? Why(AskLedger a, PlayMoment m) =>
            !m.Allowed ? "关着"
            : !m.Played ? "他还没和她玩过"
            : m.Now < a.PausedUntil ? "连着两次没玩成，停几天"
            : !m.HasLines ? "话还没写好"
            : !m.MayTalk ? "安静时段"
            : !m.CanSee ? "他不在，或者在全屏"
            : !m.HeIsFree ? "他在专心，或者在写代码"
            : !m.PetIdle ? "她没闲着"
            : !m.NothingOpen ? "正说着话，或者正玩着"
            : !m.InMood ? "她心气低"
            : m.SincePlayMinutes < PlayLog.GapMinutes ? "刚玩过"
            : m.SinceTalkMinutes < SinceTalkMinutes ? "刚说过话"
            : null;

        /// <summary>每一拍问一次：该不该去问。该问就记一次「试过」。roll：0~1 的随机数。changed：账动过，要存。</summary>
        public static bool Next(AskLedger a, PlayMoment m, string today, double roll, out string? why, out bool changed)
        {
            changed = false;
            why = Why(a, m);
            if (why != null) return false;
            if (a.Day != today)
            {
                a.Day = today;
                a.After = m.Now.AddMinutes(roll * SpreadMinutes);
                a.Tries = 0;
                a.Said = false;
                changed = true;
            }
            why = a.Said ? "今天问过了"
                : a.Tries >= TriesPerDay ? "今天试过两次了"
                : m.Now < a.After ? "再等一会儿"
                : a.Tries > 0 && (m.Now - a.LastTry).TotalMinutes < RetryMinutes ? "刚试过"
                : null;
            if (why != null) return false;
            a.Tries++;
            a.LastTry = m.Now;
            return changed = true;
        }

        public static void Asked(AskLedger a, string today)
        {
            a.Day = today;
            a.Said = true;
        }

        /// <summary>玩成了：没玩成的次数清零。连着两次没玩成：停几天再问。</summary>
        public static void Answered(AskLedger a, bool yes, DateTime now)
        {
            a.Misses = yes ? 0 : a.Misses + 1;
            if (a.Misses < MissesToPause) return;
            a.Misses = 0;
            a.PausedUntil = now.AddDays(PauseDays);
        }
    }
}
