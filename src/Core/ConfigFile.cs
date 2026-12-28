using System;
using System.IO;
using System.Text.Json;
using LolisChat.Kernel;

namespace LolisChat.Core
{
    /// <summary>各功能的小配置文件。</summary>
    public static class ConfigFile
    {
        /// <summary>没有就按默认值写一份，有就读；fix 修正不合理的值。解析失败抛出（HotConfig 会接着用上一份）。</summary>
        public static T LoadOrCreate<T>(string path, Action<T> fix = null, Func<T> create = null) where T : class, new()
        {
            T c;
            if (File.Exists(path)) c = JsonSerializer.Deserialize<T>(AtomicFile.Read(path), JsonOptions.Config) ?? new T();
            else
            {
                c = create == null ? new T() : create();
                AtomicFile.Write(path, JsonSerializer.Serialize(c, JsonOptions.Config));
            }
            fix?.Invoke(c);
            return c;
        }
    }

    /// <summary>
    /// 会热更新的配置：取 Value 时最多隔 checkSeconds 看一眼文件的修改时间，变了才重读。
    /// 读不出来就沿用上一份（第一次就坏用 fallback），同一个错只记一遍日志。哪个线程都能取。
    /// </summary>
    public sealed class HotConfig<T> where T : class
    {
        private readonly object _sync = new object();
        private readonly string _path;
        private readonly Func<string, T> _load;
        private readonly Func<T> _fallback;
        private readonly double _checkMs;
        private T _value;
        private DateTime _stamp;
        private long _checked;
        private string _error;

        /// <summary>文件改过、重读成功后触发（旧的，新的）。在取值的那个线程上、锁外触发。</summary>
        public event Action<T, T> Changed;

        public HotConfig(string path, Func<string, T> load, Func<T> fallback, double checkSeconds = 3)
        {
            _path = path; _load = load; _fallback = fallback; _checkMs = checkSeconds * 1000;
        }

        public T Value
        {
            get
            {
                T old;
                lock (_sync)
                {
                    long now = Environment.TickCount64;
                    if (_value != null && now - _checked < _checkMs) return _value;
                    _checked = now;
                    if (_value != null && Stamp() == _stamp) return _value;
                    old = _value;
                    if (!Read()) return _value;
                }
                if (old != null) try { Changed?.Invoke(old, _value); } catch (Exception ex) { Log.Write(Path.GetFileName(_path) + " 更新后处理出错：" + ex.Message); }
                return _value;
            }
        }

        private bool Read()
        {
            var stamp = Stamp();
            try
            {
                _value = _load(_path);
                _stamp = Stamp();   // 文件原来没有的话，刚刚建好
                _error = null;
                return true;
            }
            catch (Exception ex)
            {
                if (ex is JsonException) _stamp = stamp;   // 内容坏了：等他改过再读；被占用之类的下次再试
                if (ex.Message != _error) Log.Write(Path.GetFileName(_path) + (_value == null ? " 读不出来，先用默认值：" : " 读不出来，沿用上一份：") + ex.Message);
                _error = ex.Message;
                _value ??= _fallback();
                return false;
            }
        }

        private DateTime Stamp() => File.Exists(_path) ? File.GetLastWriteTimeUtc(_path) : DateTime.MinValue;
    }
}
