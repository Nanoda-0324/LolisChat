using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Kernel.Journal;
using LolisChat.Features.Abilities;
using LolisChat.Features.Bond;
using LolisChat.Features.Expression;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.World;
using LolisChat.Kernel.Time;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 小委托：她不定时向他颁布小事（摸摸头、抱抱、投喂、陪聊、一起听歌、早点睡），系统看得见就自动判定完成，完成了给看得见的奖励。
    ///   出题：每天一个今日委托（他那天第一次在电脑前、过了 dailyFromHour）+ 不定时的随口一句；她用自己的口吻说出来
    ///   判定：摸头/摸身体、拎起来、投喂种类、他说的话、正在放歌、熄屏或离开好一阵
    ///   奖励：一团爱心、心气（VPet 的好感度不碰：官方不许 mod 直接改属性）；她报喜（闪亮的动作）；今日委托完成后要贴贴，几分钟内摸头算贴贴成功
    /// 开关在 quests.json。每 30 秒（心跳）看一眼世界快照：全屏、他不在、她在睡觉时不开口；安静时段不出题（已排队的也等，报喜照旧）；
    ///   他不在时完成的，回来再报喜。
    /// 出题、报喜、宣布约定都交给开口仲裁：灵感服务按旧版一样的提示词问她，说出口后补进历史；同一时间只排一句。
    /// 第二步：她自己判定的（聊点特别的、喝水，她用 quest_done 勾掉）、她管你的（喝水、坐久了起来走走）；
    ///   每完成一个往心愿簿贴一枚贴纸（报喜那句的第一句当评语），该写小纸条时她写一张、右下角弹出来。
    /// 第三步：贴纸攒到解锁点她自己想一个小约定（专属称呼 / 口头禅 / 小话题）并宣布，之后写在实况里她自己用；
    ///   今日委托连续满 7 天画一张谢礼（quests.json thanksPainting，默认关）。
    /// </summary>
    internal sealed partial class QuestModule : ILolisModule
    {
        private const int CheckSeconds = 30;
        private LolisChatPlugin _host;
        private KernelHost _k;
        private QuestBook _book;
        private readonly Random _rng = new Random();
        private DateTime _cuddleUntil = DateTime.MinValue;
        private DateTime _lastClickPat = DateTime.MinValue;
        private DateTime _lastTick = DateTime.MinValue;
        private int _speaking;                                  // 有一句排在仲裁里（或正在写小纸条）：同一时间只排一句
        // 报喜那句没说出来（调用失败）：按委托记失败次数和下次再试的时间，冷却中的跳过、让别的委托先走；三次都失败就不报了
        private readonly Dictionary<string, (int fails, DateTime retry)> _reportFails = new Dictionary<string, (int, DateTime)>();
        private DateTime _sayRetryAfter = DateTime.MinValue;   // 出题那句没说出来（没出声、调用失败）：过一阵再试，别每 30 秒打一次接口
        private DateTime _noteRetryAfter = DateTime.MinValue;
        private DateTime _unlockRetryAfter = DateTime.MinValue;
        private int _unlockFails;
        private (int at, MuseReply reply)? _pausedUnlock;   // 同一约定恢复时复用已拿到的回复
        private DateTime _sittingSince = DateTime.MinValue;    // 他这一段连着在电脑前从什么时候开始（离开 5 分钟以上重新算）

        public string Name => "小委托";

        private QuestConfig Cfg => _host.Settings.Quests.Value.During(_k?.Hours.Here);

        public void RegisterTools(ToolRegistry tools) => tools.Add(new QuestDoneTool(this));

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，小委托不启动");
            _book = new QuestBook(LolisChatPlugin.DataFile("quest_state.json"));
            host.Quests = _book;
            host.GiveNote = (reason, text) => { bool Can() => Cfg.Enabled && Cfg.Notes && _k.MayLead; return Can() && Give(reason, text, host.State.Line(foreground: false, side: true), Can); };
            host.CuddleWait = () => _k.Clock.Now <= _cuddleUntil;
            RegisterCommands();
            host.State.AddFragment(() => Cfg.Enabled ? _book.Fragment(_k.Clock.Now) : null);
            host.State.AddFragment(() => _book.PactFragment());   // 解锁过的小约定：委托关了也还算数
            // 交换日记：他在纸条下面回的话，她第二天第一次跟他说话时读到（读一次就算读过）
            host.State.AddOneShot(() =>
            {
                var n = _book.TakeReplyToRead(_k.Clock.Now);
                if (n == null) return null;
                Log.Write($"小委托：她读到了他在 {n.At:MM-dd} 那张纸条下面的回信");
                _host.Note("up", "她读到了你的回信");
                return $"他在你 {n.At:MM-dd} 写的那张小纸条（「{Txt.Brief(n.Text.Replace("\n", " "), 24)}」）下面回了一句：「{n.Reply}」——你今天才看到，想提就自然地提一句";
            });
            host.QuestsToday = () =>
            {
                var (cfg, now) = (Cfg, _k.Clock.Now);
                return !cfg.Enabled ? null : TodayBoard.Quests(_book.Today(now), _book.CurrentStreak(now), now, cfg,
                    TodayBoard.Waiting(now, cfg, _host.ProactiveConfig.OnlyAsked, _host.Settings.Senses.Value.Music), _host.ProactiveConfig.Morale.Enabled, _book.SmallPrizes(now));
            };
            host.QuestStatus = () =>
            {
                var now = _k.Clock.Now;
                var open = _book.Active().Where(q => q.Announced).ToList();
                var (stickers, notes, streak) = _book.Snapshot(now);
                return (open.Count == 0 ? "手上没有委托" : "手上：" + string.Join("；", open.Select(q => QuestText.Line(q, now))))
                    + $"　·　心愿簿 {stickers.Count} 枚贴纸、{notes.Count} 张小纸条" + (streak > 0 ? $"，今日委托连续完成 {streak} 天" : "");
            };

            // 摸：优先按我们自己听到的点击算（每点一下都算，连点也不漏）；VPet 的摸头事件只在最近没听到点击时补算（比如别的 mod 触发的）
            host.ClickPatted = what =>
            {
                if (!Cfg.Enabled) return;
                var now = _k.Clock.Now;
                _lastClickPat = now;
                Completed(_book.Pat(now));
                if (what == MoraleWhy.Pat && now <= _cuddleUntil) Cuddled();
            };
            host.Pet.Touched += kind =>
            {
                if (!Cfg.Enabled) return;
                var now = _k.Clock.Now;
                if (kind == "raised") { Completed(_book.Hold(now)); return; }
                if (Later.Within(_lastClickPat, now, TimeSpan.FromSeconds(3))) return;   // 刚点过：那下已经算了
                Completed(_book.Pat(now));
                if (kind == "head" && now <= _cuddleUntil) Cuddled();
            };
            host.Pet.TookItemFrom += f => { if (Cfg.Enabled && host.FedByHim(f)) Completed(_book.Feed(_k.Clock.Now, f.Type)); };   // 要他喂的：VPet 自己买的不算完成
            host.Events.UserSpoke += text =>
            {
                if (!string.IsNullOrWhiteSpace(text) && !text.TrimStart().StartsWith("/")) Talked();
            };
            host.Pet.Picked += _ => Talked();   // 原版的选项对话里挑一句也算陪聊

            _k.Heartbeat.Every("小委托", TimeSpan.FromSeconds(CheckSeconds), _ => Tick(_k.World.Current), TimeSpan.FromSeconds(20));
            var c = Cfg;
            Log.Write($"小委托就绪：{(c.Enabled ? "开" : "关")}，今日委托 {(c.Daily ? $"{c.DailyFromHour} 点后" : "关")}，随口一句 {(c.Quick ? $"至少隔 {c.QuickMinGapMinutes:0} 分钟、每小时 {c.QuickChancePerHour:P0}、一天最多 {(c.QuickMaxPerDay > 0 ? c.QuickMaxPerDay.ToString() : "不限")} 句" : "关")}"
                + $"，她管你 {(c.Care ? "开" : "关")}，小纸条 {(c.Notes ? "开" : "关")}"
                + $"，手上 {_book.Active().Count} 个，连续完成 {_book.CurrentStreak(_k.Clock.Now)} 天，心愿簿 {_book.State.Stickers.Count} 枚贴纸");
        }

        /// <summary>他跟她说了一句。</summary>
        private void Talked()
        {
            if (!Cfg.Enabled) return;
            var now = _k.Clock.Now;
            Completed(_book.Chat(now));
            // 陪聊进度飘一下（完成那下由奖励来飘）；到点了、还没来得及结的不飘
            foreach (var q in _book.Active().Where(q => q.Kind == QuestKind.Chat && q.Announced && now <= q.Deadline))
                _host.Float?.Invoke("陪聊 " + QuestText.Progress(q), true);
        }

        private void Settle(DateTime now)
        {
            _book.RetryRewards(_k.Journal, now);

            // 过期
            foreach (var q in _book.Expire(now))
            {
                if (!q.Announced) continue;   // 没说出口就过期的（一直没机会开口）：悄悄作废
                // 记在到点那一刻：隔夜没开 VPet 的，也是昨天没完成，不算到今天头上
                _host.Note("down", "委托过期 · " + QuestText.Title(q), at: q.Deadline);
                // 她管你的（喝水、走走、早点睡）是为他好，没做不怪他；别的心气 -3（陪伴订事件簿去扣）
                var data = ExpiredData(q);
                QuestBook.ExpiredReward(q, now)?.ToData(data);
                _k.Journal.Add(JournalKinds.QuestExpired, "委托过期 · " + QuestText.Title(q), data, q.Deadline);
                Log.Write($"小委托：过期「{QuestText.Title(q)}」");
            }
        }

        private void Tick(WorldSnapshot w)
        {
            try
            {
                var cfg = Cfg;
                var now = _k.Clock.Now;
                double minutes = _lastTick == DateTime.MinValue ? 0 : Math.Clamp((now - _lastTick).TotalMinutes, 0, 5);
                _lastTick = now;
                _book.FlushDelivery();
                if (!cfg.Enabled) return;
                if (!_book.TryReload()) return;   // 委托簿还没读到：不出题、不结算（存盘会盖掉原来的纸条和回信）

                // 暂停结算和开口，已发出的委托仍按原截止时间记进度。
                bool wait = _host.QuestsWait(now);
                if (!wait) Settle(now);

                double idle = w.IdleSeconds;
                bool off = w.Presence == LolisChat.Kernel.World.Presence.ScreenOff;
                // 连着坐了多久：离开 5 分钟以上（或熄屏）就重新算
                if (off || idle >= 5 * 60) _sittingSince = DateTime.MinValue;
                else if (_sittingSince == DateTime.MinValue) _sittingSince = now.AddSeconds(-idle);
                // 起来走走：这次离开够久了就算（熄屏也一样，键鼠都没动）
                if (_book.Wants(QuestKind.Walk) && idle >= 60)
                    Completed(_book.Away(now, idle / 60));
                // 要她判定的开着：quest_done 一直挂着（省工具的线路平时不挂它）
                if (_book.JudgedOpen().Count > 0) _host.Agent.ToolGate?.Pin("quest_done");
                // 一起听歌：他在、在放歌，就记上这段时间
                if (_book.Wants(QuestKind.Music) && !w.IsAway && minutes > 0 && w.Song != null)
                    Completed(_book.Music(now, minutes));
                // 早点睡：熄屏或离开 15 分钟以上，算睡了
                if (_book.Wants(QuestKind.Sleep) && (off || idle >= 15 * 60))
                    Completed(_book.Asleep(now));

                if (wait || w.Speaking || Volatile.Read(ref _speaking) == 1) return;
                if (!w.CanSee) return;
                if (w.Activity == PetActivity.Sleeping) return;   // 睡着：进度照记，不出题不开口
                // 聊天接口选的不是 LolisChat（选回别的就不插手），或者还没接上模型、线路都不通（说不出口）：进度照记，不出新题、不开口
                if (!w.InCharge || !_host.ModelReady || _k.Muse.Resting != null) return;

                if (w.OnlyAsked || !_k.MayLead) return;   // 被动应答：不出题、不报喜，奖励照发，攒着的约定换回来再说
                // 先补没说出口的、再报喜，最后才出新题（一拍只说一句）
                bool held = _k.Hours.Wait(Matter.Quest) != null;   // 时段内停用：出题、报喜、解锁、写纸条都留着，过后再来
                var unsaid = held ? null : _book.Active().FirstOrDefault(q => !q.Announced);
                if (unsaid != null) { if (now >= _sayRetryAfter) OfferLine(unsaid, report: false); return; }
                var unreported = held ? null : _book.Unreported(now).FirstOrDefault(q => { lock (_reportFails) return !_reportFails.TryGetValue(q.Id, out var f) || now >= f.retry; });
                if (unreported != null) { OfferLine(unreported, report: true); return; }
                if (held) return;
                // 贴纸攒够解锁：她想一个小约定、宣布（贴贴等着的时候先不说）
                var unlock = _book.PeekUnlock();
                if (unlock != null && cfg.Unlocks && now > _cuddleUntil && now >= _unlockRetryAfter) { OfferUnlock(unlock.Value.at, unlock.Value.kind); return; }
                // 谢礼：开关开着、画画那边能画就画一张；关着就划掉
                string gift = _book.PeekGift();
                if (gift != null && (!cfg.ThanksPainting || _k.Hours.Wait(Matter.Paint) == null) && _book.GiftDone(gift))   // 先划掉、存上了再画：存不上就等下回，免得重启又画一张
                {
                    if (cfg.ThanksPainting && _host.PaintGift != null)
                    {
                        var titles = _book.Snapshot(now).stickers.Select(x => x.Title).Distinct().Take(4);
                        string why = _host.PaintGift(QuestPrompts.GiftIdea(gift, titles));
                        Log.Write("小委托：谢礼" + (why == null ? "开画了（" + gift + "）" : "没画：" + why));
                    }
                }
                // 该写的小纸条：报喜说完、他还在，再写（贴贴等着的时候先不写，别抢了贴贴）
                string noteWhy = _book.PeekNote();
                if (noteWhy != null && now > _cuddleUntil && now >= _noteRetryAfter)
                {
                    if (cfg.Notes) { WriteNote(noteWhy); return; }
                    _book.NoteWritten(noteWhy, null, now);   // 纸条关了：直接划掉
                }

                if (!w.MayStart || w.Activity == PetActivity.Traveling) return;   // 旅行路上喂不了、玩不了：不出新题
                Quest fresh = null;
                var ctx = new QuestContext
                {
                    Now = now,
                    Morale = w.Morale,
                    MusicSense = _host.Settings.Senses.Value.Music,
                    SleepAskedTonight = _book.SleepAskedTonight(now) || _host.StaysUp(now),   // 跨年夜不催他睡
                    SittingMinutes = _sittingSince == DateTime.MinValue ? 0 : (now - _sittingSince).TotalMinutes,
                };
                var taste = _host.Rapport?.On == true ? QuestGen.Taste(_book.State) : null;
                if (_book.DailyDue(now, cfg)) fresh = QuestGen.Pick(true, ctx, _rng, _book.State.Recent, cfg, taste);
                // 今日委托到点了但挑不出题（能出的类型都关了）：别挡着随口委托
                if (fresh == null && _book.QuickDue(now, cfg, minutes, _rng.NextDouble())) fresh = QuestGen.Pick(false, ctx, _rng, _book.State.Recent, cfg, taste);
                if (fresh == null) return;
                _book.Issue(fresh);
                Log.Write($"小委托：出题「{QuestText.Title(fresh)}」（{(fresh.Daily ? "今日委托" : "随口一句")}，截止 {fresh.Deadline:MM-dd HH:mm}）");
                OfferLine(fresh, report: false);
            }
            catch (Exception ex) { Log.Write("小委托检查出错：" + ex.Message); }
        }

        private static MuseRequest LineRequest(string instruction, bool byUser = false) => new MuseRequest(QuestPrompts.TurnTag, instruction) { RecentChat = 8, MaxTokens = 400, Matter = Matter.Quest, ByUser = byUser };

        private MuseRequest NoteRequest(string reason, bool byUser = false)
        {
            var recent = _book.Snapshot(_k.Clock.Now).stickers.Take(6).Select(x => x.Title).Distinct().ToList();
            return new MuseRequest(QuestPrompts.TurnTag, QuestPrompts.Note(reason, recent).Trim()) { System = QuestPrompts.NoteTask, AllowMood = false, RecentChat = 6, MaxTokens = 500, Matter = Matter.Quest, ByUser = byUser };
        }

        /// <summary>刚完成的委托：暂停时先记完成，恢复后补发奖励（爱心、心气、小标签）；报喜那句等他在电脑前再说。</summary>
        private void Completed(List<Quest> done)
        {
            if (done == null || done.Count == 0) return;
            bool wait = _host.QuestsWait(_k.Clock.Now);
            foreach (var q in done)
            {
                Log.Write($"小委托：完成「{QuestText.Title(q)}」");
                int streak = _book.State.Streak;
                _host.Note("up", "委托完成 · " + QuestText.Title(q) + (q.Daily && streak >= 2 ? $"（连续 {streak} 天）" : ""));
                // 奖励记进事件簿：表现冒爱心、陪伴加心气，各自订（见 Reward）
                _book.Award(_k.Journal, q, defer: wait);
            }
            if (wait) return;
            // 马上排报喜那句（仲裁等他看得见再说；手上已经排着一句的，Tick 里接着补）
            try { var first = _book.Unreported(_k.Clock.Now).FirstOrDefault(); if (first != null && _k.Hours.Wait(Matter.Quest) == null) OfferLine(first, report: true); } catch { }
        }

        /// <summary>委托事件里给「她的一天 · 委托详情」看的：哪一种（今日委托 / 她管你的 / 随口一句）、过期时做到哪。</summary>
        private static Dictionary<string, string> ExpiredData(Quest q)
        {
            var d = new Dictionary<string, string> { [DayTimeline.QuestKindKey] = q.Daily ? "daily" : q.Care ? "care" : "quick" };
            d[JournalKeys.QuestId] = q.Id;   // 星糖按它认：同一个只算一次
            string progress = QuestText.Progress(q);
            if (progress.Length > 0) d[DayTimeline.QuestProgressKey] = progress;
            return d;
        }

        /// <summary>贴贴成功：报喜时要的那下摸头。</summary>
        private void Cuddled()
        {
            _cuddleUntil = DateTime.MinValue;
            Log.Write("小委托：贴贴成功");
            _host.Note("up", "贴贴成功");
            _k.Journal.Add(JournalKinds.Cuddled, "贴贴成功", QuestBook.CuddleReward.ToData());
        }

        private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;

        /// <summary>
        /// 她开口：出题那句 / 报喜那句。交给开口仲裁：他看得见、没在跟她说话时，灵感服务按旧版的提示词问她一句（人设 + 实况 + 最近 8 句），
        /// 说出口后补进历史、冒气泡。出题要醒着、过了安静时段，报喜照旧。她没出声：出题过 10 分钟再试，报喜就算了。
        /// </summary>
        private void OfferLine(Quest q, bool report)
        {
            if (Interlocked.Exchange(ref _speaking, 1) == 1) return;
            bool cuddle = report && q.Daily && q.Kind != QuestKind.Sleep && Cfg.Cuddle;
            string instruction = report ? QuestPrompts.Report(q, cuddle) : QuestPrompts.Announce(q);
            string stub = QuestPrompts.HistoryStub(q, report);
            string what = report ? "报喜" : "出题";
            _k.Voice.Offer(new Utterance(report ? "委托报喜" : "委托出题", async ct =>
            {
                var r = await _k.Muse.AskAsync(LineRequest(instruction), ct).ConfigureAwait(false);
                // 暂停期间回来的沉默或失败也不划掉待办、不启动重试冷却。
                if (!Cfg.Enabled || _host.QuestsWait(_k.Clock.Now)) return null;
                if (!r.Ok)
                {
                    Log.Write("小委托：开口失败 " + r.Error);
                    if (!report) _sayRetryAfter = _k.Clock.Now.AddMinutes(r.Unfinished ? 60 : 10);   // 没写完的：马上再来多半还是这样，一次又要花好几千
                    else ReportFailed(q, count: r.Tried);
                    return null;
                }
                if (r.Silent)
                {
                    Log.Write($"小委托：她没出声（{what}「{QuestText.Title(q)}」）");
                    if (report) _book.Close(q.Id, _k.Clock.Now); else _sayRetryAfter = _k.Clock.Now.AddMinutes(10);
                    return null;
                }
                // 报喜的动作：今日委托一律比心（比心心装了才有，没装就退回闪亮）；随口一句没挑就闪亮
                string mood = report ? (q.Daily && q.Kind != QuestKind.Sleep ? LolisChatPlugin.HeartOr("闪亮") : r.Mood ?? "闪亮") : r.Mood;
                return new SpokenLine(r.Text) { Mood = mood, HistoryStub = stub, HistoryState = r.StateLine, Tag = QuestPrompts.TurnTag };
            })
            {
                Key = "quest:" + q.Id + (report ? ":report" : ":announce"),
                Priority = report ? VoicePriority.High : VoicePriority.Normal,
                Expires = report ? _k.Clock.Now.AddMinutes(30) : Min(_k.Clock.Now.AddMinutes(10), q.Deadline),
                // 题被撤回、过期了，或者小委托关了：不说。跨年零点那几分钟也不说，报喜过后再补
                StillValid = () => Cfg.Enabled && !_host.QuestsWait(_k.Clock.Now) && (report || (_k.World.Current is { QuietHours: false, Activity: not PetActivity.Sleeping }
                    && _book.Active().Any(x => x.Id == q.Id && x.Deadline > _k.Clock.Now))),
                NeedsPresence = true,
                NeedsAwake = !report,
                AllowInQuiet = report,
                Spoken = line =>
                {
                    if (report)
                    {
                        _book.SetComment(q.Id, line.Text);
                        _book.Close(q.Id, _k.Clock.Now);
                        if (cuddle) _cuddleUntil = _k.Clock.Now.AddMinutes(Math.Max(0.5, Cfg.CuddleMinutes));
                    }
                    else
                    {
                        _book.MarkAnnounced(q.Id);
                        _host.Note("life", (q.Daily ? "今日委托 · " : "随口一提 · ") + QuestText.Title(q));
                    }
                    Log.Write($"小委托：{what}" + (cuddle ? $"；{Cfg.CuddleMinutes:0} 分钟内摸头算贴贴" : ""));
                    Interlocked.Exchange(ref _speaking, 0);
                },
                Dropped = _ => Interlocked.Exchange(ref _speaking, 0),
            });
        }

        /// <summary>她判定他做到了（quest_done）：勾掉、发奖励；今日委托顺便开贴贴的窗口。返回给她看的结果。</summary>
        internal string Judge(JsonElement args)
        {
            if (!Cfg.Enabled) return "小委托关着。";
            var now = _k.Clock.Now;
            if (!_book.JudgmentArgs(args, _host.Agent.Turn?.PresentedState, out string id, out string comment))
                return "请写清委托编号和评语。";
            var q = _book.Judge(id, comment, now, out string err);
            if (q == null) return err;
            Log.Write("小委托：她判定完成");
            Completed(new List<Quest> { q });
            bool cuddle = q.Daily && Cfg.Cuddle;
            if (cuddle) _cuddleUntil = now.AddMinutes(Math.Max(0.5, Cfg.CuddleMinutes));
            return "记下了。这一轮像平常一样，接着他刚才说的、做的回他就好"
                + (cuddle ? $"；今天你心里想要的这件事他做到了，你很高兴，想挨着他（{Cfg.CuddleMinutes:0} 分钟内他摸你的头算贴贴，不用开口要）。" : "。");
        }

        /// <summary>
        /// 解锁小约定：交给开口仲裁，轮到时灵感服务让她想内容（第一行）和要说的话（后面），存下、补进历史、冒气泡。
        /// 想不出来过半小时再试，三次不成就算了。
        /// </summary>
        private void OfferUnlock(int at, string kind)
        {
            if (Interlocked.Exchange(ref _speaking, 1) == 1) return;
            _k.Voice.Offer(new Utterance("解锁小约定", async ct =>
            {
                string ask = QuestPrompts.UnlockAsk(at, kind, _book.UnlockTexts(kind)).Trim();
                if (!Cfg.Enabled || !Cfg.Unlocks || !_host.ModelReady || !_k.MayLead || !_book.BeginUnlock(at)) return null;
                var r = _pausedUnlock is { } saved && saved.at == at ? saved.reply
                    : await _k.Muse.AskAsync(new MuseRequest(QuestPrompts.TurnTag, ask) { System = QuestPrompts.UnlockTask, AllowMood = false, RecentChat = 6, MaxTokens = 300, Matter = Matter.Quest }, ct).ConfigureAwait(false);
                _pausedUnlock = null;
                if (!Cfg.Enabled || !Cfg.Unlocks) { _book.ReturnUnlock(at); return null; }
                // 生成中进入暂停，仲裁的第二次检查已晚于解锁落盘。先归还待办，不记失败。
                if (_host.QuestsWait(_k.Clock.Now))
                {
                    if (r.Ok) _pausedUnlock = (at, r);
                    _book.ReturnUnlock(at);
                    return null;
                }
                if (!r.Ok) { UnlockFailed(at, "解锁失败 " + r.Error, count: r.Tried); return null; }
                var (mood, body) = MoodTag.Parse(r.Text);
                var (item, speech) = QuestPrompts.SplitUnlock(body);
                if (item == null) { UnlockFailed(at, $"解锁（{at} 枚）没想出来：{Txt.Brief(body, 60)}"); return null; }
                _unlockFails = 0;
                var u = _book.UnlockDone(at, item, _k.Clock.Now);
                if (u == null) return null;
                string label = Unlock.Label(u.Kind);
                _host.Note("up", $"解锁{label} ·「{u.Text}」");
                _k.Journal.Add(JournalKinds.Unlock, $"解锁{label} ·「{u.Text}」", new Reward { Hearts = 20 }.ToData());   // 表现订了去冒爱心
                Log.Write($"小委托：攒满 {at} 枚贴纸，解锁{label}「{u.Text}」" + (string.IsNullOrWhiteSpace(speech) ? "" : "：" + Txt.Brief(speech, 40)));
                if (string.IsNullOrWhiteSpace(speech) || Speech.IsSilent(speech)) return null;
                return new SpokenLine(speech) { Mood = mood ?? "闪亮", HistoryStub = QuestPrompts.UnlockStub(u), HistoryState = r.StateLine, Tag = QuestPrompts.TurnTag };
            })
            {
                Key = "quest:unlock:" + at,
                Priority = VoicePriority.High,
                Expires = _k.Clock.Now.AddMinutes(10),
                NeedsPresence = true,
                AllowInQuiet = true,
                StillValid = () => Cfg.Enabled && Cfg.Unlocks && !_host.QuestsWait(_k.Clock.Now),
                Spoken = _ => Interlocked.Exchange(ref _speaking, 0),
                Dropped = _ => Interlocked.Exchange(ref _speaking, 0),
            });
        }

        private void UnlockFailed(int at, string why, bool count = true)
        {
            Log.Write("小委托：" + why);
            _unlockRetryAfter = _k.Clock.Now.AddMinutes(30);
            if (count && ++_unlockFails >= 3) { _unlockFails = 0; Log.Write($"小委托：解锁（{at} 枚）三次没想出来，算了"); }
            else _book.ReturnUnlock(at);
        }

        /// <summary>写一张小纸条（灵感服务，提示词和旧版一样）：写好存进心愿簿、补进历史（她记得自己写过）、右下角弹出来。他看得见时才写（Tick 里看过）。</summary>
        private void WriteNote(string reason)
        {
            if (Interlocked.Exchange(ref _speaking, 1) == 1) return;
            Task.Run(async () =>
            {
                try
                {
                    bool CanNote() => Cfg.Enabled && Cfg.Notes && _k.MayLead && _host.ModelReady;
                    var request = NoteRequest(reason);
                    if (!CanNote() || !_book.BeginNote(reason)) return;
                    var r = await _k.Muse.AskAsync(request).ConfigureAwait(false);
                    if (!r.Ok) { _book.ReturnNote(reason); throw new InvalidOperationException(r.Error); }
                    string state = r.StateLine;
                    string text = QuestPrompts.NoteText(r.Text);
                    if (text.Length == 0)
                    {
                        Log.Write($"小委托：小纸条没写出来（{reason}）");
                        return;
                    }
                    if (!Give(reason, text, state, CanNote)) return;
                    Log.Write($"小委托：写了张小纸条（{reason}）「{Txt.Brief(text, 40)}」");
                }
                catch (Exception ex) { Log.Write("小委托：写小纸条失败 " + ex.Message); _noteRetryAfter = _k.Clock.Now.AddMinutes(15); }
                finally { Interlocked.Exchange(ref _speaking, 0); }
            });
        }

        /// <summary>把写好的小纸条给他：存进心愿簿、补进历史、右下角弹出来。返回给没给出去。</summary>
        private bool Give(string reason, string text, string state, Func<bool> can)
        {
            var now = _k.Clock.Now;
            if (!_book.KeepNote(reason, text, now)) return false;
            // 已付费写好的只收进册，不重复写，也不在切被动后打扰他。
            if (!can()) return false;
            _host.Agent.AppendTurn(QuestPrompts.NoteStub(reason), state, text, QuestPrompts.TurnTag, null);
            var note = new QuestNote { At = now, Reason = reason, Text = text };
            _ = _host.MW.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!can()) return;
                try { CornerCards.Show(QuestBookParts.NoteCard(note, () => MainPanel.Open(_host, MainPanel.Album))); }
                catch (Exception ex) { Log.Write("小纸条卡片弹出失败：" + ex.Message); }
            }));
            return true;
        }

        /// <summary>报喜调用失败：十分钟后再试，三次都失败就不报了（进度和奖励照旧，只是不说）。</summary>
        /// <param name="count">算不算一次失败：线路不通、预算用完、没发出去的不算，不然断一阵网就把报喜的机会用光了。</param>
        private void ReportFailed(Quest q, bool count)
        {
            string id = q.Id;
            int fails;
            lock (_reportFails)
            {
                fails = (_reportFails.TryGetValue(id, out var f) ? f.fails : 0) + (count ? 1 : 0);
                _reportFails[id] = (fails, _k.Clock.Now.AddMinutes(10));
            }
            if (fails < 3) return;
            _book.Close(q.Id, _k.Clock.Now);
            lock (_reportFails) _reportFails.Remove(id);
            Log.Write($"小委托：「{QuestText.Title(q)}」的报喜三次都没说出来，不报了");
        }

        public void Dispose() => _book?.FlushDelivery();
    }

    /// <summary>她判定他做到了自己出的委托（系统看不见的那种：讲笑话、说开心事、喝水回来说一声）就勾掉。</summary>
    internal sealed class QuestDoneTool : ITool
    {
        private readonly QuestModule _m;
        public QuestDoneTool(QuestModule m) { _m = m; }

        public string Name => "quest_done";
        public bool AlwaysInChat => true;
        public string Description => "勾掉你给他出的、要你自己判定的小委托（实况里标了「你来判定」的：讲笑话、说件开心事、喝完水回来说一声……）。"
            + "只在他真的做到了之后用；没做到、敷衍、还没说完都别勾，也别替他编。勾掉会发奖励、往心愿簿贴一枚贴纸。";
        public string ParametersSchema => @"{""type"":""object"",""properties"":{""id"":{""type"":""string"",""description"":""委托编号（实况里写着；只有一个要你判定的可以不填）""},""comment"":{""type"":""string"",""description"":""你对这次的一句评语（会写在贴纸上，二十字以内）""}},""required"":[""comment""]}";

        public Task<string> ExecuteAsync(JsonElement args, CancellationToken ct) =>
            Task.FromResult(_m.Judge(args));
    }
}
