using System.Text.RegularExpressions;
using LolisChat.Core;

namespace LolisChat.Features.Abilities
{
    /// <summary>
    /// /5 指令：「/5 8」= 打分；「/5 8 后面的话」= 打分 + 后面那句当普通聊天说给她（不当理由记）。
    /// 全角斜杠、「8分」都认。没有分数的 /5 只给用法提示（意见本暂时停用）。旧的 /分、/意见 已取消。
    /// </summary>
    public static class FeedbackCommand
    {
        private static readonly Regex Rx = new Regex(@"^[/／]5(?:\s+(.*))?$", RegexOptions.Singleline);
        private static readonly Regex ScoreHead = new Regex(@"^(10|[0-9])(?:\s*分)?(?:\s+(.*))?$", RegexOptions.Singleline);

        /// <summary>是不是 /5 指令。score = null 表示只有意见；text 可能为空（光打了 /5）。</summary>
        public static bool TryParse(string input, out int? score, out string text)
        {
            score = null; text = null;
            var m = Rx.Match((input ?? "").Trim());
            if (!m.Success) return false;
            string rest = m.Groups[1].Success ? m.Groups[1].Value.Trim() : "";
            var h = ScoreHead.Match(rest);
            if (h.Success)
            {
                score = int.Parse(h.Groups[1].Value);
                text = h.Groups[2].Success ? h.Groups[2].Value.Trim() : null;
            }
            else text = rest.Length > 0 ? rest : null;
            return true;
        }
    }
}
