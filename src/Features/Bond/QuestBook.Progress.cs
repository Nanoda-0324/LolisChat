using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using LolisChat.Core;

namespace LolisChat.Features.Bond
{
    // 委托簿的「进度和判定」：他做了什么就给开着的委托记进度，做到了算完成；她自己判定的那几类。类的说明在 QuestBook.cs。
    public sealed partial class QuestBook
    {
        // ---- 进度 ----
        public List<Quest> Pat(DateTime now) => Bump(now, QuestKind.Pat, 1);
        public List<Quest> Hold(DateTime now) => Bump(now, QuestKind.Hold, 1);
        public List<Quest> Chat(DateTime now) => Bump(now, QuestKind.Chat, 1);
        public List<Quest> Music(DateTime now, double minutes) => Bump(now, QuestKind.Music, minutes);
        public List<Quest> Feed(DateTime now, string type) => Bump(now, QuestKind.Feed, 1, q => string.Equals(q.Param, type, StringComparison.OrdinalIgnoreCase));
        /// <summary>他睡了（熄屏或者离开好一阵）：截止前就算完成。</summary>
        public List<Quest> Asleep(DateTime now) => Bump(now, QuestKind.Sleep, 1);
        /// <summary>起来走走：他已经离开电脑 idleMinutes 分钟（进度取这次离开的时长，够了就完成）。</summary>
        public List<Quest> Away(DateTime now, double idleMinutes) => Bump(now, QuestKind.Walk, q => Math.Max(q.Progress, idleMinutes));

        /// <summary>某种委托正开着（插件据此决定要不要去查正在放的歌、他睡没睡）。</summary>
        public bool Wants(QuestKind k) { lock (_sync) return State.Active.Any(q => q.Open && q.Kind == k); }

        /// <summary>开着的、说出口了、要她判定的委托。</summary>
        public List<Quest> JudgedOpen() { lock (_sync) return State.Active.Where(q => q.Open && q.Announced && q.Judged).ToList(); }

        private List<Quest> Bump(DateTime now, QuestKind kind, double amount, Func<Quest, bool> match = null) =>
            Bump(now, kind, q => q.Progress + amount, match);

        private List<Quest> Bump(DateTime now, QuestKind kind, Func<Quest, double> next, Func<Quest, bool> match = null)
        {
            var done = new List<Quest>();
            lock (_sync)
            {
                bool changed = false;
                QuestState before = null;
                foreach (var q in State.Active)
                {
                    // 她还没说出口的不算（他都不知道有这回事）
                    if (!q.Open || !q.Announced || q.Kind != kind || now > q.Deadline || now < q.IssuedAt) continue;
                    if (match != null && !match(q)) continue;
                    double p = next(q);
                    if (Math.Abs(p - q.Progress) < 1e-9) continue;
                    if (done.Count == 0 && p + 1e-9 >= q.Target) before = BeforeDone();
                    q.Progress = p;
                    changed = true;
                    if (q.Progress + 1e-9 >= q.Target)
                    {
                        CompleteLocked(q, now, null);
                        done.Add(q);
                    }
                }
                if (done.Count > 0)
                {
                    ArchiveLocked(now);
                    if (!SaveDone(before)) done.Clear();
                }
                else if (changed) SaveLocked();
            }
            return done;
        }

        private const string JudgeMark = "〔你来判定，编号 ";

        // 模型传了坏编号不能退成「省略」。这一轮给她看过几件，不能跟着前一次勾选变少。
        internal bool JudgmentArgs(JsonElement args, string shown, out string id, out string comment)
        {
            id = comment = null;
            if (args.ValueKind != JsonValueKind.Object) return false;
            foreach (var field in args.EnumerateObject())
            {
                if (field.Value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(field.Value.GetString())) return false;
                if (field.Name == "id" && id == null) id = field.Value.GetString().Trim();
                else if (field.Name == "comment" && comment == null) comment = field.Value.GetString().Trim();
                else return false;
            }
            if (comment == null) return false;
            if (id != null) return true;
            if (string.IsNullOrEmpty(shown)) return false;
            int first = shown.IndexOf(JudgeMark, StringComparison.Ordinal);
            if (first < 0 || first != shown.LastIndexOf(JudgeMark, StringComparison.Ordinal)) return false;
            var open = JudgedOpen();
            if (open.Count != 1 || !shown.Contains(JudgeMark + open[0].Id + "〕", StringComparison.Ordinal)) return false;
            id = open[0].Id;
            return true;
        }

        /// <summary>
        /// 她判定他做到了（quest_done 工具）。id 可空：只有一个要她判的就勾那个。
        /// 她在这一轮回复里自己就回应了，所以直接算报过喜（不再单独开口）。返回勾掉的委托；勾不了时 error 写原因。
        /// </summary>
        public Quest Judge(string id, string comment, DateTime now, out string error)
        {
            error = null;
            lock (_sync)
            {
                var open = State.Active.Where(q => q.Open && q.Announced && q.Judged && now >= q.IssuedAt && now <= q.Deadline).ToList();
                if (open.Count == 0) { error = "现在没有要你判定的委托。"; return null; }
                Quest q;
                if (!string.IsNullOrWhiteSpace(id))
                {
                    q = open.FirstOrDefault(x => string.Equals(x.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));
                    if (q == null) { error = "编号对不上。开着的：" + string.Join("、", open.Select(x => $"{x.Id}「{QuestText.Title(x)}」")); return null; }
                }
                else if (open.Count == 1) q = open[0];
                else { error = "开着好几个，写上编号：" + string.Join("、", open.Select(x => $"{x.Id}「{QuestText.Title(x)}」")); return null; }

                var before = BeforeDone();
                q.Progress = q.Target;
                CompleteLocked(q, now, Txt.Cut((comment ?? "").Trim(), 60));
                q.Reported = true;
                ArchiveLocked(now);
                if (!SaveDone(before)) { error = "没存上，稍后再试。"; return null; }
                return q;
            }
        }

        /// <summary>按编号标成完成（一天模拟器替没模拟的动作结算用）；走同一套完成记录、贴纸、连续天数规则。已完成、已过期、不存在或未说出口返回 null。</summary>
        public Quest Complete(string id, DateTime now)
        {
            lock (_sync)
            {
                var q = State.Active.FirstOrDefault(x => x.Id == id && x.Open && x.Announced && now >= x.IssuedAt && now <= x.Deadline);
                if (q == null) return null;
                var before = BeforeDone();
                q.Progress = q.Target;
                CompleteLocked(q, now, null);
                ArchiveLocked(now);
                return SaveDone(before) ? q : null;
            }
        }

        /// <summary>完成一个：记时间、算连续天数、贴贴纸、看要不要写小纸条。</summary>
        private void CompleteLocked(Quest q, DateTime now, string comment)
        {
            q.DoneAt = now;
            if (q.Daily) CountStreakLocked(now);
            State.Stickers.Add(new Sticker { QuestId = q.Id, Kind = q.Kind, Daily = q.Daily, Title = QuestText.Title(q), At = now, Comment = string.IsNullOrEmpty(comment) ? null : comment });

            var why = new List<string>();
            if (State.Stickers.Count(s => s.Kind == q.Kind) == 1) why.Add($"他第一次完成了「{QuestText.KindName(q.Kind)}」这类委托（{QuestText.Title(q)}）");
            if (q.Daily && (State.Streak == 3 || (State.Streak > 0 && State.Streak % 7 == 0))) why.Add($"今日委托他已经连续完成 {State.Streak} 天了");
            else if (q.Daily && why.Count == 0) why.Add($"他今天把你托他的事做完了（{QuestText.Title(q)}），谢谢他");
            if (why.Count > 0) State.PendingNotes.Add(string.Join("；", why));
            // 贴纸攒到解锁点：排一个小约定（她回头自己想内容）
            if (UnlockKindAt(State.Stickers.Count) != null && !State.Unlocks.Any(u => u.At == State.Stickers.Count) && !State.PendingUnlocks.Contains(State.Stickers.Count))
                State.PendingUnlocks.Add(State.Stickers.Count);
            // 今日委托连续满 7 天：谢礼（插件那边看开关）
            if (q.Daily && State.Streak > 0 && State.Streak % 7 == 0) State.PendingGifts.Add($"今日委托他连续完成了 {State.Streak} 天");
        }

        /// <summary>报喜那句说完：拿第一句当贴纸上的评语（她判的那种已经有评语了，不覆盖）。</summary>
        public void SetComment(string questId, string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            lock (_sync)
            {
                var s = State.Stickers.LastOrDefault(x => x.QuestId == questId);
                if (s == null || !string.IsNullOrEmpty(s.Comment)) return;
                s.Comment = FirstSentence(text, 60);
                SaveLocked();
            }
        }

        /// <summary>第一句（到句号、问号、感叹号、波浪号为止）；太长的在最后一个逗号那儿收住，不留半句。</summary>
        public static string FirstSentence(string text, int max)
        {
            string t = (text ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            // 太短的第一句（「哼！」）就带上下一句
            int cut = t.Length > 6 ? t.IndexOfAny(new[] { '。', '！', '？', '!', '?', '～', '~', '…' }, 5) : -1;
            if (cut > 0) t = t.Substring(0, cut + 1);
            if (t.Length <= max) return t;
            int comma = t.LastIndexOfAny(new[] { '，', ',', '、', '；', ' ' }, max - 1);
            return comma > max / 3 ? t.Substring(0, comma) : Txt.Cut(t, max);
        }
    }
}
