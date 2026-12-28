#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using LolisChat.Core;
using LolisChat.Kernel.Time;

namespace LolisChat.Features.Play
{
    /// <summary>她在游戏里什么时候开口。</summary>
    public enum PlayCue
    {
        /// <summary>他来找她玩，刚要开始。</summary>
        Start,
        /// <summary>她赢了 / 输了这一局。</summary>
        SheWon, SheLost,
        /// <summary>这一回合平了。</summary>
        Tied,
        /// <summary>她来叫他玩。</summary>
        Ask,
    }

    /// <summary>她写好存着的那几句（state\play_lines.json）。</summary>
    public sealed class PlayLinesState
    {
        /// <summary>写的时候的人设、名字、称呼合起来的指纹：变了就重写。</summary>
        public string Print { get; set; } = "";
        public DateTime At { get; set; }
        /// <summary>上次没写成是什么时候（写成了是 null）：隔一阵再试。</summary>
        public DateTime? Failed { get; set; }
        public Dictionary<PlayCue, List<string>> Lines { get; set; } = new Dictionary<PlayCue, List<string>>();

        public static void Fix(PlayLinesState s) => s.Lines ??= new Dictionary<PlayCue, List<string>>();
    }

    /// <summary>
    /// 她在游戏里说的话。台词不写在代码里（由人设定）：第一次玩的时候请她照人设把五种场合各写几句存着，以后从里面挑，
    /// 所以一份只花一次请求，断网也有话。没写好就不说，只做动作。
    /// </summary>
    public static class PlayLines
    {
        /// <summary>记账、预算里的名字。</summary>
        public const string Purpose = "小游戏";
        public const int Each = 5, Enough = 3, MaxChars = 20, RenewDays = 30, RetryHours = 2;

        private static readonly (PlayCue cue, string mark, string when)[] Cues =
        {
            (PlayCue.Start, "开局", "他来找你玩，你答应了，马上开始"),
            (PlayCue.SheWon, "你赢了", "这一局你赢了他"),
            (PlayCue.SheLost, "你输了", "这一局你输给了他"),
            (PlayCue.Tied, "平了", "这一回合打平，要重来"),
            (PlayCue.Ask, "找他玩", "你闲着，想有人陪你玩一局；像随口冒出来的一句，不求他，也不催"),
        };

        public static string Instruction() =>
            "你和他有时候会玩桌面上的小游戏。把玩的时候会说的短话先写好，以后每次从里面挑一句说，哪种游戏都用这一份。\n"
            + $"下面 {Cues.Length} 种时候，每种写 {Each} 句，每句不超过 14 个字，同一种里的几句别太像。只写说出口的话，不带游戏名、比分和动作。\n"
            + string.Concat(Cues.Select(c => $"【{c.mark}】{c.when}\n"))
            + "\n格式：每种先单独一行写【" + Cues[0].mark + "】这样的名字，下面一行一句，不编号，不加引号。";

        /// <summary>拆她写回来的；有一种不够 <see cref="Enough"/> 句就算没写成，返回 null。</summary>
        public static Dictionary<PlayCue, List<string>>? Parse(string? reply)
        {
            var got = new Dictionary<PlayCue, List<string>>();
            List<string>? into = null;
            foreach (string raw in (reply ?? "").Split('\n'))
            {
                string line = raw.Trim();
                int close = line.IndexOf('】');
                if (line.StartsWith("【", StringComparison.Ordinal) && close > 0)
                {
                    string mark = line.Substring(1, close - 1).Trim();
                    int i = Array.FindIndex(Cues, c => c.mark == mark);
                    into = i < 0 ? null : got.TryGetValue(Cues[i].cue, out var had) ? had : got[Cues[i].cue] = new List<string>();
                    line = line.Substring(close + 1);
                }
                string? s = Clean(line);
                if (s != null && into != null && !into.Contains(s)) into.Add(s);
            }
            return Cues.All(c => got.TryGetValue(c.cue, out var l) && l.Count >= Enough) ? got : null;
        }

        /// <summary>去掉编号、项目符号、引号；空的、太长的、写了动作的不要。</summary>
        private static string? Clean(string line)
        {
            string s = System.Text.RegularExpressions.Regex.Replace(line, @"^\s*(?:[-*•·]|\d{1,2}\s*[.、)）])\s*", "").Trim();
            s = s.Trim('"', '“', '”', '「', '」').Trim();
            return s.Length == 0 || s.Length > MaxChars || s.IndexOfAny(new[] { '（', '(', '*', '[', '［', '【' }) >= 0 ? null : s;
        }

        /// <summary>人设、她的名字、怎么称呼他、写的时候的要求合起来的指纹：哪样变了都重写。</summary>
        public static string Print(string persona)
        {
            var names = Who.Current;
            string all = string.Join("\n", persona ?? "", names.Name, names.HostLine, Who.Pronoun(), Instruction());
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(all))).Substring(0, 16);
        }

        /// <summary>现在要不要（重）写：没有、人设变了、满 30 天；刚没写成的隔两小时再试。</summary>
        public static bool Due(PlayLinesState s, string print, DateTime now)
        {
            if (s.Failed is DateTime f && Later.Within(f, now, TimeSpan.FromHours(RetryHours))) return false;
            return s.Lines.Count == 0 || s.Print != print || (now - s.At).TotalDays >= RenewDays;
        }

        /// <summary>这种场合挑一句，不和上一句一样；没写好是 null。人设变了、还没重写的那会儿，旧的不用（那是照另一个她写的）。</summary>
        public static string? Pick(PlayLinesState s, string print, PlayCue cue, string? last, Func<int, int> pick)
        {
            if (s.Print != print || !s.Lines.TryGetValue(cue, out var all) || all == null) return null;
            var left = all.Where(x => !string.IsNullOrWhiteSpace(x) && x != last).ToList();
            return left.Count == 0 ? null : left[pick(left.Count)];
        }
    }
}
