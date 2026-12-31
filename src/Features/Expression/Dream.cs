#nullable enable
using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Expression
{
    [SettingsSection("dream", "她的生活", "梦", Summary = "根据当天的事编一个短梦，第二天可能会和你提起。每天消耗一次小请求。", Order = 1.7)]
    public sealed class DreamConfig
    {
        [Setting("做梦", Switch = true, Costs = true)]
        public bool Enabled { get; set; } = true;
        // 最晚 3 点：早上 4 点算新的一天，4 点以后做的梦就不知道算哪天的了（旧设置里的 4～6 会按 3 点算）
        [Setting("几点做梦", Unit = "点", Min = 0, Max = 3, Level = SettingLevel.Tune, Hint = "睡着了才做，最晚 3 点")]
        public int Hour { get; set; } = 3;
    }

    /// <summary>她做过的梦（存盘）。</summary>
    public sealed class DreamState
    {
        /// <summary>梦的是哪一天的事（按早上 4 点分天）。</summary>
        public string Day { get; set; } = "";
        public string? Text { get; set; }
        public DateTime At { get; set; }
        /// <summary>第二天在实况里提过她了。</summary>
        public bool Told { get; set; }
        /// <summary>自动做梦试过的那天（发请求前就记下：没做成、她没出声也不再试，一天最多一次请求）。</summary>
        public string Tried { get; set; } = "";
    }

    /// <summary>
    /// 梦：那天的事挑几件当素材，让她用第一人称编一个两三句的梦；第二天醒来到下午之前，实况里提她一句（提一次就算）。纯逻辑。
    /// </summary>
    public static class Dream
    {
        /// <summary>这一拍该不该自动做梦：开着、夜里 hour 点到早上 4 点之间、那天还没试过、她睡着了。</summary>
        public static bool Due(DreamConfig cfg, DreamState s, DateTime now, bool sleeping)
        {
            if (!cfg.Enabled || now.Hour < cfg.Hour || now.Hour >= DayTimeline.DayStartHour) return false;
            string day = DayTimeline.DayOf(now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return sleeping && Available(s, day);
        }

        // 日期只往后走，免得回拨覆盖了最近一次，校回去又发一遍。
        private static bool Available(DreamState s, string day) => Earlier(s.Day, day) && Earlier(s.Tried, day);

        private static bool Earlier(string previous, string day) =>
            !DateTime.TryParseExact(previous, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
            || string.CompareOrdinal(previous, day) < 0;

        internal static bool TryReserve(DreamState s, string day, Func<bool> save)
        {
            if (!Available(s, day)) return false;
            string previous = s.Tried;
            s.Tried = day;
            if (save()) return true;
            s.Tried = previous;
            return false;
        }

        /// <summary>做梦的素材：那天时间线上的几件事（她做了什么、委托、画画、心气），最多 8 件；他来聊过天也算一件。没东西返回空串。</summary>
        public static string Facts(IReadOnlyList<DayItem> items, int chats)
        {
            var picks = items.Where(i => i.Kind is DayKind.Life or DayKind.Up or DayKind.Down or DayKind.Paint or DayKind.Research or DayKind.Mood)
                .Select(i => i.Text.Length > 30 ? i.Text.Substring(0, 30) : i.Text)
                .Distinct().ToList();
            if (picks.Count > 8) picks = picks.Where((_, i) => i % (picks.Count / 8 + 1) == 0).Take(8).ToList();
            if (chats > 0) picks.Insert(0, $"他来跟你聊了 {chats} 句");
            return string.Join("；", picks);
        }

        public static string Instruction(string facts) =>
            $"你睡着了，做了一个很短的梦，素材来自今天的事：{facts}。用第一人称写这个梦，两三句，像梦一样有点跳跃、有点奇怪，不超过 80 个字。";

        /// <summary>
        /// 第二天醒来到 14 点之前，实况里提她一句：「你昨晚梦见：…（想说就顺口提一句）」。只提一次（调了就当提过了）。
        /// today 是今天的日期（按早上 4 点分天）。
        /// </summary>
        public static string? Fragment(DreamState? s, DateTime now, DateTime today)
        {
            if (s?.Text == null || s.Told || now.Hour >= 14) return null;
            if (!DateTime.TryParseExact(s.Day, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var day) || day.Date.AddDays(1) != today.Date) return null;
            s.Told = true;
            return $"你昨晚梦见：{s.Text}（想说就顺口提一句，不想说就算了）";
        }
    }
}
