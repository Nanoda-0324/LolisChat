#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;

namespace LolisChat.Features.Expression
{
    /// <summary>
    /// 气泡里出现过的话，聊天记录里都要找得到：进了对话历史的，聊天记录本来就有；没进的（VPet 自己冒的、她玩小游戏时说的、括号里的提示）在这里挑出来，记成小字。
    /// 她说的话进不进历史，要等一会儿才知道（有的气泡画出来了才补，有的要等这一轮说完），所以先记着，过一阵再对。
    /// </summary>
    public sealed class SaidBook
    {
        /// <summary>说完多久再去历史里找。</summary>
        public const double SettleSeconds = 8;
        /// <summary>她一直在说，最多等这么久。</summary>
        public const double WaitMinutes = 10;
        /// <summary>同一句在这么短的时间里又冒一次，不重复记（连着摸她会一直冒）。</summary>
        public const double RepeatMinutes = 1;
        /// <summary>他在 VPet 的选项对话里挑了一句，这么多秒之内 VPet 冒的第一句就是回他的（VPet 是当场就说的）。</summary>
        public const double ReplySeconds = 10;
        private const int LookBack = 60, MaxChars = 1000;
        /// <summary>短于这么多字的（「好呀」「来了」）太容易碰巧出现在别的话里：历史里得是单独的一句才算同一句。</summary>
        private const int ShortChars = 8;

        private readonly object _sync = new object();
        private DateTime? _picked;
        private readonly List<(string text, DateTime at)> _waiting = new List<(string, DateTime)>();
        private readonly Dictionary<string, DateTime> _last = new Dictionary<string, DateTime>();

        /// <summary>VPet 或者别的 mod 冒的一句 → 要记的小字；刚记过同一句返回 null。</summary>
        public string? Native(string text, DateTime now) => Clean(text) is { Length: > 0 } t && Fresh(t, now) ? "VPet · " + t : null;

        /// <summary>他在选项对话里挑了一句：等着她回。</summary>
        public void Picked(DateTime now) { lock (_sync) _picked = now; }

        /// <summary>VPet 冒的这一句是不是回他刚挑的那句。只认一句，问过就不等了。</summary>
        public bool Answers(DateTime now)
        {
            lock (_sync)
            {
                bool yes = _picked is { } at && now >= at && (now - at).TotalSeconds <= ReplySeconds;
                _picked = null;
                return yes;
            }
        }

        /// <summary>LolisChat 让她说的一句，先记着。</summary>
        public void Ours(string text, DateTime now)
        {
            if (text?.Trim() is not { Length: > 0 } t) return;   // 原样留着：截短了就对不上历史了
            lock (_sync) _waiting.Add((t, now));
        }

        /// <summary>到时候了的，去历史里对：历史里没有的返回出来，要记成小字。</summary>
        /// <param name="busy">她这一轮还没说完：历史还没写，先等等。</param>
        public IReadOnlyList<(string text, DateTime at)> Settle(DateTime now, bool busy, Func<IEnumerable<Msg>> history, string her)
        {
            List<(string text, DateTime at)> due;
            lock (_sync)
            {
                due = _waiting.Where(w => (now - w.at).TotalSeconds >= SettleSeconds && !busy || (now - w.at).TotalMinutes >= WaitMinutes || now < w.at).ToList();
                if (due.Count == 0) return due;
                _waiting.RemoveAll(due.Contains);
            }
            var said = history().Reverse().Where(m => m?.Role == "assistant" && !string.IsNullOrEmpty(m.Content)).Take(LookBack).Select(m => Bare(m.Content)).ToList();
            return due.Where(w => !said.Any(s => Has(s, Bare(w.text))) && Fresh(Clean(w.text), w.at)).Select(w => (Label(w.text, her), w.at)).ToList();
        }

        private static bool Has(string said, string line)
        {
            for (int i = said.IndexOf(line, StringComparison.Ordinal); i >= 0; i = said.IndexOf(line, i + 1, StringComparison.Ordinal))
                if (line.Length >= ShortChars || Edge(said, i) && Edge(said, i + line.Length)) return true;
            return false;
        }

        /// <summary>这里是一句的头或者尾：两边至少有一个是标点，或者到头了。</summary>
        private static bool Edge(string s, int i) => i == 0 || i == s.Length || !char.IsLetterOrDigit(s[i - 1]) || !char.IsLetterOrDigit(s[i]);

        /// <summary>整句在一对括号里：是系统提示，不是她说的。</summary>
        public static bool IsHint(string t) => t.Length > 2 && t[0] == '（' && t.IndexOf('）') == t.Length - 1;

        private static string Label(string t, string her) => IsHint(t) ? "提示 · " + Clean(t[1..^1]) : her + " · " + Clean(t);

        private bool Fresh(string t, DateTime now)
        {
            lock (_sync)
            {
                // 前后都算：她说的要过一会儿才对，这当口 VPet 可能已经冒过同一句
                if (_last.TryGetValue(t, out var at) && Math.Abs((now - at).TotalMinutes) < RepeatMinutes) return false;
                foreach (string old in _last.Where(p => Math.Abs((now - p.Value).TotalMinutes) >= RepeatMinutes).Select(p => p.Key).ToList()) _last.Remove(old);
                _last[t] = now;
                return true;
            }
        }

        private static string Clean(string text) => Txt.Brief(text, MaxChars);

        /// <summary>只比字：空白、换行两边不一样。</summary>
        private static string Bare(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
    }
}
