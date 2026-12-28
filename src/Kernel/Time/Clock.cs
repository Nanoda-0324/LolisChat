#nullable enable
using System;

namespace LolisChat.Kernel.Time
{
    /// <summary>现在几点。所有「到点」「过了多久」的判断都从这里拿时间，这样测试和模拟才能快进。</summary>
    public interface IClock
    {
        DateTime Now { get; }
    }

    /// <summary>「过了这时再试」：时钟往回拨过以后，记下的那个时刻会停在很远的以后，不能傻等。</summary>
    public static class Later
    {
        /// <summary>到没到 at。at 比 now 晚得超过了本来会等的最长时间，是时钟往回拨过，也算到了。</summary>
        public static bool Due(DateTime at, DateTime now, double mostMinutes) => now >= at || (at - now).TotalMinutes > mostMinutes;

        /// <summary>
        /// last 这件事是不是才过了不到 less（还在冷却、刚刚发生过）。last 停在很远的以后，是时钟往回拨过：算早就过了，不然要等到时钟追上才动。
        /// 晚一小会儿不算拨过：now 是这一拍开头取的，那件事可能就发生在这一拍里。
        /// </summary>
        public static bool Within(DateTime last, DateTime now, TimeSpan less) => now - last < less && last - now < TimeSpan.FromMinutes(1);
    }

    /// <summary>真实时间。</summary>
    public sealed class SystemClock : IClock
    {
        public static readonly SystemClock Instance = new SystemClock();
        public DateTime Now => DateTime.Now;
    }

    /// <summary>手动拨的时钟：测试和「一天模拟器」用，想快进多少就快进多少。线程安全。</summary>
    public sealed class ManualClock : IClock
    {
        private readonly object _sync = new object();
        private DateTime _now;

        public ManualClock(DateTime start) { _now = start; }

        public DateTime Now { get { lock (_sync) return _now; } }

        private TimeSpan _elapsed;
        internal TimeSpan Elapsed { get { lock (_sync) return _elapsed; } }

        public void Advance(TimeSpan by) { lock (_sync) Move(_now.Add(by)); }

        public void Set(DateTime to) { lock (_sync) Move(to); }

        private void Move(DateTime to)
        {
            if (to > _now) _elapsed += to - _now;
            _now = to;
        }
    }
}
