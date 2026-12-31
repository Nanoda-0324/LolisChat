using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;

namespace LolisChat.Features.Bond
{
    /// <summary>她开口用的旁路请求（不带工具、不带整段历史）：人设 + 最近几句 + 实况 + 这次要说什么。</summary>
    public static class QuestPrompts
    {
        public const string TurnTag = "quest";

        public const string NoteTask = "\n\n【这一张】你在给他写一张手写的小纸条。只输出纸条内容本身，不加标题、不加引号、不解释。";

        /// <summary>
        /// 出题那句：只告诉她心里想要什么（<see cref="QuestText.Wish"/>），露一点就好（<see cref="Asking"/>），要他做什么顶栏写着。
        /// 次数、时长、截止、奖励一概不提：提了再叫她别说，她反而照着念。早点睡例外：几点前睡本身就是要说的事。
        /// </summary>
        public static string Announce(Quest q) => q.Kind == QuestKind.Water || q.Kind == QuestKind.Walk
            ? $"【这次】你在关心他，想要{QuestText.Wish(q)}。顺口提一句，一到两句，"
              + (q.Kind == QuestKind.Water ? "喝完跟你说一声就行。" : "说你在这儿等他回来。")
            : q.Kind == QuestKind.Sleep
            ? $"【这次】夜深了，你想要{QuestText.Wish(q)}。软软地劝他一句，时间说个大概。"
            : $"【这次】你心里惦记着一件小事，想要{QuestText.Wish(q)}。{Asking.Softly}，一到两句。";

        /// <summary>完成后那句：像自然的反应，不复述做了几下、几分钟；今日委托报喜后凑过去等他摸头；早点睡是第二天夸他；走走是他回来了。</summary>
        public static string Report(Quest q, bool cuddle) => q.Kind == QuestKind.Sleep
            ? $"【这次】他昨晚听了你的话，{q.Param} 前就去睡了。现在见到他，开心地夸他一句，可以小小得意一下。"
            : q.Kind == QuestKind.Walk
            ? "【这次】他听了你的话，起来走了走，现在回来了。迎接他一句，夸他听话。"
            : q.Daily
                ? $"【这次】你今天想要{QuestText.Wish(q)}，他做到了。主动跑去跟他高兴一下，一到两句"
                  + (cuddle ? "。你还想被他摸摸头：别说出来，凑过去挨着他就好。" : "。")
                : $"【这次】你随口说想要{QuestText.Wish(q)}，他刚刚照做了。自然地回应一句。";

        /// <summary>小纸条：她写给他的一张便签。</summary>
        public static string Note(string reason, IEnumerable<string> recentStickers) =>
            $"【这次】给他写一张小纸条（原因：{reason}；这是系统记的说法，别照抄）。"
            + (recentStickers != null && recentStickers.Any() ? "你们最近一起做过的事：" + string.Join("、", recentStickers) + "。" : "")
            + "像手写的便签：三到五句心里话，可以提到一起做过的事，黏人一点、别肉麻过头；不讨东西，不提要求，也不催他。最后一行落款。";

        /// <summary>她写回来的收拾干净：去掉表情标签、草稿、引号。没写出来（不出声、太短）是空的。</summary>
        public static string NoteText(string raw)
        {
            var (_, body) = MoodTag.Parse(Drafts.Last(raw));
            string text = (body ?? "").Trim().Trim('"', '“', '”', '「', '」');
            return Speech.IsSilent(text) || text.Length < 6 ? "" : text;
        }

        public static string NoteStub(string reason) => ChatLog.LetterStub + $"（{reason}）］";

        public static string UnlockTask => "\n\n【这一次】只按要求的两段格式输出，不加解释、不加标题。";

        /// <summary>解锁小约定：她自己想内容，第一行是内容，后面是对他说的话。</summary>
        public static string UnlockAsk(int at, string kind, IEnumerable<string> existing)
        {
            var ex = (existing ?? Enumerable.Empty<string>()).Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
            string avoid = ex.Count > 0 ? "（已经有的：" + string.Join("、", ex.Select(x => "「" + x + "」")) + "，别重复）" : "";
            string what = kind switch
            {
                "nickname" => "「专属称呼」：给他起一个只有你会这么叫的称呼，两到四个字，亲昵但别太肉麻，别用他的真名" + avoid,
                "catchphrase" => "「专属口头禅」：想一句只对他说的口头禅，十个字以内，有你的味道" + avoid,
                _ => "「小话题」：想一个以后你们闲聊、或者你自言自语时可以聊起的小话题（只属于你们的梗、你好奇他的一件事、一起做过的事的后续），十五字以内" + avoid,
            };
            return $"【这次】你们一起攒的贴纸又够了一回，换来一个{what}。"
                + "输出两段：第一行只写这个" + (kind == "nickname" ? "称呼" : kind == "catchphrase" ? "口头禅" : "话题") + "本身（不加引号）；"
                + "换行后是你对他说的话，一到两句，高高兴兴地告诉他。";
        }

        /// <summary>拆她的回答：第一行是内容，其余是要说的话。</summary>
        public static (string item, string speech) SplitUnlock(string text)
        {
            var lines = (text ?? "").Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            if (lines.Count == 0) return (null, null);
            string item = lines[0].Trim('"', '“', '”', '「', '」', '『', '』', '\'', '*', ' ');
            foreach (var p in new[] { "称呼：", "称呼:", "口头禅：", "口头禅:", "话题：", "话题:" })
                if (item.StartsWith(p)) item = item.Substring(p.Length).Trim('"', '“', '”', '「', '」', ' ');
            if (item.Length == 0 || item.Length > 24) return (null, null);
            return (item, string.Join("", lines.Skip(1)).Trim());
        }

        /// <summary>攒贴纸解锁了新样子（<see cref="Looks"/>）：她宣布一句。</summary>
        public static string LooksAsk(int stickers, IReadOnlyList<LookItem> news)
        {
            string what = string.Join("；", news.Select(l => l.Kind switch
            {
                LookKind.Panel => $"你们的主面板多了一种皮肤「{l.Name}」（{l.About}）",
                LookKind.Bubble => $"你说话的气泡多了一种样子「{l.Name}」（{l.About}）",
                _ => $"他摸你头的时候可以冒「{l.Name}」了（{l.About}）",
            }));
            return $"【这次】你们一起攒的贴纸换来了新东西：{what}。高高兴兴地告诉他，叫他点右下角的卡片挑一个换上看看，一到两句。";
        }

        /// <summary>过节的装扮到手了，跟在写祝贺的那句指令后面：并成一回说。只列已经是他的。</summary>
        /// <param name="days">哪个节日的：「圣诞节」。</param>
        public static string GiftsInGreeting(string days, IReadOnlyList<LookItem> news) =>
            $"他还刚得了{days}专属的装扮：{Gifts(news)}。已经是他的了，放在主面板小铺的「已拥有」里。祝贺的时候高高兴兴地一起告诉他，不用一件件报名字，合起来还是一到两句。" + OnlyThese;

        /// <summary>祝贺早说过了，或者那天没碰上：单独说一句。</summary>
        public static string GiftsAsk(string days, IReadOnlyList<LookItem> news) =>
            $"【这次】他得了{days}专属的装扮：{Gifts(news)}。已经是他的了，放在主面板小铺的「已拥有」里。高高兴兴地告诉他，叫他去挑一个换上看看，不用一件件报名字，一到两句。" + OnlyThese;

        private static string Gifts(IReadOnlyList<LookItem> news) => string.Join("、", news.Select(l => $"{Looks.Title(l)}（{l.About}）"));

        private const string OnlyThese = "别的节日有没有、会有什么，都不提。";

        /// <summary>单独说的那句留在历史里的占位句。</summary>
        public static string GiftsStub(string days, IReadOnlyList<LookItem> news) => $"［系统·过节｜{days}过节，{GiftsSaid(news)}］";

        /// <summary>占位句里的那半句：聊天页认得它，在她那句话下面放去小铺的链接。</summary>
        public static string GiftsSaid(IReadOnlyList<LookItem> news) => ChatLog.GiftsMark + string.Join("、", news.Select(Looks.Title));

        public static string LooksStub(IReadOnlyList<LookItem> news) => ChatLog.LooksStub + string.Join("、", news.Select(Looks.Title)) + "，你在告诉他］";

        public static string UnlockStub(Unlock u) => $"［系统·委托｜心愿簿攒满 {u.At} 枚贴纸，你解锁了{Unlock.Label(u.Kind)}「{u.Text}」］";

        /// <summary>谢礼那张画画什么。</summary>
        public static string GiftIdea(string reason, IEnumerable<string> recentTitles)
        {
            var r = (recentTitles ?? Enumerable.Empty<string>()).Take(4).ToList();
            return "送给他的谢礼（" + reason + "）。画面温暖可爱，只有画、没有字"
                + (r.Count > 0 ? "，用小物件或场景画出你们最近一起做过的事：" + string.Join("、", r) : "") + "。";
        }

        public static string HistoryStub(Quest q, bool report) => report
            ? $"［系统·委托｜他做到了「{QuestText.Title(q)}」，你在跟他高兴］"
            : $"［系统·委托｜你跟他提了个小要求：{QuestText.Brief(q)}］";
    }
}
