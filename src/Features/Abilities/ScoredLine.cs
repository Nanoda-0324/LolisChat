using System.Collections.Generic;
using System.Text.RegularExpressions;
using LolisChat.Core;

namespace LolisChat.Features.Abilities
{
    /// <summary>被打分的那一句和它当时的处境（从历史里找）。</summary>
    public sealed class ScoredLine
    {
        public string Text;
        /// <summary>主动搭话 / 定点搭话 / 活动结算后 / 自理 / 聊天</summary>
        public string Kind;
        public string Time;
        public string UserSaid;
        public string Foreground;

        public string Situation()
        {
            var parts = new List<string> { Kind + (string.IsNullOrEmpty(Time) ? "" : " " + Time) };
            if (!string.IsNullOrEmpty(UserSaid)) parts.Add("他说「" + Txt.Brief(UserSaid, 30) + "」");
            if (!string.IsNullOrEmpty(Foreground)) parts.Add("前台 " + Txt.Brief(Foreground, 30));
            return string.Join("，", parts);
        }

        private static readonly Regex SituationRx = new Regex(@"^(聊天|主动搭话|自言自语|定点搭话|活动结算后|自理)( \d{1,2}:\d{2})?(，|$)", RegexOptions.Compiled);

        /// <summary>打分记录的备注是不是自动填的处境（「主动搭话 21:55，前台 chrome」），而不是他写的毛病。</summary>
        public static bool IsSituation(string note) => SituationRx.IsMatch((note ?? "").Trim());

        /// <summary>历史里最后一句她说出口的话（有内容的 assistant）及其前面那条 user 的处境。</summary>
        public static ScoredLine LastFrom(IReadOnlyList<Msg> history)
        {
            for (int i = history.Count - 1; i >= 0; i--)
            {
                var m = history[i];
                if (m.Role != "assistant" || Speech.IsSilent(m.Content)) continue;   // 「…」是没出声，不是能评的话
                var line = new ScoredLine { Text = m.Content.Trim(), Kind = "聊天" };
                for (int j = i - 1; j >= 0; j--)
                {
                    if (history[j].Role != "user") continue;
                    string c = (history[j].Content ?? "").TrimStart();
                    var st = Regex.Match(c, @"^［实况 [^］]*?(\d{1,2}:\d{2})([^］]*)］");
                    if (st.Success)
                    {
                        line.Time = st.Groups[1].Value;
                        var fg = Regex.Match(st.Groups[2].Value, @"前台：((?:（正对着我）刚才在用 )?[^｜（]+)");
                        if (fg.Success) line.Foreground = fg.Groups[1].Value.Trim();
                    }
                    string body = ChatLog.StripState(c);
                    if (body.StartsWith("［系统·主动搭话")) line.Kind = "主动搭话";
                    else if (body.StartsWith("［系统·自言自语")) line.Kind = "自言自语";
                    else if (body.StartsWith("［系统·定点搭话")) line.Kind = "定点搭话";
                    else if (body.StartsWith("［系统·搭话机会")) line.Kind = "活动结算后";
                    else if (body.StartsWith("［系统·陪写代码")) line.Kind = "陪写代码";
                    else if (body.StartsWith("［自理")) line.Kind = "自理";
                    else line.UserSaid = body;
                    break;
                }
                return line;
            }
            return null;
        }
    }
}
