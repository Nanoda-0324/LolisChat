#nullable enable
using System;
using System.Linq;

namespace LolisChat.Features.Life
{
    /// <summary>启动时先核对旧进度。读取期间新的开工替代旧工作，收工事件留给同一份任务。</summary>
    public sealed partial class CraftBench
    {
        private readonly object _startup = new();
        private Action? _pendingStart;
        private (bool finished, string reason)? _pendingEnd;
        private IDisposable? _retry;

        // 入口由 _startup 串行化，存盘锁只保护旧文件的读取，不跨越手艺回调。
        private void StartWhenReady(Action start)
        {
            _pendingStart = start;
            lock (_saveLock)
            {
                if (!ReadLeftLate())
                {
                    _retry ??= _beat.Every("手艺：等待读取进度", TimeSpan.FromSeconds(5), _ => RetryStartup());
                    return;
                }
            }
            _retry?.Dispose();
            _retry = null;
            _pendingStart = null;
            start();
            if (_pendingEnd is { } end)
            {
                _pendingEnd = null;
                EndCore(end.finished, end.reason);
            }
        }

        // 新活可能在第一次计划前就遇到占用。用已有的 Notes 格式区分它与本来就没有过程的旧任务。
        private const string PendingPlan = "craft:pending-plan";
        /// <summary>这件活是她自己找的。</summary>
        private const string Own = "craft:own";
        /// <summary>这件活是他叫她干的（VPet 菜单里点的），不是她自己找的：对话模式选了「被动应答」时，只有这种做好了才拿出来说。</summary>
        public static bool His(CraftJob? job) => job != null && job.Get(Own) == null;

        private void Activate(Running r)
        {
            try
            {
                if (!r.Craft.TryReady(r.Job))
                {
                    lock (_sync)
                        if (r.Timers.Count == 0)
                            r.Timers.Add(_beat.Every($"{r.Craft.Name}：等待状态", TimeSpan.FromSeconds(5), _ => RetryCraft(r)));
                    return;
                }
                if (!r.Job.Ended && r.Job.Get(PendingPlan) != null)
                {
                    r.Job.Steps = r.Craft.Plan(r.Job).ToList();
                    r.Job.Set(PendingPlan, null);
                }
                Schedule(r);
            }
            catch (Exception ex) { Drop(r, $"{r.Craft.Name}：开工出错，这次不做（{ex.Message}）"); }
        }

        private void RetryCraft(Running r)
        {
            lock (_startup)
            {
                if (r.Dropped || !r.Waiting) return;
                if (!r.Job.Ended && !SafeWants(r.Craft, r.Job.Work))
                {
                    Drop(r, $"{r.Craft.Name}：等到状态可读前已取消");
                    return;
                }
                Activate(r);
                if (!r.Waiting) Save();
            }
        }

        private void RetryStartup()
        {
            lock (_startup)
                if (_pendingStart != null) StartWhenReady(_pendingStart);
        }
    }
}
