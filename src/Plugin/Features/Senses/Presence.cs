using System;
using System.IO;
using LolisChat.Core;
using LolisChat.Features.Dialogue;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 他在不在的原料：多久没动键鼠、有没有熄屏标记。「在不在」「看不看得见」的判断只有一处——世界快照（WorldSnapshot.CanSee / IsAway），
    /// 这里不再自己判断。
    /// 熄屏标记是数据目录里的 away.txt：/2 内置熄屏时这里写（<see cref="MarkAway"/>），自己的熄屏脚本也可以写；
    /// 过期或他已经动了键鼠，这里自己作废。
    /// </summary>
    internal sealed class Presence
    {
        private readonly string _marker;
        private readonly object _sync = new object();
        private AwayStatus _off;
        private long _checked = long.MinValue;

        public Presence(string markerPath) { _marker = markerPath; }

        public double IdleSeconds => Desktop.IdleSeconds();
        public bool ScreenOff => Marker().Away;

        /// <summary>记下他走开了（/2 熄屏时）：写熄屏标记，下一次读马上看到。</summary>
        public void MarkAway()
        {
            lock (_sync)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(_marker));
                    File.WriteAllText(_marker, StateExtras.AwayMarker(DateTime.Now));
                    _checked = long.MinValue;
                    Log.Write("熄屏：记下他走开了");
                }
                catch (Exception ex) { Log.Write("熄屏标记没写上：" + ex.Message); }
            }
        }

        /// <summary>熄屏标记（两秒内只读一次文件）。</summary>
        public AwayStatus Marker()
        {
            lock (_sync)
            {
                long now = Environment.TickCount64;
                if (_checked != long.MinValue && now - _checked < 2000) return _off;
                _checked = now;
                _off = default;
                try
                {
                    if (!File.Exists(_marker)) return _off;
                    _off = StateExtras.Away(File.ReadAllText(_marker), DateTime.Now, IdleSeconds);
                    if (_off.Delete) { try { File.Delete(_marker); } catch { } Log.Write("离开标记作废（他回来了或标记过期）"); }
                }
                catch { }
                return _off;
            }
        }
    }
}
