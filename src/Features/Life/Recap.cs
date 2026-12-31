#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using LolisChat.Core;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Life
{
    [SettingsSection("recap", "记忆与记录", "回顾", Summary = "每月初写一份上个月的小结，12 月 31 日写一整年的。", Order = 3)]
    public sealed class RecapConfig
    {
        [Setting("月度回顾", Switch = true, Costs = true)]
        public bool Monthly { get; set; } = true;
        [Setting("年终回顾", Level = SettingLevel.Tune, Costs = true, Hint = "12 月 31 日晚上，错过了元旦后补")]
        public bool Yearly { get; set; } = true;
        [Setting("她写几句话", Level = SettingLevel.Tune, Costs = true, Hint = "关闭后只有统计数字，不产生费用")]
        public bool Letter { get; set; } = true;
        [Setting("写好后弹出卡片", Level = SettingLevel.Tune, Keywords = "写好了弹卡片")]
        public bool Card { get; set; } = true;
        [Setting("年终回顾开始时间", Unit = "点", Min = 0, Max = 23, Level = SettingLevel.Tune, Keywords = "年终回顾从几点起")]
        public int YearEveHour { get; set; } = 18;
    }

    /// <summary>回顾哪一段：一个月，或者一整年。To 不含。</summary>
    public sealed class RecapPeriod
    {
        public DateTime From { get; init; }
        public DateTime To { get; init; }
        public bool IsYear { get; init; }

        /// <summary>存盘、文件名用的键：「2026-11」或「2026」。</summary>
        public string Key => IsYear ? From.Year.ToString(CultureInfo.InvariantCulture) : From.ToString("yyyy-MM", CultureInfo.InvariantCulture);

        /// <summary>给人看的名字：「十一月」「2026 年」。</summary>
        public string Name => IsYear ? $"{From.Year} 年" : Recap.MonthName(From.Month);

        public static RecapPeriod Month(int year, int month)
        {
            var from = new DateTime(year, month, 1);
            return new RecapPeriod { From = from, To = from.AddMonths(1) };
        }

        public static RecapPeriod Year(int year) => new RecapPeriod { From = new DateTime(year, 1, 1), To = new DateTime(year + 1, 1, 1), IsYear = true };

        /// <summary>「2026-11」「2026」解析回来；不认识返回 null。</summary>
        public static RecapPeriod? Parse(string? key)
        {
            key = key?.Trim();
            if (DateTime.TryParseExact(key, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var m)) return Month(m.Year, m.Month);
            if (key != null && key.Length == 4 && int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out int y) && y is > 2000 and < 3000) return Year(y);
            return null;
        }

        public bool Contains(DateTime t) => t >= From && t < To;
    }

    /// <summary>一段时间里的数（都从事件簿、聊天记录、回忆册里数出来）。</summary>
    public sealed class RecapStats
    {
        public int ChatDays { get; set; }
        public int HisLines { get; set; }
        public int HerLines { get; set; }
        /// <summary>她主动开口（不算自言自语）。</summary>
        public int Initiatives { get; set; }
        /// <summary>开工次数（干活、学习、玩）。</summary>
        public int Activities { get; set; }
        /// <summary>按收工时间累计的小时数，含上期开始且有实际用时的活动。</summary>
        public double ActivityHours { get; set; }
        /// <summary>做得最多的那件活和次数。</summary>
        public string? TopActivity { get; set; }
        public int TopActivityCount { get; set; }
        public int MusicSessions { get; set; }
        public double MusicHours { get; set; }
        public int Paintings { get; set; }
        public int Research { get; set; }
        public int TravelNotes { get; set; }
        public int Notes { get; set; }
        public int Stickers { get; set; }
        public int Quests { get; set; }
        public int Wishes { get; set; }
        public int FocusRounds { get; set; }
        public double FocusMinutes { get; set; }
        public int RainyDays { get; set; }
        public int SnowyDays { get; set; }
        public int Diaries { get; set; }
        /// <summary>这段时间里练熟的事（<see cref="Growth.Within"/>）。</summary>
        public List<string> Grown { get; set; } = new List<string>();
        /// <summary>有动静的月份（年终回顾用）。</summary>
        public int ActiveMonths { get; set; }

        /// <summary>什么都没有：这段时间她还没来，或者全关着。不写回顾。</summary>
        public bool IsEmpty => ChatDays == 0 && Activities == 0 && ActivityHours == 0 && MusicSessions == 0 && Paintings + Research + TravelNotes + Notes + Stickers + Quests + Wishes == 0
            && FocusRounds == 0 && Diaries == 0;
    }

    /// <summary>上次写到哪了（state\recap.json）。</summary>
    public sealed class RecapState
    {
        /// <summary>写过的最近一个月，「2026-11」。</summary>
        public string LastMonth { get; set; } = "";
        public int LastYear { get; set; }
        /// <summary>写好了、但文件没存上的（键 → 整篇 Markdown）：下次检查时只重试存盘，不再请她重写。</summary>
        public Dictionary<string, string> Unsaved { get; set; } = new Dictionary<string, string>();
        /// <summary>请她写、没写成的（键 → 几回）：满 <see cref="Recap.MaxTries"/> 回就只留数字。</summary>
        public Dictionary<string, int> Tries { get; set; } = new Dictionary<string, int>();

        /// <summary>手改坏、旧文件缺的补齐。</summary>
        public static void Fix(RecapState s)
        {
            s.LastMonth ??= "";
            s.Unsaved ??= new Dictionary<string, string>();
            s.Tries ??= new Dictionary<string, int>();
        }
    }

    /// <summary>
    /// 回顾：每月初回头看上个月，12-31 晚上回头看一整年。数字从事件簿、聊天记录、回忆册里数，给卡片和回忆册看；
    /// 她再用自己的口吻写几句（灵感服务，一次旁路），只拿数字和日记摘要当素材、不念数字。存成 .md（笔记文件夹的「回顾」子文件夹）。纯逻辑。
    /// </summary>
    public static class Recap
    {
        /// <summary>一期最多请她写几回（线路出错、她没出声）。</summary>
        public const int MaxTries = 3;

        private static readonly string[] Months = { "一月", "二月", "三月", "四月", "五月", "六月", "七月", "八月", "九月", "十月", "十一月", "十二月" };

        /// <summary>跨年前后（到元旦早上 8 点）：回顾、里程碑的卡片都不来打岔。早一点停，写到一半的也赶在倒数前弹完。</summary>
        public static bool NearNewYear(DateTime now) => now.Month == 12 && now.Day == 31 && now.TimeOfDay >= new TimeSpan(23, 25, 0) || now.Month == 1 && now.Day == 1 && now.Hour < 8;

        /// <summary>
        /// 只数真的聊天：他打的字（表情图、系统占位句不算），她回他的话（自己嘀咕的、主动开口的、写在纸条上的、没出声的不算）。
        /// msgs 是归档加上现在的历史，裁历史裁到一半断了电的话两头会有同一条，只数一次。
        /// </summary>
        public static List<(DateTime at, string role)> Talk(IEnumerable<Msg> msgs) =>
            ChatLog.Visible(msgs.Where(m => m != null).GroupBy(m => (m.At, m.Role, m.Content)).Select(g => g.First()).OrderBy(m => m.At).ToList(), int.MaxValue)
                .Where(l => !l.IsNote && (l.IsUser ? l.Text.Length > 0 : l.IsSpoken && !l.IsMonologue && !l.IsProactive && (l.Pic != null || !Speech.IsSilent(l.Text))))
                .Select(l => (l.At, l.IsUser ? "user" : "assistant")).ToList();

        public static string MonthName(int month) => Months[Math.Clamp(month, 1, 12) - 1];

        /// <summary>
        /// 现在该写哪一段：年终回顾在 12-31 晚上（YearEveHour 起），没见着就元旦后七天里补；月度回顾在每月 1~7 号写上个月。
        /// 两个都该写时先写年的。第一次装上时已经过了 7 号，上个月就不补了（调试命令能补）。
        /// </summary>
        public static RecapPeriod? Due(DateTime now, RecapConfig cfg, RecapState s)
        {
            if (NearNewYear(now)) return null;
            if (cfg.Yearly)
            {
                int? year = now.Month == 12 && now.Day == 31 && now.Hour >= cfg.YearEveHour ? now.Year
                    : now.Month == 1 && now.Day <= 7 ? now.Year - 1 : (int?)null;
                if (year is int y && s.LastYear < y) return RecapPeriod.Year(y);
            }
            if (cfg.Monthly && now.Day <= 7)
            {
                var prev = new DateTime(now.Year, now.Month, 1).AddMonths(-1);
                var p = RecapPeriod.Month(prev.Year, prev.Month);
                if (string.CompareOrdinal(s.LastMonth ?? "", p.Key) < 0) return p;
            }
            return null;
        }

        /// <summary>这一段过完了没有：月份过完、年份过完；12-31 晚上 YearEveHour 起算这一年过完（年终回顾那时写）。没过完的只能试写、预览，不记进度。</summary>
        public static bool Over(RecapPeriod p, DateTime now, RecapConfig cfg) =>
            p.To <= now || (p.IsYear && now.Year == p.From.Year && now.Month == 12 && now.Day == 31 && now.Hour >= cfg.YearEveHour);

        /// <summary>写完（或者没什么可写）以后记下来，下次不再写这一段。</summary>
        public static void MarkDone(RecapState s, RecapPeriod p)
        {
            if (p.IsYear) s.LastYear = Math.Max(s.LastYear, p.From.Year);
            else if (string.CompareOrdinal(s.LastMonth ?? "", p.Key) < 0) s.LastMonth = p.Key;
        }

        /// <summary>
        /// 数一段时间：事件簿（开工收工、应援、委托、专心、天气、主动开口）、聊天记录（时间和谁说的）、回忆册（画、笔记、游记、纸条、贴纸）、日记的日子。
        /// </summary>
        public static RecapStats Count(RecapPeriod p, IEnumerable<JournalEntry> journal, IEnumerable<(DateTime at, string role)> chat,
            IEnumerable<AlbumItem> album, IEnumerable<DateTime> diaryDays)
        {
            var s = new RecapStats();
            var months = new HashSet<int>();
            var talk = chat.Where(c => p.Contains(c.at)).ToList();
            s.HisLines = talk.Count(c => c.role == "user");
            s.HerLines = talk.Count(c => c.role == "assistant");
            s.ChatDays = talk.Where(c => c.role == "user").Select(c => c.at.Date).Distinct().Count();
            foreach (var c in talk) months.Add(c.at.Month);

            var names = new Dictionary<string, int>();
            DateTime? started = null;
            var weatherDays = new Dictionary<DateTime, string>();
            foreach (var e in journal.Where(e => p.Contains(e.At)).OrderBy(e => e.At))
            {
                months.Add(e.At.Month);
                switch (e.Kind)
                {
                    case JournalKinds.ActivityStarted:
                        s.Activities++;
                        string name = (e.Get("name") ?? "").Trim();
                        if (name.Length > 0) names[name] = names.TryGetValue(name, out int n) ? n + 1 : 1;
                        started = e.At;
                        break;
                    case JournalKinds.ActivityEnded:
                        // 实际用时自己记着；老的记录里没有，拿开始和结束去减（中间电脑睡过去的会多算）
                        if (Number(e.Get("spend")) is > 0 and var spent) s.ActivityHours += spent / 60;
                        else if (started is DateTime st && e.At - st < TimeSpan.FromHours(12)) s.ActivityHours += (e.At - st).TotalHours;
                        started = null;
                        break;
                    case JournalKinds.Music:
                        s.MusicSessions++;
                        s.MusicHours += Number(e.Get("minutes")) / 60;
                        break;
                    case JournalKinds.QuestDone: s.Quests++; break;
                    case JournalKinds.WishMet: s.Wishes++; break;
                    case JournalKinds.HerInitiative: s.Initiatives++; break;
                    case JournalKinds.Focus:
                        s.FocusRounds++;
                        double m = Number(e.Get("minutes"));
                        if (m <= 0) m = Number(new string(e.Text.SkipWhile(ch => !char.IsDigit(ch)).TakeWhile(char.IsDigit).ToArray()));
                        s.FocusMinutes += m;
                        break;
                    case JournalKinds.Weather:
                        weatherDays[e.At.Date] = e.Text;
                        break;
                }
            }
            s.RainyDays = weatherDays.Values.Count(t => t.Contains('雨'));
            s.SnowyDays = weatherDays.Values.Count(t => t.Contains('雪'));
            if (names.Count > 0)
            {
                var top = names.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).First();
                (s.TopActivity, s.TopActivityCount) = (top.Key, top.Value);
            }

            foreach (var a in album.Where(a => p.Contains(a.At)))
            {
                months.Add(a.At.Month);
                switch (a.Kind)
                {
                    case AlbumKind.Painting: s.Paintings++; break;
                    case AlbumKind.Research: s.Research++; break;
                    case AlbumKind.Travel: s.TravelNotes++; break;
                    case AlbumKind.Note: s.Notes++; break;
                    case AlbumKind.Sticker: s.Stickers++; break;
                }
            }
            s.Diaries = diaryDays.Where(p.Contains).Select(d => d.Date).Distinct().Count();
            s.ActiveMonths = months.Count;
            return s;
        }

        private static double Number(string? v) =>
            double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && d > 0 && !double.IsInfinity(d) ? d : 0;

        private static string Hours(double h) => h >= 10 ? h.ToString("0", CultureInfo.InvariantCulture) : h.ToString("0.#", CultureInfo.InvariantCulture);

        /// <summary>
        /// 数字写成几行（没有的不写）。you 是怎么称呼他：卡片上写「你」，给灵感服务的素材写「他」。
        /// </summary>
        public static List<string> Lines(RecapStats s, string you = "你")
        {
            var l = new List<string>();
            if (s.ChatDays > 0)
                l.Add($"聊天 {s.ChatDays} 天，{you}说了 {s.HisLines} 句，她回了 {s.HerLines} 句" + (s.Initiatives > 0 ? $"，她主动和{you}说话 {s.Initiatives} 次" : ""));
            if (s.Activities > 0)
                l.Add($"工作、学习、玩耍 {s.Activities} 次" + (s.ActivityHours >= 1 ? $"，共 {Hours(s.ActivityHours)} 小时" : "")
                    + (s.TopActivity != null ? $"；最常做「{s.TopActivity}」（{s.TopActivityCount} 次）" : ""));
            else if (s.ActivityHours > 0)
                l.Add("工作、学习、玩耍共 " + (s.ActivityHours >= 1 ? $"{Hours(s.ActivityHours)} 小时"
                    : s.ActivityHours * 60 < 1 ? "不到 1 分钟" : $"{s.ActivityHours * 60:0} 分钟"));
            if (s.MusicSessions > 0) l.Add($"跟着音乐应援 {s.MusicSessions} 场" + (s.MusicHours >= 1 ? $"，共 {Hours(s.MusicHours)} 小时" : ""));
            var works = new List<string>();
            if (s.Paintings > 0) works.Add($"画了 {s.Paintings} 张画");
            if (s.Research > 0) works.Add($"写了 {s.Research} 篇笔记");
            if (s.TravelNotes > 0) works.Add($"旅行回来写了 {s.TravelNotes} 篇游记");
            if (works.Count > 0) l.Add(string.Join("，", works));
            if (s.Grown.Count > 0) l.Add(string.Join("，", s.Grown));
            var bond = new List<string>();
            if (s.Quests > 0) bond.Add($"完成小委托 {s.Quests} 个");
            if (s.Stickers > 0) bond.Add($"攒了 {s.Stickers} 枚贴纸");
            if (s.Notes > 0) bond.Add($"给{you}写了 {s.Notes} 张小纸条");
            if (s.Wishes > 0) bond.Add($"实现心愿 {s.Wishes} 个");
            if (bond.Count > 0) l.Add(string.Join("，", bond));
            if (s.FocusRounds > 0) l.Add($"陪{you}专心 {s.FocusRounds} 轮" + (s.FocusMinutes > 0 ? $"，共 {s.FocusMinutes:0} 分钟" : ""));
            var sky = new List<string>();
            if (s.RainyDays > 0) sky.Add($"下雨 {s.RainyDays} 天");
            if (s.SnowyDays > 0) sky.Add($"下雪 {s.SnowyDays} 天");
            if (sky.Count > 0) l.Add(string.Join("，", sky));
            if (s.Diaries > 0) l.Add($"写了 {s.Diaries} 篇日记");
            return l;
        }

        /// <summary>日记摘要挑一部分当素材：多了就均匀地挑 max 篇，按日子排。</summary>
        public static List<string> PickDiaries(IEnumerable<(DateTime day, string summary)> diaries, RecapPeriod p, int max)
        {
            var list = diaries.Where(d => p.Contains(d.day) && !string.IsNullOrWhiteSpace(d.summary)).OrderBy(d => d.day).ToList();
            if (list.Count > max && max > 0)
            {
                double step = (double)list.Count / max;
                list = Enumerable.Range(0, max).Select(i => list[(int)(i * step)]).ToList();
            }
            return list.Select(d => $"{d.day.ToString("MM-dd", CultureInfo.InvariantCulture)} {d.summary.Replace("\n", " ").Trim()}").ToList();
        }

        /// <summary>给灵感服务的指令：素材（数字、日记摘要；年终还有每个月的一行），第一行标题，后面正文；别念数字、别编。</summary>
        public static string Instruction(RecapPeriod p, RecapStats s, IReadOnlyList<string> diaries, IReadOnlyList<string>? monthLines = null)
        {
            var parts = new List<string>
            {
                p.IsYear ? $"{p.From.Year} 年过到头了，这是你和他这一年的素材：" : $"{p.Name}过完了，这是你和他{p.Name}的素材：",
            };
            parts.AddRange(Lines(s, "他").Select(x => "- " + x));
            if (monthLines != null && monthLines.Count > 0) { parts.Add("每个月："); parts.AddRange(monthLines.Select(x => "- " + x)); }
            if (diaries.Count > 0) { parts.Add("你的日记摘要："); parts.AddRange(diaries.Select(x => "- " + x)); }
            parts.Add(p.IsYear
                ? "用你自己的口吻写一段年终回顾给他看。第一行写一个小标题，不超过 12 个字，不加书名号；第二行起写正文：六到十句，不超过 350 个字。" + Pick(diaries, "几件") + "说说这一年的心情，最后对新的一年说一句。"
                : $"用你自己的口吻写一段{p.Name}的回顾给他看。第一行写一个小标题，不超过 12 个字，不加书名号；第二行起写正文：四到六句，不超过 200 个字。{Pick(diaries, "一两件")}说说这个月的心情，可以对下个月说一句。");
            parts.Add("数字卡片上已经有了，正文里说成「常常」「偶尔」就好；只写素材里有的事。");
            return string.Join("\n", parts);
        }

        /// <summary>有日记才叫她挑事情说：素材里只剩数字时叫她挑，她只能编。</summary>
        private static string Pick(IReadOnlyList<string> diaries, string some) => diaries.Count > 0 ? $"从日记里挑{some}你最记得的事说说，" : "";

        /// <summary>灵感服务写回来的：第一行当标题（去掉 #、书名号、引号），后面当正文；只有一行就用「十一月回顾」当标题。</summary>
        public static (string title, string text) Parse(string? reply, RecapPeriod p)
        {
            var lines = (reply ?? "").Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            string fallback = p.Name + "回顾";
            if (lines.Count == 0) return (fallback, "");
            string head = lines[0].TrimStart('#').Trim().Trim('《', '》', '「', '」', '“', '”', '"').Trim();
            if (head.StartsWith("标题", StringComparison.Ordinal)) head = head.Substring(2).TrimStart('：', ':', ' ').Trim();
            if (lines.Count == 1 || head.Length == 0 || head.Length > 20) return (fallback, string.Join("\n", lines));
            return (head, string.Join("\n", lines.Skip(1)));
        }

        /// <summary>文件名：「回顾_2026-11.md」「回顾_2026.md」。</summary>
        public static string FileName(RecapPeriod p) => $"回顾_{p.Key}.md";

        /// <summary>旁注：「十一月回顾 · 12-01 写」。</summary>
        public static string Meta(RecapPeriod p, DateTime written) => $"{p.Name}回顾 · {written.ToString("MM-dd", CultureInfo.InvariantCulture)} 写";

        /// <summary>
        /// 存成 .md：「# 标题」、旁注、数字（每行「- 」开头）、她写的话。没写话（关着、没额度）时只有数字。
        /// </summary>
        public static string Markdown(RecapPeriod p, DateTime written, string title, IReadOnlyList<string> lines, string? text)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("# ").Append(title).Append("\n\n").Append(Meta(p, written)).Append("\n\n");
            foreach (var l in lines) sb.Append("- ").Append(l).Append('\n');
            if (!string.IsNullOrWhiteSpace(text)) sb.Append('\n').Append(text!.Trim()).Append('\n');
            return sb.ToString();
        }

        /// <summary>从文件名认出是哪一段：「回顾_2026-11」→ 十一月，「回顾_2026」→ 2026 年；不认识返回 null。</summary>
        public static RecapPeriod? PeriodOf(string fileName)
        {
            string name = Path.GetFileNameWithoutExtension(fileName);
            return name.StartsWith("回顾_", StringComparison.Ordinal) ? RecapPeriod.Parse(name.Substring(3)) : null;
        }
    }
}
