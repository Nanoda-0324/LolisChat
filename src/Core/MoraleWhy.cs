#nullable enable
using System.Collections.Generic;

namespace LolisChat.Core
{
    /// <summary>
    /// 心气因为什么动了，说法都在这里：记的人、飘字的人、写进聊天记录的人用的是同一份字，改一处就都改了。
    /// 加一种：加一个常量，在 <see cref="Written"/> 里写上聊天记录里的说法（书面一点）。
    /// 新的一种要和别的（数值、好感）飘在同一块里，再到表现领域的 FloatFrom 里归好。
    /// </summary>
    public static class MoraleWhy
    {
        public const string Pat = "摸摸头", Body = "摸摸", Raised = "被拎起来";
        public const string HighFive = "击掌", Hug = "抱抱", Pinky = "拉钩";
        public const string Fed = "喂了她", Gift = "送了礼物", Wish = "心愿成真";
        public const string QuestDone = "委托完成", QuestGone = "委托过期", Cuddle = "贴贴", Milestone = "里程碑";
        public const string Talk = "聊天", Praised = "被夸了", Scolded = "被凶了", Answered = "回了她", AnsweredLate = "晚回也算回", Ignored = "被晾着";
        public const string Soothed = "被哄了", Lonely = "好几天没人理";
        public const string Together = "一起玩";
        public const string HighScore = "高分", LowScore = "低分";

        /// <summary>他说话的口气（<see cref="ToneTag"/>）算哪一种；都不是就是平常聊天。</summary>
        public static string Of(string? tone) => tone switch { ToneTag.Scold => Scolded, ToneTag.Soothe => Soothed, ToneTag.Praise => Praised, _ => Talk };

        /// <summary>全部说法 → 聊天记录里的写法。</summary>
        public static IReadOnlyDictionary<string, string> Written { get; } = new Dictionary<string, string>
        {
            [Pat] = "摸头", [Body] = "摸身体", [Raised] = "拎起",
            [HighFive] = "击掌", [Hug] = "拥抱", [Pinky] = "拉钩",
            [Fed] = "投喂", [Gift] = "送礼", [Wish] = "心愿达成",
            [QuestDone] = "委托完成", [QuestGone] = "委托过期", [Cuddle] = "贴贴成功", [Milestone] = "里程碑达成",
            [Talk] = "聊天", [Praised] = "称赞", [Scolded] = "责备", [Answered] = "回应", [AnsweredLate] = "回应（较晚）", [Ignored] = "未回应",
            [Soothed] = "安抚", [Lonely] = "数日未理会",
            [Together] = "一起玩",
            [HighScore] = "评分偏高", [LowScore] = "评分偏低",
        };

        /// <summary>聊天记录里的写法；不认得的（别的 mod 加的）原样。</summary>
        public static string Formal(string why) => Written.TryGetValue(why, out var s) ? s : why;
    }
}
