using System;
using System.Collections.Generic;
using System.Linq;

namespace LolisChat.Features.Bond
{
    /// <summary>委托怎么说：显示用的短标题、给她看的说明、进度。</summary>
    public static class QuestText
    {
        public static string FoodWord(string type) => type switch
        {
            "Drink" => "喝的",
            "Snack" => "零食",
            "Meal" => "正餐",
            "Gift" => "礼物",
            _ => "吃的",
        };

        /// <summary>「聊点特别的」的题目：键 → （短标题，给她看的说明）。她自己判定做没做到。</summary>
        private static readonly Dictionary<string, (string title, string brief)> AskTopics = new Dictionary<string, (string, string)>
        {
            ["joke"] = ("讲个笑话", "给你讲个笑话（冷笑话也算）"),
            ["happy"] = ("说件开心事", "跟你说一件他最近开心的事"),
            ["word"] = ("教我一个新词", "教你一个新词、或者一个冷知识"),
            ["praise"] = ("夸夸我", "认真地夸你几句（敷衍的不算）"),
            ["nickname"] = ("给我起个外号", "给你起一个新外号（你喜欢才算）"),
            ["busy"] = ("说说在忙啥", "跟你讲讲他今天在忙什么"),
            ["song"] = ("推荐一首歌", "给你推荐一首他喜欢的歌，说说为什么喜欢"),
        };
        public static readonly string[] AskKeys = AskTopics.Keys.ToArray();

        /// <summary>某类委托的名字（贴纸、小纸条用）：「摸摸头」「聊点特别的」。</summary>
        public static string KindName(QuestKind k) => k switch
        {
            QuestKind.Pat => "摸摸头",
            QuestKind.Hold => "抱抱",
            QuestKind.Feed => "投喂",
            QuestKind.Chat => "陪聊",
            QuestKind.Music => "一起听歌",
            QuestKind.Sleep => "早点睡",
            QuestKind.Ask => "聊点特别的",
            QuestKind.Water => "喝水",
            QuestKind.Walk => "起来走走",
            _ => k.ToString(),
        };

        /// <summary>短标题（聊天记录、小标签）：「摸摸头 ×5」「陪聊 8 句」「投喂：零食」。</summary>
        public static string Title(Quest q) => q.Kind switch
        {
            QuestKind.Pat => $"摸摸头 ×{q.Target}",
            QuestKind.Hold => "抱起来一次",
            QuestKind.Feed => "投喂：" + FoodWord(q.Param),
            QuestKind.Chat => $"陪聊 {q.Target} 句",
            QuestKind.Music => $"一起听歌 {q.Target} 分钟",
            QuestKind.Sleep => $"{q.Param} 前睡觉",
            QuestKind.Ask => q.Param != null && AskTopics.TryGetValue(q.Param, out var a) ? a.title : "聊点特别的",
            QuestKind.Water => "去喝杯水",
            QuestKind.Walk => $"起来走走 {q.Target} 分钟",
            _ => q.Kind.ToString(),
        };

        /// <summary>给她看的：这个委托要他做什么（她用自己的话说出来）。</summary>
        public static string Brief(Quest q) => q.Kind switch
        {
            QuestKind.Pat => q.Daily ? $"今天之内摸摸你的头（或身体）{q.Target} 下" : $"{Minutes(q)} 分钟内摸摸你的头 {q.Target} 下",
            QuestKind.Hold => $"{Minutes(q)} 分钟内把你抱起来（拎起来）一次",
            QuestKind.Feed => $"今天喂你一样{FoodWord(q.Param)}（VPet 商店里买，吃到就算）",
            QuestKind.Chat => q.Daily ? $"今天陪你聊满 {q.Target} 句" : $"{Minutes(q)} 分钟内跟你说 {q.Target} 句话",
            QuestKind.Music => q.Daily ? $"今天放歌陪你一起听，累计 {q.Target} 分钟" : $"{Minutes(q)} 分钟内放首歌陪你听 {q.Target} 分钟",
            QuestKind.Sleep => $"今晚 {q.Param} 之前睡觉（熄屏或离开电脑就算）",
            QuestKind.Ask => (q.Daily ? "今天之内" : $"{Minutes(q)} 分钟内")
                + (q.Param != null && AskTopics.TryGetValue(q.Param, out var a) ? a.brief : "跟你聊点特别的"),
            QuestKind.Water => $"他该喝水了：让他去喝杯水，喝完回来跟你说一声（{Minutes(q)} 分钟内）",
            QuestKind.Walk => $"他已经连着在电脑前坐了 {q.Param} 小时：让他起来走走，离开电脑 {q.Target} 分钟（{Minutes(q)} 分钟内）",
            _ => Title(q),
        };

        /// <summary>她开口提、他做到了以后说的那句用的：只有想要什么，没有次数、时长和怎么才算（写了她就照着念）。</summary>
        public static string Wish(Quest q) => q.Kind switch
        {
            QuestKind.Pat => "他摸摸你的头",
            QuestKind.Hold => "他抱你一下",
            QuestKind.Feed => $"他喂你一样{FoodWord(q.Param)}",
            QuestKind.Chat => "他陪你说说话",
            QuestKind.Music => "他放首歌，陪你一起听",
            QuestKind.Sleep => $"他今晚 {q.Param} 前就去睡",
            QuestKind.Ask => "他" + (q.Param != null && AskTopics.TryGetValue(q.Param, out var a) ? a.brief : "跟你聊点特别的"),
            QuestKind.Water => "他去喝杯水",
            QuestKind.Walk => $"他起来走走（在电脑前连着坐了 {q.Param} 小时）",
            _ => Title(q),
        };

        private static int Minutes(Quest q) => (int)Math.Round((q.Deadline - q.IssuedAt).TotalMinutes);

        /// <summary>进度：「3/5」「12/20 分钟」；只要一次的不写进度。</summary>
        public static string Progress(Quest q)
        {
            if (q.Target <= 1 || q.Kind == QuestKind.Walk) return "";
            string unit = q.Kind == QuestKind.Music ? " 分钟" : "";
            return $"{Math.Min(q.Target, (int)Math.Floor(q.Progress))}/{q.Target}{unit}";
        }

        /// <summary>剩多少时间：「还剩 12 分钟」「今天」「01:00 前」。</summary>
        public static string Left(Quest q, DateTime now)
        {
            if (q.Kind == QuestKind.Sleep) return q.Param + " 前";
            if (q.Daily) return "今天";
            int m = Math.Max(0, (int)Math.Ceiling((q.Deadline - now).TotalMinutes));
            return $"还剩 {m} 分钟";
        }

        /// <summary>聊天记录顶栏那行：「摸摸头 ×5 · 3/5 · 还剩 8 分钟」。</summary>
        public static string Line(Quest q, DateTime now)
        {
            string p = Progress(q);
            return Title(q) + (p.Length > 0 ? " · " + p : "") + " · " + Left(q, now);
        }
    }
}
