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
        /// <summary>「今天」从凌晨 4 点算起（夜猫子过了零点还算前一天）。</summary>
        public static DateTime DayStart(DateTime now) => (now.Hour < 4 ? now.Date.AddDays(-1) : now.Date).AddHours(4);
        public static string DayKey(DateTime now) => DayStart(now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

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

        /// <param name="taste">每种再乘多少（<see cref="Taste"/>）；null = 不管他爱做哪种。</param>
        public static Quest Pick(bool daily, QuestContext ctx, Random rng, IList<QuestKind> recent, QuestConfig cfg, Func<QuestKind, double> taste = null)
        {
            var now = ctx.Now;
            var w = new List<(QuestKind k, double weight)>();
            void Add(QuestKind k, double weight)
            {
                if (weight <= 0 || !cfg.Allows(k)) return;
                if (recent != null && recent.Take(3).Contains(k)) weight *= 0.15;   // 最近出过的少出
                if (taste != null) weight *= taste(k);
                w.Add((k, weight));
            }
            bool night = Night(now);
            bool sitLong = ctx.SittingMinutes >= cfg.WalkAfterMinutes;
            if (daily)
            {
                Add(QuestKind.Pat, 1);
                Add(QuestKind.Feed, 1);
                Add(QuestKind.Chat, 1);
                Add(QuestKind.Ask, 1);
                if (ctx.MusicSense) Add(QuestKind.Music, 0.8);
            }
            else
            {
                if (night && !ctx.SleepAskedTonight) Add(QuestKind.Sleep, 8);
                Add(QuestKind.Pat, ctx.Morale < 45 ? 2.5 : 1.2);   // 心情低：多讨摸
                Add(QuestKind.Hold, 0.8);
                Add(QuestKind.Chat, ctx.Morale < 45 ? 1.5 : 1);
                Add(QuestKind.Ask, 0.9);
                if (ctx.MusicSense && !night) Add(QuestKind.Music, 0.6);
                // 她管你：坐久了让他起来走走、去喝水（深夜不催这些，深夜只催睡觉）
                if (!night && sitLong) Add(QuestKind.Walk, 3);
                if (!night && now.Hour >= 8) Add(QuestKind.Water, ctx.SittingMinutes >= 90 ? 1 : 0.5);
            }
            if (w.Count == 0) return null;
            double r = rng.NextDouble() * w.Sum(x => x.weight);
            var kind = w[w.Count - 1].k;
            foreach (var (k, weight) in w) { if (r < weight) { kind = k; break; } r -= weight; }

            var q = new Quest { Kind = kind, Daily = daily, IssuedAt = now };
            var endOfDay = DayStart(now).AddDays(1);
            switch (kind)
            {
                case QuestKind.Pat:
                    q.Target = daily ? rng.Next(8, 16) : rng.Next(2, 5);
                    q.Deadline = daily ? endOfDay : now.AddMinutes(10);
                    break;
                case QuestKind.Hold:
                    q.Target = 1;
                    q.Deadline = now.AddMinutes(15);
                    break;
                case QuestKind.Feed:
                    q.Param = new[] { "Snack", "Drink", "Meal" }[rng.Next(3)];
                    q.Target = 1;
                    q.Deadline = endOfDay;
                    break;
                case QuestKind.Chat:
                    q.Target = daily ? rng.Next(5, 11) : rng.Next(2, 4);
                    q.Deadline = daily ? endOfDay : now.AddMinutes(30);
                    break;
                case QuestKind.Music:
                    q.Target = daily ? rng.Next(2, 5) * 5 : 5;   // 分钟
                    q.Deadline = daily ? endOfDay : now.AddMinutes(40);
                    break;
                case QuestKind.Sleep:
                {
                    // 截止：00:30 / 01:00 / 01:30 里离现在至少一小时的那个
                    var midnight = now.Hour < 4 ? now.Date : now.Date.AddDays(1);   // 今晚那个零点
                    var cands = new[] { 30, 60, 90 }.Select(m => midnight.AddMinutes(m)).Where(t => t >= now.AddMinutes(60)).ToList();
                    var dl = cands.Count > 0 ? cands[rng.Next(cands.Count)] : now.AddMinutes(60);
                    q.Deadline = dl;
                    q.Param = dl.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
                    q.Target = 1;
                    break;
                }
                case QuestKind.Ask:
                {
                    var keys = QuestText.AskKeys;
                    q.Param = keys[rng.Next(keys.Length)];
                    q.Target = 1;
                    q.Deadline = daily ? endOfDay : now.AddMinutes(30);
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
            return q;
        }
    }
}
