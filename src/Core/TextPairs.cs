#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace LolisChat.Core
{
    /// <summary>一句话拆成「相邻两个汉字」：比两句话像不像时用，本机算，不用分词。</summary>
    public static class TextPairs
    {
        /// <summary>虚字和到处都用的字：带着它们的字对说明不了在讲什么（「为什」「的时」「不会」）。</summary>
        private const string Hollow = "的了吗呢吧啊呀喵么是在会就都也还不没有我你他她它这那什怎为个着过把被给和跟与很太又再才只能要到得地上下里";
        private static readonly HashSet<string> Common = new HashSet<string>(StringComparer.Ordinal)
            { "时候", "突然", "主人", "人家", "今天", "昨天", "明天", "现在", "东西", "事情", "觉得", "知道", "感觉", "喜欢", "可以", "已经", "因为", "所以", "看见", "听见",
              "睡觉", "自己", "别人", "出来", "起来", "味道", "永远", "一面" };

        /// <summary>只留说得出在讲什么的字对：判断两句话说的是不是同一件事。</summary>
        public static HashSet<string> Topic(string? s) => Of(s, p => Hollow.Contains(p[0]) || Hollow.Contains(p[1]) || Common.Contains(p));

        /// <summary>两组字对有多像：重合的 ÷ 少的那组，0～1。</summary>
        public static double Alike(HashSet<string> a, HashSet<string> b)
        {
            int least = Math.Min(a.Count, b.Count);
            return least == 0 ? 0 : (double)a.Count(b.Contains) / least;
        }

        /// <summary>只看汉字：英文、路径、数字在技术话题里到处都是，按它们算什么都像。</summary>
        /// <param name="skip">这两个字不算（太常见、说明不了内容）。</param>
        public static HashSet<string> Of(string? s, Func<string, bool> skip)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; s != null && i + 1 < s.Length; i++)
                if (Han(s[i]) && Han(s[i + 1]) && s.Substring(i, 2) is var pair && !skip(pair)) set.Add(pair);
            return set;
        }

        private static bool Han(char ch) => ch >= '一' && ch <= '鿿';
    }
}
