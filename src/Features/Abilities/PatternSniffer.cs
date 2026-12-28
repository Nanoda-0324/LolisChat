using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using LolisChat.Core;

namespace LolisChat.Features.Abilities
{
    /// <summary>
    /// 套路嗅探：平时不写任何禁令，只在她连着两句犯同一个老毛病时，下一轮临时提醒一次（和假动作检查一个思路）。
    ///   问句收尾：两句都以问题结尾（抛个问题等他接）。
    ///   自己收回：两句都带「算了」「当我没说」「不问了」这类说完又收回去的尾巴。
    ///   提手上的活：两句都提到实况里「正在：…」那件活。
    /// 只看她对他说的话（聊天回复、主动搭话），嘀咕不算。
    /// </summary>
    public static class PatternSniffer
    {
        public sealed class Said { public string Text; public string Activity; }

        private static readonly Regex Undo = new Regex("算了|当我没说|不问了|没事了|就当我没|不说了|收回|骗你的", RegexOptions.Compiled);
        private static readonly Regex StateActivity = new Regex(@"正在[忙学玩做]?：([^（｜］]+)", RegexOptions.Compiled);

        public static bool EndsWithQuestion(string s)
        {
            string t = (s ?? "").Trim().TrimEnd('~', '～', '。', '…', '.', ' ', '喵');
            return t.EndsWith("？") || t.EndsWith("?") || t.EndsWith("吗") || t.EndsWith("呢？") || t.EndsWith("嘛？");
        }

        public static bool SelfUndo(string s) => Undo.IsMatch(s ?? "");

        public static bool MentionsActivity(string s, string activity)
        {
            if (string.IsNullOrWhiteSpace(activity) || string.IsNullOrWhiteSpace(s)) return false;
            string a = activity.Trim().Trim('!', '！');
            return a.Length >= 2 && s.Contains(a);
        }

        /// <summary>从 user 消息开头的实况行里取「正在：…」的活名；没有返回 null。</summary>
        public static string ActivityOf(string userContent)
        {
            string first = (userContent ?? "").Split('\n')[0];
            if (!first.StartsWith("［实况")) return null;
            var m = StateActivity.Match(first);
            return m.Success ? m.Groups[1].Value.Trim() : null;
        }

        /// <summary>最近两句都犯了同一种毛病就返回一句提醒，否则 null。</summary>
        public static string Check(IReadOnlyList<Said> recent)
        {
            if (recent == null || recent.Count < 2) return null;
            var a = recent[recent.Count - 2]; var b = recent[recent.Count - 1];
            if (EndsWithQuestion(a.Text) && EndsWithQuestion(b.Text))
                return "你最近两句都用问句收尾，像在等他接话；这次说完就停，不用再抛问题";
            if (SelfUndo(a.Text) && SelfUndo(b.Text))
                return "你最近两句都是说完又自己收回（算了、当我没说…）；这次说出口的就别找补";
            if (MentionsActivity(a.Text, a.Activity) && MentionsActivity(b.Text, b.Activity))
                return $"你最近两句都在提手上的活（{b.Activity}）；这次聊点别的，或者不说";
            return null;
        }

        /// <summary>从历史里取她最近几句对他说的话（跳过嘀咕和沉默），带上那一轮实况里的活名。</summary>
        public static List<Said> Recent(IReadOnlyList<Msg> history, int n = 2)
        {
            var res = new List<Said>();
            for (int i = history.Count - 1; i >= 0 && res.Count < n; i--)
            {
                var m = history[i];
                if (m.Role != "assistant" || m.HasToolCalls || string.IsNullOrWhiteSpace(m.Content) || Speech.IsSilent(m.Content)) continue;
                string user = null;
                for (int j = i - 1; j >= 0; j--) if (history[j].Role == "user") { user = history[j].Content; break; }
                if (ChatLog.StripState(user).StartsWith("［系统·自言自语")) continue;
                res.Insert(0, new Said { Text = m.Content.Trim(), Activity = ActivityOf(user) });
            }
            return res;
        }
    }
}
