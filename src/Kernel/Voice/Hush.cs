#nullable enable
using System;
using System.IO;
using System.Text.Json;
using LolisChat.Kernel.Time;

namespace LolisChat.Kernel.Voice
{
    /// <summary>
    /// 「安静一会儿」：他让她先别出声，到某个时刻为止（一小时、或者到明早）。存盘，重启 VPet 也记着；到点自己作废。
    /// 安静的时候世界快照里算「安静时段」，开口仲裁只放紧急的（线路断了、换档提示），角落卡片先攒着，等安静完再弹。
    /// 线程安全。
    /// </summary>
    public sealed class Hush
    {
        private sealed class Saved
        {
            public DateTime? Until { get; set; }
        }

        private readonly object _sync = new object();
        private readonly string? _path;
        private readonly IClock _clock;
        private readonly ILog _log;
        private DateTime? _until;
        /// <summary>最久安静这么长；存着的比这还晚，是时钟往回拨过，当已经到点。</summary>
        private static readonly TimeSpan Most = TimeSpan.FromDays(2);

        public Hush(string? statePath, IClock clock, ILog? log = null)
        {
            _path = statePath;
            _clock = clock;
            _log = log ?? NullLog.Instance;
            // 读不到就当没在安静；之后他再说一次「安静」会整份重写，不怕盖掉
            if (_path == null) return;
            var r = AtomicFile.ReadJson<Saved>(_path, null);
            _until = r.Value?.Until;
            if (r.Error != null) _log.Write("安静", $"上次的安静时刻读不出来（{r.State}），当没在安静：" + r.Error);
        }

        /// <summary>开始安静、提前结束、到点作废都会触发（到点作废在下一次有人问的时候发现）。</summary>
        public event Action? Changed;

        /// <summary>安静到几点；没在安静是 null。</summary>
        public DateTime? Until
        {
            get
            {
                bool expired;
                DateTime? until;
                lock (_sync)
                {
                    expired = _until is DateTime u && Later.Due(u, _clock.Now, Most.TotalMinutes);
                    if (expired) { _until = null; Save(); }
                    until = _until;
                }
                if (expired) { _log.Write("安静", "安静时间到了"); Changed?.Invoke(); }
                return until;
            }
        }

        public bool Active => Until != null;

        /// <summary>从现在起安静一段时间（比原来定的早结束也照新的算）。</summary>
        public void For(TimeSpan span) => To(_clock.Now + span);

        /// <summary>安静到某个时刻；时刻已经过了就等于不安静。</summary>
        public void To(DateTime until)
        {
            lock (_sync)
            {
                var now = _clock.Now;
                _until = until <= now ? null : until > now + Most ? now + Most : until;
                Save();
            }
            _log.Write("安静", _until == null ? "安静的时刻已经过了，没设" : $"安静到 {until:MM-dd HH:mm}");
            Changed?.Invoke();
        }

        /// <summary>提前结束。</summary>
        public void Stop()
        {
            bool was;
            lock (_sync)
            {
                was = _until != null;
                _until = null;
                Save();
            }
            if (!was) return;
            _log.Write("安静", "提前结束安静");
            Changed?.Invoke();
        }

        /// <summary>「到明早」是几点：早上 morningHour 点（现在还没到那个点就是今天的，过了就是明天的）。</summary>
        public static DateTime NextMorning(DateTime now, int morningHour)
        {
            int h = Math.Clamp(morningHour, 0, 23);
            var today = now.Date.AddHours(h);
            return now < today ? today : today.AddDays(1);
        }

        private void Save()
        {
            if (_path == null) return;
            try { AtomicFile.Write(_path, JsonSerializer.Serialize(new Saved { Until = _until })); }
            catch (Exception ex) { _log.Write("安静", "没存上：" + ex.Message); }
        }
    }
}
