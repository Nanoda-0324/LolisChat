#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace LolisChat.Core
{
    /// <summary>
    /// 模型（多半是中转站那头）偶尔写到半截又从头重写，把几份草稿一起交回来：「……明天也继续听歌」空一行「主人，今日委托连续三天啦……」。
    /// 小纸条、贴纸评语里都碰到过，和提示词无关。这里只留写完了的最后一份。纯逻辑。
    /// </summary>
    public static class Drafts
    {
        /// <summary>两段的开头有多像才算同一份重写的。真碰到的都在 0.59 以上，正常的上下两段最高 0.36。</summary>
        private const double Same = 0.5, SameWhenCut = 0.42;
        private const int HeadChars = 40, ShortBlock = 10;
        private const string Ends = "。！？!?…~～”」』）)】♪♡喵";

        private static readonly Regex Blank = new Regex(@"\n[ \t]*\n\s*", RegexOptions.Compiled);
        /// <summary>段首的标签，也认模型自己编的（「[乐]」）。</summary>
        private static readonly Regex Tag = new Regex(@"^[\[［【][\u4e00-\u9fff]{1,4}[\]］】]\s*", RegexOptions.Compiled);
        private static readonly Regex Second = new Regex(@"\s{2,}[\[［【][\u4e00-\u9fff]{1,4}[\]］】].*$", RegexOptions.Compiled | RegexOptions.Singleline);

        /// <summary>有几份草稿就只留写完了的最后一份；只有一份原样还回去。</summary>
        public static string Last(string? text)
        {
            if (string.IsNullOrEmpty(text)) return text ?? "";
            var blocks = Blank.Split(text.Replace("\r", "").Trim()).Where(b => b.Length > 0).ToList();
            var starts = new List<int> { 0 };
            for (int i = 1; i < blocks.Count; i++)
            {
                bool cut = !Ended(blocks[i - 1]), tagged = Tag.IsMatch(blocks[i]);
                if (cut && tagged || Alike(blocks[i], blocks[starts[^1]]) >= (cut ? SameWhenCut : Same)) starts.Add(i);
            }
            if (starts.Count == 1) return text;
            var drafts = starts.Select((from, n) => blocks.GetRange(from, (n + 1 < starts.Count ? starts[n + 1] : blocks.Count) - from)).ToList();
            var keep = drafts.LastOrDefault(d => Ended(d[^1]) || d.Count > 1 && d[^1].Length <= ShortBlock * 2) ?? drafts[^1];   // 末尾短短一行是落款
            string kept = string.Join("\n\n", keep);
            return MoodTag.Cut(kept).mood == null ? Tag.Replace(kept, "") : kept;
        }

        /// <summary>早先截成一行存下来的评语：混进了下一份草稿的，从那儿去掉。</summary>
        public static string Mend(string line) => Second.Replace(line, "");

        /// <summary>写完了的样子：句子收住了，或者末尾一行是落款。</summary>
        private static bool Ended(string block) => Ends.Contains(block[^1]) || block.Substring(block.LastIndexOf('\n') + 1).StartsWith('—');

        /// <summary>两段开头那几十个字有多像（按两个字一组数，0～1）。</summary>
        private static double Alike(string a, string b)
        {
            var x = Pairs(a); var y = Pairs(b);
            if (x.Count < ShortBlock || y.Count < ShortBlock) return 0;
            int all = x.Count + y.Count, same = 0;
            foreach (var p in x) if (y.Remove(p)) same++;
            return 2.0 * same / all;
        }

        private static List<string> Pairs(string block)
        {
            string s = new string(Tag.Replace(block, "").Where(c => !char.IsWhiteSpace(c)).Take(HeadChars).ToArray());
            return Enumerable.Range(0, Math.Max(0, s.Length - 1)).Select(i => s.Substring(i, 2)).ToList();
        }
    }
}
