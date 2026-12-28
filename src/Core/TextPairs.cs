#nullable enable
using System;
using System.Collections.Generic;

namespace LolisChat.Core
{
    /// <summary>一句话拆成「相邻两个汉字」：比两句话像不像时用，本机算，不用分词。</summary>
    public static class TextPairs
    {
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
