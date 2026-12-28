using System.Linq;

namespace LolisChat.Core
{
    /// <summary>她说的一句话的共用判断：算不算「不出声」、开头是哪几个字。对话、陪伴、委托、发言本、灵感服务都用，所以放在共用件里。</summary>
    public static class Speech
    {
        /// <summary>
        /// 一句话的开头（开头去重用：嘀咕、主动搭话、发言本）：第一个标点前的字，最多 4 个（「啦啦……还挺清醒」→「啦啦」）。
        /// 去重只给开头不给原句——原句放进提示等于教她抄。
        /// </summary>
        public static string Opener(string reply)
        {
            string s = (reply ?? "").Trim().TrimStart('（', '(', '「', '“', '"');
            int i = 0;
            while (i < s.Length && !IsStop(s[i])) i++;
            s = s.Substring(0, i).Trim();
            if (s.Length == 0) return null;
            return s.Length > 4 ? s.Substring(0, 4) : s;
        }

        private static bool IsStop(char c) => char.IsWhiteSpace(c) || char.IsPunctuation(c) || "~～…—，。！？、；：,.!?;:".IndexOf(c) >= 0;

        /// <summary>她选择不出声：空、只有省略号/句号、或者只回了「嗯」。</summary>
        public static bool IsSilent(string reply)
        {
            if (string.IsNullOrWhiteSpace(reply)) return true;
            string t = reply.Trim().Trim('「', '」', '“', '”', '"').TrimEnd('。', '.', '…', '～', '~').Trim();
            if (t.Length == 0) return true;
            if (t == "嗯" || t == "嗯嗯") return true;
            return t.All(c => c == '…' || c == '.' || c == '。' || c == '·' || char.IsWhiteSpace(c));
        }
    }
}
