#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using LolisChat.Kernel.Time;

namespace LolisChat.Features.Life
{
    /// <summary>题材从哪来：设置里的固定方向（其中「聊过的事」单独算一种，只有它要看最近的聊天），或者今天的一件事。</summary>
    public enum PaintTopicKind { Direction, Chat, Work, Song, Weather, Quest, Festival, Mood, Book, Research }

    /// <summary>一个题材：哪一种、交给她的那几个字、抽中的权重。</summary>
    public sealed record PaintTopic(PaintTopicKind Kind, string Text, double Weight = 1)
    {
        /// <summary>♥ 按这个归类：固定方向一个方向一类，今天的事一种一类（歌、天气……）。</summary>
        public string Group => Kind is PaintTopicKind.Direction or PaintTopicKind.Chat ? Text : Kind.ToString();
    }

    /// <summary>今天的事，插件层数好交进来；没有的、开关关着的留空。</summary>
    public sealed class PaintToday
    {
        /// <summary>今天干过的活（不算画画本身）。</summary>
        public IReadOnlyList<string> Works { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> Quests { get; init; } = Array.Empty<string>();
        public string? Song { get; init; }
        /// <summary>现在的天气，只有「小雨」这样的词，不带地名。</summary>
        public string? Weather { get; init; }
        public string? Festival { get; init; }
        /// <summary>心气在哪一档；平常不用给。</summary>
        public string? Mood { get; init; }
        /// <summary>今天读的书名。</summary>
        public string? Book { get; init; }
        /// <summary>这几天研究过的问题。</summary>
        public IReadOnlyList<string> Research { get; init; } = Array.Empty<string>();
    }

    /// <summary>画过的一个题材和哪天画的（paint_state.json）。</summary>
    public sealed class PaintedTopic
    {
        public string Text { get; set; } = "";
        public DateTime At { get; set; }
    }

    /// <summary>画成的一张和它的归类：抽题材时拿它查 ♥（paint_state.json）。</summary>
    public sealed class PaintedWork
    {
        public string File { get; set; } = "";
        public string Group { get; set; } = "";
    }

    /// <summary>
    /// 画什么：有今天的事，七成从里面挑，三成从设置里的「题材方向」挑；一周内画过的不再挑，都画过了就挑最久没画的。
    /// 他点过 ♥ 的那类多抽到一些。纯逻辑。加一种今天的事：<see cref="PaintTopicKind"/>、<see cref="PaintToday"/>、<see cref="FromToday"/> 各加一处，插件层数好。
    /// </summary>
    public static class PaintTopics
    {
        public const double TodayShare = 0.7, MaxBoost = 2.5;
        public const int FreshDays = 7, KeepWorks = 200;
        private const int KeepTopics = 200;

        public static readonly string[] Defaults =
        {
            "窗外的天气和光线", "这个季节的风景", "桌上的小物件（静物）", "你自己在做的一件小事", "想象中的地方",
            "小动物", "最近读的书里的场景", "和他聊过的事*0.4", "好吃的东西*0.3",
        };

        /// <summary>「和他聊过的事*0.4」→（和他聊过的事，0.4）；没后缀权重 1。</summary>
        public static (string name, double weight) Parse(string? raw)
        {
            string t = (raw ?? "").Trim();
            int star = t.LastIndexOf('*');
            if (star > 0 && double.TryParse(t.Substring(star + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out double w))
                return (t.Substring(0, star).Trim(), Math.Max(0, w));
            return (t, 1);
        }

        /// <summary>设置里的「题材方向」。写着「聊过」「聊天」这样的是聊过的事；歌名、书名里有这些字不算，它们不从这里来。</summary>
        public static IReadOnlyList<PaintTopic> Directions(IEnumerable<string>? themes) =>
            (themes ?? Enumerable.Empty<string>()).Select(Parse).Where(x => x.name.Length > 0 && x.weight > 0)
                .Select(x => new PaintTopic(NeedsChat(x.name) ? PaintTopicKind.Chat : PaintTopicKind.Direction, x.name, x.weight)).ToList();

        private static readonly Regex Chatted = new Regex("(?<!无)聊(过|到|起|天|的事|的话题)", RegexOptions.Compiled);

        /// <summary>这个方向是不是「聊过的事」：是的话想画什么时会带上最近几句聊天。「无聊的小猫」不是。</summary>
        public static bool NeedsChat(string? direction) => direction != null && Chatted.IsMatch(direction);

        /// <summary>今天的事变成题材。节日那天多半画节日。</summary>
        public static IReadOnlyList<PaintTopic> FromToday(PaintToday t)
        {
            var list = new List<PaintTopic>();
            void Add(PaintTopicKind kind, string? what, Func<string, string> text, double weight = 1)
            {
                if (!string.IsNullOrWhiteSpace(what)) list.Add(new PaintTopic(kind, text(what.Trim()), weight));
            }
            Add(PaintTopicKind.Festival, t.Festival, x => x + "的气氛", 4);
            // 活和委托一天能有好几件：几件合起来算一份，不然别的抽不到
            foreach (string w in t.Works) Add(PaintTopicKind.Work, w, x => $"你今天做的「{x}」", 1.0 / t.Works.Count);
            foreach (string q in t.Quests) Add(PaintTopicKind.Quest, q, x => $"今天一起完成的小事「{x}」", 1.0 / t.Quests.Count);
            foreach (string r in t.Research) Add(PaintTopicKind.Research, r, x => $"你研究过的「{x}」", 1.0 / t.Research.Count);
            Add(PaintTopicKind.Song, t.Song, x => $"今天一起听的歌《{x}》");
            Add(PaintTopicKind.Weather, t.Weather, x => $"外面的天气：{x}");
            Add(PaintTopicKind.Book, t.Book, x => $"今天读的《{x}》里的场景");
            Add(PaintTopicKind.Mood, t.Mood, x => $"你现在「{x}」的心情", 0.6);
            return list;
        }

        /// <summary>抽一个题材；一个都没有返回 null。</summary>
        /// <param name="loved">这张画（文件路径）他点没点 ♥：现查，取消了马上不算。</param>
        public static PaintTopic? Pick(IReadOnlyList<PaintTopic> directions, IReadOnlyList<PaintTopic> today, PaintState s, DateTime now, Func<string, bool> loved, Random rng)
        {
            var last = s.Topics.GroupBy(t => t.Text).ToDictionary(g => g.Key, g => g.Max(t => t.At));
            List<PaintTopic> Fresh(IReadOnlyList<PaintTopic> pool) => pool.Where(t => t.Weight > 0 && !(last.TryGetValue(t.Text, out var at) && Later.Within(at, now, TimeSpan.FromDays(FreshDays)))).ToList();
            var a = Fresh(today);
            var b = Fresh(directions);
            var from = a.Count == 0 ? b : b.Count == 0 || rng.NextDouble() < TodayShare ? a : b;
            if (from.Count == 0) return today.Concat(directions).Where(t => t.Weight > 0).OrderBy(t => last[t.Text]).FirstOrDefault();

            var hearts = s.Works.Where(w => loved(w.File)).GroupBy(w => w.Group).ToDictionary(g => g.Key, g => g.Count());
            // 老版本只记了抽过的顺序、没有日期：最近那三个照旧少抽
            double W(PaintTopic t) => t.Weight * Boost(hearts.GetValueOrDefault(t.Group)) * (!last.ContainsKey(t.Text) && s.RecentThemes.Take(3).Contains(t.Text) ? 0.15 : 1);
            double r = rng.NextDouble() * from.Sum(W);
            foreach (var t in from) { if (r < W(t)) return t; r -= W(t); }
            return from[^1];
        }

        /// <summary>一个 ♥ 多抽到一半，最多 2.5 倍。</summary>
        public static double Boost(int hearts) => Math.Min(MaxBoost, 1 + 0.5 * Math.Max(0, hearts));

        /// <summary>抽中了：记下今天画它。</summary>
        public static void Remember(PaintState s, PaintTopic t, DateTime now)
        {
            s.Topics.RemoveAll(x => x.Text == t.Text);
            s.Topics.Insert(0, new PaintedTopic { Text = t.Text, At = now });
            if (s.Topics.Count > KeepTopics) s.Topics.RemoveRange(KeepTopics, s.Topics.Count - KeepTopics);
            PaintLogic.PushRecent(s.RecentThemes, t.Text, 6);
        }

        /// <summary>画成了一张（过程图、仓库里拿的不记）。</summary>
        public static void Finished(PaintState s, string file, string? group)
        {
            if (string.IsNullOrEmpty(group)) return;
            s.Works.RemoveAll(w => string.Equals(w.File, file, StringComparison.OrdinalIgnoreCase));
            s.Works.Insert(0, new PaintedWork { File = file, Group = group });
            if (s.Works.Count > KeepWorks) s.Works.RemoveRange(KeepWorks, s.Works.Count - KeepWorks);
        }

        /// <summary>两份记录合成一份：同一个题材留晚的那天，同一张画只留一条，新的在前。</summary>
        public static List<PaintedTopic> Merge(IEnumerable<PaintedTopic> a, IEnumerable<PaintedTopic> b) =>
            a.Concat(b).OrderByDescending(t => t.At).DistinctBy(t => t.Text).Take(KeepTopics).ToList();

        public static List<PaintedWork> Merge(IEnumerable<PaintedWork> newer, IEnumerable<PaintedWork> older) =>
            newer.Concat(older).DistinctBy(w => w.File, StringComparer.OrdinalIgnoreCase).Take(KeepWorks).ToList();
    }
}
