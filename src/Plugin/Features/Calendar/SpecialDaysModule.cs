#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Bond;
using LolisChat.Features.Calendar;
using LolisChat.Features.Companion;
using LolisChat.Features.Life;
using LolisChat.Kernel;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.World;

namespace LolisChat.Plugin
{
    /// <summary>今天过节，主面板顶上摆的那一条：叫什么、她说的祝贺（还没说是 null）、几张节日照片。</summary>
    internal sealed record FestiveDay(string Name, string? Line, IReadOnlyList<ShelfPhoto> Photos);

    /// <summary>
    /// 特殊日子（表在 <see cref="SpecialDays"/>，走到哪一步在 <see cref="DayBook"/>）：节日当天早上 8 点以后第一次在电脑前见到他，来祝贺一句；
    /// 主面板顶上摆这个节日的照片和那句话。照片只看不解锁：到了日子 VPet 自己会解锁。
    /// 状态 state\days.json，跨年夜（<see cref="NewYearModule"/>）也记在这一份里。
    /// </summary>
    internal sealed class SpecialDaysModule : ILolisModule
    {
        internal const string Tag = "days";
        private const double AgainMinutes = 5;
        private readonly object _sync = new object();
        private LolisChatPlugin _host = null!;
        private KernelHost _k = null!;
        private StateFile<DaysState> _state = null!;
        private bool _offered;
        private DateTime _again = DateTime.MinValue;   // 说出口了还没等到画出来的回执、或者没说成：过了这时再看
        private DateTime? _born;
        private DateTime _bornRead = DateTime.MinValue;

        private DateTime _day;   // 上一拍是哪天
        private SaveRetry _save = null!;

        public string Name => "特殊日子";

        private SpecialDaysConfig Cfg => _host.Settings.Days.Value;

        /// <summary>祝贺说了、跨年走了一步：面板跟着重画。哪个线程都可能。</summary>
        public event Action? Changed;

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，特殊日子不启动");
            _state = new StateFile<DaysState>(_k.Layout.State("days.json"), JsonOptions.Data, m => Log.Write("特殊日子：" + m), DaysState.Fix);
            _save = new SaveRetry(_state.Save, _k.Clock);
            host.Days = this;
            host.Settings.Days.Changed += (_, _) => Changed?.Invoke();
            _k.Heartbeat.Every("特殊日子", TimeSpan.FromSeconds(20), _ => Tick(), TimeSpan.FromSeconds(25));
            _k.Console.Register("过节", "过节：今天是什么日子、祝贺过没有、接下来几个日子", _ => Describe());
            Log.Write($"特殊日子就绪：过节祝贺={Cfg.Greet}，摆照片={Cfg.Banner}，跨年={Cfg.NewYear}");
        }

        // ---------------- 状态（跨年夜也用这一份） ----------------

        /// <summary>看一眼状态；暂时读不到返回 false。look 是拿着锁跑的：里面别问界面线程（<see cref="Born"/>、<see cref="Today"/>、照片），界面那边可能正等着这把锁。</summary>
        internal bool Read(Action<DaysState> look)
        {
            lock (_sync)
            {
                if (!_state.TryReload()) return false;
                look(_state.Value);
                return true;
            }
        }

        /// <summary>改状态，change 返回改没改；改了就存盘、让面板重画。没存上的过一会儿再存：说过没有丢了，重启后会再说一遍、再花一次。</summary>
        internal void Write(Func<DaysState, bool> change)
        {
            bool changed;
            lock (_sync) if (changed = _state.TryReload() && change(_state.Value)) { _save.Mark(); _save.Flush(now: true); }
            if (changed) Changed?.Invoke();
        }

        /// <summary>他在 VPet 里填的生日；没填是 null。一小时看一次。</summary>
        internal DateTime? Born
        {
            get
            {
                var now = _k.Clock.Now;
                if (now - _bornRead < TimeSpan.FromHours(1) && now >= _bornRead) return _born;
                try
                {
                    _born = _host.MW.Dispatcher.Invoke(() => _host.MW.GameSavesData?.GetDateTime("HostBDay", default));
                    if (_born?.Year < 1900) _born = null;   // 没填过
                    _bornRead = now;
                }
                catch (Exception ex) { Log.Write("特殊日子：生日没读出来 " + ex.Message); }
                return _born;
            }
        }

        private IReadOnlyList<SpecialDay> Today(DateTime now) => SpecialDays.On(now.Date, Born);

        // ---------------- 祝贺 ----------------

        /// <summary>早上的卡片先等等：今天的祝贺还没说。</summary>
        public bool CardsWait
        {
            get
            {
                if (!Cfg.Greet || _k.World.Current.OnlyAsked) return false;
                var now = _k.Clock.Now;
                var today = Today(now);   // 要问界面线程，不能拿着锁问
                bool wait = false;
                Read(s => wait = DayBook.CardsWait(s, today, now));
                return wait;
            }
        }

        /// <summary>今天的祝贺还没说、也还会来说：过节到手的装扮并进那句里，先别另说。状态读不到时也等着，免得说成两回。</summary>
        public bool GreetComing
        {
            get
            {
                if (!Greets) return false;
                var now = _k.Clock.Now;
                var today = Today(now);   // 要问界面线程，不能拿着锁问
                bool coming = today.Count > 0;
                Read(s => coming = DayBook.Coming(s, today, now));
                return coming;
            }
        }

        /// <summary>过节会不会自己来说话：开关开着，也不是「被动应答」。</summary>
        public bool Greets => Cfg.Greet && !_k.World.Current.OnlyAsked;

        private void Tick()
        {
            try
            {
                lock (_sync) _save.Flush();
                var w = _k.World.Current;
                var now = _k.Clock.Now;
                if (_day != now.Date)
                {
                    bool over = _day != default;
                    _day = now.Date;
                    if (over) Changed?.Invoke();   // 过了零点：面板最上面那条换成今天的，或者收掉
                }
                if (!Cfg.Greet || now.Hour < DayBook.FromHour || !w.CanSee) return;
                var today = Today(now);
                if (today.Count == 0) return;
                SpecialDay? due = null;
                Write(s =>
                {
                    bool met = DayBook.Meet(s, today, now);
                    due = DayBook.Due(s, today, now);
                    return met;
                });
                if (due != null && !_offered && !w.OnlyAsked && Later.Due(_again, now, AgainMinutes) && w.InCharge && (_host.ModelReady || due.Id == SpecialDays.NewYear)) Offer(due, now.Date);
            }
            catch (Exception ex) { Log.Write("特殊日子出错：" + ex.Message); }
        }

        private void Offer(SpecialDay day, DateTime date)
        {
            _offered = true;
            void Done(string? why)
            {
                _again = _k.Clock.Now.AddMinutes(why == null ? 1 : AgainMinutes);
                _offered = false;
            }
            _k.Voice.Offer(new Utterance(Name, ct => ComposeAsync(day, date, ct))
            {
                Key = Tag, Priority = VoicePriority.High, NeedsAwake = true, Expires = date.AddDays(1).AddSeconds(-1),
                StillValid = () => WhyNot(date) == null, Spoken = _ => Done(null), Dropped = Done,
            });
        }

        /// <summary>这会儿为什么不该说了；还能说是 null。</summary>
        private string? WhyNot(DateTime date)
        {
            var w = _k.World.Current;
            return !Cfg.Greet ? "开关关了" : w.OnlyAsked ? "被动应答" : _k.Clock.Now.Date != date ? "这一天过了" : w.Activity == PetActivity.Sleeping ? "她睡下了" : w.HushUntil != null ? "他让她安静" : !w.CanSee ? "他看不见" : null;
        }

        private async Task<SpokenLine?> ComposeAsync(SpecialDay day, DateTime date, CancellationToken ct)
        {
            string key = DayBook.Key(day.Id, date);
            string? text = null, mood = null, state = null;
            bool missed = false;
            int savedCount = 0;
            IReadOnlyList<LookItem> gifts = Array.Empty<LookItem>();   // 这句里一起提的、刚到手的装扮
            Read(s =>
            {
                var m = DayBook.Mark(s, key);
                (text, mood) = (m.Line, m.Mood);
                if (text != null && m.Gifts is { } ids)
                {
                    savedCount = ids.Count;
                    gifts = ids.Select(Looks.Find).OfType<LookItem>().ToList();
                }
                missed = day.Id == SpecialDays.NewYear && s.Night is { Invited: true, Blessed: false } n && n.Year == date.Year;
            });
            bool Available() => gifts.Count == 0 || _host.Stars is { On: true } shop && gifts.All(l => shop.Owned.Contains(l.Id));
            // 装扮和祝贺分开存。旧稿所说的装扮已不可用，就不能原样重放。
            if (savedCount != gifts.Count || !Available()) { text = null; gifts = Array.Empty<LookItem>(); }
            if (text == null)
            {
                bool photos = Cfg.Banner && Photos(date).Count > 0, ok = false;
                MuseReply r = new MuseReply { Skipped = true, Error = "没接模型" };
                if (_host.ModelReady)
                {
                    gifts = _host.Stars?.Unsaid() ?? gifts;   // 该送的先送到再写：不然祝贺说完了才到手，又得说一回
                    string also = gifts.Count > 0 ? QuestPrompts.GiftsInGreeting(_host.Stars!.DaysOf(gifts, forHer: true), gifts) : "";
                    r = await _k.Muse.AskAsync(new MuseRequest(Tag, SpecialDays.Instruction(day, photos, missed, also)) { RecentChat = 2, MaxTokens = 300, Matter = Matter.Always }, ct).ConfigureAwait(false);
                    ok = r.Ok && !r.Silent && !string.IsNullOrWhiteSpace(r.Text);
                }
                string? ready = null;
                Write(s =>
                {
                    var m = DayBook.Mark(s, key);
                    if (ok) DayBook.Wrote(m, r.Text.Trim(), r.Mood, gifts.Select(l => l.Id).ToList());
                    else DayBook.Failed(m, r.Tried, _k.Clock.Now);
                    // 元旦这句是补昨晚的，不能就这么算了：没接模型、线路歇着，或者试了两回都没写成，说现成的
                    if (!ok && day.Id == SpecialDays.NewYear && !ct.IsCancellationRequested && (!r.Tried || m.Tries >= 2)) DayBook.Wrote(m, ready = NewYearLines.Pick(NewYearLines.NextDay), "撇头");
                    return true;
                });
                if (ready != null) (r, ok, gifts) = (new MuseReply { Ok = true, Text = ready, Mood = "撇头" }, true, Array.Empty<LookItem>());   // 现成的没提装扮
                if (!ok) { SpeakLog.Write($"{Name}：「{day.Name}」的祝贺没写成（{r.Error ?? "没出声"}），过半小时再看"); return null; }
                (text, mood, state) = (r.Text.Trim(), r.Mood, r.StateLine);
            }
            string line = text;
            return new SpokenLine(line)
            {
                Mood = mood, Tag = Tag, HistoryStub = SpecialDays.Stub(day, gifts.Count > 0 ? QuestPrompts.GiftsSaid(gifts) : null), HistoryState = state,
                Receipt = new QuietReceipt(_host, Name, line, _ => WhyNot(date) ?? (Available() ? null : "装扮已不可用"), () =>
                {
                    if (gifts.Count > 0) _host.Stars?.Mentioned(gifts);   // 先划掉再记祝贺：倒过来的话，中间那一下会被当成「不会再祝贺了」另说一回
                    Said(day, date, line);
                }),
            };
        }

        /// <summary>祝贺画出来了：记账。</summary>
        /// <param name="also">同一件事另外要记的，和这个一起存：分两次存，中间断了电就有一个还当没说过。</param>
        internal void Said(SpecialDay day, DateTime date, string line, Action<DaysState>? also = null)
        {
            Write(s => { DayBook.Say(s, day.Id, date, line); also?.Invoke(s); return true; });
            _k.Journal.Add(JournalKinds.HerInitiative, $"{day.Name} · {Txt.Brief(line, 80)}", new Dictionary<string, string> { ["kind"] = Tag });
            Log.Write($"特殊日子：「{day.Name}」祝贺过了");
        }

        // ---------------- 主面板顶上那条 ----------------

        private List<ShelfPhoto> Photos(DateTime date)
        {
            var ids = Today(date).Select(d => d.Id).ToHashSet();
            try { return _host.MW.Dispatcher.Invoke(() => new PhotoAlbum(_host.MW).Festive(ids, date)); }
            catch (Exception ex) { Log.Write("特殊日子：节日照片没读出来 " + ex.Message); return new List<ShelfPhoto>(); }
        }

        /// <summary>今天要摆的那条；不过节、点了 ×、话和照片都没有是 null。</summary>
        public FestiveDay? Banner()
        {
            var now = _k.Clock.Now;
            var today = Today(now);
            if (!Cfg.Banner || today.Count == 0) return null;
            bool closed = false;
            string? line = null;
            Read(s =>
            {
                var marks = today.Select(d => DayBook.Find(s, d.Id, now)).Where(m => m != null).ToList();
                closed = marks.Any(m => m!.Closed);
                line = marks.LastOrDefault(m => m!.Said && m.Line != null)?.Line;
            });
            if (closed) return null;
            var photos = Photos(now.Date);
            return line == null && photos.Count == 0 ? null : new FestiveDay(string.Join("、", today.Select(d => d.Name)), line, photos);
        }

        public void CloseBanner()
        {
            var now = _k.Clock.Now;
            var today = Today(now);   // 要问界面线程，不能拿着锁问
            Write(s =>
            {
                foreach (var d in today) DayBook.Mark(s, DayBook.Key(d.Id, now)).Closed = true;
                return true;
            });
        }

        // ---------------- 日历 ----------------

        /// <summary>从今天起一年里的日子；你们的里程碑（第 100 天、周年）从里程碑那边的「第一天」算。</summary>
        public IReadOnlyList<CalendarRow> Ahead() => SpecialDays.Ahead(_k.Clock.Now, Born, _k.Holidays(), LolisChat.Features.Bond.Milestones.DaysAhead(_host.FirstDay?.Invoke(), LolisChat.Features.Expression.DayTimeline.DayOf(_k.Clock.Now)));

        /// <summary>月历上某天写什么（所有的节，加上他的生日）。</summary>
        public IReadOnlyList<string> NamesOf(DateTime day) =>
            Born is DateTime b && SpecialDays.BirthdayOf(b).On(day.Year) == day.Date ? Festivals.Names(day, _k.Holidays()).Append("你的生日").ToList() : Festivals.Names(day, _k.Holidays());

        private string Describe()
        {
            var now = _k.Clock.Now;
            var today = Today(now);
            string head = today.Count == 0 ? "今天没有要祝贺的日子" : "";
            Read(s =>
            {
                foreach (var d in today)
                    head += $"今天是{d.Name}：" + (DayBook.Find(s, d.Id, now) is not { } m ? "还没见到他" : m.Said ? $"祝贺过了「{m.Line}」" : m.Line != null ? $"写好了还没说「{m.Line}」" : Num.Format($"还没说（没写成 {m.Tries} 次）")) + "\n";
            });
            if (today.Count > 0) head += Num.Format($"能摆的照片 {Photos(now.Date).Count} 张");
            return head + "\n接下来：\n" + string.Join("\n", Ahead().Take(8).Select(r => Num.Format($"- {r.From:yyyy-MM-dd} {r.Name}")));
        }

        public void Dispose() { lock (_sync) _save?.Flush(now: true); }
    }
}
