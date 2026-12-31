using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using LolisChat.Core;
using LolisChat.Kernel;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Time;

namespace LolisChat.Features.Bond
{
    /// <summary>
    /// 小委托：她向他颁布的小事（摸摸头、抱抱、投喂、陪聊、一起听歌、早点睡），系统看得见就自动判定完成。
    /// 两种节奏：每天一个「今日委托」（一整天、奖励大），和不定时的「随口一句」（限时十几分钟、奖励小）。
    /// 这里是纯逻辑（出题、记进度、过期、存盘），不碰 VPet；插件那边负责听事件、让她开口、发奖励。
    /// 第二步加了：她自己判定的（Ask 聊点特别的、Water 喝水回来说一声，她用 quest_done 勾掉）、她管你的（Water、Walk 起来走走）；
    /// 每完成一个往心愿簿贴一枚贴纸，第一次完成某类 / 连续几天时她写一张小纸条。
    /// 第三步：贴纸攒到 10 / 30 / 60 / 100… 解锁小约定（专属称呼、专属口头禅、小话题，她自己想、写进实况）；
    /// 心愿簿里有里程碑（贴纸数、最长连续天数、九类都做过）；今日委托连续满 7 天可以画一张谢礼（要花钱，默认关）。
    ///
    /// 委托簿：出题、记进度、过期、存盘。线程安全（事件线程、定时器线程都会调）。
    /// 各 On* 返回这一下刚完成的委托（调用方去发奖励）。
    /// 分在四个文件里：这里是出题、过期、存盘；QuestBook.Progress.cs 进度和判定；QuestBook.Notes.cs 纸条、回信、谢礼；QuestBook.Unlocks.cs 小约定和里程碑。
    /// </summary>
    public sealed partial class QuestBook
    {
        public const int HistoryMax = 100;
        private readonly object _sync = new object();
        private readonly string _path;
        public QuestState State { get; private set; } = new QuestState();

        /// <summary>
        /// 委托簿真读到了（或者确实没有、坏了从空的开始）。文件在但暂时读不到时为 false：这时不出题、不存盘
        /// （存盘会把原来的纸条、回信、贴纸盖掉），过一会儿 <see cref="TryReload"/> 再读。
        /// </summary>
        public bool Ready { get; private set; } = true;

        public QuestBook(string path)
        {
            _path = path;
            Read();
        }

        /// <summary>上次没读到：再读一次。读到了（或者本来就好好的）返回 true。</summary>
        public bool TryReload()
        {
            lock (_sync)
            {
                if (Ready) return true;
                Read();
                if (Ready) Log.Write("委托簿：这次读到了");
                return Ready;
            }
        }

        private void Read()
        {
            var r = _path == null ? new ReadResult<QuestState> { State = ReadState.Missing } : AtomicFile.ReadJson<QuestState>(_path, JsonOptions.Data);
            Ready = r.CanOverwrite;
            if (r.State == ReadState.Unavailable) Log.Write("委托簿暂时读不到，先不出题、不存盘：" + r.Error);
            else if (r.State == ReadState.Damaged) Log.Write("委托簿坏了、备份也用不了（坏的另存了一份），从空的开始：" + r.Error);
            else if (r.State == ReadState.FromBackup) Log.Write("委托簿坏了，改用上一版备份：" + r.Error);
            State = r.Value ?? new QuestState();
            State.Active ??= new List<Quest>();
            State.History ??= new List<Quest>();
            // 以前出的能拖到第二天凌晨 4 点：改成当天结。早点睡说好了几点，照说好的算
            foreach (var q in State.Active)
                if (q is { Open: true } && q.Kind != QuestKind.Sleep && q.Deadline > QuestGen.DayEnd(q.IssuedAt)) q.Deadline = QuestGen.DayEnd(q.IssuedAt);
            // 只核对从盘上读回的完成项，避免和刚完成、正在发奖的委托撞在一起。
            _loadedRewards = State.Active.Concat(State.History).Where(q => q?.Done == true).ToList();
            State.Recent ??= new List<QuestKind>();
            State.Notes ??= new List<QuestNote>();
            State.PendingNotes ??= new List<string>();
            State.Unlocks ??= new List<Unlock>();
            State.PendingUnlocks ??= new List<int>();
            State.PendingGifts ??= new List<string>();
            State.BestStreak = Math.Max(State.BestStreak, State.Streak);
            // 2.0 早先存下来的：几份草稿连在一起的纸条、评语
            foreach (var n in State.Notes) n.Text = Drafts.Last(n.Text);
            foreach (var s in State.Stickers ?? new List<Sticker>()) if (s.Comment != null) s.Comment = Drafts.Mend(s.Comment);
            if (State.Stickers == null)
            {
                // 有心愿簿之前完成的：补成贴纸（没有评语）
                State.Stickers = State.History.Concat(State.Active).Where(q => q.Done).OrderBy(q => q.DoneAt)
                    .Select(q => new Sticker { QuestId = q.Id, Kind = q.Kind, Daily = q.Daily, Title = QuestText.Title(q), At = q.DoneAt.Value }).ToList();
            }
        }

        public const int NotesMax = 200;

        public List<Quest> Active() { lock (_sync) return State.Active.Where(q => q.Open).ToList(); }
        public bool HasOpen(bool daily) { lock (_sync) return State.Active.Any(q => q.Open && q.Daily == daily); }

        /// <summary>今日委托该出了：今天还没出过、过了起始点、手上没有没完成的今日委托。</summary>
        public bool DailyDue(DateTime now, QuestConfig cfg)
        {
            if (!cfg.Enabled || !cfg.Daily) return false;
            if (now.Hour < cfg.DailyFromHour) return false;
            var start = QuestGen.DayStart(now);
            var end = start.AddDays(1);
            bool Today(DateTime at) => at >= start && at < end;
            lock (_sync)
            {
                if (State.LastDailyDay == QuestGen.DayKey(now) || State.Active.Any(q => q.Open && q.Daily)) return false;
                // 回拨后最后一次签发可能在未来。按记录认这一天，历史裁过的还有贴纸。
                return !State.Active.Concat(State.History).Any(q => q.Daily && Today(q.IssuedAt))
                    && !State.Stickers.Any(s => s.Daily && Today(s.At) && Today(IssuedLocked(s)));
            }
        }

        /// <summary>随口一句该出了：过了最小间隔、手上没有随口一句；再按每小时几率摇（minutes = 这次检查隔了多久）。</summary>
        public bool QuickDue(DateTime now, QuestConfig cfg, double minutes, double roll)
        {
            if (!cfg.Enabled || !cfg.Quick) return false;
            lock (_sync)
            {
                if (State.Active.Any(q => q.Open && !q.Daily)) return false;
                if (Later.Within(State.LastQuickAt, now, TimeSpan.FromMinutes(cfg.QuickMinGapMinutes))) return false;
                if (cfg.QuickMaxPerDay > 0 && QuickToday(now) >= cfg.QuickMaxPerDay) return false;
            }
            double p = 1 - Math.Pow(1 - Math.Clamp(cfg.QuickChancePerHour, 0, 1), Math.Max(0, minutes) / 60.0);
            return roll < p;
        }

        /// <summary>这枚贴纸算哪天的：委托是哪天出的就算哪天（以前过了零点还能做昨天那件）。历史裁掉了的看贴上的时刻。</summary>
        private DateTime IssuedLocked(Sticker s) => Find(s.QuestId)?.IssuedAt ?? s.At;

        public bool SleepAskedTonight(DateTime now) { lock (_sync) return State.LastSleepDay == QuestGen.NightKey(now); }

        /// <summary>今天（零点起）出过几句随口一句。</summary>
        public int QuickToday(DateTime now)
        {
            var start = QuestGen.DayStart(now);
            lock (_sync) return State.Active.Concat(State.History).Count(q => !q.Daily && q.IssuedAt >= start && q.IssuedAt <= now);
        }

        public void Issue(Quest q)
        {
            if (q == null) return;
            lock (_sync)
            {
                State.Active.Add(q);
                if (q.Daily) State.LastDailyDay = QuestGen.DayKey(q.IssuedAt);
                else State.LastQuickAt = q.IssuedAt;
                if (q.Kind == QuestKind.Sleep) State.LastSleepDay = QuestGen.NightKey(q.IssuedAt);
                State.Recent.Insert(0, q.Kind);
                if (State.Recent.Count > 6) State.Recent.RemoveRange(6, State.Recent.Count - 6);
                SaveLocked();
            }
        }

        public void MarkAnnounced(string id) { lock (_sync) { var q = State.Active.FirstOrDefault(x => x.Id == id); if (q != null) { q.Announced = true; SaveLocked(); } } }
        public void MarkReported(string id) { lock (_sync) { var q = Find(id); if (q != null) { q.Reported = true; SaveLocked(); } } }

        /// <summary>委托完成时的奖励（插件写事件簿与一天模拟器共用同一份规则）。</summary>
        public static Reward DoneReward(Quest q) =>
            new Reward { Morale = q.Daily ? 14 : 6, Why = MoraleWhy.QuestDone, Hearts = q.Daily ? 18 : 8, Mood = q.Daily && q.Kind != QuestKind.Sleep ? "欢呼" : null };

        /// <summary>贴贴成功的奖励。</summary>
        public static Reward CuddleReward => new Reward { Morale = 5, Why = MoraleWhy.Cuddle, Hearts = 30, Mood = "比心" };

        /// <summary>
        /// 委托过期时的奖惩：今日委托和「她管你的」不扣，其余随口一句心气 -3；不扣返回 null。
        /// 隔了天才结的（那会儿 VPet 关着）也不扣：昨天的账不算到今天头上。
        /// </summary>
        /// <param name="now">什么时候结的；不写 = 到点就结。</param>
        public static Reward ExpiredReward(Quest q, DateTime? now = null) =>
            !q.Daily && !q.Care && !(now is DateTime at && SettledLate(q, at)) ? new Reward { Morale = -3, Why = MoraleWhy.QuestGone } : null;

        /// <summary>隔了天才结：截止在前一天，而且不是刚过零点这一两拍。</summary>
        private static bool SettledLate(Quest q, DateTime now) => q.Deadline.Date != now.Date && now - q.Deadline > TimeSpan.FromMinutes(5);

        private Quest Find(string id) => State.Active.FirstOrDefault(x => x.Id == id) ?? State.History.FirstOrDefault(x => x.Id == id);

        /// <summary>到期没完成的：标过期、挪进历史。返回刚过期的。</summary>
        public List<Quest> Expire(DateTime now)
        {
            var gone = new List<Quest>();
            lock (_sync)
            {
                foreach (var q in State.Active)
                    if (q.Open && now > q.Deadline) { q.Expired = true; gone.Add(q); }
                if (gone.Count > 0) { ArchiveLocked(now); SaveLocked(); }
            }
            return gone;
        }

        /// <summary>完成了还没报喜的（他不在时完成的，回来再报）。</summary>
        public List<Quest> Unreported(DateTime now, double maxHours = 12)
        {
            lock (_sync)
                return State.History.Concat(State.Active).Where(q => q.Done && !q.Reported && (now - q.DoneAt.Value).TotalHours <= maxHours).ToList();
        }

        /// <summary>说出口之前就过期/完成的也会留在历史里；手上只留开着的、和完成了还没报喜的。</summary>
        private void ArchiveLocked(DateTime now)
        {
            var moved = State.Active.Where(q => q.Expired || (q.Done && q.Reported)).ToList();
            foreach (var q in moved) { State.Active.Remove(q); State.History.Add(q); }
            var doneOld = State.Active.Where(q => q.Done && !q.Reported && (now - q.DoneAt.Value).TotalHours > 12).ToList();
            foreach (var q in doneOld) { State.Active.Remove(q); State.History.Add(q); }
            if (State.History.Count > HistoryMax) State.History.RemoveRange(0, State.History.Count - HistoryMax);
        }

        /// <summary>
        /// 撤回还开着的委托（调试时出错了题之类）：不算完成也不算过期，不奖不罚，直接挪进历史。
        /// id 空 = 最新出的那个。返回撤回的那个；没有开着的返回 null。
        /// </summary>
        public Quest Withdraw(string id = null)
        {
            lock (_sync)
            {
                var q = id == null
                    ? State.Active.Where(x => x.Open).OrderByDescending(x => x.IssuedAt).FirstOrDefault()
                    : State.Active.FirstOrDefault(x => x.Id == id && x.Open);
                if (q == null) return null;
                q.Withdrawn = true;
                q.Expired = true;   // 不再算开着的；过期检查只看到期的，撤回的不会被当成过期罚
                State.Active.Remove(q);
                State.History.Add(q);
                SaveLocked();
                return q;
            }
        }

        /// <summary>报喜说完了：挪进历史。</summary>
        public void Close(string id, DateTime now)
        {
            lock (_sync)
            {
                var q = State.Active.FirstOrDefault(x => x.Id == id);
                if (q == null) return;
                q.Reported = true;
                ArchiveLocked(now);
                SaveLocked();
            }
        }

        /// <summary>实况里那一句：她给他出的委托和进度（只写说出口了的）。</summary>
        public string Fragment(DateTime now)
        {
            List<Quest> open;
            lock (_sync) open = State.Active.Where(q => q.Open && q.Announced && now <= q.Deadline).ToList();
            if (open.Count == 0) return null;
            var parts = open.Select(q =>
            {
                string p = QuestText.Progress(q);
                return $"{(q.Daily ? "今天的" : "随口一提")}：{QuestText.Brief(q)}" + (p.Length > 0 ? $"（进度 {p}）" : "") + (q.Daily ? "" : $"（{QuestText.Left(q, now)}）")
                    + (q.Judged ? $"{JudgeMark}{q.Id}〕" : "");
            });
            bool judged = open.Any(q => q.Judged), auto = open.Any(q => !q.Judged);
            return "你跟他提过的小要求：" + string.Join("；", parts) + "。"
                + "说过一次就够了，他不提你也别再提。"
                + (auto ? "没标「你来判定」的系统自己会算，不用追问进度。" : "")
                + (judged ? "标了「你来判定」的，他真做到了就用 quest_done 勾掉。" : "");
        }

        /// <summary>今日委托连续完成几天（断了就是 0）。</summary>
        public int CurrentStreak(DateTime now)
        {
            lock (_sync)
                return string.CompareOrdinal(State.StreakDay, QuestGen.DayKey(now.AddDays(-1))) >= 0 ? State.Streak : 0;
        }

        /// <summary>按完成时间认前三份，包括旧版昨晚出、今晨才完成的委托。</summary>
        public HashSet<string> SmallPrizes(DateTime now)
        {
            lock (_sync)
                return State.Stickers.Where(s => !s.Daily && s.At.Date == now.Date).OrderBy(s => s.At)
                    .Take(Stars.SmallPerDay).Select(s => s.QuestId).ToHashSet();
        }

        /// <summary>今天的委托（副本）：今天出的、说出口了的，做完的、没赶上的也在，撤回的不算。今日委托在前，再是还能做的（先到点的在前），做完的、没赶上的在后。</summary>
        public List<Quest> Today(DateTime now)
        {
            string day = QuestGen.DayKey(now);
            lock (_sync)
                return State.Active.Concat(State.History)
                    .Where(q => q.Announced && !q.Withdrawn && (QuestGen.DayKey(q.IssuedAt) == day || q.Open && now <= q.Deadline))
                    .Select(q => q.Copy())
                    .OrderByDescending(q => q.Daily).ThenBy(q => QuestText.Mark(q, now)).ThenBy(q => q.Open ? q.Deadline : q.DoneAt ?? q.Deadline).ToList();
        }

        /// <summary>存盘（拿着锁调）。没读到原来的委托簿时不存；留上一版 .bak。返回存没存上。</summary>
        private bool SaveLocked()
        {
            if (_path == null) return true;
            if (!Ready) { Log.Write("委托簿：还没读到原来的，这次改动先不存"); return false; }
            if (AtomicFile.TryWrite(_path, JsonSerializer.Serialize(State, JsonOptions.Data), keepBackup: true, out string error)) return true;
            Log.Write("委托簿保存失败：" + error);
            return false;
        }
    }
}
