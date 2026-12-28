#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Life
{
    [SettingsSection("growth", "她的生活", "成长", Order = 6,
        Summary = "常做的事会越来越拿手，进度在回忆册的「成长」里。")]
    public sealed class GrowthConfig
    {
        [Setting("做熟了的事她会记得", Level = SettingLevel.Tune, Hint = "画画、研究会越做越好")]
        public bool Enabled { get; set; } = true;
        [Setting("研究过的她想得起来", Level = SettingLevel.Tune, Hint = "聊到时会想起来，也会画进画里")]
        public bool Lore { get; set; } = true;
        [Setting("和你的默契", Level = SettingLevel.Tune, Hint = "记得你们之间的话和你常喂她的东西")]
        public bool Rapport { get; set; } = true;
    }

    /// <summary>state\growth.json。会什么、哪天到的都从事件簿现算，这里只记提过哪些、不让提哪些。</summary>
    public sealed class GrowthState
    {
        /// <summary>他不让提的（<see cref="Practice.Key"/>）。</summary>
        public List<string> Hidden { get; set; } = new List<string>();
        /// <summary>哪一样到了哪一档跟她提过了（「学书法:3」）。</summary>
        public List<string> Told { get; set; } = new List<string>();
        /// <summary>他说到时给过她一句的：哪一样 → 哪天（yyyy-MM-dd）。</summary>
        public Dictionary<string, string> Said { get; set; } = new Dictionary<string, string>();
    }

    /// <summary>给她的一句：写什么、用掉以后要记下什么。</summary>
    public sealed record GrowthLine(string Text, string? Told = null, string? Said = null);

    /// <summary>
    /// 做熟了的事怎么进聊天：只在他说了话的那一轮，一轮最多一句，不给她回数和档位（她不念数字和机制）。纯逻辑。
    /// </summary>
    public static class Growth
    {
        /// <summary>刚到的几天里才提。</summary>
        private const int FreshDays = 2;
        /// <summary>同一样活隔这么多天才再给一次。</summary>
        private const int SameGapDays = 7;
        /// <summary>比这长的多半是贴进来的文章，不在里面找。</summary>
        private const int LongText = 80;
        private static readonly string[] AskWords = { "拿手", "擅长", "特长", "本事", "会什么", "会做什么", "会干什么", "会哪些", "会些什么", "都会啥" };

        /// <summary>他这句话该让她想起什么；没有是 null。</summary>
        /// <param name="her">她的名字。</param>
        /// <param name="all">她做过的活（熟的在前）。</param>
        public static GrowthLine? For(string? text, string her, IReadOnlyList<Practice> all, GrowthState s, DateTime today)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var known = all.Where(p => p.Level >= Practices.Known && !s.Hidden.Contains(p.Key)).ToList();
            if (known.Count == 0) return null;
            // 说的是她才算：「我今天学习了一天」不是在问她
            bool toHer = text.Length <= LongText && (text.Contains('你') || her.Length > 0 && text.Contains(her, StringComparison.OrdinalIgnoreCase));
            if (toHer && AskWords.Any(text.Contains)) return new GrowthLine("你做熟了的事：" + string.Join("、", known.Take(3).Select(p => p.Name)));
            if (toHer && !s.Said.ContainsValue(Key(today)) && known.FirstOrDefault(p => Names(p, text) && !Recently(s, p, today)) is { } said)
                return new GrowthLine($"「{said.Name}」这事你常做，{(said.Level > Practices.Known ? "很拿手" : "已经熟了")}（想提就提）", Said: said.Key);
            if (known.FirstOrDefault(p => (today - p.Reached[^1]).Days is >= 0 and < FreshDays && !s.Told.Contains(Mark(p))) is { } fresh)
                return new GrowthLine($"你最近把「{fresh.Name}」{(fresh.Level == Practices.Levels.Count ? "练成了看家本领" : fresh.Level > Practices.Known ? "练得很拿手了" : "练熟了")}（想提就顺口提一句，不提也行）", Told: Mark(fresh));
            return null;
        }

        /// <summary>那一句给出去了：记下来，返回新的一份（原来那份不动）。</summary>
        public static GrowthState Used(GrowthState s, GrowthLine line, DateTime today)
        {
            var next = new GrowthState { Hidden = s.Hidden, Told = s.Told, Said = s.Said };
            if (line.Told is string told) next.Told = s.Told.Append(told).ToList();
            if (line.Said is string said) next.Said = new Dictionary<string, string>(s.Said) { [said] = Key(today) };
            return next;
        }

        /// <summary>一样活以后提不提。</summary>
        public static GrowthState Hide(GrowthState s, string key, bool hide) =>
            new GrowthState { Hidden = hide ? s.Hidden.Append(key).Distinct().ToList() : s.Hidden.Where(h => h != key).ToList(), Told = s.Told, Said = s.Said };

        /// <summary>一路上：哪天、哪样、到了哪一档；新的在前。</summary>
        public static IReadOnlyList<(DateTime day, string text)> Steps(IEnumerable<Practice> all) =>
            all.SelectMany(p => p.Reached.Select((d, i) => (day: d, text: i == 0 ? $"{p.Name}会一点了" : $"{p.Name}练到「{Practices.Levels[i].Word}」"))).OrderByDescending(x => x.day).ToList();

        /// <summary>一段时间里哪几样练熟了（回顾用）：每样只说到得最高的那一档，「会一点」的、他不让提的不算。</summary>
        public static List<string> Within(IEnumerable<Practice> all, IReadOnlyCollection<string> hidden, Func<DateTime, bool> within, int max = 4) =>
            all.Where(p => !hidden.Contains(p.Key)).Select(p => (p.Name, level: p.Reached.Select((d, i) => within(d) ? i + 1 : 0).DefaultIfEmpty().Max()))
                .Where(x => x.level >= Practices.Known).OrderByDescending(x => x.level).Take(max).Select(x => $"{x.Name}练到「{Practices.Levels[x.level - 1].Word}」").ToList();

        /// <summary>话里有没有这样活：「学书法」他说「书法」也算。一个字的（「卷」）太容易撞上，不认。</summary>
        private static bool Names(Practice p, string text)
        {
            string n = p.Name.Length >= 3 && p.Name[0] == '学' && p.Name[1] != '习' ? p.Name[1..] : p.Name;
            return n.Length >= 2 && text.Contains(n, StringComparison.OrdinalIgnoreCase);
        }

        private static bool Recently(GrowthState s, Practice p, DateTime today) =>
            s.Said.TryGetValue(p.Key, out var day) && DateTime.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && (today - d).Days is >= 0 and < SameGapDays;

        private static string Mark(Practice p) => p.Key + ":" + p.Level.ToString(CultureInfo.InvariantCulture);
        private static string Key(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
