#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace LolisChat.Kernel.Time
{
    /// <summary>一拍：现在几点、第几拍。</summary>
    public sealed class Beat
    {
        public Beat(DateTime now, long number) { Now = now; Number = number; }
        public DateTime Now { get; }
        public long Number { get; }
    }

    /// <summary>登记过的一件事（给调试台和日志看）。</summary>
    public sealed class JobInfo
    {
        public string Name { get; init; } = "";
        /// <summary>多久做一次；一次性的为 null。</summary>
        public TimeSpan? Interval { get; init; }
        public DateTime NextRun { get; init; }
        public DateTime? LastRun { get; init; }
        public long Runs { get; init; }
        public string? LastError { get; init; }
        /// <summary>异步任务上一次还没做完。</summary>
        public bool Running { get; init; }
        /// <summary>一共花了多少毫秒、最慢的一次多少毫秒、分出去多少内存（字节）。异步任务只算交出线程以前的那段。</summary>
        public double TotalMs { get; init; }
        public double WorstMs { get; init; }
        public long Allocated { get; init; }
    }

    /// <summary>
    /// 心跳：整个 mod 只有这一个定时器。各功能把「每隔多久做一次」「某个时刻做一次」登记上来，心跳每拍挑到点的做。
    ///
    /// 为什么只有一个：以前每个功能各起一个定时器，三十多个各走各的，会互相抢、难以调试，也没法快进。
    /// 现在所有到点判断都用同一个时钟、同一拍，测试和「一天模拟器」直接拨时钟再调 <see cref="Tick"/> 就行。
    ///
    /// 规矩：
    /// · 同步任务要快（毫秒级），慢活（调模型、读大文件）用 <see cref="EveryAsync"/>，上一次没做完就跳过这一次，不会叠起来。
    /// · 任务抛异常不影响别的任务和下一次；最近一次错误记在 <see cref="Jobs"/> 里，并写日志（同一个任务连续出错只记前几次）。
    /// · 每拍先触发 <see cref="Ticking"/>（世界快照在这里刷新），再按登记顺序做到点的任务。
    /// </summary>
    public sealed class Heartbeat : IDisposable
    {
        private sealed class Job
        {
            public Job(string name, TimeSpan? interval, DateTime next, Action<Beat>? run, Func<Beat, Task>? runAsync)
            { Name = name; Interval = interval; Next = next; Run = run; RunAsync = runAsync; }
            public readonly string Name;
            public readonly TimeSpan? Interval;
            public readonly Action<Beat>? Run;
            public readonly Func<Beat, Task>? RunAsync;
            public DateTime Next;
            public TimeSpan? Deadline;
            public DateTime? Last;
            public long Runs;
            public string? LastError;
            public int ErrorStreak;
            public Task? Pending;
            public bool Cancelled;
            public long Ticks, Worst, Allocated;
        }

        private sealed class Handle : IDisposable
        {
            private readonly Heartbeat _owner;
            private readonly Job _job;
            public Handle(Heartbeat owner, Job job) { _owner = owner; _job = job; }
            public void Dispose() => _owner.Remove(_job);
        }

        private readonly object _sync = new object();
        private readonly List<Job> _jobs = new List<Job>();
        private readonly IClock _clock;
        private readonly ILog _log;
        private int _ticking;
        private long _number;
        private DateTime _last;   // 上一拍是几点
        private Timer? _timer;
        private readonly CancellationTokenSource _stopping = new CancellationTokenSource();

        /// <summary>收尾时取消（<see cref="Dispose"/>）：异步任务等完模型、读完文件后看一眼，取消了就别再写状态、碰界面。</summary>
        public CancellationToken Stopping => _stopping.Token;

        /// <summary>收尾时最多等在途的异步任务这么久（界面线程上等，不能久）。</summary>
        public static readonly TimeSpan StopGrace = TimeSpan.FromSeconds(1.5);

        public Heartbeat(IClock clock, ILog? log = null)
        {
            _clock = clock;
            _log = log ?? NullLog.Instance;
        }

        public IClock Clock => _clock;

        private readonly Stopwatch _uptime = Stopwatch.StartNew();
        private TimeSpan Elapsed => _clock is ManualClock manual ? manual.Elapsed : _uptime.Elapsed;

        /// <summary>从登记起等一段时间做一次。调系统时间不改变剩余等待时长。</summary>
        internal IDisposable After(string name, TimeSpan delay, Action<Beat> action) =>
            Add(new Job(name, null, _clock.Now + delay, action, null) { Deadline = Elapsed + delay });

        /// <summary>每拍开头触发（在任务之前）：世界快照之类要在任务之前刷新的东西挂在这里。</summary>
        public event Action<Beat>? Ticking;

        /// <summary>每隔 interval 做一次（第一次在 firstDelay 之后，默认就是 interval 之后）。返回值 Dispose 掉就取消。</summary>
        public IDisposable Every(string name, TimeSpan interval, Action<Beat> action, TimeSpan? firstDelay = null) =>
            Add(new Job(name, Positive(interval), _clock.Now + (firstDelay ?? interval), action, null));

        /// <summary>异步版：上一次还没做完时跳过这一次。</summary>
        public IDisposable EveryAsync(string name, TimeSpan interval, Func<Beat, Task> action, TimeSpan? firstDelay = null) =>
            Add(new Job(name, Positive(interval), _clock.Now + (firstDelay ?? interval), null, action));

        /// <summary>到 when 那一拍做一次（when 已经过去就下一拍做）。</summary>
        public IDisposable At(string name, DateTime when, Action<Beat> action) => Add(new Job(name, null, when, action, null));

        /// <summary>异步的一次性任务。</summary>
        public IDisposable AtAsync(string name, DateTime when, Func<Beat, Task> action) => Add(new Job(name, null, when, null, action));

        /// <summary>登记过的任务（按下次时间排）。</summary>
        public IReadOnlyList<JobInfo> Jobs
        {
            get
            {
                lock (_sync)
                    return _jobs.OrderBy(j => j.Next).Select(j => new JobInfo
                    {
                        Name = j.Name, Interval = j.Interval, NextRun = j.Next, LastRun = j.Last, Runs = j.Runs,
                        LastError = j.LastError, Running = j.Pending != null && !j.Pending.IsCompleted,
                        TotalMs = j.Ticks * 1000.0 / Stopwatch.Frequency, WorstMs = j.Worst * 1000.0 / Stopwatch.Frequency, Allocated = j.Allocated,
                    }).ToList();
            }
        }

        /// <summary>
        /// 做一拍：触发 <see cref="Ticking"/>，再做所有到点的任务。正在做上一拍时直接返回（不会重入）。
        /// 测试和模拟直接调它；真实运行由 <see cref="Start"/> 起的定时器调。
        /// </summary>
        public void Tick()
        {
            if (Interlocked.Exchange(ref _ticking, 1) == 1) return;
            try
            {
                var now = _clock.Now;
                var beat = new Beat(now, Interlocked.Increment(ref _number));
                try { Ticking?.Invoke(beat); }
                catch (Exception ex) { _log.Write("心跳", "刷新快照出错：" + ex.Message); }

                List<Job> due;
                lock (_sync)
                {
                    // 时钟往回拨过：周期任务跟着往回挪，不然要等到时钟追上才动（定死时刻的一次性任务不动）
                    if (now < _last) foreach (var j in _jobs) if (j.Interval != null && j.Next > now) j.Next -= _last - now;
                    var elapsed = Elapsed;
                    foreach (var j in _jobs)
                        if (j.Deadline is TimeSpan deadline)
                            j.Next = deadline <= elapsed ? now : now + (deadline - elapsed);
                    _last = now;
                }
                lock (_sync) due = _jobs.Where(j => !j.Cancelled && j.Next <= now).ToList();
                foreach (var job in due) RunJob(job, beat);
            }
            finally { Interlocked.Exchange(ref _ticking, 0); }
        }

        /// <summary>
        /// 一拍一拍快进到 until（时钟必须是 <see cref="ManualClock"/>）。step 是每拍跨多久，默认 1 秒。
        /// 异步任务每拍都等它做完再走下一拍，保证快进的结果和真实运行一样。
        /// </summary>
        public async Task RunUntilAsync(DateTime until, TimeSpan? step = null)
        {
            if (_clock is not ManualClock manual) throw new InvalidOperationException("快进要用 ManualClock");
            var by = step ?? TimeSpan.FromSeconds(1);
            while (manual.Now < until)
            {
                manual.Advance(by);
                Tick();
                Task[] pending;
                lock (_sync) pending = _jobs.Where(j => j.Pending != null && !j.Pending.IsCompleted).Select(j => j.Pending!).ToArray();
                if (pending.Length > 0) await Task.WhenAll(pending).ConfigureAwait(false);
            }
        }

        /// <summary>开始真实计时（默认每秒一拍）。</summary>
        public void Start(TimeSpan? period = null)
        {
            var p = period ?? TimeSpan.FromSeconds(1);
            _timer?.Dispose();
            _timer = new Timer(_ => Tick(), null, p, p);
        }

        /// <summary>
        /// 停：不再起新的一拍，发出 <see cref="Stopping"/>，再等在途的异步任务一会儿（最多 <see cref="StopGrace"/>）。
        /// 等不完的任务自己看 Stopping 收手（灵感服务这时也已经停了，等模型的会马上回来）。
        /// </summary>
        public void Dispose()
        {
            _timer?.Dispose();
            _timer = null;
            Task[] pending;
            lock (_sync)
            {
                pending = _jobs.Where(j => j.Pending != null && !j.Pending.IsCompleted).Select(j => j.Pending!).ToArray();
                foreach (var j in _jobs) j.Cancelled = true;
                _jobs.Clear();
            }
            try { _stopping.Cancel(); } catch (ObjectDisposedException) { }
            if (pending.Length > 0)
            {
                try { Task.WaitAll(pending, StopGrace); }
                catch (AggregateException) { }   // 任务自己出错、被取消：收尾不管
                if (pending.Any(t => !t.IsCompleted)) _log.Write("心跳", $"收尾：还有 {pending.Count(t => !t.IsCompleted)} 件异步任务没做完，不等了（它们看到收尾信号会自己停）");
            }
        }

        private IDisposable Add(Job job)
        {
            lock (_sync) _jobs.Add(job);
            return new Handle(this, job);
        }

        private void Remove(Job job)
        {
            lock (_sync) { job.Cancelled = true; _jobs.Remove(job); }
        }

        private void RunJob(Job job, Beat beat)
        {
            lock (_sync)
            {
                if (job.Cancelled) return;
                // 异步任务上一次还没做完：这一次跳过，下次照常排
                if (job.RunAsync != null && job.Pending != null && !job.Pending.IsCompleted)
                {
                    if (job.Interval is TimeSpan skipEvery) job.Next = beat.Now + skipEvery;
                    return;
                }
                job.Last = beat.Now;
                job.Runs++;
                if (job.Interval is TimeSpan every) job.Next = NextAfter(job.Next, every, beat.Now);
                else { job.Cancelled = true; _jobs.Remove(job); }
            }
            long from = Stopwatch.GetTimestamp(), had = GC.GetAllocatedBytesForCurrentThread();
            try
            {
                if (job.Run != null) { job.Run(beat); Succeeded(job); }
                else if (job.RunAsync != null)
                {
                    var task = job.RunAsync(beat);
                    lock (_sync) job.Pending = task;
                    task.ContinueWith(t => { if (t.IsFaulted) Failed(job, t.Exception?.GetBaseException()); else Succeeded(job); }, TaskScheduler.Default);
                }
            }
            catch (Exception ex) { Failed(job, ex); }
            long took = Stopwatch.GetTimestamp() - from;
            lock (_sync)
            {
                job.Ticks += took;
                job.Worst = Math.Max(job.Worst, took);
                job.Allocated += Math.Max(0, GC.GetAllocatedBytesForCurrentThread() - had);
            }
        }

        /// <summary>下一次：从原定时间按间隔往后排，跳过已经错过的（电脑睡眠醒来不会补做一串）。</summary>
        private static DateTime NextAfter(DateTime scheduled, TimeSpan every, DateTime now)
        {
            var next = scheduled + every;
            if (next <= now) next = now + every;
            return next;
        }

        private void Succeeded(Job job) { lock (_sync) job.ErrorStreak = 0; }

        private void Failed(Job job, Exception? ex)
        {
            int streak;
            lock (_sync) { job.LastError = ex?.Message ?? "未知错误"; streak = ++job.ErrorStreak; }
            // 同一个任务连续出错：只记前三次和之后每第 100 次，免得日志被刷爆
            if (streak <= 3 || streak % 100 == 0) _log.Write("心跳", $"「{job.Name}」出错（连续第 {streak} 次）：{ex?.Message}");
        }

        private static TimeSpan Positive(TimeSpan t) => t > TimeSpan.Zero ? t : throw new ArgumentOutOfRangeException(nameof(t), "间隔必须大于 0");
    }
}
