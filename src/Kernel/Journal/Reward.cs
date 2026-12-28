#nullable enable
using System.Collections.Generic;
using System.Globalization;

namespace LolisChat.Kernel.Journal
{
    /// <summary>
    /// 事件簿里的「奖励」。一个领域做成了一件事（委托完成、贴贴、心愿成真……），在记下这件事时顺手写上该给什么，
    /// 别的领域订事件簿、各管各的：陪伴管心气，表现管爱心和动作，记忆管记一条。领域之间就不用互相直接调用。
    /// 写在 <see cref="JournalEntry.Data"/> 里，有哪项做哪项；没写奖励的事件 <see cref="From"/> 返回 null。
    /// </summary>
    public sealed class Reward
    {
        public const string MoraleKey = "reward.morale", TreatKey = "reward.treat", WhyKey = "reward.why", HeartsKey = "reward.hearts",
            MoodKey = "reward.mood", RememberKey = "reward.remember", SummaryKey = "reward.summary", TopicKey = "reward.topic", LevelKey = "reward.level";

        /// <summary>心气：正的是奖励，负的是失望（软扣分，扣不到底）。</summary>
        public double Morale { get; init; }
        /// <summary>心愿成真那种大奖励：心气按「心愿成真」那一档加（这时不看 <see cref="Morale"/>）。</summary>
        public bool Treat { get; init; }
        /// <summary>这个心愿有多难得，0~1：越难得心气加得越多，1 = 加满。</summary>
        public double Level { get; init; }
        /// <summary>心气变化记的原因（「委托完成」）；不写就用事件的文字。</summary>
        public string? Why { get; init; }
        /// <summary>冒几颗爱心。</summary>
        public int Hearts { get; init; }
        /// <summary>做一个动作（「比心」……）。</summary>
        public string? Mood { get; init; }
        /// <summary>记一条常用记忆（事件类）：全文、摘要、主题。</summary>
        public string? Remember { get; init; }
        public string? RememberSummary { get; init; }
        public string? RememberTopic { get; init; }

        /// <summary>写进事件的 Data（给了 into 就加在它上面）。</summary>
        public Dictionary<string, string> ToData(Dictionary<string, string>? into = null)
        {
            var d = into ?? new Dictionary<string, string>();
            if (Morale != 0) d[MoraleKey] = Morale.ToString(CultureInfo.InvariantCulture);
            if (Treat) d[TreatKey] = "1";
            if (Level > 0) d[LevelKey] = Level.ToString("0.###", CultureInfo.InvariantCulture);
            if (!string.IsNullOrEmpty(Why)) d[WhyKey] = Why!;
            if (Hearts > 0) d[HeartsKey] = Hearts.ToString(CultureInfo.InvariantCulture);
            if (!string.IsNullOrEmpty(Mood)) d[MoodKey] = Mood!;
            if (!string.IsNullOrEmpty(Remember))
            {
                d[RememberKey] = Remember!;
                if (!string.IsNullOrEmpty(RememberSummary)) d[SummaryKey] = RememberSummary!;
                if (!string.IsNullOrEmpty(RememberTopic)) d[TopicKey] = RememberTopic!;
            }
            return d;
        }

        /// <summary>从事件里读出奖励；没写奖励的（大多数事件）返回 null。</summary>
        public static Reward? From(JournalEntry? e)
        {
            if (e?.Data == null) return null;
            double.TryParse(e.Get(MoraleKey), NumberStyles.Float, CultureInfo.InvariantCulture, out double morale);
            double.TryParse(e.Get(LevelKey), NumberStyles.Float, CultureInfo.InvariantCulture, out double level);
            int.TryParse(e.Get(HeartsKey), NumberStyles.Integer, CultureInfo.InvariantCulture, out int hearts);
            var r = new Reward
            {
                Morale = morale, Treat = e.Get(TreatKey) == "1", Level = level, Why = e.Get(WhyKey), Hearts = hearts, Mood = e.Get(MoodKey),
                Remember = e.Get(RememberKey), RememberSummary = e.Get(SummaryKey), RememberTopic = e.Get(TopicKey),
            };
            return r.Morale != 0 || r.Treat || r.Hearts > 0 || r.Mood != null || r.Remember != null ? r : null;
        }
    }
}
