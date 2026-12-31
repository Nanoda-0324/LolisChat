#nullable enable
using System.Collections.Concurrent;

namespace LolisChat.Core
{
    /// <summary>
    /// 有的模型叫它别想也照样先想再答（SCNet 的 GLM-5.3-Flash）。她说一句短话只给三四百字的地方，全被想光，正文一个字没有，
    /// 看着就像她一直不想开口。遇上一回就多给地方再问一次，并且记住这个模型，以后直接多给。不多想的模型不受影响：上限放大了也不多花。
    /// </summary>
    internal static class ThinkRoom
    {
        /// <summary>给会多想的模型至少留这么多输出：想掉一两千是常事。</summary>
        public const int Least = 4096;

        private static readonly ConcurrentDictionary<string, bool> _thinks = new();
        private static string Key(LolisConfig cfg) => cfg.ApiBaseUrl + "\n" + cfg.Model;

        /// <summary>叫它别想、地方又给得少的请求才归这里管；聊天和工作台给得够，不动。</summary>
        private static bool Small(LolisConfig cfg) => cfg.EffectiveThinkingLevel == "off" && cfg.MaxTokens < Least;

        /// <summary>这次照哪份发：认得它会多想的，多给地方。</summary>
        public static LolisConfig For(LolisConfig cfg) => Small(cfg) && _thinks.ContainsKey(Key(cfg)) ? Wide(cfg) : cfg;

        /// <summary>回来的这句是不是地方被想光了（没正文，或者说到一半断了）：是就记住它，给一份地方够的再问一次；不是返回 null。</summary>
        public static LolisConfig? Again(LolisConfig cfg, ChatResult r)
        {
            if (!Small(cfg) || r.FinishReason != "length" || r.Message?.HasToolCalls == true) return null;
            bool thought = r.Usage?.Reasoning > 0 || !string.IsNullOrWhiteSpace(r.Message?.Reasoning);
            if (!thought && !string.IsNullOrWhiteSpace(r.Message?.Content)) return null;   // 没想，就是话多：照原来的
            if (_thinks.TryAdd(Key(cfg), true)) Log.Write($"模型「{cfg.Model}」关不掉思考，字数全用来想了：多留些地方再问一次，以后直接多留");
            return Wide(cfg);
        }

        private static LolisConfig Wide(LolisConfig cfg) { var c = cfg.Copy(); c.MaxTokens = Least; return c; }
    }
}
