using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;

namespace LolisChat.Features.Bond
{
    /// <summary>出题时看的情境。</summary>
    public sealed class QuestContext
    {
        public DateTime Now;
        public double Morale = 60;
        /// <summary>「认出在放的歌」开着（不然听歌委托判不了）。</summary>
        public bool MusicSense = true;
        /// <summary>今晚已经出过「早点睡」。</summary>
        public bool SleepAskedTonight;
        /// <summary>他连着在电脑前坐了多久（分钟；中间离开 5 分钟以上就重新算）。</summary>
        public double SittingMinutes;
    }

    /// <summary>出题：按情境加权抽一种，再随机填参数。纯函数（给定随机数就确定），好测。</summary>
    public static class QuestGen
    {
        /// <summary>委托按日历上的一天算：零点换日，当天出的当天结（12-31 用户定；她的一天、预算那些还是凌晨 4 点换）。</summary>
        public static DateTime DayStart(DateTime now) => now.Date;
        public static string DayKey(DateTime now) => now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        /// <summary>这一天的最后一刻：什么委托都不拖过它。落在这天里面，没做完也记在这天头上。</summary>
        public static DateTime DayEnd(DateTime now) => now.Date.AddDays(1).AddSeconds(-1);

        /// <summary>「这一晚」从凌晨 4 点分：过了零点还是同一晚，早点睡一晚只催一回。</summary>
        public static DateTime NightStart(DateTime now) => (now.Hour < 4 ? now.Date.AddDays(-1) : now.Date).AddHours(4);
        public static string NightKey(DateTime now) => NightStart(now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        /// <summary>深夜（22 点到 1 点半）：随口一句优先出「早点睡」。</summary>
        public static bool Night(DateTime now) => now.Hour >= 22 || (now.Hour == 0) || (now.Hour == 1 && now.Minute < 30);

        /// <summary>
        /// 他爱做哪种：做成的多出一点、老放着过期的少出一点（0.5～1.5 倍，没出过的照旧）。
        /// 催他喝水、起来走走、早睡是为他好，不看他爱不爱；没说出口的、撤回的不算。
        /// </summary>
        public static Func<QuestKind, double> Taste(QuestState s)
        {
            var done = s.Stickers?.GroupBy(x => x.Kind).ToDictionary(g => g.Key, g => g.Count()) ?? new Dictionary<QuestKind, int>();
            var missed = s.History.Where(q => q.Expired && q.Announced && !q.Withdrawn && !q.Care).GroupBy(q => q.Kind).ToDictionary(g => g.Key, g => g.Count());
            return k =>
            {
                if (k is QuestKind.Water or QuestKind.Walk or QuestKind.Sleep) return 1;
                double d = done.GetValueOrDefault(k), m = missed.GetValueOrDefault(k);
                return Math.Clamp(2 * (d + 2) / (d + m + 4), 0.5, 1.5);
            };
        }

        /// <summary>今日委托至少留这么多分钟（听歌最长 20 分钟）：再晚就不出了，明天再说。</summary>
        public const double DailyNeeds = 30;

        internal static IEnumerable<QuestKind> DailyKinds(bool music)
        {
            yield return QuestKind.Pat;
            yield return QuestKind.Feed;
            yield return QuestKind.Chat;
            yield return QuestKind.Ask;
            if (music) yield return QuestKind.Music;
        }

        /// <param name="taste">每种再乘多少（<see cref="Taste"/>）；null = 不管他爱做哪种。</param>
        public static Quest Pick(bool daily, QuestContext ctx, Random rng, IList<QuestKind> recent, QuestConfig cfg, Func<QuestKind, double> taste = null)
        {
            var now = ctx.Now;
            var w = new List<(QuestKind k, double weight)>();
            var dayEnd = DayEnd(now);
            double left = (DayStart(now).AddDays(1) - now).TotalMinutes;
            // needs：做它要多少分钟。零点前来不及的不出，不留到第二天
            void Add(QuestKind k, double weight, double needs)
            {
                if (weight <= 0 || needs > left || !cfg.Allows(k)) return;
                if (recent != null && recent.Take(3).Contains(k)) weight *= 0.15;   // 最近出过的少出
                if (taste != null) weight *= taste(k);
                w.Add((k, weight));
            }
            bool night = Night(now);
            bool sitLong = ctx.SittingMinutes >= cfg.WalkAfterMinutes;
            if (daily)
            {
                foreach (var k in DailyKinds(ctx.MusicSense)) Add(k, k == QuestKind.Music ? 0.8 : 1, DailyNeeds);
            }
            else
            {
                if (night && !ctx.SleepAskedTonight) Add(QuestKind.Sleep, 8, 30);
                Add(QuestKind.Pat, ctx.Morale < 45 ? 2.5 : 1.2, 10);   // 心情低：多讨摸
                Add(QuestKind.Hold, 0.8, 15);
                Add(QuestKind.Chat, ctx.Morale < 45 ? 1.5 : 1, 30);
                Add(QuestKind.Ask, 0.9, 30);
                if (ctx.MusicSense && !night) Add(QuestKind.Music, 0.6, 40);
                // 她管你：坐久了让他起来走走、去喝水（深夜不催这些，深夜只催睡觉）
                if (!night && sitLong) Add(QuestKind.Walk, 3, 40);
                if (!night && now.Hour >= 8) Add(QuestKind.Water, ctx.SittingMinutes >= 90 ? 1 : 0.5, 20);
            }
            if (w.Count == 0) return null;
            double r = rng.NextDouble() * w.Sum(x => x.weight);
            var kind = w[w.Count - 1].k;
            foreach (var (k, weight) in w) { if (r < weight) { kind = k; break; } r -= weight; }

            var q = new Quest { Kind = kind, Daily = daily, IssuedAt = now };
            switch (kind)
            {
                case QuestKind.Pat:
                    q.Target = daily ? rng.Next(8, 16) : rng.Next(2, 5);
                    q.Deadline = daily ? dayEnd : now.AddMinutes(10);
                    break;
                case QuestKind.Hold:
                    q.Target = 1;
                    q.Deadline = now.AddMinutes(15);
                    break;
                case QuestKind.Feed:
                    q.Param = new[] { "Snack", "Drink", "Meal" }[rng.Next(3)];
                    q.Target = 1;
                    q.Deadline = dayEnd;
                    break;
                case QuestKind.Chat:
                    q.Target = daily ? rng.Next(5, 11) : rng.Next(2, 4);
                    q.Deadline = daily ? dayEnd : now.AddMinutes(30);
                    break;
                case QuestKind.Music:
                    q.Target = daily ? rng.Next(2, 5) * 5 : 5;   // 分钟
                    q.Deadline = daily ? dayEnd : now.AddMinutes(40);
                    break;
                case QuestKind.Sleep:
                {
                    // 截止：零点前是 23:30 / 24:00，过了零点是 00:30 / 01:00 / 01:30，挑离现在至少一小时的；都不够就 24:00，过了零点是一小时后
                    bool late = now.Hour < 4;
                    var midnight = DayStart(now).AddDays(late ? 0 : 1);   // 今晚那个零点
                    var cands = (late ? new[] { 30, 60, 90 } : new[] { -30, 0 }).Select(m => midnight.AddMinutes(m)).Where(t => t >= now.AddMinutes(60)).ToList();
                    var dl = cands.Count > 0 ? cands[rng.Next(cands.Count)] : late ? now.AddMinutes(60) : midnight;
                    q.Deadline = dl;
                    q.Param = !late && dl == midnight ? "24:00" : dl.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
                    q.Target = 1;
                    break;
                }
                case QuestKind.Ask:
                {
                    var keys = QuestText.AskKeys;
                    q.Param = keys[rng.Next(keys.Length)];
                    q.Target = 1;
                    q.Deadline = daily ? dayEnd : now.AddMinutes(30);
                    break;
                }
                case QuestKind.Water:
                    q.Target = 1;
                    q.Deadline = now.AddMinutes(20);
                    break;
                case QuestKind.Walk:
                    q.Target = 5;   // 离开电脑 5 分钟
                    q.Param = Math.Max(1, Math.Round(ctx.SittingMinutes / 60, 1)).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);   // 坐了几小时
                    q.Deadline = now.AddMinutes(40);
                    break;
            }
            if (q.Deadline > dayEnd) q.Deadline = dayEnd;
            return q;
        }
    }
}
