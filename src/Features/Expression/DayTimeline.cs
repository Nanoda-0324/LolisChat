#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;
using LolisChat.Kernel.Journal;

namespace LolisChat.Features.Expression
{
    /// <summary>「她的一天」里一件事的种类：决定小圆点的颜色和怎么写。</summary>
    public enum DayKind
    {
        /// <summary>她主动找你说的话。</summary>
        Talk,
        /// <summary>她自己嘀咕的。</summary>
        Mutter,
        /// <summary>生活里的事：开始干活、委托、读书、构思、选题……</summary>
        Life,
        /// <summary>好事：委托完成、贴贴、解锁、心气涨了。</summary>
        Up,
        /// <summary>不太好的事：委托过期、没回应、画到一半停了。</summary>
        Down,
        /// <summary>画画（草稿、涂色、成画，带图）。</summary>
        Paint,
        /// <summary>写好一篇研究笔记、一条小记。</summary>
        Research,
        /// <summary>心气换档。</summary>
        Mood,
        /// <summary>VPet 自己的提示（升级、结算……）。</summary>
        VPet,
        /// <summary>你们之间的里程碑（认识 100 天……）。单独一类：不当做梦的素材（<see cref="Dream.Facts"/> 只挑列出来的几类）。</summary>
        Milestone,
    }

    /// <summary>时间线上的一行。</summary>
    public sealed class DayItem
    {
        public DateTime At { get; init; }
        public DayKind Kind { get; init; }
        public string Text { get; init; } = "";
        /// <summary>配图（画画的过程图、成画）。</summary>
        public string? Image { get; init; }
        /// <summary>事件簿里的种类（<see cref="JournalKinds"/>）。</summary>
        public string Source { get; init; } = "";
    }

    /// <summary>一天的小结：顶上那一排数。</summary>
    public sealed class DaySummary
    {
        public int Talks { get; init; }
        public int Mutters { get; init; }
        public int Paintings { get; init; }
        public int Research { get; init; }
        public int QuestsDone { get; init; }
        public int QuestsMissed { get; init; }
        public int Pages { get; init; }
        /// <summary>干完的活（工作、学习、玩耍做到时间的；中途停的不算）。</summary>
        public int Activities { get; init; }
        /// <summary>这一天心气的头一个档位和最后一个档位（「有点闷」）；没换过档是 null。</summary>
        public string? FirstMood { get; init; }
        public string? LastMood { get; init; }
        public bool Empty { get; init; }
    }

    /// <summary>回忆册「那天」的缩略里时间线数不出来的几样：干了哪些活、应援几场多久、天气。</summary>
    public sealed class DayDigest
    {
        public IReadOnlyList<string> Activities { get; init; } = Array.Empty<string>();
        public int MusicSessions { get; init; }
        public double MusicMinutes { get; init; }
        public string? Weather { get; init; }
    }

    /// <summary>这一天的一个委托：完成的还是错过的、叫什么、旁注（「今日委托 · 做到 8/16」，早先的记录没有）。</summary>
    public sealed class DayQuest
    {
        public DateTime At { get; init; }
        public bool Done { get; init; }
        public string Title { get; init; } = "";
        public string? Detail { get; init; }
    }

    /// <summary>
    /// 「她的一天」：把事件簿里某一天的记录排成一条时间线，再数一数。纯逻辑，界面层照着画。
    /// 一天从早上 4 点算到第二天 4 点（和预算一样）：凌晨还在聊的算前一天。
    /// 认的是事件簿里的这些：她开口、嘀咕、心气换档、跟着音乐应援（够 <see cref="MusicMinutes"/> 分钟的），里程碑，以及聊天记录里插的那些小事（note.*）。别的种类不上时间线
    /// （开工、收工有表现模块记的「开始玩耍 · 跳绳」「完成 · 跳绳」小标签，工作日志那两条不再重复上）。
    /// </summary>
    public static class DayTimeline
    {
        public const int DayStartHour = 4;

        /// <summary>应援不到这么多分钟的不上时间线（VPet 的应援常常一响就起、一停就落）。</summary>
        public const double MusicMinutes = 2;

        /// <summary>某个时刻算哪一天（日期部分）。</summary>
        public static DateTime DayOf(DateTime t) => t.Hour < DayStartHour ? t.Date.AddDays(-1) : t.Date;

        /// <summary>某一天的起止（含起点，不含终点）。</summary>
        public static (DateTime from, DateTime to) Bounds(DateTime day) => (day.Date.AddHours(DayStartHour), day.Date.AddDays(1).AddHours(DayStartHour));

        public static IReadOnlyList<DayItem> Build(IEnumerable<JournalEntry> entries) =>
            entries.Select(ToItem).Where(i => i != null).Select(i => i!).OrderBy(i => i.At).ToList();

        private static DayItem? ToItem(JournalEntry e)
        {
            string text = (e.Text ?? "").Trim();
            if (text.Length == 0) return null;
            DayKind? kind = e.Kind switch
            {
                JournalKinds.HerInitiative => DayKind.Talk,
                JournalKinds.Monologue => DayKind.Mutter,
                JournalKinds.MoraleBand => DayKind.Mood,
                JournalKinds.Music when Minutes(e) >= MusicMinutes => DayKind.Life,
                JournalKinds.TravelStarted or JournalKinds.TravelEnded or JournalKinds.TravelNote => DayKind.Life,
                JournalKinds.Weather or JournalKinds.Errand or JournalKinds.PlaySession => DayKind.Life,
                JournalKinds.Focus => DayKind.Up,
                JournalKinds.Milestone => DayKind.Milestone,
                "note.life" => DayKind.Life,
                "note.up" => DayKind.Up,
                "note.down" => DayKind.Down,
                "note.paint" => DayKind.Paint,
                "note.ok" => text.StartsWith("研究笔记", StringComparison.Ordinal) || text.StartsWith("小记 · ", StringComparison.Ordinal) ? DayKind.Research : DayKind.Up,
                "note.sys" or ChatNotes.Prefix + ChatNote.His or ChatNotes.Prefix + ChatNote.Hers => DayKind.VPet,
                _ => null,
            };
            if (kind == null) return null;
            if (kind == DayKind.VPet && text.StartsWith("VPet · ", StringComparison.Ordinal)) text = text.Substring("VPet · ".Length);
            if (e.Kind == ChatNotes.Prefix + ChatNote.His) text = "你选了 · " + text;
            return new DayItem { At = e.At, Kind = kind.Value, Text = text, Image = e.Get("image"), Source = e.Kind };
        }

        private static double Minutes(JournalEntry e) =>
            double.TryParse(e.Get("minutes"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var m) ? m : 0;

        public static DaySummary Summarize(IReadOnlyList<DayItem> items)
        {
            var moods = items.Where(i => i.Kind == DayKind.Mood).Select(i => MoodWord(i.Text)).Where(w => w != null).ToList();
            return new DaySummary
            {
                Talks = items.Count(i => i.Kind == DayKind.Talk),
                Mutters = items.Count(i => i.Kind == DayKind.Mutter),
                Paintings = items.Count(i => i.Kind == DayKind.Paint && (i.Text.StartsWith("画作完成", StringComparison.Ordinal) || i.Text.StartsWith("涂鸦完成", StringComparison.Ordinal))),
                Research = items.Count(i => i.Kind == DayKind.Research),
                // 「委托完成 · 心气 +11」是心气飘字记的小标签，不是又完成了一个
                QuestsDone = items.Count(i => i.Kind == DayKind.Up && i.Text.StartsWith("委托完成", StringComparison.Ordinal) && !ChatNotes.IsMoraleText(i.Text)),
                QuestsMissed = items.Count(i => i.Kind == DayKind.Down && i.Text.StartsWith("委托过期", StringComparison.Ordinal) && !ChatNotes.IsMoraleText(i.Text)),
                Pages = items.Count(i => i.Kind == DayKind.Life && i.Text.StartsWith("读书", StringComparison.Ordinal)),
                Activities = items.Count(i => i.Kind == DayKind.Life && i.Text.StartsWith("完成 · ", StringComparison.Ordinal)),
                FirstMood = moods.FirstOrDefault(),
                LastMood = moods.LastOrDefault(),
                Empty = items.Count == 0,
            };
        }

        /// <summary>
        /// 回忆册「那天」的缩略：这天干了哪些活（工作日志里开工、收工的名字，加上「完成 · 跳绳」小标签，按先后、同一件只算一次）、
        /// 跟着音乐应援了几场多久（够 <see cref="MusicMinutes"/> 分钟的）、那天的天气。工作日志不上时间线（有小标签重复），这里要算上：
        /// 1.x 导进来的老日子只有工作日志。
        /// </summary>
        public static DayDigest Digest(IEnumerable<JournalEntry> entries)
        {
            var list = entries.OrderBy(e => e.At).ToList();
            var acts = new List<string>();
            void Act(string? name) { name = (name ?? "").Trim(); if (name.Length > 0 && !acts.Contains(name)) acts.Add(name); }
            int music = 0;
            double minutes = 0;
            string? weather = null;
            foreach (var e in list)
            {
                string text = (e.Text ?? "").Trim();
                switch (e.Kind)
                {
                    case JournalKinds.ActivityStarted:
                    case JournalKinds.ActivityEnded:
                        Act(e.Get("name"));
                        break;
                    case "note.life" when text.StartsWith("完成 · ", StringComparison.Ordinal):
                        Act(text.Substring("完成 · ".Length));
                        break;
                    case JournalKinds.Music when Minutes(e) >= MusicMinutes:
                        music++;
                        minutes += Minutes(e);
                        break;
                    case JournalKinds.Weather when text.Length > 0:
                        weather ??= text.StartsWith("天气 · ", StringComparison.Ordinal) ? text.Substring("天气 · ".Length) : text;
                        break;
                }
            }
            return new DayDigest { Activities = acts, MusicSessions = music, MusicMinutes = minutes, Weather = weather };
        }

        /// <summary>有记录的日子（「那天」能翻的、日历上加粗的）：时间线上有东西，或者她那天开过工、收过工。</summary>
        public static IEnumerable<DateTime> Days(IEnumerable<JournalEntry> entries) =>
            entries.Where(e => e.Kind == JournalKinds.ActivityStarted || e.Kind == JournalKinds.ActivityEnded || ToItem(e) != null)
                .Select(e => DayOf(e.At)).Distinct();

        /// <summary>
        /// 这一天的委托：完成了哪些、错过了哪些（事件簿里委托模块记的那两种），按先后。
        /// 种类和做到哪是 12-18 以后才记的，更早的只有名字。
        /// </summary>
        public static IReadOnlyList<DayQuest> Quests(IEnumerable<JournalEntry> entries)
        {
            var list = new List<DayQuest>();
            foreach (var e in entries.OrderBy(e => e.At))
            {
                bool done = e.Kind == JournalKinds.QuestDone;
                if (!done && e.Kind != JournalKinds.QuestExpired) continue;
                string title = (e.Text ?? "").Trim();
                int dot = title.IndexOf(" · ", StringComparison.Ordinal);
                if (dot >= 0) title = title.Substring(dot + 3).Trim();
                if (title.Length == 0) continue;
                string? kind = e.Get(QuestKindKey) switch
                {
                    "daily" => "今日委托",
                    "care" => "她关心你的",
                    "quick" => "随口一句",
                    _ => null,
                };
                string? progress = e.Get(QuestProgressKey);
                var detail = new List<string>();
                if (kind != null) detail.Add(kind);
                if (!done && !string.IsNullOrEmpty(progress)) detail.Add("进度 " + progress);
                list.Add(new DayQuest { At = e.At, Done = done, Title = title, Detail = detail.Count == 0 ? null : string.Join(" · ", detail) });
            }
            return list;
        }

        /// <summary>委托事件里记种类的键（daily / care / quick）和记进度的键（「8/16」）。</summary>
        public const string QuestKindKey = JournalKeys.Quest, QuestProgressKey = "progress";

        /// <summary>「心气 · 有点闷（他好久没跟你说话了）」→「有点闷」。</summary>
        public static string? MoodWord(string text)
        {
            string t = text.StartsWith("心气 · ", StringComparison.Ordinal) ? text.Substring("心气 · ".Length) : text;
            int paren = t.IndexOf('（');
            if (paren >= 0) t = t.Substring(0, paren);
            t = t.Trim();
            return t.Length == 0 ? null : t;
        }
    }
}
