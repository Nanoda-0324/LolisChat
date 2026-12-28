#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Kernel;
using LolisChat.Kernel.Time;

namespace LolisChat.Features.Abilities
{
    /// <summary>
    /// 提醒本的存盘和交接（规矩在 <see cref="ReminderBook"/>）。到点的交给「到点提醒」，两边各有一份文件，不可能同时存好，所以：
    ///   · 那边说记好了，这边才划掉；没记好就留着，过一会儿再交（那边认得出是同一条，不会重说）；
    ///   · 这边划掉了却没存进去，过一会儿再存；这时候 VPet 关了，重启会再交一次，那边记着送到过，也不会重说；
    ///   · 取消要存进去才算数：没存上就放回来，如实说没取消成；
    ///   · 交接和取消在同一把锁里：正要交的时候取消了，就不会再交。
    /// 线程安全。加锁顺序：这里 → 到点提醒 → 仲裁。
    /// </summary>
    public sealed class ReminderDesk
    {
        private readonly object _sync = new object();
        private readonly StateFile<ReminderState> _file;
        private readonly SaveRetry _save;
        private readonly ReminderBook _book;
        private readonly IClock _clock;

        public ReminderDesk(StateFile<ReminderState> file, IClock clock)
        {
            _file = file;
            _clock = clock;
            _book = new ReminderBook(file.Value);
            _save = new SaveRetry(() => _file.Ready && _file.Save(), clock);
        }

        /// <summary>提醒的文件读到了没有；没读到时不能定、不能取消。</summary>
        public bool Ready { get { lock (_sync) return Reload(); } }
        public IReadOnlyList<Reminder> Items { get { lock (_sync) return _book.Items; } }
        public string List() { lock (_sync) return _book.List(_clock.Now); }
        public List<Reminder> Match(string? which) { lock (_sync) return _book.Match(which); }

        /// <summary>定一个，存进去才算；定不了返回原因。</summary>
        public (Reminder? made, string? why) Add(DateTime due, string? note)
        {
            lock (_sync)
            {
                if (!Reload()) return (null, "提醒的记录暂时读不到，过一会儿再试");
                var (made, why) = _book.Add(_clock.Now, due, note);
                if (made == null) return (null, why);
                _save.Mark();
                if (_save.Flush(now: true)) return (made, null);
                _book.Remove(made.Id);
                return (null, "没存上，过一会儿再试");
            }
        }

        /// <summary>取消一个。withdraw：叫「到点提醒」也别说了，返回它是不是还没说出口、而且记好了。返回 true 就不会再响，重启也不会。</summary>
        public bool Cancel(int id, Func<Reminder, bool> withdraw)
        {
            lock (_sync)
            {
                var r = Reload() ? _book.Items.FirstOrDefault(x => x.Id == id) : null;
                if (r == null || !withdraw(r)) return false;
                _book.Remove(id);
                _save.Mark();
                if (_save.Flush(now: true)) return true;
                _book.PutBack(r);
                return false;
            }
        }

        /// <summary>每两秒一次。soon：快到点了，先想好那句；handOver：到点了，交出去，返回那边记好了没有。返回这次交好了几条。</summary>
        public int Tick(double soonSeconds, Action<Reminder> soon, Func<Reminder, bool> handOver)
        {
            lock (_sync)
            {
                if (!Reload()) return 0;
                var now = _clock.Now;
                foreach (var r in _book.Items)
                    if (now < r.Due && (r.Due - now).TotalSeconds <= soonSeconds) soon(r);
                int done = 0;
                foreach (var r in _book.Due(now))
                {
                    if (!handOver(r)) continue;
                    _book.Remove(r.Id);
                    _save.Mark();
                    done++;
                }
                _save.Flush(now: done > 0);
                return done;
            }
        }

        /// <summary>最早的那个改成现在到点（测试用，不存盘）；没有返回 false。</summary>
        public bool Hurry()
        {
            lock (_sync)
            {
                if (_book.Items.FirstOrDefault() is not Reminder next) return false;
                next.Due = _clock.Now;
                return true;
            }
        }

        public void Close() { lock (_sync) _save.Flush(now: true); }

        private bool Reload()
        {
            if (_file.Ready) return true;
            if (!_file.TryReload()) return false;
            _book.Use(_file.Value);
            return true;
        }
    }
}
