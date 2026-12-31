#nullable enable
using System.Text.RegularExpressions;

namespace LolisChat.Core
{
    /// <summary>
    /// 他这句话是什么口气，由她听：回他的话时，在最前面写一个记号 [他凶] [他哄] [他夸]，显示前去掉，陪伴那边拿去算心气。
    /// 人话列不全：「离我远点」「我不会不要你的」一个词表里的词都没有，她却听得懂；词表（<c>MoraleConfig</c>）照旧当场先认一遍。
    /// 和表情标签（<see cref="MoodTag"/>）一样，历史里存着、发给模型时拼回去，不然她越往后越不写。
    /// </summary>
    public static class ToneTag
    {
        public const string Scold = "凶", Soothe = "哄", Praise = "夸";

        /// <summary>接在规矩最后的那段（设置「让她自己判断你的语气」开着才有）。</summary>
        public const string Rule = "\n【他的口气】只判断他这句对你的口气，方括号里的字照写。记号放在整条回复最前面，系统会收走，他看不到。后面照样可以接表情或动作标签。"
            + "[他凶] 骂你、嫌你、赶你走、说不要你，拐着弯挖苦你也算。[他哄] 跟你道歉、安慰你、说会陪你。[他夸] 夸你、谢你、说喜欢你、跟你亲昵。"
            + "平常聊天、让你做事、说的是别人别的事、学别人说话、闹着玩的，都不写。";

        internal const string Pattern = @"[\[［【]他(" + Scold + "|" + Soothe + "|" + Praise + @")[\]］】]";
        private static readonly Regex Head = new Regex(@"^\s*" + Pattern + @"\s*", RegexOptions.Compiled);

        /// <summary>拆出开头的记号：返回（哪种口气，去掉以后的正文）；没有就是（null，原文）。</summary>
        public static (string? tone, string? text) Parse(string? reply)
        {
            if (string.IsNullOrEmpty(reply)) return (null, reply);
            var m = Head.Match(reply);
            return m.Success ? (m.Groups[1].Value, reply.Substring(m.Length)) : (null, reply);
        }

        /// <summary>口气记号和表情标签一起拆；两个写反了次序也认。</summary>
        public static (string? tone, string? mood, string? text) Split(string? reply)
        {
            var (tone, rest) = Parse(reply);
            var (mood, text) = MoodTag.Cut(rest);
            if (tone == null) (tone, text) = Parse(text);
            return (tone, mood, text);
        }

        /// <summary>发给模型时拼回开头的样子。</summary>
        public static string Mark(string? tone) => string.IsNullOrEmpty(tone) ? "" : "[他" + tone + "]";
    }
}
