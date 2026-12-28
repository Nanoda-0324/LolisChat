#nullable enable
using System;
using LolisChat.Kernel.Time;

namespace LolisChat.Kernel.World
{
    /// <summary>
    /// 当前这一拍的世界快照。宿主提供「怎么拍一张快照」（要碰 VPet 和 Windows），这里每拍刷新一次、给所有人读。
    /// 线程安全：读到的永远是一份完整的快照。
    /// </summary>
    public sealed class WorldState
    {
        private readonly Func<DateTime, WorldSnapshot> _capture;
        private readonly ILog _log;
        private volatile WorldSnapshot _current;

        public WorldState(Func<DateTime, WorldSnapshot> capture, IClock clock, ILog? log = null)
        {
            _capture = capture;
            _log = log ?? NullLog.Instance;
            _current = WorldSnapshot.Empty(clock.Now);
        }

        public WorldSnapshot Current => _current;

        /// <summary>挂到心跳上：每拍开头刷新。</summary>
        public void Attach(Heartbeat heartbeat) => heartbeat.Ticking += beat => Refresh(beat.Now);

        /// <summary>现拍一张（出错就沿用上一张，只把时间更新）。</summary>
        public WorldSnapshot Refresh(DateTime now)
        {
            try { _current = _capture(now) with { Now = now }; }
            catch (Exception ex)
            {
                _log.Write("世界", "拍快照出错，沿用上一张：" + ex.Message);
                _current = _current with { Now = now };
            }
            return _current;
        }
    }
}
