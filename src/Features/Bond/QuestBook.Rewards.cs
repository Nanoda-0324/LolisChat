using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;
using LolisChat.Kernel.Journal;

namespace LolisChat.Features.Bond
{
    public sealed partial class QuestBook
    {
        // 只在确实要完成时留回退副本。写入失败不能按已经完成发奖、贴纸或发谢礼。
        private QuestState BeforeDone() => _path == null ? null : State.BeforeDone();

        private bool SaveDone(QuestState before)
        {
            if (SaveLocked()) return true;
            if (before != null) State = before;
            return false;
        }

        private readonly List<(Quest quest, int streak)> _retryRewards = new();
        private List<Quest> _loadedRewards;

        internal void Award(JournalBook journal, Quest q, bool defer = false)
        {
            int streak = State.Streak;
            if (defer || !Post(journal, q, streak)) lock (_sync) _retryRewards.Add((q, streak));
        }

        // 完成记录和贴纸已存上，事件可能没写完。启动后核对最近一天，不追发更早的旧档。
        internal void RetryRewards(JournalBook journal, DateTime now)
        {
            List<(Quest quest, int streak)> pending;
            lock (_sync)
            {
                if (!Ready) return;
                if (_loadedRewards != null)
                {
                    foreach (var q in _loadedRewards)
                        if (q.DoneAt is DateTime at && at <= now && now - at < TimeSpan.FromDays(1)
                            && !string.IsNullOrEmpty(q.Id) && State.Stickers.Any(s => s.QuestId == q.Id && s.At == at)
                            && !_retryRewards.Any(p => p.quest.Id == q.Id))
                            _retryRewards.Add((q, State.StreakDay == QuestGen.DayKey(q.IssuedAt == default ? at : q.IssuedAt) ? State.Streak : 0));
                    _loadedRewards = null;
                }
                if (_retryRewards.Count == 0) return;
                pending = _retryRewards.ToList();
            }
            var from = pending.Min(p => p.quest.DoneAt.Value).Date;
            var to = pending.Max(p => p.quest.DoneAt.Value).Date.AddDays(1);
            if (!journal.TryRead(from, to, e => e.Kind == JournalKinds.QuestDone, out var entries)) return;
            foreach (var p in pending)
            {
                var q = p.quest;
                // 旧事件没有编号，遇到同名同一刻的也不再发。
                bool seen = entries.Any(e => e.Get(JournalKeys.QuestId) == q.Id ||
                    (e.Get(JournalKeys.QuestId) == null && e.Text == "委托完成 · " + QuestText.Title(q)
                    && Math.Abs((e.At - q.DoneAt.Value).TotalSeconds) < 60));
                if (seen || Post(journal, q, p.streak)) lock (_sync) _retryRewards.Remove(p);
            }
        }

        private static bool Post(JournalBook journal, Quest q, int streak)
        {
            var data = DoneReward(q).ToData();
            data[JournalKeys.QuestId] = q.Id;
            data[JournalKeys.Quest] = q.Daily ? "daily" : q.Care ? "care" : "quick";
            if (q.Daily) data[JournalKeys.Streak] = Num.Format($"{streak}");
            return journal.TryAdd(JournalKinds.QuestDone, "委托完成 · " + QuestText.Title(q), data, q.DoneAt);
        }
    }
}
