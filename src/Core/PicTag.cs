#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace LolisChat.Core
{
    /// <summary>
    /// 她这句带一张表情图：整句最后写 [发图：名字]，显示前去掉，图跟在话后面。能写哪几张，那一轮的实况里说了才算
    /// （<see cref="Offered"/>）；没说能发、名字对不上的，记号照样去掉，图不发。
    /// 和表情标签（<see cref="MoodTag"/>）一样，发出去的历史里存着、发给模型时拼回去：他问起「刚才那张」她才知道。
    /// </summary>
    public static class PicTag
    {
        // 「表情图」是他发来时的写法（HisPic），她看多了会学着写，也当成要发
        // 圆括号的、没写名字的、没收尾的（写到一半断了）也认：认不出来就会印在气泡里、被读出来
        private static readonly Regex Any = new Regex(@"[ \t]*(?:[\[［【]\s*(?:发|表情)图\s*[:：]([^\[\]［］【】\r\n]{0,200})(?:[\]］】]|$)|[（(]\s*(?:发|表情)图\s*[:：]([^（()）\r\n]{0,200})(?:[）)]|$))", RegexOptions.Compiled | RegexOptions.Multiline);

        /// <summary>拆出记号（写在哪儿都认，写了几个只取第一个）：返回（图的名字，去掉以后的正文）。没有记号是（null，原文）；有记号没写名字是（null，去掉以后的正文）。</summary>
        public static (string? pic, string? text) Cut(string? reply)
        {
            if (string.IsNullOrEmpty(reply)) return (null, reply);
            var m = Any.Match(reply);
            if (!m.Success) return (null, reply);
            string name = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
            int about = name.IndexOfAny(new[] { '（', '(' });   // 连着后面的说明一起抄了
            name = (about >= 0 ? name.Substring(0, about) : name).Trim();
            return (name.Length == 0 ? null : name, Any.Replace(reply, "").Trim());
        }

        /// <summary>发给模型时拼回最后的样子。</summary>
        public static string Mark(string? pic) => string.IsNullOrEmpty(pic) ? "" : "[发图：" + pic + "]";

        /// <summary>这一轮的实况里说了能发这张：写成「名字（什么样子）」，用顿号隔着。</summary>
        public static bool Offered(string? stateLine, string pic) =>
            stateLine != null && (stateLine.Contains("：" + pic + "（", StringComparison.Ordinal) || stateLine.Contains("、" + pic + "（", StringComparison.Ordinal)) && stateLine.Contains("[发图：", StringComparison.Ordinal);
    }

    /// <summary>
    /// 他发来的一张表情图（和她用同一套）：在他那句里单独占一行，写成「［表情图：名字（什么样子）］」，发给模型、存进历史都是这样；
    /// 给人看的聊天记录里换回图（<see cref="ChatLog"/>）。
    /// </summary>
    public static class HisPic
    {
        private static readonly Regex Row = new Regex(@"^［表情图：([^（）［］\r\n]{1,20})（[^［］\r\n]*）］$", RegexOptions.Compiled);

        private static readonly Regex Plain = new Regex(@"[［］\[\]【】\r\n]+", RegexOptions.Compiled);   // 写在说明里会认不回来

        /// <param name="use">什么样子、什么时候用。</param>
        public static string Mark(string name, string use) => "［表情图：" + name + "（" + Plain.Replace(use, " ").Trim() + "）］";

        /// <summary>这一行是不是一张图；是就给名字。</summary>
        public static string? Name(string? row) => row != null && Row.Match(row.Trim()) is { Success: true } m ? m.Groups[1].Value : null;

        /// <summary>他这几句里有没有图。</summary>
        public static bool In(string? said) => said != null && said.Contains("［表情图：", StringComparison.Ordinal) && said.Split('\n').Any(r => Name(r) != null);

        /// <summary>只留他打的字。</summary>
        public static string Words(string? said) => said == null ? "" : string.Join("\n", said.Split('\n').Where(r => Name(r) == null)).Trim();

        /// <summary>写进日记素材时：图不是他说的话，换成一句说明。</summary>
        public static string Told(string said) => !In(said) ? said : string.Join("\n", said.Split('\n').Select(r => Name(r) is { } pic ? "（发来一张表情图：" + pic + "）" : r));

        /// <summary>按先后拆开：一段字（pic 是 null）、一张图（text 是空的）……没有图就是原样一段。</summary>
        public static IEnumerable<(string text, string? pic)> Split(string said)
        {
            if (!In(said)) { yield return (said, null); yield break; }
            var words = new List<string>();
            foreach (string row in said.Split('\n'))
            {
                if (Name(row) is not { } pic) { words.Add(row); continue; }
                if (string.Join("\n", words).Trim() is { Length: > 0 } before) yield return (before, null);
                words.Clear();
                yield return ("", pic);
            }
            if (string.Join("\n", words).Trim() is { Length: > 0 } rest) yield return (rest, null);
        }
    }
}
