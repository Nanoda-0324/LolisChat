#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using LolisChat.Kernel;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Time;

namespace LolisChat.Features.Life
{
    /// <summary>
    /// 一门手艺（画画、研究……）：跟着她干的一件活走——开工、过程几步、收工。
    /// 想加一门新手艺（比如写诗）：实现这个接口，在模块里交给 <see cref="CraftBench"/>；
    /// 什么时候做哪一步、做到哪存盘、VPet 重启后接着做、调试快进，都由手艺台管，手艺只管每一步做什么。
    /// </summary>
    public interface ICraft
    {
        /// <summary>手艺名：日志、存盘、调试命令里用（画画、研究）。</summary>
        string Name { get; }

        /// <summary>这件活要不要做这门手艺（看开关和活名）。</summary>
        bool Wants(string work);

        /// <summary>做这门手艺算哪一类花费（分时段设置按它停用）；不花钱是 Always。</summary>
        Matter Matter { get; }

        /// <summary>依赖的旧状态暂时读不到时，保留任务，由心跳重试，不能把跳过当成做完。</summary>
        bool TryReady(CraftJob job) => true;

        /// <summary>
        /// 开工那一刻（同步、要快，不调模型）：这一份要定的事记进 job（<see cref="CraftJob.Set"/>），
        /// 返回过程几步各在开工后第几分钟（没有过程就返回空的）。
        /// </summary>
        IReadOnlyList<double> Plan(CraftJob job);

        /// <summary>开工（后台）：构思、选题……返回 false = 这次不做了（过程和收工都跳过）。</summary>
        Task<bool> BeginAsync(CraftJob job);

        /// <summary>过程第 step 步（从 0 数）。同一份的开工、各步、收工依次做，不会重叠；活已经结束时 job.Ended 为 true，要不要还做由手艺定。</summary>
        Task StepAsync(CraftJob job, int step);

        /// <summary>收工：活干完了（finished）或中途停了。收工时开工或过程还在做，会先等它做完。</summary>
        Task FinishAsync(CraftJob job, bool finished, string reason);
    }

    /// <summary>一份手艺活：跟着哪件活、几点开工、过程做到第几步、手艺自己记的东西。整份存盘，VPet 重启后接着做。</summary>
    public sealed class CraftJob
    {
        public string Craft { get; set; } = "";
        public string Work { get; set; } = "";
        public DateTime StartedAt { get; set; }
        /// <summary>这件活大概多少分钟。</summary>
        public double Minutes { get; set; }
        /// <summary>过程各步：开工后第几分钟。</summary>
        public List<double> Steps { get; set; } = new List<double>();
        /// <summary>过程做完（或跳过）了几步。</summary>
        public int StepsDone { get; set; }
        /// <summary>开工那步做完了。</summary>
        public bool Begun { get; set; }
        /// <summary>活已经结束（在收工）。</summary>
        public bool Ended { get; set; }
        /// <summary>活是干完的（不是中途停的）。</summary>
        public bool Finished { get; set; }
        public string? EndReason { get; set; }
        /// <summary>手艺自己记的（想画什么、草稿在哪……）。读写用 <see cref="Get"/> / <see cref="Set"/>（线程安全）。</summary>
        public Dictionary<string, string> Notes { get; set; } = new Dictionary<string, string>();

        public string? Get(string key) { lock (Notes) return Notes.TryGetValue(key, out var v) ? v : null; }

        /// <summary>记一件事（null = 删掉）。手艺台在每一步做完后存盘。</summary>
        public void Set(string key, string? value) { lock (Notes) { if (value == null) Notes.Remove(key); else Notes[key] = value; } }

        internal CraftJob Copy()
        {
            lock (Notes)
                return new CraftJob
                {
                    Craft = Craft, Work = Work, StartedAt = StartedAt, Minutes = Minutes, Steps = new List<double>(Steps), StepsDone = StepsDone,
                    Begun = Begun, Ended = Ended, Finished = Finished, EndReason = EndReason, Notes = new Dictionary<string, string>(Notes),
                };
        }
    }

    /// <summary>
    /// 手艺台：她开始干一件活，就看哪几门手艺要跟着做，按时间把过程几步挂到心跳上，活结束时收工。
    /// 做到哪一步存在 state\crafts.json：VPet 重启后她还在干同一件活就接着做（画好的草稿不再花钱重画），收工收到一半断了也接着收。
    /// 线程安全；手艺的每一步都在后台线程上跑。
    /// </summary>
    public sealed partial class CraftBench
    {
        private sealed class Running
        {
            public Running(ICraft craft, CraftJob job) { Craft = craft; Job = job; }
            public readonly ICraft Craft;
            public readonly CraftJob Job;
            /// <summary>开工 → 各步 → 收工依次串起来。</summary>
            public Task Chain = Task.CompletedTask;
            public readonly List<IDisposable> Timers = new List<IDisposable>();
            /// <summary>收工已经排上了（活结束、调试快进），不再排第二次。</summary>
            public bool Closing;
            public bool Waiting;
            /// <summary>放下了（开工说不做、被新活顶掉）：后面排着的都不做。</summary>
            public bool Dropped;
        }

        private readonly object _sync = new object();
        private readonly object _saveLock = new object();
        private readonly Heartbeat _beat;
        private readonly IClock _clock;
        private readonly string? _path;
        private readonly ILog _log;
        private readonly List<ICraft> _crafts = new List<ICraft>();
        private readonly List<Running> _running = new List<Running>();
        private List<CraftJob> _left;
        /// <summary>启动时进度文件暂时读不到（被别的程序占着）：这时不能存，存了就把上次没做完的盖掉。</summary>
        private bool _unread;

        public CraftBench(Heartbeat beat, string? statePath, ILog? log = null)
        {
            _beat = beat;
            _clock = beat.Clock;
            _path = statePath;
            _log = log ?? NullLog.Instance;
            _left = Load();
        }

        public void Add(ICraft craft) { lock (_sync) _crafts.Add(craft); }

        public IReadOnlyList<string> Names { get { lock (_sync) return _crafts.Select(c => c.Name).ToList(); } }

        /// <summary>这门手艺正在做、还没收工的那份；没在做返回 null。</summary>
        public CraftJob? Current(string craft)
        {
            lock (_sync) return _running.FirstOrDefault(r => r.Craft.Name == craft && !r.Closing && !r.Dropped)?.Job;
        }

        /// <summary>手上所有的（含正在收工的），给调试命令看。</summary>
        public IReadOnlyList<(CraftJob job, bool closing)> All
        {
            get { lock (_sync) return _running.Where(r => !r.Dropped).Select(r => (r.Job, r.Closing)).ToList(); }
        }

        /// <summary>手艺在一步中间记下了要紧的东西（比如成品已经画好）：马上存一次盘，断在这里重启也不重做。</summary>
        public void Checkpoint() => Save();

        /// <summary>排着的事都做完、存盘也写完了（测试和调试用）。</summary>
        public async Task Settled()
        {
            while (true)
            {
                Task[] chains;
                lock (_sync) chains = _running.Select(r => r.Chain).ToArray();
                if (chains.All(t => t.IsCompleted)) break;   // 还在等下一步的那份：链是空着的，不算没做完
                await Task.WhenAll(chains).ConfigureAwait(false);
            }
            lock (_saveLock) { }   // 收工、放下是「拿掉 + 存盘」一起做的：等正在写的那次写完
        }

        /// <summary>
        /// 她开始干一件活。resumed：启动时发现她已经在干（VPet 存档恢复出来的活不会触发开工）——
        /// 存盘里有同一件就接着做，没有就当刚开工。
        /// </summary>
        /// <param name="own">她自己挑的（含他点过头的、日程上的）。</param>
        /// <param name="alone">没人点头、也不是日程上的，她自己就去了：时段内停用的手艺不开工。</param>
        public void WorkStarted(string work, double minutes, bool resumed = false, bool own = false, bool alone = false)
        {
            lock (_startup)
            {
                _pendingEnd = null;
                StartWhenReady(() => StartCore(work, minutes, resumed, own, alone));
            }
        }

        private void StartCore(string work, double minutes, bool resumed, bool own, bool alone)
        {
            List<Running> stale;
            List<ICraft> crafts;
            lock (_sync)
            {
                stale = _running.Where(r => !r.Closing && !r.Dropped).ToList();
                crafts = _crafts.ToList();
            }
            foreach (var r in stale) Drop(r, $"{r.Craft.Name}：「{r.Job.Work}」没等到收工就开了新活，这份放下");
            var taken = TakeLeftovers(resumed ? work : null);
            foreach (var craft in crafts)
            {
                if (taken.Contains(craft.Name) || !SafeWants(craft, work)) continue;
                if ((alone || resumed) && Skip(craft, work)) continue;   // resumed：启动时她已经在干、存盘里又没有这一份，多半就是时段内没开工的那件，别趁重启开了工
                var job = new CraftJob { Craft = craft.Name, Work = work, StartedAt = _clock.Now, Minutes = Math.Max(0, minutes) };
                job.Set(PendingPlan, "1");
                if (own) job.Set(Own, "1");
                Launch(craft, job);
            }
            Save();
        }

        /// <summary>活结束了：每份都收工（还没到点的过程不做了；正在做的那步先做完）。</summary>
        public void WorkEnded(bool finished, string reason)
        {
            lock (_startup)
            {
                if (_pendingStart != null) { _pendingEnd = (finished, reason); return; }
                EndCore(finished, reason);
            }
        }

        private void EndCore(bool finished, string reason)
        {
            bool any;
            lock (_sync)
            {
                var list = _running.Where(r => !r.Closing && !r.Dropped).ToList();
                foreach (var r in list) Close(r, finished, reason, markNow: true);
                any = list.Count > 0;
            }
            if (any) Save();
        }

        /// <summary>启动时她没在干活：上次收工没收完的接着收，还没收工的放下（那件活已经不在了）。</summary>
        public void NoWorkAtStartup()
        {
            lock (_startup) StartWhenReady(() => TakeLeftovers(null));
        }

        /// <summary>
        /// 调试：这门手艺正在做的那份不等时间，马上把剩下的过程做完、按「干完了」收工（之后那件活到点结束也不再收第二次）。
        /// 没在做时，startIfIdle 就不看开关、不等活，马上开一份走一遍（活名记成 idleWork）。
        /// </summary>
        public string FastForward(string craftName, bool startIfIdle, string idleWork = "（调试）")
        {
            ICraft? craft;
            lock (_sync)
            {
                craft = _crafts.FirstOrDefault(c => c.Name == craftName);
                if (craft == null) return $"没有「{craftName}」这门手艺";
                var r = _running.FirstOrDefault(x => x.Craft.Name == craftName && !x.Closing && !x.Dropped);
                if (r != null)
                {
                    if (r.Waiting) return "手艺状态暂时读不到，恢复后再快进";
                    StopTimers(r);
                    for (int i = r.Job.StepsDone; i < r.Job.Steps.Count; i++) Chain(r, i);
                    Close(r, true, "调试快进", markNow: false);
                    return $"「{r.Job.Work}」的{craftName}马上做完（剩 {Math.Max(0, r.Job.Steps.Count - r.Job.StepsDone)} 步 + 收工），结果看日志";
                }
            }
            if (!startIfIdle) return $"她没在做{craftName}";
            var job = new CraftJob { Craft = craft.Name, Work = idleWork, StartedAt = _clock.Now, Minutes = 1 };
            try { job.Steps = craft.Plan(job).ToList(); }
            catch (Exception ex) { return "开工出错：" + ex.Message; }
            var run = new Running(craft, job);
            lock (_sync)
            {
                _running.Add(run);
                run.Chain = Task.Run(() => BeginAsync(run));
                for (int i = 0; i < job.Steps.Count; i++) Chain(run, i);
                Close(run, true, "调试快进", markNow: false);
            }
            Save();
            return $"马上走一遍{craftName}（开工 → 过程 {job.Steps.Count} 步 → 收工），结果看日志";
        }

        // ---------------- 里面 ----------------

        private bool SafeWants(ICraft craft, string work)
        {
            try { return craft.Wants(work); }
            catch (Exception ex) { _log.Write("手艺", $"{craft.Name}：判断要不要做出错（{ex.Message}）"); return false; }
        }

        /// <summary>开一份：没开过工就开工，还没做的过程按开工时间挂到心跳上（时间已过的下一拍就做）。</summary>
        private void Launch(ICraft craft, CraftJob job)
        {
            var r = new Running(craft, job) { Waiting = true, Closing = job.Ended };
            lock (_sync) _running.Add(r);
            Activate(r);
        }

        private void Schedule(Running r)
        {
            var job = r.Job;
            lock (_sync)
            {
                r.Waiting = false;
                StopTimers(r);
                if (job.Ended)
                {
                    Close(r, job.Finished, job.EndReason ?? "重启后接着收工", markNow: true);
                    return;
                }
                if (!job.Begun) r.Chain = Task.Run(() => BeginAsync(r));
                for (int i = job.StepsDone; i < job.Steps.Count; i++)
                {
                    int step = i;
                    r.Timers.Add(_beat.At($"{r.Craft.Name}：第 {step + 1} 步", job.StartedAt.AddMinutes(job.Steps[i]), _ => { lock (_sync) if (!r.Closing && !r.Dropped) Chain(r, step); }));
                }
            }
        }

        /// <summary>
        /// 上次存盘的：收工没收完的接着收；同一件活（work）还在干就接着做；别的放下。返回接着做的手艺名。
        /// </summary>
        private HashSet<string> TakeLeftovers(string? work)
        {
            List<CraftJob> left;
            Dictionary<string, ICraft> crafts;
            lock (_sync)
            {
                left = _left;
                _left = new List<CraftJob>();
                crafts = _crafts.GroupBy(c => c.Name).ToDictionary(g => g.Key, g => g.First());
            }
            var resumed = new HashSet<string>();
            foreach (var job in left)
            {
                if (!crafts.TryGetValue(job.Craft, out var craft))
                {
                    _log.Write("手艺", $"存盘里有「{job.Craft}」的一份，但这门手艺没装上，放下");
                    continue;
                }
                if (job.Ended)
                {
                    _log.Write("手艺", $"{craft.Name}：「{job.Work}」上次收工没收完，接着收");
                    Launch(craft, job);
                    continue;
                }
                if (work == null || job.Work != work || !SafeWants(craft, work))
                {
                    _log.Write("手艺", $"{craft.Name}：重启前「{job.Work}」那份没接上（活已经不在了），放下");
                    continue;
                }
                _log.Write("手艺", $"{craft.Name}：接着做重启前的「{job.Work}」（{job.StartedAt:HH:mm} 开工，过程做到第 {job.StepsDone}/{job.Steps.Count} 步）");
                Launch(craft, job);
                resumed.Add(craft.Name);
            }
            if (left.Count > 0) Save();
            return resumed;
        }

        // 下面三个在锁里调

        private void Chain(Running r, int step) =>
            r.Chain = r.Chain.ContinueWith(_ => StepAsync(r, step), TaskScheduler.Default).Unwrap();

        private void StopTimers(Running r)
        {
            foreach (var t in r.Timers) t.Dispose();
            r.Timers.Clear();
        }

        /// <summary>排上收工。markNow：马上记成「活结束了」（手艺正在做的那步看得到）；否则等收工那一刻再记（调试快进，剩下的过程照做）。</summary>
        private void Close(Running r, bool finished, string reason, bool markNow)
        {
            r.Closing = true;
            if (markNow) Mark(r.Job, finished, reason);
            if (r.Waiting) return; // 保留重试心跳，状态恢复后只收工。
            StopTimers(r);
            r.Chain = r.Chain.ContinueWith(_ => FinishAsync(r, finished, reason, mark: !markNow), TaskScheduler.Default).Unwrap();
        }

        private static void Mark(CraftJob job, bool finished, string reason)
        {
            job.Ended = true;
            job.Finished = finished;
            job.EndReason = reason;
        }

        private async Task BeginAsync(Running r)
        {
            bool ok;
            try { ok = await r.Craft.BeginAsync(r.Job).ConfigureAwait(false); }
            catch (Exception ex) { _log.Write("手艺", $"{r.Craft.Name}：开工出错，这次不做（{ex.Message}）"); ok = false; }
            if (!ok) { Drop(r, null); return; }
            r.Job.Begun = true;
            Save();
        }

        private async Task StepAsync(Running r, int step)
        {
            if (r.Dropped || step < r.Job.StepsDone) return;
            try { await r.Craft.StepAsync(r.Job, step).ConfigureAwait(false); }
            catch (Exception ex) { _log.Write("手艺", $"{r.Craft.Name}：第 {step + 1} 步出错（{ex.Message}）"); }
            r.Job.StepsDone = Math.Max(r.Job.StepsDone, step + 1);
            Save();
        }

        private async Task FinishAsync(Running r, bool finished, string reason, bool mark)
        {
            try
            {
                if (r.Dropped) return;
                if (mark) { Mark(r.Job, finished, reason); Save(); }
                await r.Craft.FinishAsync(r.Job, finished, reason).ConfigureAwait(false);
            }
            catch (Exception ex) { _log.Write("手艺", $"{r.Craft.Name}：收工出错（{ex.Message}）"); }
            finally
            {
                lock (_saveLock)
                {
                    lock (_sync) _running.Remove(r);
                    SaveLocked();
                }
            }
        }

        private void Drop(Running r, string? why)
        {
            lock (_saveLock)
            {
                lock (_sync)
                {
                    r.Dropped = true;
                    StopTimers(r);
                    _running.Remove(r);
                }
                SaveLocked();
            }
            if (why != null) _log.Write("手艺", why);
        }

        private List<CraftJob> Load()
        {
            if (_path == null) return new List<CraftJob>();
            var r = AtomicFile.ReadJson<List<CraftJob>>(_path, KernelJson.State);
            _unread = !r.CanOverwrite;
            if (_unread) _log.Write("手艺", "进度暂时读不到：上次没做完的这次先不接，也先不存盘：" + r.Error);
            else if (r.Error != null) _log.Write("手艺", $"进度读不出来（{r.State}）：" + r.Error);
            return (r.Value ?? new List<CraftJob>()).Where(j => j != null).ToList();
        }

        /// <summary>启动时没读到：存盘前再读一次。读到了，放回待接手的列表，按正常启动流程核对阶段；还是读不到返回 false，先不存。</summary>
        private bool ReadLeftLate()
        {
            if (!_unread || _path == null) return true;
            var r = AtomicFile.ReadJson<List<CraftJob>>(_path, KernelJson.State);
            if (!r.CanOverwrite) return false;
            lock (_sync) _left = (r.Value ?? new List<CraftJob>()).Where(j => j != null).ToList();
            _unread = false;
            _log.Write("手艺", $"进度这次读到了：上次没做完的 {_left.Count} 件等待核对");
            return true;
        }

        // 拍快照和写盘在同一把锁（_saveLock）里：不然先拍的旧快照可能后写，盖掉新的（收过工的又被当成没收完、重启后再收一次）。
        // 锁的顺序一律先 _saveLock 后 _sync。
        private void Save()
        {
            if (_path == null) return;
            lock (_saveLock) SaveLocked();
        }

        /// <summary>付费步骤的发起标记必须随当前任务落盘。在存盘锁内检查和提交。</summary>
        internal bool TryReserve(CraftJob job, string key, out string reason)
        {
            lock (_saveLock)
            {
                if (job.Get(key) != null)
                {
                    reason = "上次请求结果未确认，为避免重复扣费不再自动重发，请检查账单与作品目录";
                    return false;
                }
                reason = "任务进度无法保存，未发送出图请求";
                lock (_sync)
                    if (!_running.Any(r => !r.Dropped && r.Job == job)) return false;
                job.Set(key, "1");
                if (SaveLocked()) return true;
                job.Set(key, null);
                return false;
            }
        }

        private bool SaveLocked()
        {
            if (_path == null) return false;
            if (!ReadLeftLate()) { _log.Write("手艺", "进度文件还是读不到，这次先不存"); return false; }
            try
            {
                List<CraftJob> jobs;
                lock (_sync) jobs = _running.Where(r => !r.Dropped).Select(r => r.Job.Copy()).Concat(_left.Select(j => j.Copy())).ToList();
                AtomicFile.Write(_path, JsonSerializer.Serialize(jobs, KernelJson.State));
                return true;
            }
            catch (Exception ex) { _log.Write("手艺", "存进度失败：" + ex.Message); return false; }
        }
    }
}
