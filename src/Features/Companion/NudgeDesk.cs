#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Kernel;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Voice;

namespace LolisChat.Features.Companion
{
    /// <summary>
    /// 到点提醒的送达（纯逻辑，账在 <see cref="NudgeBox"/>）：番茄钟和「二十分钟后叫我」共用。
    ///   · 快到点时先把那句想好（<see cref="Prepare"/>）；过了原定时间 8 秒还没写好，就说现成的，迟到的不用；
    ///   · 他自己定的时间：安静时段、安静一会儿、睡着、旅行都照说；他一直在跟她聊天，最多让 60 秒；
    ///   · 几条同时到点：一条一条冒，每条至少停几秒，不会一闪而过；
    ///   · 气泡真的画出来、那时和过一会儿他都看得见，才算送到（<see cref="IShowReceipt"/>）；否则留着，等他看得见时合成一张卡片补一次；
    ///   · 存不进盘：照样提醒，过一会儿再存；<see cref="Due"/> 返回 false，交它来的那边先别划掉自己的记录。
    /// 线程安全。加锁顺序：交提醒来的模块 → 这里 → 仲裁；这里不会反过来调它们。
    /// </summary>
    public sealed class NudgeDesk
    {
        /// <summary>过了原定时间最多再等她几秒；等不到就说现成的。</summary>
        public const double LineWaitSeconds = 8;
        /// <summary>他一直在跟她聊天、插不上话：等这么久就不等了。</summary>
        public const double PushAfterSeconds = 60;
        /// <summary>提前多久开始想那句话。</summary>
        public const double PrepareSeconds = 60;
        /// <summary>过了点这么久才发现（VPet 关着、电脑睡着）：不再冒气泡，直接用卡片补。</summary>
        public const double LateSeconds = 90;
        /// <summary>交给 VPet 这么久气泡还没画出来：当没冒成，改用卡片。</summary>
        public const double ShowWaitSeconds = 15;
        /// <summary>画出来以后过几秒再看一眼他还在不在（世界快照会慢一拍，刚切进全屏的认得出来）。</summary>
        public const double ConfirmSeconds = 2;
        /// <summary>一条气泡至少让他看几秒，再冒下一条。</summary>
        public const double ReadSeconds = 6;

        private enum Phase { Queued, Offered, Composing, Handed, Showing, Shown }

        /// <summary>这次开着时正在送的一条。</summary>
        private sealed class Live
        {
            public Live(NudgeCall call, DateTime since) { Call = call; Since = since; }
            public NudgeCall Call { get; set; }
            public DateTime Since;
            public Phase Phase;
            public bool Pushed;
            public Draft? Draft;
            public DateTime OfferedAt, TakenAt, TextAt, HandedAt, ShownAt;
            public bool Hers, SeenAtShow;
            /// <summary>话已经备好，又说只要现成的了（见 <see cref="NudgeDesk.Plain"/>）：备好的作废，重说一次。</summary>
            public bool Stale;
        }

        /// <summary>她正在写的那句。</summary>
        private sealed class Draft
        {
            public DateTime At;
            public Task<(string text, string? mood)?> Line = Task.FromResult<(string, string?)?>(null);
            public CancellationTokenSource Stop = new CancellationTokenSource();
            public DateTime? DoneAt;
        }

        private sealed class Receipt : IShowReceipt
        {
            private readonly NudgeDesk _desk;
            private readonly Live _live;
            public Receipt(NudgeDesk desk, Live live) { _desk = desk; _live = live; }
            public bool Before(bool last) => _desk.Showing(_live, last);
            public bool After(bool shown) => _desk.Shown(_live, shown);
        }

        private readonly object _sync = new object();
        private readonly List<Live> _live = new List<Live>();
        private readonly Dictionary<string, Draft> _drafts = new Dictionary<string, Draft>();
        private readonly HashSet<string> _cancelled = new HashSet<string>();   // 文件还读不到时取消的
        private readonly StateFile<NudgeState> _file;
        private readonly SaveRetry _save;
        private readonly HashSet<string> _unsaved = new HashSet<string>();     // 哪几条盘上还不是最新的
        private readonly NudgeBox _box;
        private readonly VoiceArbiter _voice;
        private readonly IClock _clock;
        private readonly Func<bool> _seen;
        private readonly Action<string> _log;
        private readonly Func<TimeSpan, CancellationToken, Task> _delay;
        private DateTime _nextAt = DateTime.MinValue;   // 上一条停够了，下一条才冒
        private readonly HashSet<string> _carding = new HashSet<string>();     // 正在画到卡片上的

        /// <param name="seen">他现在看得见吗（没全屏、没熄屏、没走开）。</param>
        /// <param name="delay">等几秒（测试里换掉）。</param>
        public NudgeDesk(StateFile<NudgeState> file, VoiceArbiter voice, IClock clock, Func<bool> seen, Action<string> log, Func<TimeSpan, CancellationToken, Task>? delay = null)
        {
            _file = file;
            _voice = voice;
            _clock = clock;
            _seen = seen;
            _log = log;
            _delay = delay ?? Task.Delay;
            _box = new NudgeBox(file.Value);
            _save = new SaveRetry(() => _file.Ready && _file.Save(), clock);   // 没读到文件之前不存，等 Reload 合并好
            int left = _box.Restart();
            if (left > 0) { _save.Mark(); Flush(); _log($"到点提醒：上次有 {N(left)} 条没送到，等他看得见时用卡片补"); }
        }

        /// <summary>还没送达的（调试用）。</summary>
        public IReadOnlyList<Nudge> Pending { get { lock (_sync) return _box.Items.ToList(); } }

        /// <summary>快到点了：先把那句想好。同一个点只想一次。</summary>
        /// <param name="still">见 <see cref="NudgeCall.Still"/>。</param>
        public void Prepare(string key, DateTime at, Func<CancellationToken, Task<(string text, string? mood)?>> line, Func<bool>? still = null)
        {
            lock (_sync)
            {
                if (still?.Invoke() == false) return;
                if (_drafts.TryGetValue(key, out var old))
                {
                    if (old.At == at) return;
                    Stop(old);
                }
                _drafts[key] = Write(at, line);
            }
        }

        /// <summary>
        /// 到点了。同一条（Key + 原定时间）交来几次都只提醒一次。late：过了点很久才发现，不冒气泡，直接等着用卡片补。
        /// 返回：盘上已经记着这条了，交它来的那边可以划掉自己的；false 就留着，过一会儿再交一次。
        /// </summary>
        public bool Due(NudgeCall call, bool late = false)
        {
            lock (_sync)
            {
                if (call.Still?.Invoke() == false) call = call.Plain();   // 备好以后、交过来之前开关拨过
                Reload();
                if (!_box.Add(call.Key, call.At, call.Text, forCard: late, call.Until)) return !_unsaved.Contains(call.Key) || Flush();
                Mark(call.Key);
                foreach (var old in _live.Where(l => l.Call.Key == call.Key).ToList()) Retire(old);   // 番茄钟的上一段还没说完：只留最新的
                _drafts.Remove(call.Key, out var draft);
                if (draft != null && (late || draft.At != call.At)) { Stop(draft); draft = null; }
                if (!late)
                {
                    draft ??= call.Line == null ? null : Write(call.At, call.Line);
                    _live.Add(new Live(call, _clock.Now) { Draft = draft });
                    Next();
                }
                return Flush(now: true);
            }
        }

        /// <summary>不用提醒了（番茄钟停了、提醒取消了）。返回 true：之后不会再有气泡和卡片，盘上也没有了；false：已经冒出来了，或者没存上。</summary>
        public bool Withdraw(string key)
        {
            lock (_sync)
            {
                Reload();
                if (!_file.Ready) _cancelled.Add(key);
                if (_drafts.Remove(key, out var draft)) Stop(draft);
                bool told = _carding.Contains(key);
                foreach (var l in _live.Where(l => l.Call.Key == key).ToList())
                {
                    told |= l.Phase >= Phase.Showing;
                    Retire(l);
                }
                // 冒出来过的记成送到了：交它来的那边再交一次也不会重说。没冒的只是拿掉，那边要是没取消成，还能再交
                foreach (var n in _box.Items.Where(n => n.Key == key).ToList())
                {
                    if (told) _box.Finish(n.Key, n.At, _clock.Now); else _box.Remove(n.Key, n.At);
                    Mark(key);
                }
                Next();
                return _file.Ready && (!_unsaved.Contains(key) || Flush(now: true)) && !told;
            }
        }

        /// <summary>这些（键以 prefix 开头）照样提醒，但只说现成的：她写好的、正在写的那句都不要了，也不进聊天历史。话备好了、气泡还没画的重说一次；气泡已经开了的收不回来，让它说完，只是不进历史。</summary>
        public void Plain(string prefix)
        {
            lock (_sync)
            {
                foreach (string key in _drafts.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList())
                {
                    _drafts.Remove(key, out var d);
                    Stop(d!);
                }
                foreach (var l in _live.Where(l => l.Phase < Phase.Shown && l.Call.Key.StartsWith(prefix, StringComparison.Ordinal)))
                {
                    if (l.Phase == Phase.Showing) { l.Call = l.Call.Plain(); continue; }
                    if (l.Draft != null) Stop(l.Draft);
                    l.Draft = null;
                    l.Stale = l.Phase == Phase.Handed && (l.Hers || l.Call.HistoryStub != null);
                    l.Call = l.Call.Plain();
                }
            }
        }

        /// <summary>每两秒一次：补存盘、送下一条、看气泡冒出来没有。</summary>
        public void Tick()
        {
            lock (_sync)
            {
                Reload();
                var now = _clock.Now;
                Rewound(now);
                foreach (var l in _live.ToList())
                {
                    // 过了时限还没写好：不等了，省得白写
                    if (l.Draft is { DoneAt: null } d && now > Deadline(l.Call)) { Stop(d); l.Draft = null; }
                    if (l.Phase == Phase.Offered && !l.Pushed && (now - l.Since).TotalSeconds >= PushAfterSeconds)
                    {
                        _log($"{l.Call.Source}：他一直在说话，等了 {N(PushAfterSeconds)} 秒，不等了");
                        Offer(l);
                    }
                    else if (l.Phase is Phase.Handed or Phase.Showing && (now - l.HandedAt).TotalSeconds >= ShowWaitSeconds)
                        ToCard(l, "气泡一直没冒出来");
                    else if (l.Phase == Phase.Shown && (now - l.ShownAt).TotalSeconds >= ConfirmSeconds)
                    {
                        if (l.SeenAtShow && _seen()) { _box.Finish(l.Call.Key, l.Call.At, now); Mark(l.Call.Key); Retire(l); }
                        else ToCard(l, "气泡冒了但他没看见");
                    }
                }
                // 兜底：账上有、手上却没在送的，一律用卡片补，不会有哪条两头都不管
                foreach (var n in _box.Items.Where(n => !n.ForCard && !_live.Exists(l => l.Call.Key == n.Key && l.Call.At == n.At)).ToList()) { n.ForCard = true; Mark(n.Key); }
                Next();
                Flush();
            }
        }

        private DateTime _lastTick;

        /// <summary>时钟往回拨过：手上记的时刻都在以后，从现在重新算，不然后面排着的全等着。</summary>
        private void Rewound(DateTime now)
        {
            if (_lastTick - now > TimeSpan.FromSeconds(5))
            {
                if (_nextAt > now) _nextAt = now;
                foreach (var l in _live) (l.Since, l.HandedAt, l.ShownAt) = (Min(l.Since, now), Min(l.HandedAt, now), Min(l.ShownAt, now));
            }
            _lastTick = now;
        }

        private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;

        // ---------------- 一条气泡的路 ----------------

        /// <summary>手上没有正在说的，就送最早的那条。</summary>
        private void Next()
        {
            if (_clock.Now < _nextAt || _live.Exists(l => l.Phase != Phase.Queued)) return;
            var l = _live.OrderBy(x => x.Call.At).FirstOrDefault();
            if (l != null) Offer(l);
        }

        private void Offer(Live l)
        {
            if (l.Phase == Phase.Queued) l.OfferedAt = _clock.Now;
            l.Phase = Phase.Offered;
            l.Pushed = (_clock.Now - l.Since).TotalSeconds >= PushAfterSeconds;
            bool mine = false;   // 这个候选真的开始想了（同一条补交过一次时，只有先轮到的那个算）
            _voice.Offer(new Utterance(l.Call.Source, ct => { mine = Take(l); return mine ? ComposeAsync(l, ct) : Task.FromResult<SpokenLine?>(null); })
            {
                Key = l.Call.Key,
                Priority = VoicePriority.Urgent,
                NeedsPresence = false,
                Asked = true,   // 都是他定的
                AllowInQuiet = true,
                AllowWhileBusy = l.Pushed,
                StillValid = () => { lock (_sync) return _live.Contains(l) && !l.Stale; },
                Dropped = why => { if (mine) lock (_sync) { if (!Again(l)) ToCard(l, "没说成，" + why); } },
            });
        }

        /// <summary>备好的话作废了：用现成的重新排一次。返回是不是这种情形。</summary>
        private bool Again(Live l)
        {
            if (!_live.Contains(l) || !l.Stale) return false;
            l.Stale = false;
            Offer(l);
            return true;
        }

        /// <summary>轮到这条说了。补交的那个候选要是还排着，拿掉。</summary>
        private bool Take(Live l)
        {
            lock (_sync)
            {
                if (!_live.Contains(l) || l.Phase != Phase.Offered) return false;
                l.Phase = Phase.Composing;
                l.TakenAt = _clock.Now;
                _voice.Withdraw(l.Call.Key);
                return true;
            }
        }

        private async Task<SpokenLine?> ComposeAsync(Live l, CancellationToken ct)
        {
            Draft? draft;
            TimeSpan left;
            lock (_sync) { draft = l.Draft; left = Deadline(l.Call) - _clock.Now; }
            if (draft != null && !draft.Line.IsCompleted && left > TimeSpan.Zero)
                await Task.WhenAny(draft.Line, _delay(left, ct)).ConfigureAwait(false);

            string text = l.Call.Text;
            string? mood = null, why = null;
            if (draft == null) why = l.Call.Line == null ? null : "还没想好";
            else if (!draft.Line.IsCompleted) why = "还没想好";
            else
            {
                try
                {
                    var said = await draft.Line.ConfigureAwait(false);
                    if (draft.DoneAt > Deadline(l.Call)) why = "想好时已经过了时限";
                    else if (said is (string t, var m) && !string.IsNullOrWhiteSpace(t)) (text, mood) = (t, m);
                    else why = "没写成";
                }
                catch (OperationCanceledException) { why = "还没想好"; }
                catch (Exception ex) { why = "没写成（" + ex.Message + "）"; }
            }
            if (draft != null) Stop(draft);
            NudgeCall call;
            lock (_sync)
            {
                call = l.Call;
                if (draft != null && l.Draft == null) { (text, mood, why) = (call.Text, null, "不要了"); draft = null; }   // 等的时候说了只要现成的（见 Plain）
            }
            if (why != null) _log($"{l.Call.Source}：她那句{why}，说现成的");
            lock (_sync)
            {
                l.Hers = why == null && draft != null;
                l.TextAt = l.Hers ? draft!.DoneAt ?? _clock.Now : _clock.Now < Deadline(l.Call) ? _clock.Now : Max(Deadline(l.Call), l.Since);
                l.HandedAt = _clock.Now;
                l.Phase = Phase.Handed;
                if (!ReferenceEquals(call, l.Call)) (text, mood, call, l.Hers) = (l.Call.Text, null, l.Call, false);   // 就在刚才又说了只要现成的
            }
            return new SpokenLine(text) { Mood = mood ?? call.Mood, Tag = call.Tag, HistoryStub = call.HistoryStub, Receipt = new Receipt(this, l) };
        }

        /// <summary>VPet 要画这个气泡了：已经取消、已经改用卡片的就别画。last：马上出第一个字，从这里起收不回来。</summary>
        private bool Showing(Live l, bool last)
        {
            lock (_sync)
            {
                if (!_live.Contains(l) || l.Phase != Phase.Handed) return false;
                if (l.Hers && Again(l)) return false;   // 现成的那句照画：字是一样的
                if (last) l.Phase = Phase.Showing;
                return true;
            }
        }

        /// <summary>返回：这句要不要补进历史（画的时候已经说了只要现成的，就不补）。</summary>
        private bool Shown(Live l, bool shown)
        {
            bool seen = shown && _seen();
            lock (_sync)
            {
                if (!_live.Contains(l)) return false;   // 等太久、已经改用卡片了
                if (!shown) { ToCard(l, "气泡没冒成"); return false; }
                l.Phase = Phase.Shown;
                l.ShownAt = _clock.Now;
                l.SeenAtShow = seen;
                _nextAt = l.ShownAt.AddSeconds(ReadSeconds);
                // 分开记，才看得出慢在哪：前面还有几条在冒、他在聊天插不上话、等她写、等气泡画出来
                _log($"{l.Call.Source}：到点 {T(l.Call.At)}，排到 {T(l.OfferedAt)}，插上话 {T(l.TakenAt)}，话好 {T(l.TextAt)}（{(l.Hers ? "她写的" : "现成的")}），气泡 {T(l.ShownAt)}");
                return l.Call.HistoryStub != null;
            }
        }

        private void ToCard(Live l, string why)
        {
            if (!_live.Contains(l)) return;
            Retire(l);
            _box.ToCard(l.Call.Key, l.Call.At);
            Mark(l.Call.Key);
            _log($"{l.Call.Source}：{why}，等他看得见时用卡片补");
        }

        private void Retire(Live l)
        {
            _live.Remove(l);
            if (l.Phase == Phase.Offered) _voice.Withdraw(l.Call.Key);
            if (l.Draft != null) Stop(l.Draft);
        }

        // ---------------- 没看见的：一张卡片 ----------------

        /// <summary>有要用卡片补的，而且他现在看得见。</summary>
        public bool HasCard { get { lock (_sync) return _carding.Count == 0 && _box.ForCard(_clock.Now).Count > 0 && _seen(); } }

        /// <summary>该用卡片补的；他看不见、没有要补的、上一张还没回话时返回空。拿到以后要调 <see cref="CardDone"/>。</summary>
        public List<Nudge> TakeForCard()
        {
            lock (_sync)
            {
                if (_carding.Count > 0 || !_seen()) return new List<Nudge>();
                var list = _box.ForCard(_clock.Now);
                _carding.UnionWith(list.Select(n => n.Key));
                return list;
            }
        }

        /// <summary>卡片画出来了（销账）；没画出来的下一拍再试。</summary>
        public void CardDone(IReadOnlyList<Nudge> list, bool shown)
        {
            lock (_sync)
            {
                _carding.Clear();
                if (!shown) return;
                foreach (var n in list) { _box.Finish(n.Key, n.At, _clock.Now); Mark(n.Key); }
                _log($"到点提醒：用卡片补了 {N(list.Count)} 条" + (Flush(now: true) ? "" : "，账还没存上，过一会儿再存"));
            }
        }

        // ---------------- 小东西 ----------------

        /// <summary>启动时没读到文件的，每拍再读：读到了把上次没送到的接回来补。</summary>
        private void Reload()
        {
            if (_file.Ready || !_file.TryReload()) return;
            int old = _box.Merge(_file.Value, _cancelled);
            _cancelled.Clear();
            foreach (var l in _live.Where(l => _box.Find(l.Call.Key, l.Call.At) == null).ToList()) Retire(l);   // 文件里记着早就送到过的
            _save.Mark();
            Flush(now: true);
            if (old > 0) _log($"到点提醒：上次有 {N(old)} 条没送到，等他看得见时用卡片补");
        }

        private void Mark(string key) { _unsaved.Add(key); _save.Mark(); }

        private bool Flush(bool now = false)
        {
            if (!_save.Flush(now)) return false;
            _unsaved.Clear();
            return true;
        }

        private Draft Write(DateTime at, Func<CancellationToken, Task<(string text, string? mood)?>> line)
        {
            var d = new Draft { At = at };
            d.Line = Task.Run(async () =>
            {
                try { return await line(d.Stop.Token).ConfigureAwait(false); }
                finally { lock (_sync) d.DoneAt = _clock.Now; }
            });
            _ = d.Line.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);   // 没人等它时出的错也算看过了
            return d;
        }

        private static DateTime Deadline(NudgeCall c) => c.At.AddSeconds(LineWaitSeconds);
        private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;
        private static string T(DateTime t) => t.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        private static string N(double n) => n.ToString("0", CultureInfo.InvariantCulture);
        private static void Stop(Draft d) { try { d.Stop.Cancel(); } catch (ObjectDisposedException) { } }

        /// <summary>收尾：在写的都停下，没存的再存一次。</summary>
        public void Close()
        {
            lock (_sync)
            {
                foreach (var d in _drafts.Values.Concat(_live.Select(l => l.Draft).OfType<Draft>())) Stop(d);
                _drafts.Clear();
                Reload();
                Flush(now: true);
            }
        }
    }
}
