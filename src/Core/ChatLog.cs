using System;
using System.Collections.Generic;

namespace LolisChat.Core
{
    /// <summary>聊天记录里插的一条小事（从事件簿里挑出来的，见 Features/Expression/ChatNotes）。</summary>
    public sealed class ChatNote
    {
        public DateTime At { get; set; }
        /// <summary>他在 VPet 的选项对话里挑的那句、她照着台词回的那句：不是小事，是说出口的话，画成话框。</summary>
        public const string His = "you", Hers = "her";
        public bool IsTalk => Kind is His or Hers;
        /// <summary>样式：up / down / life / ok / paint / sys，或者 <see cref="His"/>、<see cref="Hers"/>。</summary>
        public string Kind { get; set; }
        public string Text { get; set; }
        /// <summary>带图的（画）：图的完整路径。</summary>
        public string Image { get; set; }
    }

    /// <summary>聊天记录窗口里显示的一条。</summary>
    public sealed class ChatLine
    {
        public bool IsUser;
        /// <summary>系统记的一笔（如活动结算），显示成灰色小字，不是谁说的话。</summary>
        public bool IsNote;
        public string Text;
        /// <summary>这句的时间（历史里没记时间的是 MinValue）。</summary>
        public DateTime At;
        /// <summary>她自己嘀咕的（不是对他说的）：聊天记录里显示成括号念白。</summary>
        public bool IsMonologue;
        /// <summary>她主动找他说的（不是回他的话）。</summary>
        public bool IsProactive;
        /// <summary>她写给他的小纸条：不是说出口的话，聊天页里是中间的一张纸。</summary>
        public bool IsLetter;
        /// <summary>她在说新装扮到手了（攒贴纸解锁的、过节送的）：话下面放一个去小铺的链接。</summary>
        public bool ToLooks;
        /// <summary>谁说出口的一句话（不是小事，也不是小纸条）。</summary>
        public bool IsSpoken => !IsNote && !IsLetter;
        /// <summary>她说这句时手上在做什么（「学习：学书法」）；没记的为 null。</summary>
        public string Doing;
        /// <summary>跟在这句后面的表情图的名字（<see cref="PicTag"/>）；没有为 null。他发来的单独成一条，Text 是空的（<see cref="HisPic"/>）。</summary>
        public string Pic;
        /// <summary>时间线插进来的小事（IsNote 为 true）：up / down / life / paint / ok；历史里摘出来的备注为 null。</summary>
        public string Kind;
        /// <summary>小事带的图（画）。</summary>
        public string Image;

        /// <summary>显示用文字：自言自语套一层全角括号（原文已整句带括号的不重复套）。</summary>
        public string DisplayText => IsMonologue && !IsUser && !IsNote ? Mutter(Text) : Text;

        public static string Mutter(string s)
        {
            s = (s ?? "").Trim();
            return s.StartsWith("（") && s.EndsWith("）") ? s : "（" + s + "）";
        }
    }

    /// <summary>
    /// 把历史整理成给人看的聊天记录：去掉每条 user 开头的［实况…］行；
    /// 系统发起的轮（［自理］、主动搭话提示等以［开头的 user）不显示；工具调用和工具结果不显示。
    /// </summary>
    public static class ChatLog
    {
        /// <summary>小纸条在历史里的占位句，后面跟着为什么写。</summary>
        public const string LetterStub = "［系统·委托｜你给他写了张小纸条";

        /// <summary>攒贴纸解锁了装扮的占位句，后面跟着是哪几件。</summary>
        public const string LooksStub = "［系统·委托｜你们攒贴纸得了";
        /// <summary>过节的占位句里，提到装扮到手的那半句，后面跟着是哪几件。</summary>
        public const string GiftsMark = "你告诉他专属装扮到手了：";
        private const string DayStub = "［系统·过节｜";

        public static List<ChatLine> Visible(IEnumerable<Msg> history, int max = 200)
        {
            var list = new List<ChatLine>();
            bool mutter = false;   // 上一条 user 是自言自语的短版 → 下一句有内容的 assistant 是嘀咕
            bool own = false;      // 上一条 user 是主动搭话的提示 → 下一句是她主动说的
            bool letter = false;   // 上一条 user 是写纸条的占位句 → 下一句是纸条上的字
            bool looks = false;    // 上一条 user 是装扮到手的占位句 → 下一句带去小铺的链接
            foreach (var m in history)
            {
                if (m == null || string.IsNullOrWhiteSpace(m.Content)) continue;
                if (m.Role == "user")
                {
                    string t = StripState(m.Content);
                    mutter = t.StartsWith("［系统·自言自语");
                    letter = t.StartsWith(LetterStub, StringComparison.Ordinal);
                    looks = t.StartsWith(LooksStub, StringComparison.Ordinal) || t.StartsWith(DayStub, StringComparison.Ordinal) && t.Contains(GiftsMark, StringComparison.Ordinal);
                    own = t.StartsWith("［系统·主动搭话") || t.StartsWith("［系统·定点搭话") || t.StartsWith("［系统·搭话机会") || t.StartsWith("［系统·陪写代码");
                    if (t.StartsWith("［系统·搭话机会"))
                    {
                        // 活动结算那轮：把结算行（"00:53 跳绳，做了 10分钟…"）摘出来当备注
                        foreach (string line in t.Split('\n'))
                        {
                            string l = line.Trim().TrimStart('-', '·', '•', ' ');
                            if (System.Text.RegularExpressions.Regex.IsMatch(l, @"^\d{1,2}:\d{2}\s"))
                                list.Add(new ChatLine { IsNote = true, Text = "结算 · " + l, At = m.At });
                        }
                        continue;
                    }
                    if (t.StartsWith("［系统｜他用 /5"))
                    {
                        list.Add(new ChatLine { IsNote = true, Text = "评分 · " + t.Substring("［系统｜他用 /5".Length).Replace("］", " ").Trim(), At = m.At });
                        continue;
                    }
                    if (t.Length == 0 || IsSystem(t)) continue;
                    foreach (string sent in m.Lines(t))
                        foreach (var (words, pic) in HisPic.Split(LookNote.Short(sent))) list.Add(new ChatLine { IsUser = true, Text = words, At = m.At, Pic = pic });
                }
                else if (m.Role == "assistant")
                {
                    if (m.HasToolCalls && string.IsNullOrWhiteSpace(MoodTag.Parse(m.Content).text)) continue;
                    list.Add(new ChatLine { IsUser = false, Text = MoodTag.Parse(m.Content.Trim()).text.Trim(), At = m.At, IsMonologue = mutter, IsProactive = own && !mutter, IsLetter = letter, ToLooks = looks && !m.HasToolCalls, Doing = m.Doing, Pic = m.Pic });
                    mutter = letter = false;
                    if (!m.HasToolCalls) own = looks = false;   // 工具的过渡话不带链接，等本轮最后一句
                }
            }
            return list.Count > max ? list.GetRange(list.Count - max, max) : list;
        }

        /// <summary>他从 from 到 to（不含）说了几句：表情图不算一句话。</summary>
        public static int Said(IReadOnlyList<Msg> history, DateTime from, DateTime to) => Visible(history, int.MaxValue).FindAll(l => l.IsUser && l.Text.Length > 0 && l.At >= from && l.At < to).Count;

        /// <summary>
        /// 把时间线上的小事按时间插进聊天记录（成 IsNote 行）。只插第一句之后的（更早的那段聊天已经不显示了）；
        /// 聊天记录是空的就只放最近 maxAlone 条。lines 原样不动，返回新列表。
        /// </summary>
        public static List<ChatLine> Merge(List<ChatLine> lines, IEnumerable<ChatNote> events, int maxAlone = 30)
        {
            var evs = new List<ChatNote>();
            foreach (var e in events ?? Array.Empty<ChatNote>()) if (e != null && !string.IsNullOrWhiteSpace(e.Text)) evs.Add(e);
            evs.Sort((a, b) => a.At.CompareTo(b.At));
            DateTime first = DateTime.MaxValue;
            foreach (var l in lines) if (l.At > DateTime.MinValue) { first = l.At; break; }
            if (first == DateTime.MaxValue) { if (evs.Count > maxAlone) evs = evs.GetRange(evs.Count - maxAlone, maxAlone); }
            else evs = evs.FindAll(e => e.At >= first);
            var res = new List<ChatLine>(lines.Count + evs.Count);
            int k = 0;
            foreach (var l in lines)
            {
                // 没记时间的那句：放在前一句后面，不拿来比
                while (l.At > DateTime.MinValue && k < evs.Count && evs[k].At < l.At) res.Add(Line(evs[k++]));
                res.Add(l);
            }
            while (k < evs.Count) res.Add(Line(evs[k++]));
            return res;

            static ChatLine Line(ChatNote e) => e.IsTalk ? new ChatLine { IsUser = e.Kind == ChatNote.His, Text = e.Text, At = e.At }
                : new ChatLine { IsNote = true, Text = e.Text, At = e.At, Kind = e.Kind ?? "life", Image = e.Image };
        }

        /// <summary>
        /// 最近几句对话，给不带整段历史的请求当上下文：「主人：…」「我：…」「我（嘀咕）：…」。
        /// 取最后 max 条、去掉备注，每句并成一行、截到 chars 字。
        /// </summary>
        public static List<string> Recent(IEnumerable<Msg> history, int max, int chars, string him = "主人")
        {
            var res = new List<string>();
            foreach (var l in Visible(history, max))
                if (!l.IsNote) res.Add((l.IsUser ? him + "：" : l.IsMonologue ? "我（嘀咕）：" : "我：") + Txt.Brief(l.IsUser && l.Pic != null ? "［表情图：" + l.Pic + "］" : l.Text, chars));
            return res;
        }

        /// <summary>
        /// 给工作台看的「刚才聊天里的几句」：最近 maxLines 句纯对话（不要备注、去实况），用「 / 」连成一行（实况行只能是单行），总长不超过 maxChars（留后面的）。
        /// 没有就返回 null。
        /// </summary>
        public static string Brief(IEnumerable<Msg> history, int maxLines = 6, int maxChars = 400)
        {
            var lines = Recent(history, 50, 80, Who.He);
            if (lines.Count == 0) return null;
            var tail = new List<string>();
            int n = 0;
            for (int i = lines.Count - 1; i >= 0 && tail.Count < maxLines; i--)
            {
                if (n + lines[i].Length > maxChars && tail.Count > 0) break;
                tail.Insert(0, lines[i]); n += lines[i].Length;
            }
            return string.Join(" / ", tail);
        }

        /// <summary>系统发起的那几种 user 消息（去掉实况行之后）。他自己打的「[1,2,3]」「［注］」不算。</summary>
        public static bool IsSystem(string t) => IsSystemStub(t) || t.StartsWith("［自理") || t.StartsWith("[系统") || t.StartsWith("[自理");

        /// <summary>
        /// 系统占位句：「［系统·…］」「［系统｜…］」，第一行里有收尾的「］」（后面可以跟附注）。他自己打的「［系统设计］这是什么」不算：
        /// 只认我们写的那两种分隔符，不只看「［系统」开头。
        /// </summary>
        public static bool IsSystemStub(string t)
        {
            if (t == null || !(t.StartsWith("［系统·", StringComparison.Ordinal) || t.StartsWith("［系统｜", StringComparison.Ordinal))) return false;
            int end = t.IndexOf('］'), nl = t.IndexOf('\n');
            return end > 0 && (nl < 0 || end < nl);
        }

        public static string StripState(string content)
        {
            string t = (content ?? "").TrimStart();
            if (t.StartsWith("［实况"))
            {
                int nl = t.IndexOf('\n');
                t = nl < 0 ? "" : t.Substring(nl + 1);
            }
            return t.Trim();
        }
    }
}
