using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;
using LolisChat.Kernel.Time;

namespace LolisChat.Features.Memory
{
    /// <summary>
    /// 闪回：他说的话跟某条记忆很像时，不等她自己去 recall，直接把那条附进这一轮实况（人听到相关的词，记忆自己就冒出来）。
    /// 本地按「相邻两个汉字」重合算相似度（至少 4 处且占他这句 35%，长句重合 6 处以上也算），不调接口；命中的记一次使用，让升降层真的转起来。
    /// 核心层已经全文在 system 里，不参与。同一条几小时内不重复闪。
    /// </summary>
    public static class Flashback
    {
        public const int MinShared = 4;
        public const double MinScore = 0.35;
        /// <summary>长句里比例会被摊薄：重合到这么多处就不看比例（真实发言上测过，不多出误闪）。</summary>
        public const int LongShared = 6;
        public const double CooldownHours = 6;

        // 太常见、不说明内容的两字组合
        private static readonly HashSet<string> Stop = new HashSet<string>
        {
            "主人", "这个", "那个", "什么", "怎么", "我们", "你们", "他们", "一下", "没有", "就是", "可以", "还是", "因为", "所以",
            "然后", "现在", "今天", "时候", "一个", "不是", "知道", "觉得", "感觉", "真的", "这样", "那样", "已经", "还有", "有点",
            "人家", "喵喵", "哈哈", "嗯嗯", "好的", "是不", "不会", "要不", "一点", "这么", "那么", "怎样", "为什", "么样",
        };

        public static HashSet<string> Bigrams(string s) => TextPairs.Of(s, Stop.Contains);

        /// <summary>他这句话的两字组合有多少能在那条记忆里找到：返回（重合个数，重合占他这句的比例）。</summary>
        public static (int shared, double score) Score(HashSet<string> query, HashSet<string> entry)
        {
            if (query.Count == 0) return (0, 0);
            int n = query.Count(entry.Contains);
            return (n, (double)n / query.Count);
        }

        /// <summary>挑最像的一条（常用层和档案，不含核心），够不上门槛或都在冷却里就返回 null。</summary>
        public static MemoryEntry Pick(IEnumerable<MemoryEntry> live, string userText, DateTime now)
        {
            var q = Bigrams(userText);
            if (q.Count < MinShared) return null;
            MemoryEntry best = null; double bestScore = 0;
            foreach (var e in live)
            {
                if (e.Tier == MemoryTier.Core) continue;
                if (e.LastUsed != null && Later.Within(e.LastUsed.Value, now, TimeSpan.FromHours(CooldownHours))) continue;
                var (shared, score) = Score(q, Bigrams(e.Content + " " + e.Summary + " " + e.Topic));
                if (!((shared >= MinShared && score >= MinScore) || shared >= LongShared)) continue;
                if (score > bestScore) { best = e; bestScore = score; }
            }
            return best;
        }

        public static string Fragment(MemoryEntry e)
        {
            if (e == null) return null;
            return $"脑子里闪过一条记忆 #{e.Id}：{Txt.Brief(e.Content, 120)}（用得上就自然带出来，用不上别硬提）";
        }
    }
}
