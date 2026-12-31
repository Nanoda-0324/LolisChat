#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace LolisChat.Features.Bond
{
    /// <summary>「委托与心愿」里一件事的样子：能做的、完成的、没完成的、还没出的。按这个先后排。</summary>
    public enum TodayMark { Open, Done, Missed, Waiting }

    /// <summary>
    /// 「委托与心愿」里的一行。Tag：今日委托（小委托不标）；Side：右边那几个字（剩余时间、几点完成的）；How：怎么算完成；
    /// Progress、Share：做到哪了（「3/8」、0~1），只要一次的没有；Reward：奖励。
    /// </summary>
    public sealed record TodayRow(TodayMark Mark, string Title, string Side = "", string Tag = "", string How = "", string Progress = "", double Share = 0, string Reward = "");

    /// <summary>
    /// 聊天页顶上「委托与心愿」点开看的那一张：今天的委托、她的心愿，各自的奖励和剩余时间。纯逻辑，只管写什么，不管怎么画。
    /// 奖励写的是规则里的数（心气高的时候实际涨得少一些）。
    /// </summary>
    public static class TodayBoard
    {
        /// <param name="today"><see cref="QuestBook.Today"/>。</param>
        /// <param name="streak">今日委托连着完成几天了（<see cref="QuestBook.CurrentStreak"/>）。</param>
        /// <param name="waiting">今日委托还没出时写的那句；null = 不会出（开关关着）。</param>
        /// <param name="mood">心气开着没有：关了不写心气那份。</param>
        public static IReadOnlyList<TodayRow> Quests(IReadOnlyList<Quest> today, int streak, DateTime now, QuestConfig cfg, string? waiting, bool mood = true, HashSet<string>? smallPrizes = null)
        {
            var rows = new List<TodayRow>();
            if (waiting != null && !today.Any(q => q.Daily)) rows.Add(new TodayRow(TodayMark.Waiting, waiting, Tag: DailyTag));
            // 小委托的星糖一天只给前几件：先完成的先占
            var paid = smallPrizes ?? today.Where(q => !q.Daily && q.Done).OrderBy(q => q.DoneAt).Take(Stars.SmallPerDay).Select(q => q.Id).ToHashSet();
            foreach (var q in today)
            {
                var mark = QuestText.Mark(q, now);
                bool stars = q.Daily || (q.Done ? paid.Contains(q.Id) : paid.Count < Stars.SmallPerDay);
                rows.Add(new TodayRow(mark, QuestText.Title(q),
                    Side: mark switch { TodayMark.Done => Clock(q.DoneAt!.Value) + " 完成", TodayMark.Missed => "未完成", _ => "剩余 " + QuestText.Span(q.Deadline - now) },
                    Tag: q.Daily ? DailyTag : "",
                    How: mark == TodayMark.Open ? QuestText.How(q) : "",
                    Progress: mark == TodayMark.Done ? "" : QuestText.Progress(q),
                    Share: mark == TodayMark.Done || q.Target <= 0 ? 0 : Math.Clamp(q.Progress / q.Target, 0, 1),
                    Reward: mark == TodayMark.Missed ? "" : Prize(q, cfg, stars, streak, mood)));
            }
            return rows;
        }

        public const string DailyTag = "今日委托";

        /// <summary>今天没有今日委托时写什么。null = 今日委托关着。</summary>
        /// <param name="asked">对话模式是「被动应答」：她不出委托。</param>
        public static string? Waiting(DateTime now, QuestConfig cfg, bool asked, bool music = true) =>
            !cfg.Daily ? null
            : asked ? "被动应答模式下不派发"
            : !QuestGen.DailyKinds(music).Any(cfg.Allows) ? "今日不再派发"
            : now.Hour < cfg.DailyFromHour ? $"{cfg.DailyFromHour}:00 后派发"
            : (QuestGen.DayStart(now).AddDays(1) - now).TotalMinutes < QuestGen.DailyNeeds ? "今日不再派发"
            : "即将派发";

        private static string Prize(Quest q, QuestConfig cfg, bool stars, int streak, bool mood)
        {
            var got = new List<string>();
            if (mood) got.Add(q.Done ? "心气" : Num($"心气 +{QuestBook.DoneReward(q).Morale:0}")   // 做完的实际涨了多少看聊天里那条小标签，这里不报规则里的数
                + (q.Daily && cfg.Cuddle && q.Kind != QuestKind.Sleep && !q.Done ? Num($"（完成后摸头再 +{QuestBook.CuddleReward.Morale:0}）") : ""));
            if (cfg.Shop && stars)
            {
                int n = q.Daily ? Stars.Daily : Stars.Small, days = q.Done ? streak : streak + 1;
                if (q.Daily && days > 0 && days % 7 == 0) n += Stars.Week;   // 连着第 7、14 天的那份
                got.Add(Num($"星糖 +{n}"));
            }
            got.Add("贴纸 +1");
            return string.Join(" · ", got);
        }

        /// <summary>她的心愿那一行；没有心愿、开关关着是 null。</summary>
        /// <param name="gain">实现心愿心气至少加多少；null = 心气关着。steady：之后稳住几小时（0 = 没有）。</param>
        public static TodayRow? Wish(Wishlist.State w, DateTime now, double money, double level, double? gain, double steady, bool shop)
        {
            if (!string.IsNullOrEmpty(w.LastFulfilled) && w.FulfilledAt.Date == now.Date)
                return new TodayRow(TodayMark.Done, w.LastFulfilled, Clock(w.FulfilledAt) + " 实现");
            if (string.IsNullOrEmpty(w.Name)) return null;
            var got = new List<string>();
            var left = Wishlist.Until(w) - now;
            if (left > TimeSpan.Zero && gain is { } more) got.Add((level >= 1 ? "心气加满" : Num($"心气 +{more:0} 起")) + (steady > 0 ? Num($"（稳定 {steady * (1 + level):0} 小时）") : ""));
            if (left > TimeSpan.Zero && shop) got.Add(Num($"星糖 +{Stars.Wish(level)}"));
            return new TodayRow(TodayMark.Open, w.Name,
                Side: left <= TimeSpan.Zero ? "即将更换" : left.TotalHours < 24 ? "剩余 " + QuestText.Span(left) : Num($"剩余 {Math.Ceiling(left.TotalDays):0} 天"),
                How: Num($"{(w.Type == "Gift" ? "礼物" : "食物")} · {w.Price:0} 金币（") + (money >= w.Price ? "余额足够）" : Num($"还差 {Math.Ceiling(w.Price - money):0}）")),
                Reward: string.Join(" · ", got));
        }

        private static string Clock(DateTime t) => t.ToString("HH:mm", CultureInfo.InvariantCulture);
        private static string Num(FormattableString s) => Core.Num.Format(s);
    }
}
