#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LolisChat.Kernel.Time;

namespace LolisChat.Features.Calendar
{
    /// <summary>某一年的某个日子：祝贺过没有、说了什么。</summary>
    public sealed class DayMark
    {
        /// <summary>「xmas:2026」。</summary>
        public string Key { get; set; } = "";
        public bool Said { get; set; }
        /// <summary>写好的那句；没说成的下次接着用，不再写一遍。</summary>
        public string? Line { get; set; }
        public string? Mood { get; set; }
        /// <summary>那句里一起提了哪几件刚到手的装扮；没提是 null。</summary>
        public List<string>? Gifts { get; set; }
        /// <summary>没写成几次了。</summary>
        public int Tries { get; set; }
        public DateTime? NotBefore { get; set; }
        /// <summary>那天第一次在电脑前见到他。</summary>
        public DateTime? Met { get; set; }
        /// <summary>主面板上那条点了 ×。</summary>
        public bool Closed { get; set; }
    }

    /// <summary>state\days.json。</summary>
    public sealed class DaysState
    {
        public List<DayMark> Marks { get; set; } = new List<DayMark>();
        /// <summary>最近一次跨年夜走到哪了。</summary>
        public NewYearNight? Night { get; set; }

        /// <summary>手改坏、旧文件缺的补齐。</summary>
        public static void Fix(DaysState s) => (s.Marks ??= new List<DayMark>()).RemoveAll(m => string.IsNullOrEmpty(m?.Key));
    }

    /// <summary>过节祝贺走到哪一步：一个日子一年只说一次，没写成隔半小时再试、最多三次。纯逻辑，存盘归插件层。</summary>
    public static class DayBook
    {
        /// <summary>早上几点以后才说。</summary>
        public const int FromHour = 8;
        public const int MaxTries = 3;
        public const double RetryMinutes = 30;
        /// <summary>生日那天 VPet 自己先说「生日快乐」，她晚一点。</summary>
        public const double BirthdayDelayMinutes = 30;
        /// <summary>见到他这么久还没说成：早上的卡片不再等它。</summary>
        public const double CardsWaitMinutes = 15;
        private const int Keep = 60;

        public static string Key(string id, DateTime day) => id + ":" + day.Year.ToString(CultureInfo.InvariantCulture);

        /// <summary>记着的那条；没有就新建一条（没存盘）。</summary>
        public static DayMark Mark(DaysState s, string key)
        {
            var m = s.Marks.FirstOrDefault(x => x.Key == key);
            if (m != null) return m;
            s.Marks.Add(m = new DayMark { Key = key });
            if (s.Marks.Count > Keep) s.Marks.RemoveRange(0, s.Marks.Count - Keep);
            return m;
        }

        public static DayMark? Find(DaysState s, string id, DateTime day) => s.Marks.FirstOrDefault(x => x.Key == Key(id, day));

        /// <summary>这会儿该祝贺哪一个日子；没有是 null。见没见到他由调用方看。</summary>
        public static SpecialDay? Due(DaysState s, IEnumerable<SpecialDay> today, DateTime now) =>
            now.Hour < FromHour ? null : today.FirstOrDefault(d => Find(s, d.Id, now) is var m && Open(m) && (m?.NotBefore is not DateTime wait || Later.Due(wait, now, RetryMinutes)));

        /// <summary>今天还有祝贺要说：到手的装扮等着并进去，不另说一回。</summary>
        public static bool Coming(DaysState s, IEnumerable<SpecialDay> today, DateTime now) => today.Any(d => Open(Find(s, d.Id, now)));

        private static bool Open(DayMark? m) => m == null || !m.Said && (m.Line != null || m.Tries < MaxTries);

        /// <summary>今天头一回见到他：记下来；生日的从这时起再等半小时。返回有没有改。</summary>
        public static bool Meet(DaysState s, IEnumerable<SpecialDay> today, DateTime now)
        {
            bool changed = false;
            foreach (var d in today)
            {
                var m = Mark(s, Key(d.Id, now));
                if (m.Met != null) continue;
                m.Met = now;
                if (d.Id == SpecialDays.Birthday) m.NotBefore = now.AddMinutes(BirthdayDelayMinutes);
                changed = true;
            }
            return changed;
        }

        /// <summary>早上的卡片（小报、回顾、里程碑）要不要先等等：今天有祝贺还没说，见到他也还没过多久。</summary>
        public static bool CardsWait(DaysState s, IEnumerable<SpecialDay> today, DateTime now) =>
            now.Hour >= FromHour && today.Any(d => d.Id != SpecialDays.Birthday && Find(s, d.Id, now) is var m && Open(m)
                && (m?.Met is not DateTime met || !Later.Due(met.AddMinutes(CardsWaitMinutes), now, CardsWaitMinutes)));

        /// <summary>写好了。</summary>
        public static void Wrote(DayMark m, string line, string? mood, IReadOnlyCollection<string>? gifts = null) { m.Line = line; m.Mood = mood; m.Gifts = gifts?.Count > 0 ? gifts.ToList() : null; m.NotBefore = null; }

        /// <summary>没写成。手上还有旧稿的，是用不了了才来重写：一起去掉，不然次数管不到它，会一直试到当天结束。</summary>
        /// <param name="tried">请求真的发出去了（没额度、线路歇着的不算一次）。</param>
        public static void Failed(DayMark m, bool tried, DateTime now)
        {
            if (tried) m.Tries++;
            m.Line = null; m.Mood = null; m.Gifts = null;
            m.NotBefore = now.AddMinutes(RetryMinutes);
        }

        public static void Say(DaysState s, string id, DateTime day, string? line)
        {
            var m = Mark(s, Key(id, day));
            m.Said = true;
            m.Line = line ?? m.Line;
        }
    }
}
