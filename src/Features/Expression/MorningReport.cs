#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Expression
{
    [SettingsSection("morning", "她的生活", "晨间小报", Summary = "早上回到电脑前，弹出昨天的小结。", Order = 1.6)]
    public sealed class MorningConfig
    {
        [Setting("晨间小报", Switch = true)]
        public bool Enabled { get; set; } = true;
        [Setting("加一句她的话", Costs = true, Hint = "每天消耗一次小请求", Level = SettingLevel.Tune)]
        public bool HerLine { get; set; } = true;
        [Setting("早上几点后弹", Unit = "点", Min = 4, Max = 12, Level = SettingLevel.Tune)]
        public int FromHour { get; set; } = 6;
        [Setting("过了几点就不弹了", Unit = "点", Min = 9, Max = 22, Level = SettingLevel.Tune)]
        public int ToHour { get; set; } = 14;
    }

    /// <summary>拼小报要的东西：昨天的小结、聊了几句、画和笔记的题目、小计划。</summary>
    public sealed class MorningInput
    {
        public DateTime Yesterday { get; init; }
        public DaySummary Summary { get; init; } = new DaySummary { Empty = true };
        /// <summary>昨天他说了几句。</summary>
        public int Chats { get; init; }
        public IReadOnlyList<string> Paintings { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> Research { get; init; } = Array.Empty<string>();
        /// <summary>昨天晚上对小计划的那句（事件簿里「对小计划 · 做完 2/3 件」）。</summary>
        public string? PlanReview { get; init; }
        /// <summary>今天的小计划（已经定了的话）。</summary>
        public IReadOnlyList<string> PlanToday { get; init; } = Array.Empty<string>();
        /// <summary>昨晚她做的梦（梦的是昨天的事）。</summary>
        public string? Dream { get; init; }
        /// <summary>今天的天气（「今天 阴 -14~-7°C」）；没设城市、没查到是 null。</summary>
        public string? Weather { get; init; }
    }

    /// <summary>小报的版面：头条一行，昨天、今天各几条短的，一句梦（没有是 null）。</summary>
    public sealed record MorningLayout(string Headline, IReadOnlyList<string> Yesterday, IReadOnlyList<string> Today, string? Dream);

    /// <summary>
    /// 晨间小报：昨天的事排成一张小报（本地拼，不花钱），界面层照着摆进一张角落卡片；「她的一句」另外问灵感服务，用 <see cref="Facts"/> 当材料。
    /// 找了他几次、嘀咕几次、过期几个委托都不写：是报数，也像在怪他。
    /// </summary>
    public static class MorningReport
    {
        /// <summary>每一栏最多几条：多了就不像小报，像清单。</summary>
        public const int MaxItems = 3;
        /// <summary>题目、梦最多几个字。</summary>
        private const int TitleMax = 18, DreamMax = 40;

        /// <summary>昨天有没有可说的（一件事都没有、也没聊过天，就不弹）。</summary>
        public static bool Worth(MorningInput m) => !m.Summary.Empty || m.Chats > 0 || m.Paintings.Count > 0 || m.Research.Count > 0;

        /// <summary>排版面：昨天最值得说的一件做头条（画 → 弄明白的问题 → 一起做完的事 → 聊天），别的挑几条短的。</summary>
        public static MorningLayout Lay(MorningInput m)
        {
            var s = m.Summary;
            var news = new List<(string head, string brief)>();
            if (m.Paintings.Count > 0) news.Add(($"新画《{Title(m.Paintings[^1])}》" + (m.Paintings.Count > 1 ? $"，一天画了 {m.Paintings.Count} 张" : ""), ""));
            if (m.Research.Count > 0) news.Add(($"弄明白了：{Title(m.Research[^1])}", $"弄明白了{Title(m.Research[^1])}"));
            if (s.QuestsDone > 0) news.Add(($"你们一起做完了 {s.QuestsDone} 件小事", $"一起做完 {s.QuestsDone} 件小事"));
            if (m.Chats > 0) news.Add(($"你们聊了 {m.Chats} 句", $"聊了 {m.Chats} 句"));
            var rest = news.Skip(1).Select(n => n.brief).ToList();
            if (!string.IsNullOrWhiteSpace(m.PlanReview)) rest.Add(m.PlanReview!);
            if (s.FirstMood != null) rest.Add(s.FirstMood == s.LastMood ? $"心气一直{s.FirstMood}" : $"心气：{s.FirstMood} → {s.LastMood}");
            return new MorningLayout(news.Count > 0 ? news[0].head : "平平常常的一天", rest.Take(MaxItems).ToList(), m.PlanToday.Take(MaxItems).ToList(), Dream(m.Dream));
        }

        /// <summary>报头右边的天气（「晴 0~8°C」：日期已经写着今天了，降水概率也写短，一行放得下）；没有是 null。</summary>
        public static string? Sky(MorningInput m)
        {
            if (string.IsNullOrWhiteSpace(m.Weather)) return null;
            string w = m.Weather!.Trim().Replace("降水概率", "降水");
            return w.StartsWith("今天 ", StringComparison.Ordinal) ? w[3..] : w;
        }

        /// <summary>给她写那句用的材料（几件昨天的事 + 今天的打算、天气）。里头的「你」是她、「他」是他。</summary>
        public static string Facts(MorningInput m)
        {
            var s = m.Summary;
            var parts = new List<string>();
            if (m.Chats > 0) parts.Add($"你们聊了 {m.Chats} 句");
            if (m.Paintings.Count > 0) parts.Add("你画了" + string.Join("、", m.Paintings.Take(3).Select(p => $"「{Title(p)}」")));
            if (m.Research.Count > 0) parts.Add("你写了笔记" + string.Join("、", m.Research.Take(2).Select(r => $"「{Title(r)}」")));
            if (s.QuestsDone > 0) parts.Add($"他陪你做完了 {s.QuestsDone} 件小事");
            if (s.Pages > 0) parts.Add($"你翻了 {s.Pages} 页书");
            if (s.FirstMood != null) parts.Add(s.FirstMood == s.LastMood ? $"你的心气一直是「{s.FirstMood}」" : $"你的心气从「{s.FirstMood}」到「{s.LastMood}」");
            if (Dream(m.Dream) is string d) parts.Add("昨晚你梦见：" + d);
            if (parts.Count == 0) parts.Add("平平常常的一天");
            if (m.PlanToday.Count > 0) parts.Add("你今天打算：" + string.Join("、", m.PlanToday));
            if (!string.IsNullOrWhiteSpace(m.Weather)) parts.Add(m.Weather!.Trim());
            return string.Join("；", parts);
        }

        /// <summary>问她要一句问候的指令。</summary>
        public static string Instruction(MorningInput m) =>
            $"他今天第一次回到电脑前，右下角弹了一张晨间小报，说的是昨天：{Facts(m)}。头条是「{Lay(m).Headline}」，你在头条底下写一句给他的问候（照现在的时间说早安或者午安），不超过 30 个字；"
            + "可以顺口提一件昨天的事或者今天的打算，头条已经写了的别再念一遍。";

        /// <summary>题目写短：她给画起的常是一整句，留头一截；末尾的问号去掉，好接在「弄明白了」后面。</summary>
        private static string Title(string title)
        {
            string t = title.Trim();
            int cut = t.IndexOfAny(new[] { '，', '。', '；', '（', '(' });
            if (cut >= 4 && t.Length > TitleMax) t = t[..cut];
            t = t.TrimEnd('？', '?', '！', '!', '。');
            return t.Length <= TitleMax ? t : t[..TitleMax] + "…";
        }

        /// <summary>梦写短：去掉开头的「我梦见」；太长就停在一句说完的地方。没做梦是 null。</summary>
        private static string? Dream(string? dream)
        {
            string d = (dream ?? "").Replace("\n", " ").Trim();
            foreach (string lead in new[] { "我梦见", "人家梦见", "梦见" })
                if (d.StartsWith(lead, StringComparison.Ordinal)) { d = d[lead.Length..].TrimStart('，', '：', '了', ' '); break; }
            if (d.Length == 0) return null;
            if (d.Length <= DreamMax) return d;
            int end = d.LastIndexOfAny(new[] { '。', '！', '？' }, DreamMax - 1);
            return end >= 12 ? d[..(end + 1)] : d[..DreamMax] + "…";
        }
    }
}
