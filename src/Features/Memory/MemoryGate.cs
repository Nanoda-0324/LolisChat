using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using LolisChat.Core;

namespace LolisChat.Features.Memory
{
    /// <summary>
    /// remember 写入前的把关：记忆里只放"关于他、关于你们之间发生过的事、查得到的资料"。
    /// 拒收（并告诉她该去哪）：
    ///   · 自己的说话方式 / 搭话规矩 —— 那归人设和发言本，记进核心会跟人设打架
    ///   · 自己的内务（整理了记忆、归档了、重启了）
    ///   · 没头没尾的一时状态（他正在看 xx）
    ///   · 和已有条目几乎一样的（让她带 replaces 去更新）
    ///   · 核心层写满了
    /// 自动修正（不拒收）：常用层补日期、摘要截到 30 字。新主题照收，但把现有主题列给她，免得主题越分越碎。
    /// </summary>
    public static class MemoryGate
    {
        public const int SummaryMax = 30;
        public const int ContentMax = 300;     // 核心 / 常用；档案不限
        public const double DuplicateRatio = 0.6;

        private static readonly HashSet<string> StyleTopics = new HashSet<string> { "说话方式", "规矩", "主动搭话", "发言蒸馏", "打分反馈", "口癖", "语气" };
        private static readonly Regex StyleRule = new Regex(
            @"(以后|下次|今后|往后|别再|不要再|不许|少用|多用|要记得).{0,12}(说话|语气|口癖|开口|搭话|措辞|句式|嘟囔|撒娇|卖萌|省略号|句尾|回话|自称)|(说话|语气|口癖|搭话|措辞|句式)(要|别|得|该|不能)");
        private static readonly Regex Chores = new Regex(@"^(我)?(刚|刚刚|已经|已)?(把)?(记忆|记下|整理|归档|重启|部署|升降层|写日志|写了日记)");
        private static readonly Regex Transient = new Regex(@"(正在|这会儿|此刻|现在在|刚刚在)");
        private static readonly Regex HasDate = new Regex(@"(\d{1,2}-\d{1,2})|(\d{1,2}月\d{1,2}[日号])|(\d{4}[-/年])");

        /// <summary>返回拒收理由（给她看）；null = 收。content / summary 可能被就地修正。</summary>
        public static string Check(IEnumerable<MemoryEntry> live, string tier, ref string content, ref string summary, string topic, int replaces,
            int coreLimit, DateTime now)
        {
            content = (content ?? "").Trim();
            var all = live.ToList();

            if (topic != null && StyleTopics.Contains(topic.Trim()) || StyleRule.IsMatch(content))
                return "没记：这是你自己的说话方式/搭话规矩，归人设和发言本管，不进记忆（记进来会跟人设打架）。真觉得人设该改，跟他说一声。";
            if (Chores.IsMatch(content))
                return "没记：这是你自己的内务，不用记。";
            if (!HasDate.IsMatch(content) && Transient.IsMatch(content) && content.Length < 40)
                return "没记：一时的状态，过去就过去了。要是值得记，写清哪天、发生了什么。";

            if (tier != MemoryTier.Archive && content.Length > ContentMax)
                return $"没记：{content.Length} 字太长了（核心/常用 {ContentMax} 字内）。拆成几条，或者细节记进 archive。";

            if (replaces <= 0)
            {
                string c = content;
                var dup = all.Where(e => e.Type != "diary")
                    .Select(e => (e, r: Similarity(e.Content, c)))
                    .Where(x => x.r >= DuplicateRatio).OrderByDescending(x => x.r).FirstOrDefault();
                if (dup.e != null)
                    return $"没记：和 #{dup.e.Id}（{Txt.Brief(dup.e.Summary ?? dup.e.Content, 30)}）几乎一样。要更新就带 replaces={dup.e.Id} 重记；确实是另一件事，就把区别写清楚。";
            }

            if (tier == MemoryTier.Core && coreLimit > 0)
            {
                int used = all.Where(e => e.Tier == MemoryTier.Core && e.Id != replaces).Sum(e => e.Content.Length + 3);
                if (used + content.Length > coreLimit)
                    return $"没记：核心记忆已经 {used} 字，再加就超过 {coreLimit}。改记成 common，或者先 recall 查到哪条旧的可以合并，带上它的编号用 replaces 重记。";
            }

            // 修正
            if (tier == MemoryTier.Common && !HasDate.IsMatch(content)) content = now.ToString("MM-dd", CultureInfo.InvariantCulture) + " " + content;
            if (!string.IsNullOrWhiteSpace(summary) && summary.Trim().Length > SummaryMax) summary = summary.Trim().Substring(0, SummaryMax);
            return null;
        }

        /// <summary>新主题时给的提示（空 = 已有主题或没填）。</summary>
        public static string TopicHint(IEnumerable<MemoryEntry> live, string topic)
        {
            if (string.IsNullOrWhiteSpace(topic)) return "";
            var topics = live.Where(e => !string.IsNullOrWhiteSpace(e.Topic)).GroupBy(e => e.Topic.Trim())
                .OrderByDescending(g => g.Count()).Select(g => g.Key).ToList();
            if (topics.Contains(topic.Trim())) return "";
            return "（新主题「" + topic.Trim() + "」。现有主题：" + string.Join("、", topics.Take(15)) + "——能归进去的下次就别另开。）";
        }

        /// <summary>字符二元组重合度（Dice），中文够用。</summary>
        public static double Similarity(string a, string b)
        {
            var x = Bigrams(a); var y = Bigrams(b);
            if (x.Count == 0 || y.Count == 0) return 0;
            int inter = x.Intersect(y).Count();
            return 2.0 * inter / (x.Count + y.Count);
        }

        private static HashSet<string> Bigrams(string s)
        {
            s = Regex.Replace(s ?? "", @"[\s\p{P}]+", "");
            var set = new HashSet<string>();
            for (int i = 0; i + 1 < s.Length; i++) set.Add(s.Substring(i, 2));
            return set;
        }
    }
}
