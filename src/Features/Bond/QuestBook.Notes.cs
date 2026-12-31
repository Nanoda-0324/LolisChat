using System;
using System.Collections.Generic;
using System.Linq;

namespace LolisChat.Features.Bond
{
    // 委托簿的「纸条、回信、谢礼」：该写的小纸条、他的回信、心愿簿里贴纸和纸条的副本、连续天数。类的说明在 QuestBook.cs。
    public sealed partial class QuestBook
    {
        /// <summary>排一张小纸条：到了里程碑，或者调试。</summary>
        public void QueueNote(string reason) { lock (_sync) { State.PendingNotes.Add(reason); SaveLocked(); } }

        /// <summary>该写的小纸条（原因）；没有返回 null。</summary>
        public string PeekNote() { lock (_sync) return State.PendingNotes.FirstOrDefault(); }

        /// <summary>他在某张纸条下面回了一句（再回就换掉原来那句，她要重新读一遍）。找不到那张、写的是空的、存不上，返回 false（存不上时纸条照旧，回信不算写上）。</summary>
        public bool ReplyToNote(DateTime noteAt, string text, DateTime now)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            lock (_sync)
            {
                var n = State.Notes.FirstOrDefault(x => x.At == noteAt);
                if (n == null) return false;
                var (reply, at, read) = (n.Reply, n.ReplyAt, n.ReplyRead);
                n.Reply = text.Trim();
                n.ReplyAt = now;
                n.ReplyRead = false;
                if (SaveLocked()) return true;
                (n.Reply, n.ReplyAt, n.ReplyRead) = (reply, at, read);   // 没存上：别让界面当成回好了
                return false;
            }
        }

        /// <summary>
        /// 交换日记：他的回信她第二天才读到——回在今天以前（按早上 4 点分天）、她还没读过的那张（最早的那张先读）。
        /// 读了就记上「读过了」，所以每封只给她看一次。没有返回 null。
        /// </summary>
        public QuestNote TakeReplyToRead(DateTime now)
        {
            var today = QuestGen.NightStart(now);
            lock (_sync)
            {
                var n = State.Notes.Where(x => x.Reply != null && !x.ReplyRead && x.ReplyAt is DateTime r && r < today).OrderBy(x => x.ReplyAt).FirstOrDefault();
                if (n == null) return null;
                n.ReplyRead = true;
                SaveLocked();
                return new QuestNote { At = n.At, Reason = n.Reason, Text = n.Text, Reply = n.Reply, ReplyAt = n.ReplyAt, ReplyRead = true };
            }
        }

        /// <summary>纸条写好了（text 为空 = 没写出来，也划掉这条原因，别反复调接口）。</summary>
        public void NoteWritten(string reason, string text, DateTime now)
        {
            lock (_sync)
            {
                State.PendingNotes.Remove(reason);
                KeepNote(reason, text, now);
            }
        }

        internal bool KeepNote(string reason, string text, DateTime now)
        {
            lock (_sync)
            {
                if (!string.IsNullOrWhiteSpace(text))
                {
                    State.Notes.Add(new QuestNote { At = now, Reason = reason, Text = text.Trim() });
                    if (State.Notes.Count > NotesMax) State.Notes.RemoveRange(0, State.Notes.Count - NotesMax);
                }
                return SaveDeliveryLocked();
            }
        }

        /// <summary>心愿簿窗口用：贴纸和纸条的副本（新的在前）。</summary>
        public (List<Sticker> stickers, List<QuestNote> notes, int streak) Snapshot(DateTime now)
        {
            int streak = CurrentStreak(now);
            lock (_sync)
                return (State.Stickers.AsEnumerable().Reverse().Select(s => new Sticker { QuestId = s.QuestId, Kind = s.Kind, Daily = s.Daily, Title = s.Title, At = s.At, Comment = s.Comment }).ToList(),
                        State.Notes.AsEnumerable().Reverse().Select(n => new QuestNote { At = n.At, Reason = n.Reason, Text = n.Text, Reply = n.Reply, ReplyAt = n.ReplyAt, ReplyRead = n.ReplyRead }).ToList(),
                        streak);
        }

        private void CountStreakLocked(DateTime now)
        {
            string today = QuestGen.DayKey(now);
            if (State.StreakDay == today) return;
            string yesterday = QuestGen.DayKey(now.AddDays(-1));
            if (State.StreakDay == yesterday) State.Streak++;
            else
            {
                // 时钟曾跳到未来再校正时，用已有的每日贴纸接上昨天，不把未来那天也算进来。
                var days = State.Stickers.Where(s => s.Daily && s.At != default).Select(s => QuestGen.DayStart(IssuedLocked(s))).ToHashSet();
                State.Streak = 1;
                for (var day = QuestGen.DayStart(now).AddDays(-1); days.Contains(day); day = day.AddDays(-1)) State.Streak++;
            }
            State.StreakDay = today;
            State.BestStreak = Math.Max(State.BestStreak, State.Streak);
        }

        // ---- 谢礼 ----

        public string PeekGift() { lock (_sync) return State.PendingGifts.FirstOrDefault(); }
        /// <summary>划掉一份谢礼。没存上就还留着、返回 false：画一张要花钱，不能重启又来一遍。</summary>
        public bool GiftDone(string reason) { lock (_sync) return TakeLocked(State.PendingGifts, reason, firstOnly: false); }
    }
}
