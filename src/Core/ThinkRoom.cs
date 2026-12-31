#nullable enable
using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;

namespace LolisChat.Core
{
    /// <summary>
    /// 有的模型叫它别想也照样先想再答（GLM-5.3-Flash）。她说一句短话只给三四百字的地方，全被想光，正文一个字没有，
    /// 看着就像她一直不想开口。这里管「叫它别想」的那些请求：
    ///   · 认得它关不掉的（档案里记着，或者这次开着碰上过）：改发「低」，头一次就给到 <see cref="Most"/>。接口不认「低」就照原来的写法发。
    ///   · 还不认得、没写完的（想光了、断在半句）：放宽到 <see cref="Most"/> 再问一次，只问这一次，免得一直花。
    /// 认得的不先给一半再放宽：重问要从头想，前一次白花；两次加起来又要四分钟，她说一句话最多等三分钟，等不到就掐了。
    /// 不多想的模型不受影响：上限放大了也不多花。
    /// </summary>
    internal static class ThinkRoom
    {
        /// <summary>给会多想的模型、和没写完要再问的，留这么多输出：想掉一两千是常事，长文要三四千。</summary>
        public const int Most = 8192;
        /// <summary>放宽以后最多等几秒：免费的线路一秒出五十来个 token，写满要两分半，照平常的 120 秒会被当成线路不通。</summary>
        public const int Patience = 300;

        private static readonly ConcurrentDictionary<string, bool> _thinks = new(), _noLow = new();
        private static string Key(LolisConfig cfg) => cfg.ApiBaseUrl + "\n" + cfg.Model;

        private static bool Off(LolisConfig cfg) => cfg.EffectiveThinkingLevel == "off";

        /// <summary>这次照哪份发：认得它会多想的，发「低」、多给地方。</summary>
        public static LolisConfig For(LolisConfig cfg)
        {
            if (!Off(cfg) || !(cfg.AlwaysThinks || _thinks.ContainsKey(Key(cfg)))) return cfg;
            var c = cfg.Copy();
            c.AlwaysThinks = !_noLow.ContainsKey(Key(cfg));
            return Widen(c);
        }

        /// <summary>接口说请求写得不对，而这次带着「低」：多半是不认它。记下来，以后不带。</summary>
        public static bool LowRefused(LolisConfig sent, HttpRequestException ex)
        {
            if (!Off(sent) || !sent.AlwaysThinks || ex.StatusCode is not (HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity)) return false;
            _noLow[Key(sent)] = true;
            return true;
        }

        /// <summary>叫它别想，它却把地方都拿去想了：记住它。</summary>
        public static void Learn(LolisConfig sent, ChatResult r)
        {
            if (!Off(sent) || !r.Unfinished) return;
            bool thought = r.Usage?.Reasoning > 0 || !string.IsNullOrWhiteSpace(r.Message?.Reasoning) || string.IsNullOrWhiteSpace(r.Message?.Content);
            if (thought && _thinks.TryAdd(Key(sent), true) && !sent.AlwaysThinks) Log.Write($"模型「{sent.Model}」关不掉思考，字数都用来想了：以后改用最低一档，多留些地方");
        }

        /// <summary>没写完的，给一份放宽了的再问一次；写完了、本来就给得够、本来就让它想的返回 null。</summary>
        public static LolisConfig? Again(LolisConfig sent, ChatResult r)
        {
            if (!Off(sent) || !r.Unfinished || sent.MaxTokens >= Most) return null;
            return Widen(sent.Copy());
        }

        /// <summary>本来就给得够的（聊天）不动，等多久也照旧：他正等着，线路卡住了要早点知道。</summary>
        private static LolisConfig Widen(LolisConfig c)
        {
            if (c.MaxTokens >= Most) return c;
            c.MaxTokens = Most;
            c.RequestTimeoutSeconds = Math.Max(c.RequestTimeoutSeconds, Patience);
            return c;
        }
    }
}
