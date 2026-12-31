#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.World;

namespace LolisChat.Kernel.Voice
{
    /// <summary>开口仲裁的规矩（实验室里能调）。</summary>
    [SettingsSection("voice", "陪伴", "说话间隔", Summary = "她一次只说一句，两句之间留点空。", Order = 90)]
    public sealed class VoiceRules
    {
        [Setting("她两句话的最短间隔", Unit = "秒", Hint = "回你的话不算", Level = SettingLevel.Lab, Min = 0, Max = 3600, Keywords = "她两句话之间至少隔")]
        public double MinGapSeconds { get; set; } = 45;

        [Setting("生成一句话最多等多久", Unit = "秒", Hint = "超过这个时间就不说了", Level = SettingLevel.Lab, Min = 10, Max = 600, Keywords = "一句话最多想多久")]
        public double ComposeTimeoutSeconds { get; set; } = 180;
    }

    /// <summary>候选的状态（给调试台看）。</summary>
    public sealed class UtteranceInfo
    {
        public string Source { get; init; } = "";
        public string Key { get; init; } = "";
        public int Priority { get; init; }
        public DateTime Offered { get; init; }
        public DateTime? Expires { get; init; }
        /// <summary>现在为什么还没说（「他看不见」「安静时段」……），能说为 null。</summary>
        public string? Waiting { get; init; }
    }

    /// <summary>
    /// 开口仲裁：她想说的每一句都先排在这里，每拍（心跳）挑一句最该说的说出来。一次只说一句（说完才挑下一句）。
    ///
    /// 挑法：过期的作废；还不能说的（他看不见、安静时段、他正在跟她说话、离上一句太近）先等；
    /// 能说的里面优先级高的先，同级先来的先。被选中才调 compose 生成那句话（调模型），生成完交给 <see cref="ISpeaker"/>。
    /// 她在想一句闲话（<see cref="Utterance.Yields"/>）时来了要紧的话：等 5 秒，还没想好就不说了，让要紧的先说。
    ///
    /// 为什么要有它：以前二十多处各自让她开口，会撞在同一秒、会扎堆，「什么时候算他看不见」各处口径也不一样。
    /// 每次「说了 / 没说 / 为什么没说」都写进开口日志（类别「开口」）。线程安全。
    /// </summary>
    public sealed class VoiceArbiter
    {
        private readonly object _sync = new object();
        private readonly List<Utterance> _queue = new List<Utterance>();
        private readonly ISpeaker _speaker;
        private readonly IClock _clock;
        private readonly Func<VoiceRules> _rules;
        private readonly ILog _log;
        // 生成前和交付前再读一次，设置可能先于下一拍改变。
        internal Func<bool>? MayLead { get; init; }
        private static readonly TimeSpan YieldAfter = TimeSpan.FromSeconds(5);    // 要紧的话等闲话多久
        private static readonly TimeSpan YieldGrace = TimeSpan.FromSeconds(2);    // 叫停以后再等它多久，不理就不等了
        private Floor? _floor;          // 正在生成、还没说出口的那句
        private Task? _yielded;         // 让掉、作废的那句的生成（可能不理取消，还在跑）：它占着「她在说话」，不能反过来挡住要紧的话

        /// <summary>
        /// 选中的那一句（作废标记跟着这一句走，不会漏给下一句）。
        /// Cancel：想的时候被作废了（他开口了），想完也不说；Committed：已经决定说、开始冒气泡，这时他再开口也不收回。
        /// </summary>
        private sealed class Floor
        {
            public Floor(Utterance u, TimeSpan timeout) { U = u; Cts = new CancellationTokenSource(timeout); }
            public Utterance U { get; }
            public CancellationTokenSource Cts { get; }
            public string? Cancel;
            public bool Committed;
            /// <summary>让掉了、作废了就完成：不等它想完。</summary>
            public TaskCompletionSource Yielded { get; } = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        private DateTime _lastSpoke = DateTime.MinValue;

        public VoiceArbiter(ISpeaker speaker, IClock clock, Func<VoiceRules> rules, ILog? log = null)
        {
            _speaker = speaker;
            _clock = clock;
            _rules = rules;
            _log = log ?? NullLog.Instance;
        }

        /// <summary>说出口了一句（在生成它的那个线程上触发）。</summary>
        public event Action<Utterance, SpokenLine>? Spoke;

        /// <summary>上一句说出口的时间。</summary>
        public DateTime LastSpoke { get { lock (_sync) return _lastSpoke; } }

        /// <summary>正在生成的那一句的来源（没有为 null）。</summary>
        public string? Composing { get { lock (_sync) return _floor?.U.Source; } }

        /// <summary>交一个候选。Key 相同的旧候选被替换（正在生成的那句不受影响）。</summary>
        public void Offer(Utterance u)
        {
            lock (_sync)
            {
                u.Offered = _clock.Now;
                var old = _queue.FindIndex(x => x.Key == u.Key);
                if (old >= 0) _queue.RemoveAt(old);
                _queue.Add(u);
            }
        }

        /// <summary>撤回一个还没说的候选；撤到了返回 true。</summary>
        public bool Withdraw(string key)
        {
            lock (_sync) return _queue.RemoveAll(x => x.Key == key) > 0;
        }

        private (DateTime since, DateTime until, string why)? _hold;
        private bool _stopped;

        /// <summary>到 until 为止只说要紧的（<see cref="VoicePriority.Urgent"/>），别的先排着：马上有一句掐着点要说的，别让闲话占了位置。null = 不用等了。</summary>
        public void Hold(DateTime? until, string why = "")
        {
            lock (_sync) _hold = until is DateTime t ? (_clock.Now, t, why) : null;
        }

        /// <summary>VPet 要关了：不再挑人开口，排着的不说了，正在想的那句叫停（不等它，关窗口的线程等不起）。</summary>
        public void Stop()
        {
            Floor? f;
            lock (_sync)
            {
                _stopped = true;
                _queue.Clear();
                f = _floor;
                if (f != null && !f.Committed) f.Cancel ??= "VPet 要关了";
            }
            if (f != null) StepAside(f);
        }

        /// <summary>他开口了：作废标了 DropWhenUserSpeaks 的候选。</summary>
        public void UserSpoke()
        {
            List<Utterance> gone;
            Floor? stop = null;
            lock (_sync)
            {
                gone = _queue.Where(x => x.DropWhenUserSpeaks).ToList();
                _queue.RemoveAll(x => x.DropWhenUserSpeaks);
                // 已经选中、正在想的那句也算：想完了也不说，能停就让它停（已经开始冒气泡的不收回）
                if (_floor != null && !_floor.Committed && _floor.U.DropWhenUserSpeaks && _floor.Cancel == null)
                {
                    _floor.Cancel = "他开口了";
                    stop = _floor;
                }
            }
            if (stop != null) StepAside(stop);
            foreach (var u in gone) Drop(u, "他开口了");
        }

        /// <summary>排着的候选和各自在等什么。</summary>
        public IReadOnlyList<UtteranceInfo> Pending(WorldSnapshot world)
        {
            lock (_sync)
                return _queue.Select(u => new UtteranceInfo
                {
                    Source = u.Source, Key = u.Key, Priority = u.Priority, Offered = u.Offered, Expires = u.Expires, Waiting = WhyWait(u, world),
                }).ToList();
        }

        /// <summary>
        /// 每拍调一次：清掉过期的；没有正在生成的那句时，挑一句能说的开始生成。
        /// 返回开始生成的那句的任务（测试和快进用来等它说完）；这一拍没挑就返回 null。
        /// </summary>
        public Task? Tick(WorldSnapshot world)
        {
            Floor? pick = null, yielded = null;
            List<Utterance> expired;
            lock (_sync)
            {
                if (_stopped) return null;
                var now = world.Now;
                expired = _queue.Where(u => u.Expires is DateTime e && now > e).ToList();
                _queue.RemoveAll(expired.Contains);
                if (_floor == null)
                {
                    var u = _queue.Where(x => WhyWait(x, world) == null)
                        .OrderByDescending(x => x.Priority).ThenBy(x => x.Offered).FirstOrDefault();
                    if (u != null)
                    {
                        _queue.Remove(u);
                        _floor = pick = new Floor(u, ComposeTimeout());
                    }
                }
                else if (!_floor.Committed && _floor.Cancel == null && Blocked(_floor.U, world) is string why)
                {
                    yielded = _floor;
                    yielded.Cancel = why;
                }
                else if (Yielding(_floor) && Held(world) is Utterance urgent)
                {
                    yielded = _floor;
                    _floor.Cancel = "让给要紧的话（" + urgent.Source + "）";
                }
            }
            if (yielded != null) StepAside(yielded);
            foreach (var u in expired) Drop(u, "过期了还没说出口");
            if (pick == null) return null;
            return Task.Run(() => SpeakAsync(pick));
        }

        /// <summary>
        /// 作废了的那句让出位置：叫它停；不理的话最多再等 <see cref="YieldGrace"/>，不会一直占着、挡住后面要紧的话。
        /// 要在锁外调：取消回调（断开请求）不在锁里跑。
        /// </summary>
        private static void StepAside(Floor f)
        {
            try { f.Cts.Cancel(); } catch (ObjectDisposedException) { }
            f.Yielded.TrySetResult();
        }

        /// <summary>占着位置的这句能不能让（锁里调）：标了可以让、还没决定说、也没被作废。</summary>
        private static bool Yielding(Floor f) => f.U.Yields && !f.Committed && f.Cancel == null;

        /// <summary>有没有一句要紧的话，早就能说了、只是被占着位置等了太久（锁里调）。</summary>
        private Utterance? Held(WorldSnapshot world)
        {
            Utterance? found = null;
            foreach (var u in _queue.Where(x => x.Priority >= VoicePriority.Urgent))
            {
                if (WhyWait(u, world) != null) { u.HeldSince = null; continue; }
                if (u.HeldSince is not DateTime since || since > world.Now) u.HeldSince = world.Now;   // 时钟往回拨过从头算
                if (found == null && world.Now - u.HeldSince >= YieldAfter) found = u;
            }
            return found;
        }

        /// <summary>「她在说话」是不是只因为一句让得掉的（或者已经让掉、还没停下来的）闲话在想（锁里调）。</summary>
        private bool OnlySmallTalk() => (_floor != null && _floor.U.Yields && !_floor.Committed) || _yielded is { IsCompleted: false };

        /// <summary>现在这句为什么还不能说；能说返回 null。</summary>
        private static string? Blocked(Utterance u, WorldSnapshot w) =>
            u.Asked ? null : w.OnlyAsked ? "对话模式是「被动应答」" : !w.InCharge ? "当前不由她接话" : null;

        private string? WhyWait(Utterance u, WorldSnapshot w)
        {
            if (u.NotBefore is DateTime nb && w.Now < nb) return $"{nb:HH:mm:ss} 之后才说";
            if (u.NeedsPresence && !w.CanSee) return w.Fullscreen ? "他在全屏" : w.Presence == Presence.ScreenOff ? "他熄屏了" : "他不在电脑前";
            if (Blocked(u, w) is string why) return why;
            if (u.Priority < VoicePriority.Urgent && w.HushUntil is DateTime hush) return $"他让她安静一会儿（到 {hush:HH:mm}）";
            if (u.Priority < VoicePriority.Urgent && w.Trip?.Watching == true) return "他正陪她看旅行的故事";
            if (u.NeedsAwake && w.Activity == PetActivity.Sleeping) return "她在睡觉";
            if (!u.AllowInQuiet && w.QuietHours) return "安静时段";
            if (!u.AllowWhileBusy && (w.UserEngaged || (w.Speaking && !(u.Priority >= VoicePriority.Urgent && OnlySmallTalk())))) return "他正在跟她说话";
            if (u.Priority < VoicePriority.Urgent)
            {
                if (_hold is { } hold && w.Now >= hold.since.AddMinutes(-1) && w.Now < hold.until) return hold.why;   // 时钟往回拨了很多就不等了（校准那几秒不算）
                var gap = TimeSpan.FromSeconds(Math.Max(0, _rules().MinGapSeconds));
                if (w.Now >= _lastSpoke && w.Now - _lastSpoke < gap) return "离上一句太近";   // 时钟往回拨过的不算近
            }
            return null;
        }

        private TimeSpan ComposeTimeout() => TimeSpan.FromSeconds(Math.Max(5, _rules().ComposeTimeoutSeconds));

        private async Task SpeakAsync(Floor f)
        {
            var u = f.U;
            SpokenLine? line = null;
            // 排着队的时候开关关了、日子过了：一个请求都不发
            string? failure = Still(u) ? null : "轮到时已经不用说了";
            if (failure == null) try
            {
                var compose = u.Compose(f.Cts.Token);
                // 只发取消不够：有的候选不理取消，那就不等它了，先把发言位置让出来；迟到的结果不说，生成时写进历史的撤回
                var first = await Task.WhenAny(compose, Task.Delay(ComposeTimeout() + TimeSpan.FromSeconds(5)), GiveUp(f)).ConfigureAwait(false);
                if (first != compose)
                {
                    if (f.Yielded.Task.IsCompleted) lock (_sync) _yielded = compose;
                    failure = "想太久了，算了";
                    _ = compose.ContinueWith(t =>
                    {
                        _log.Write("开口", $"{u.Source} 迟到的结果不说了" + (t.IsFaulted ? "（出错：" + t.Exception?.GetBaseException().Message + "）" : ""));
                        if (t.Status == TaskStatus.RanToCompletion) Settle(u, t.Result, false);
                    }, TaskScheduler.Default);
                }
                else
                {
                    line = await compose.ConfigureAwait(false);
                    if (line == null || string.IsNullOrWhiteSpace(line.Text)) failure = "想了想，没说出口";
                }
            }
            catch (OperationCanceledException) { failure = "想太久了，算了"; }
            catch (Exception ex) { failure = "生成出错：" + ex.Message; }
            if (failure == null && !Still(u)) failure = "想好了，但已经不用说了";
            lock (_sync)
            {
                if (f.Cancel != null) failure = f.Cancel;   // 想的时候他开口了（取消引起的「想太久」也归到这）
                else if (failure == null) f.Committed = true;   // 从这一刻起他再开口也不收回这句
            }

            if (failure != null)
            {
                Release(f);
                Settle(u, line, false);
                Drop(u, failure);
                return;
            }
            SpeakResult said;
            try { said = _speaker.Speak(line!); }
            catch (Exception ex)
            {
                Release(f);
                Settle(u, line, false);
                Drop(u, "气泡没显示出来：" + ex.Message);
                return;
            }
            if (!said.Shown)
            {
                // 宿主没冒气泡（比如嘀咕补不进历史）：不算说过话，不进冷却
                Release(f);
                Settle(u, line, false);
                Drop(u, said.Why ?? "气泡没冒");
                return;
            }
            lock (_sync) _lastSpoke = _clock.Now;
            Release(f);
            _log.Write("开口", $"{u.Source}：{Brief(line!.Text)}");
            Settle(u, line, true);
            try { u.Spoken?.Invoke(line!); } catch (Exception ex) { _log.Write("开口", $"{u.Source} 说完后的回调出错：{ex.Message}"); }
            try { Spoke?.Invoke(u, line!); } catch (Exception ex) { _log.Write("开口", "通知出错：" + ex.Message); }
        }

        /// <summary>这句还该不该说（<see cref="Utterance.StillValid"/>）；问的时候出错当不该说。</summary>
        private bool Still(Utterance u)
        {
            try { return (u.Asked || MayLead?.Invoke() != false) && (u.StillValid?.Invoke() ?? true); }
            catch (Exception ex) { _log.Write("开口", $"{u.Source} 复查出错：{ex.Message}"); return false; }
        }

        /// <summary>让掉以后再等一小会儿：它理会取消就正常收尾，不理就不等了。</summary>
        private static async Task GiveUp(Floor f)
        {
            await f.Yielded.Task.ConfigureAwait(false);
            await Task.Delay(YieldGrace).ConfigureAwait(false);
        }

        /// <summary>让出发言位置（只放自己这一句；作废标记跟着它一起扔掉）。</summary>
        private void Release(Floor f)
        {
            lock (_sync) if (ReferenceEquals(_floor, f)) _floor = null;
            f.Cts.Dispose();
        }

        private void Settle(Utterance u, SpokenLine? line, bool said)
        {
            if (line?.Settle == null) return;
            try { line.Settle(said); } catch (Exception ex) { _log.Write("开口", $"{u.Source} 收尾回调出错：{ex.Message}"); }
        }

        private void Drop(Utterance u, string why)
        {
            _log.Write("开口", $"{u.Source} 没说：{why}");
            try { u.Dropped?.Invoke(why); } catch (Exception ex) { _log.Write("开口", $"{u.Source} 作废回调出错：{ex.Message}"); }
        }

        private static string Brief(string s) => s.Length <= 40 ? s : s.Substring(0, 40) + "…";
    }
}
