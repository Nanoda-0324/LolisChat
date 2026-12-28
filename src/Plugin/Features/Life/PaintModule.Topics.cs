#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Bond;
using LolisChat.Features.Companion;
using LolisChat.Features.Expression;
using LolisChat.Features.Life;

namespace LolisChat.Plugin
{
    /// <summary>画画模块的一部分：今天有哪些事能画。都是已经记下来的，各跟着自己的开关走，不为了选题多查一次。</summary>
    internal sealed partial class PaintModule
    {
        /// <summary>研究过的问题几天里算「最近的事」。</summary>
        private const int ResearchDays = 3;

        /// <summary>不问她想画什么、或者设成只用固定方向时，没有今天的事。</summary>
        private IReadOnlyList<PaintTopic> TodayTopics()
        {
            var cfg = Cfg;
            if (!cfg.AskIdea || !cfg.FromToday) return Array.Empty<PaintTopic>();
            try { return PaintTopics.FromToday(Today(cfg)).Where(t => MayUse(t.Kind, t.Text, cfg)).ToList(); }
            catch (Exception ex) { Log.Write("画画：今天的事没理出来，照固定方向画：" + ex.Message); return Array.Empty<PaintTopic>(); }
        }

        /// <summary>
        /// 这一种题材现在还能不能用：今天的事各跟着自己的开关，固定方向得还写在设置里。
        /// 抽题材时问一次，想画什么之前再问一次：抽完到想之间他可能关掉了，重启后接着做的那张更可能。
        /// </summary>
        private bool MayUse(PaintTopicKind kind, string text, PaintConfig cfg)
        {
            var set = _host.Settings;
            return kind is PaintTopicKind.Direction or PaintTopicKind.Chat ? PaintTopics.Directions(cfg.Themes).Any(d => d.Text == text)
                : cfg.FromToday && kind switch
                {
                    PaintTopicKind.Quest => set.Quests.Value.Enabled,
                    PaintTopicKind.Song => set.Senses.Value.Music,
                    PaintTopicKind.Weather => set.Weather.Value is { Enabled: true, InState: true },
                    PaintTopicKind.Mood => _host.ProactiveConfig.Morale.Enabled,
                    PaintTopicKind.Book => set.Bookshelf.Value.Enabled,
                    PaintTopicKind.Research => set.Growth.Value.Lore,
                    _ => true,
                };
        }

        private PaintToday Today(PaintConfig cfg)
        {
            var day = DayTimeline.DayOf(_k.Clock.Now);
            var (from, to) = DayTimeline.Bounds(day);
            var entries = _k.Journal.Read(from, to);
            double morale = _host.Morale?.Value ?? MoraleBand.NormalFrom;
            return new PaintToday
            {
                Research = Lores.Distinct((_host.Lore?.Invoke() ?? Array.Empty<Lore>()).Where(l => (_k.Clock.Now - l.At).TotalDays is >= 0 and < ResearchDays)).Select(l => l.Topic).ToList(),
                Works = DayTimeline.Digest(entries).Activities.Where(w => !PaintLogic.IsPaintWork(cfg, w)).ToList(),
                Quests = DayTimeline.Quests(entries).Where(q => q.Done).Select(q => q.Title.Split(" ×")[0]).Distinct().ToList(),
                Song = _host.TopSongs?.Invoke(SongBook.Keep).Where(s => DayTimeline.DayOf(s.LastAt) == day).MaxBy(s => s.LastAt)?.Title,
                Weather = _host.Weather?.Current()?.Now,
                Festival = _k.World.Current.Festival,
                Mood = morale is >= MoraleBand.NormalFrom and < MoraleBand.NormalTo ? null : MoraleBand.Of(morale, _host.Morale?.Style).Name,
                Book = _host.CurrentBook?.Invoke().file == null ? null : BookshelfModule.TitleIn(entries.LastOrDefault(e => BookshelfModule.TitleIn(e.Text) != null)?.Text),
            };
        }
    }
}
