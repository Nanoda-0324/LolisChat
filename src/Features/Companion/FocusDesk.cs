#nullable enable
using System;
using LolisChat.Kernel;
using LolisChat.Kernel.Time;

namespace LolisChat.Features.Companion
{
    /// <summary>
    /// 番茄钟的存盘和交接（规矩在 <see cref="FocusTimer"/>）。到点的那句交给「到点提醒」，两份文件不可能同时存好：
    /// 那边存上了，这边才存「已经切到下一段」；中间断了，重开以后会再交一次，那边认得出是同一条，不会重说。
    /// 线程安全。加锁顺序：这里 → 到点提醒 → 仲裁。
    /// </summary>
    public sealed class FocusDesk
    {
        private readonly object _sync = new object();
        private readonly StateFile<FocusState> _file;
        private readonly SaveRetry _save;
        private readonly IClock _clock;
        private FocusTimer _timer;
        private bool _touched;                       // 这次开着以后他动过：文件后来才读到的话，以现在的为准
        private (NudgeCall call, bool late)? _owed;  // 到点提醒那边还没存上的那句

        public FocusDesk(StateFile<FocusState> file, IClock clock)
        {
            _file = file;
            _clock = clock;
            _timer = new FocusTimer(file.Value);
            _save = new SaveRetry(() => { if (!_file.TryReload()) return false; _file.Replace(_timer.State); return _file.Save(); }, clock);
        }

        public FocusState State { get { lock (_sync) return _timer.State; } }
        public string? Describe() { lock (_sync) return _timer.Describe(_clock.Now); }
        public string? Fragment() { lock (_sync) return _timer.Fragment(_clock.Now); }

        /// <summary>刚才的改动存上了没有。没存上会自己再试，但这时候关掉 VPet，下次打开会接着上次存上的样子。</summary>
        public bool Saved { get { lock (_sync) return !_save.Dirty; } }

        public void StartPomodoro(FocusConfig c) => Change(() => _timer.StartPomodoro(_clock.Now, c));
        public void StartSingle(double minutes) => Change(() => _timer.StartSingle(_clock.Now, minutes));

        /// <summary>停下，到点提醒也撤掉；返回停之前的样子，没在跑返回 null。</summary>
        public FocusState? Stop(Func<bool> withdraw)
        {
            lock (_sync)
            {
                var was = _timer.State;
                if (!was.Running) return null;
                Change(() => _timer.Stop());
                withdraw();
                return was;
            }
        }

        private void Change(Action act)
        {
            lock (_sync)
            {
                act();
                _touched = true;
                _owed = null;
                _save.Mark();
                _save.Flush(now: true);
            }
        }

        /// <summary>
        /// 每几秒一次。到点就切到下一段，把要说的那句交出去，返回发生了什么；没到点返回 null。
        /// call：这件事要怎么说；handOver：交给到点提醒（late = 过了很久才发现，直接用卡片），返回那边存上了没有。
        /// </summary>
        public FocusEvent? Tick(FocusConfig c, Func<FocusEvent, DateTime, NudgeCall> call, Func<NudgeCall, bool, bool> handOver)
        {
            lock (_sync)
            {
                if (!_file.Ready && _file.TryReload() && !_touched) _timer = new FocusTimer(_file.Value);
                if (_owed is var (old, wasLate) && handOver(old, wasLate || (_clock.Now - old.At).TotalSeconds > NudgeDesk.LateSeconds)) _owed = null;   // 隔了很久才交得上：不冒过时的气泡
                if (_owed == null) _save.Flush();
                var at = _timer.State.Until;
                var e = _timer.Tick(_clock.Now, c);
                if (e == null) return null;
                _save.Mark();
                var said = call(e, at);
                bool late = e.Kind == FocusEventKind.Expired || (_clock.Now - at).TotalSeconds > NudgeDesk.LateSeconds;
                if (handOver(said, late)) _save.Flush(now: true);
                else _owed = (said, late);
                return e;
            }
        }

        /// <summary>几秒内要到点的话，会发生什么、几点；没有返回 null。</summary>
        public (FocusEvent next, DateTime at)? Soon(FocusConfig c, double seconds)
        {
            lock (_sync)
            {
                var at = _timer.State.Until;
                double left = (at - _clock.Now).TotalSeconds;
                return left > 0 && left <= seconds && _timer.Upcoming(c) is FocusEvent e ? (e, at) : null;
            }
        }

        /// <summary>这一段改成现在到点（测试用，不存盘）；没在跑返回 false。</summary>
        public bool Hurry()
        {
            lock (_sync)
            {
                if (!_timer.State.Running) return false;
                _timer.State.Until = _clock.Now;
                return true;
            }
        }

        public void Close() { lock (_sync) if (_owed == null) _save.Flush(now: true); }
    }
}
