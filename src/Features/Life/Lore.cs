#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using LolisChat.Core;

namespace LolisChat.Features.Life
{
    /// <summary>她研究过的一个问题，从一篇研究笔记里读出来。</summary>
    /// <param name="Subject">题目里最要紧的那样东西（「企鹅」）；早先的笔记没写，是 null。</param>
    /// <param name="Gist">弄明白了什么。</param>
    public sealed record Lore(string Topic, string? Subject, string Title, DateTime At, string File, string Gist);

    /// <summary>给她的一句，和用掉以后要记下的那几篇（隔几天才再提）。</summary>
    public sealed record LoreLine(string Text, IReadOnlyList<string> Files);

    /// <summary>
    /// 见识：她研究过的，说到时想得起来，也不再研究第二遍。笔记文件就是唯一的底：他删了哪篇，她就不记得哪篇。纯逻辑。
    /// </summary>
    public static class Lores
    {
        /// <summary>同一篇隔这么多天才再提。</summary>
        public const int GapDays = 3;
        /// <summary>两个题目重合到这么多算同一个（重合的字对 ÷ 短的那个）。拿她真研究过的题目量过：同题最低 0.36，不同题最高 0.20。</summary>
        public const double SameAt = 0.3;
        /// <summary>比这长的多半是贴进来的文章，不在里面找。</summary>
        private const int LongText = 80;
        private const int GistMax = 120;
        /// <summary>虚字和到处都用的字：带着它们的字对说明不了在讲什么（「为什」「的时」「不会」）。</summary>
        private const string Hollow = "的了吗呢吧啊呀喵么是在会就都也还不没有我你他她它这那什怎为个着过把被给和跟与很太又再才只能要到得地上下里";
        private static readonly HashSet<string> Common = new HashSet<string>(StringComparer.Ordinal)
            { "时候", "突然", "主人", "人家", "今天", "昨天", "明天", "现在", "东西", "事情", "觉得", "知道", "感觉", "喜欢", "可以", "已经", "因为", "所以", "看见", "听见",
              "睡觉", "自己", "别人", "出来", "起来", "味道", "永远", "一面" };

        private static readonly Regex Asked = new Regex("研究(了|过|出)?(些|点)?(什么|啥|哪些)|研究(成果|笔记)", RegexOptions.Compiled);
        private static readonly Regex Stamp = new Regex(@"^(?:研究|小记)_(\d{8}_\d{4})", RegexOptions.Compiled);
        private static readonly Regex Searched = new Regex("网上搜了「(.+?)」", RegexOptions.Compiled);
        /// <summary>早先的笔记里，哪句像是结论：靠前的更像。</summary>
        private static readonly string[] Found = { "结论", "原来", "才知道", "发现", "真相", "秘诀", "结果" };
        /// <summary>他在问缘由：重合一处也算说到了（「企鹅的脚不冷吗」）。</summary>
        private static readonly Regex Why = new Regex("为什么|为啥|怎么|吗", RegexOptions.Compiled);

        /// <summary>写在笔记末尾、给以后的自己看的两行（<see cref="Read"/> 读回来）。</summary>
        public static string Footer(ResearchJob j) =>
            "> 题目：" + j.Topic + (string.IsNullOrWhiteSpace(j.Subject) ? "" : "；主角：" + j.Subject)
            + (j.Points.Count == 0 ? "" : "\n> 弄明白的：" + string.Join("；", j.Points));

        /// <summary>读一篇笔记。不是她写的研究笔记（末尾没有「选题」那行）返回 null：他可能把别的 .md 放在同一个文件夹里。</summary>
        public static Lore? Read(string file, string text, DateTime written)
        {
            var lines = (text ?? "").Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            string? Foot(string head) => lines.LastOrDefault(l => l.StartsWith("> " + head, StringComparison.Ordinal))?[(head.Length + 2)..].Trim();
            if (Foot("选题：") is not string from) return null;
            string title = Research.NoteTitle(text ?? "", Path.GetFileNameWithoutExtension(file));
            string[] topic = (Foot("题目：") ?? "").Split("；主角：");
            string? searched = Searched.Match(from) is { Success: true } m ? m.Groups[1].Value : null;
            var at = Stamp.Match(Path.GetFileName(file)) is { Success: true } s
                && DateTime.TryParseExact(s.Groups[1].Value, "yyyyMMdd_HHmm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : written;
            string body = string.Concat(lines.Where(l => l[0] is not ('#' or '>' or '—')));
            return new Lore(topic[0].Length > 0 ? topic[0] : searched ?? title, topic.Length > 1 && topic[1].Length > 0 ? topic[1] : null, title, at, file,
                Foot("弄明白的：") is { Length: > 0 } gist ? gist : Txt.Cut(OldGist(body), GistMax));
        }

        /// <summary>早先的笔记没单写结论：开头多半是闲话，从像结论的那句起取。</summary>
        private static string OldGist(string body)
        {
            int at = Found.Select(w => body.IndexOf(w, StringComparison.Ordinal)).FirstOrDefault(i => i >= 0, -1);
            if (at < 0) return body;
            int start = body.LastIndexOfAny(new[] { '。', '！', '？', '～' }, at) + 1;
            return body[start..];
        }

        /// <summary>两个题目是不是在问同一件事：0～1。</summary>
        public static double Alike(string a, string b)
        {
            var x = Terms(a);
            var y = Terms(b);
            int least = Math.Min(x.Count, y.Count);
            return least == 0 ? 0 : (double)x.Count(y.Contains) / least;
        }

        /// <summary>几个候选里挑第一个没研究过的；都研究过就挑最不像的。</summary>
        public static T Fresh<T>(IReadOnlyList<T> candidates, Func<T, string> topic, IReadOnlyCollection<string> past)
        {
            double Seen(T c) => past.Select(p => Alike(topic(c), p)).DefaultIfEmpty(0).Max();
            var all = candidates.Select(c => (c, seen: Seen(c))).ToList();
            int fresh = all.FindIndex(x => x.seen < SameAt);
            return fresh >= 0 ? all[fresh].c : all.MinBy(x => x.seen).c;
        }

        /// <summary>同一个问题研究过几遍的只留最近那篇；新的在前。</summary>
        public static IReadOnlyList<Lore> Distinct(IEnumerable<Lore> all)
        {
            var res = new List<Lore>();
            foreach (var l in all.OrderByDescending(l => l.At))
                if (!res.Any(r => Alike(r.Topic, l.Topic) >= SameAt)) res.Add(l);
            return res;
        }

        /// <summary>他这句话该让她想起什么；没有是 null。</summary>
        /// <param name="told">哪篇几时提过。</param>
        public static LoreLine? For(string? text, string her, IReadOnlyList<Lore> all, IReadOnlyDictionary<string, DateTime> told, DateTime now)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > LongText || all.Count == 0) return null;
            var said = Terms(text);
            int need = Why.IsMatch(text) ? 1 : 2;
            var hit = all.Where(l => !(told.TryGetValue(l.File, out var at) && (now - at).TotalDays is >= 0 and < GapDays))
                .Select(l => (l, score: Shared(said, l) + (l.Subject is { Length: >= 2 } s && text.Contains(s, StringComparison.Ordinal) ? 2 : 0)))
                .Where(x => x.score >= need).OrderByDescending(x => x.score).ThenByDescending(x => x.l.At).Select(x => x.l).FirstOrDefault();
            if (hit != null)
                return new LoreLine($"你自己研究过「{hit.Topic}」，弄明白的是：{hit.Gist}（用得上就自然带出来，用不上就算了）", Distinct(all).Contains(hit) ? all.Where(l => Alike(l.Topic, hit.Topic) >= SameAt).Select(l => l.File).ToList() : new[] { hit.File });
            bool toHer = text.Contains('你') || her.Length > 0 && text.Contains(her, StringComparison.OrdinalIgnoreCase);
            return toHer && Asked.IsMatch(text) ? new LoreLine("你最近研究过：" + string.Join("、", Distinct(all).Take(3).Select(l => $"「{l.Topic}」")), Array.Empty<string>()) : null;
        }

        private static int Shared(HashSet<string> said, Lore l) { var own = Terms(l.Topic + "。" + l.Title); return said.Count(own.Contains); }

        private static HashSet<string> Terms(string s) => TextPairs.Of(s, p => Hollow.Contains(p[0]) || Hollow.Contains(p[1]) || Common.Contains(p));
    }
}
