#nullable enable
using System;
using System.Collections.Generic;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Features.Expression;
using LolisChat.Kernel;
using LolisChat.Kernel.Time;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 心气区间的记账员（陪伴模块建、陪伴模块收）：每 30 秒把她此刻的心气记进 state\morale_days.json（<see cref="MoraleHistory"/>），
    /// 隔 5 分钟存一次盘；「她的一天」和回忆册「那天」从 <see cref="LolisChatPlugin.MoraleRangeOf"/> 读最低、最高、大多时候。
    /// 心气关着时不记。
    /// </summary>
    internal sealed class MoraleDaysRecorder : IDisposable
    {
        private static readonly TimeSpan Every = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan SaveEvery = TimeSpan.FromMinutes(5);

        private readonly KernelHost _k;
        private readonly Func<Morale?> _morale;
        private readonly Func<bool> _enabled;
        private readonly StateFile<MoraleHistoryState> _file;
        private DateTime _last = DateTime.MinValue, _lastSave = DateTime.MinValue;
        private bool _dirty;

        public MoraleDaysRecorder(KernelHost k, Func<Morale?> morale, Func<bool> enabled)
        {
            _k = k;
            _morale = morale;
            _enabled = enabled;
            _file = new StateFile<MoraleHistoryState>(k.Layout.State("morale_days.json"), JsonOptions.Data, m => Log.Write("心气区间：" + m), s => (s.Days ??= new List<MoraleDay>()).RemoveAll(d => d == null));
            k.Heartbeat.Every("心气区间", Every, _ => Tick());
        }

        /// <summary>某一天的区间；没记过返回 null。</summary>
        public MoraleRange? RangeOf(DateTime day)
        {
            lock (_file) return MoraleHistory.Range(_file.Value, day);
        }

        private void Tick()
        {
            try
            {
                var now = _k.Clock.Now;
                double minutes = _last == DateTime.MinValue ? 0 : (now - _last).TotalMinutes;
                _last = now;
                var m = _morale();
                if (m == null || !_enabled() || minutes <= 0) return;
                lock (_file)
                {
                    if (!_file.TryReload()) return;   // 暂时读不到：先不记，免得拿空的底子存回去盖掉以前的
                    MoraleHistory.Record(_file.Value, DayTimeline.DayOf(now), m.Value, minutes);
                    _dirty = true;
                    if (Later.Within(_lastSave, now, SaveEvery)) return;
                    _lastSave = now;
                    _dirty = !_file.Save();   // 没存上：下次再存，退出时也还会存
                }
            }
            catch (Exception ex) { Log.Write("心气区间：记账出错 " + ex.Message); }
        }

        public void Dispose()
        {
            try { lock (_file) if (_dirty) _file.Save(); }
            catch { }
        }
    }
}
