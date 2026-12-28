#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;

namespace LolisChat.Features.Bond
{
    /// <summary>只有他们俩懂的一句话、一个词。</summary>
    public sealed class SharedWord
    {
        /// <summary>原话里的那几个字。</summary>
        public string Say { get; set; } = "";
        /// <summary>什么意思、怎么来的。</summary>
        public string Mean { get; set; } = "";
        /// <summary>出现过的日子，旧的在前；到两天才算数。</summary>
        public List<DateTime> Days { get; set; } = new List<DateTime>();
        /// <summary>上回提醒她是几时。</summary>
        public DateTime? Given { get; set; }
    }

    /// <summary>他喂过她的一样东西。</summary>
    public sealed class FedItem
    {
        public string Name { get; set; } = "";
        /// <summary>VPet 的种类：Meal、Snack、Drink……</summary>
        public string Type { get; set; } = "";
        public int Times { get; set; }
        public DateTime Last { get; set; }
    }

    /// <summary>state\rapport.json。</summary>
    public sealed class RapportState
    {
        public List<SharedWord> Words { get; set; } = new List<SharedWord>();
        /// <summary>他让忘掉的（<see cref="Rapport.Key"/>）：日记再写到也不收。</summary>
        public List<string> Forgotten { get; set; } = new List<string>();
        public List<FedItem> Fed { get; set; } = new List<FedItem>();
    }

    /// <summary>
    /// 默契：只有他们俩懂的话（写日记时顺带留意，隔天又出现才算数）、他常喂她什么。委托合不合他口味在 <see cref="QuestGen.Taste"/>。
    /// 纯逻辑，都直接改传进来的那份状态，返回改没改。按日历的天数，和日记一样。
    /// </summary>
    public static class Rapport
    {
        /// <summary>只出现过一次的，这么多天后忘掉；同一句隔这么多天才再提醒她。</summary>
        public const int KeepDays = 30, GapDays = 3;
        /// <summary>最近一个月里他们有这么多天都说过的，是平常话，不收。</summary>
        public const int CommonDays = 4;
        /// <summary>喂过几回算「常喂」。</summary>
        public const int UsualTimes = 3;
        private const int MinSay = 3, MaxSay = 12, MaxMean = 40, KeepWords = 60, KeepFed = 60, LongText = 80;

        /// <summary>比对时只看字：标点、空格、大小写不管。</summary>
        public static string Key(string? s) => new string((s ?? "").Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

        /// <summary>日记里写到的一句。得是那天真说过的、不长不短、平常不挂在嘴边的，他也没让忘掉。</summary>
        /// <param name="spoken">那天的对话。</param>
        /// <param name="daysSaid">这几个字（<see cref="Key"/>）最近一个月里出现在几天的对话里。</param>
        public static bool Learn(RapportState s, string? say, string? mean, DateTime day, IEnumerable<string> spoken, Func<string, int> daysSaid)
        {
            string key = Key(say);
            if (key.Length is < MinSay or > MaxSay || string.IsNullOrWhiteSpace(mean) || s.Forgotten.Contains(key) || !spoken.Any(l => Key(l).Contains(key, StringComparison.Ordinal))) return false;
            if (s.Words.FirstOrDefault(w => Same(Key(w.Say), key)) is { } old) return Seen(old, day);
            if (daysSaid(key) >= CommonDays) return false;
            s.Words.Add(new SharedWord { Say = say!.Trim(), Mean = Txt.Cut(mean.Trim(), MaxMean), Days = { day.Date } });
            if (s.Words.Count > KeepWords) s.Words.Remove(s.Words.OrderBy(w => w.Days.Count).ThenBy(w => w.Days[^1]).First());
            return true;
        }

        /// <summary>他说了一句话：里面有哪句老话，记下今天又出现了；该提醒她的是哪句（没有是 null）。</summary>
        public static (bool changed, SharedWord? word) Heard(RapportState s, string? text, DateTime now)
        {
            bool changed = s.Words.RemoveAll(w => w.Days.Count == 1 && (now.Date - w.Days[0]).TotalDays > KeepDays) > 0;
            if (string.IsNullOrWhiteSpace(text) || text.Length > LongText) return (changed, null);
            string said = Key(text);
            SharedWord? hit = null;
            foreach (var w in s.Words.Where(w => said.Contains(Key(w.Say), StringComparison.Ordinal)))
            {
                changed |= Seen(w, now);
                if (hit == null && w.Days.Count >= 2 && !(w.Given is DateTime g && (now - g).TotalDays is >= 0 and < GapDays)) hit = w;
            }
            return (changed, hit);
        }

        // 从排队到拼实况之间，他可能已经点了「忘掉」。
        internal static string? Take(RapportState s, string key, DateTime now)
        {
            if (s.Forgotten.Contains(key)) return null;
            var word = s.Words.FirstOrDefault(w => Key(w.Say) == key && w.Days.Count >= 2);
            if (word == null) return null;
            word.Given = now;
            return Line(word);
        }

        public static string Line(SharedWord w) => $"「{w.Say}」是你们俩之间的话：{w.Mean}（{w.Days[0].Month} 月 {w.Days[0].Day} 日来的；接得上就接，别解释）";

        /// <summary>算数的那些，新的在前（回忆册用）。</summary>
        public static IReadOnlyList<SharedWord> Known(RapportState s) => s.Words.Where(w => w.Days.Count >= 2).OrderByDescending(w => w.Days[0]).ToList();

        public static bool Forget(RapportState s, string say)
        {
            string key = Key(say);
            if (s.Words.RemoveAll(w => Key(w.Say) == key) == 0) return false;
            if (!s.Forgotten.Contains(key)) s.Forgotten.Add(key);
            return true;
        }

        /// <summary>他喂了她一样东西。</summary>
        public static bool Fed(RapportState s, string? name, string? type, DateTime now)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 20 || type is not ("Meal" or "Snack" or "Drink")) return false;
            var item = s.Fed.FirstOrDefault(f => f.Name == name);
            if (item == null) s.Fed.Add(item = new FedItem { Name = name });
            item.Type = type;
            item.Times++;
            item.Last = now;
            if (s.Fed.Count > KeepFed) s.Fed.Remove(s.Fed.Where(f => f != item).OrderBy(f => f.Times).ThenBy(f => f.Last).First());
            return true;
        }

        /// <summary>他最常喂她的吃的 / 喝的；还没有常喂的是 null。</summary>
        public static string? Usual(RapportState s, bool drink) =>
            s.Fed.Where(f => f.Type == "Drink" == drink && f.Times >= UsualTimes).OrderByDescending(f => f.Times).ThenByDescending(f => f.Last).FirstOrDefault()?.Name;

        /// <summary>一句套着另一句也算同一句（「喵喵侦探」「喵喵侦探出动」）。</summary>
        private static bool Same(string a, string b) => a.Contains(b, StringComparison.Ordinal) || b.Contains(a, StringComparison.Ordinal);

        private static bool Seen(SharedWord w, DateTime day)
        {
            if (w.Days.Contains(day.Date)) return false;
            w.Days.Add(day.Date);
            w.Days.Sort();
            if (w.Days.Count > 10) w.Days.RemoveAt(1);   // 头一回和最近几回留着就够
            return true;
        }
    }
}
