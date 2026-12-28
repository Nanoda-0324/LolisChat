#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace LolisChat.Kernel.Settings
{
    /// <summary>说明里的一条：名字和解释。</summary>
    public sealed record GuideLine(string Name, string Text);

    /// <summary>说明里的一张卡。</summary>
    public sealed record GuideCard(string Group, string Title, string Lead, IReadOnlyList<GuideLine> Lines, string Keywords, string GroupLead = "");

    /// <summary>
    /// 设置最后一页「关于 LolisChat」的字（mod\lolischat\about.md，写法见那份文件开头）：分成卡，把 {…} 换成现在的数。
    /// 字放在文件里，改说明不用动代码；数从设置和程序里取，调过的、改过规矩的都不会写错。
    /// </summary>
    public static class GuideBook
    {
        private static readonly Regex Hole = new Regex(@"\{([^{}]+)\}", RegexOptions.Compiled);

        public static IReadOnlyList<GuideCard> Parse(string text)
        {
            var cards = new List<GuideCard>();
            string group = "", groupLead = "", title = "", lead = "", keys = "";
            var lines = new List<GuideLine>();
            void Close()
            {
                if (title.Length > 0) cards.Add(new GuideCard(group, title, lead, lines.ToArray(), keys, groupLead));
                (title, lead, keys) = ("", "", "");
                lines.Clear();
            }
            foreach (string raw in (text ?? "").Split('\n'))
            {
                string l = raw.Trim();
                if (l.Length == 0 || l.StartsWith("//", StringComparison.Ordinal)) continue;
                if (l.StartsWith("## ", StringComparison.Ordinal)) { Close(); title = l.Substring(3).Trim(); }
                else if (l.StartsWith("# ", StringComparison.Ordinal)) { Close(); (group, groupLead) = (l.Substring(2).Trim(), ""); }
                else if (l[0] == '>' && title.Length == 0) groupLead = l.Substring(1).Trim();
                else if (l[0] == '>') lead = l.Substring(1).Trim();
                else if (l[0] == '~') keys = l.Substring(1).Trim();
                else if (l.StartsWith("- ", StringComparison.Ordinal))
                {
                    int colon = l.IndexOf('：');
                    lines.Add(colon < 0 ? new GuideLine("", l.Substring(2).Trim()) : new GuideLine(l.Substring(2, colon - 2).Trim(), l.Substring(colon + 1).Trim()));
                }
            }
            Close();
            return cards;
        }

        /// <summary>把 {…} 换成数；认不出的留个「？」，不把大括号露给他看。</summary>
        public static string Fill(string text, Func<string, string?> value) => Hole.Replace(text, m => value(m.Groups[1].Value) ?? "？");

        /// <summary>字里用到的全部 {…}（测试拿来逐个对）。</summary>
        public static IEnumerable<string> Holes(string text) => Hole.Matches(text).Select(m => m.Groups[1].Value).Distinct();
    }
}
