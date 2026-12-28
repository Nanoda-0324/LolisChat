#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LolisChat.Kernel.Settings
{
    /// <summary>
    /// settings.json 里的一节，类型化访问。<see cref="Value"/> 每次取都是同一份对象（文件变了才换新的），
    /// 别直接改它的属性——要改用 <see cref="Update"/>。
    /// </summary>
    public sealed class SettingsSection<T> : SettingsStore.ISectionCache, ISettingsSource where T : class, new()
    {
        private readonly SettingsStore _store;
        private readonly object _sync = new object();
        private T? _value;
        // 每作废一次加一：读的人在锁外读文件（不能拿着本节的锁去等仓库的锁，写的人是反过来拿的，会互相等死），读完对一下版本，中间被作废过就不往缓存里放
        private int _version;
        private Action? _touched;

        internal SettingsSection(SettingsStore store, SectionDescriptor descriptor)
        {
            _store = store;
            Descriptor = descriptor;
        }

        public SectionDescriptor Descriptor { get; }
        public string Key => Descriptor.Key;

        /// <summary>这一节变了（文件被改或有人 Update）。在改动的那个线程上触发。</summary>
        public event Action<T>? Changed;

        /// <summary>当前设置（文件里没写的项是代码默认值）。</summary>
        public T Value
        {
            get
            {
                _store.Refresh();
                int version;
                lock (_sync)
                {
                    if (_value != null) return _value;
                    version = _version;
                }
                var loaded = Load();   // 里面要拿仓库的锁：这时手上不能有本节的锁
                lock (_sync)
                {
                    if (_value == null && _version == version) _value = loaded;
                    return _value ?? loaded;
                }
            }
        }

        /// <summary>
        /// 改设置：在当前值的副本上改，只把真的变了的那几项写回文件，再通知订阅者。一项都没变就不写。
        /// （整节都写进去的话，没动过的项会跟着被钉成现在的默认值，以后默认值改了它不跟着走；别处刚改的项也会被旧值盖回去。）
        /// </summary>
        public void Update(Action<T> change)
        {
            // 先看一眼文件：他刚手改过的话，在改过的基础上改，不覆盖掉
            _store.Refresh(now: true);
            var copy = Load();
            var before = Known(copy);
            change(copy);
            var changed = Known(copy).Where(kv => !JsonNode.DeepEquals(before[kv.Key], kv.Value)).ToList();
            if (changed.Count > 0) Write(changed.ToDictionary(kv => kv.Key, kv => kv.Value));
        }

        /// <summary>某一层（或全部）恢复默认值：把这些键从文件里删掉，以后代码默认值改了也跟着走。</summary>
        public void ResetToDefaults(SettingLevel? onlyLevel = null) =>
            Write(Descriptor.Settings.Where(s => onlyLevel == null || s.Level == onlyLevel).ToDictionary(s => s.Path, s => (JsonNode?)null));

        object ISettingsSource.Current => Value;

        ISettingsFile ISettingsSource.File => _store;

        private T? _defaults;
        object ISettingsSource.Defaults => _defaults ??= new T();

        /// <summary>文件里这一项写的原样（副本）；没写过是 null。</summary>
        public JsonNode? Written(string path) => Find(_store.ReadSection(Key), path)?.DeepClone();

        public long Writes(string path) => _store.Writes(Key, path);

        /// <summary>按路径改几项，null = 删掉回到默认值（见 <see cref="SettingsStore.PatchSection"/>）。</summary>
        public void Write(IReadOnlyDictionary<string, JsonNode?> values) => _store.PatchSection(Key, values);

        event Action? ISettingsSource.Changed
        {
            add { lock (_sync) _touched += value; }
            remove { lock (_sync) _touched -= value; }
        }

        void SettingsStore.ISectionCache.Invalidate()
        {
            lock (_sync) { _value = null; _version++; }
        }

        void SettingsStore.ISectionCache.Notify()
        {
            Action? touched;
            lock (_sync) touched = _touched;
            try { touched?.Invoke(); }
            catch (Exception ex) { _store.Log.Write("设置", $"「{Key}」变更通知出错：{ex.Message}"); }
            if (Changed == null) return;
            try { Changed.Invoke(Value); }
            catch (Exception ex) { _store.Log.Write("设置", $"「{Key}」变更通知出错：{ex.Message}"); }
        }

        /// <summary>
        /// 整节先按类型读一遍（没写设置说明的属性也读进来，比如自定义的斜杠指令、睡前台词）；
        /// 再按设置说明逐项过一遍：夹上下限、记日志。整节读不懂（某项类型写错）就一项一项读，只有写错的那项用默认值（记在 <see cref="Unread"/>）。
        /// </summary>
        private T Load()
        {
            var raw = _store.RawSection(Key);
            T v;
            var bad = Array.Empty<string>();
            try { v = raw.Deserialize<T>(KernelJson.Settings) ?? new T(); }
            catch (Exception ex)
            {
                _store.Log.Write("设置", $"「{Key}」整节读不懂，一项一项读：{ex.Message}");
                bad = raw.Where(kv => !Reads(kv.Key, kv.Value)).Select(kv => kv.Key).ToArray();
                foreach (var key in bad) raw.Remove(key);
                try { v = raw.Deserialize<T>(KernelJson.Settings) ?? new T(); } catch { v = new T(); }
                raw = _store.RawSection(Key);
            }
            lock (_sync) _unread = bad;
            foreach (var s in Descriptor.Settings)
            {
                var node = Find(raw, s.Path);
                if (node == null) continue;
                try
                {
                    using var doc = JsonDocument.Parse(node.ToJsonString());
                    var before = doc.RootElement;
                    s.SetValue(v, before.Clone());
                    if (before.ValueKind == JsonValueKind.Number && s.OutOfRange(before.GetDouble()))
                        _store.Log.Write("设置", $"「{s.Label}」写的 {before.GetDouble()} 超出范围，按 {s.GetValue(v)} 用");
                }
                catch (Exception ex) { _store.Log.Write("设置", $"「{s.Label}」的值读不懂，用默认值：{ex.Message}"); }
            }
            return v;
        }

        private static bool Reads(string key, JsonNode? value)
        {
            try { new JsonObject { [key] = value?.DeepClone() }.Deserialize<T>(KernelJson.Settings); return true; }
            catch { return false; }
        }

        private string[] _unread = Array.Empty<string>();

        /// <summary>文件里写着、但读不懂的键（手改写错了）。给没写设置说明的键补内容、整段写回之前要看一眼：在这里头就别写，会盖掉他写的。</summary>
        public bool Unread(string key)
        {
            _ = Value;
            lock (_sync) return _unread.Contains(key, StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>认识的项（[Setting] 标过的）现在各是什么值：路径 → JSON。</summary>
        private Dictionary<string, JsonNode?> Known(T v) =>
            Descriptor.Settings.ToDictionary(s => s.Path, s => JsonSerializer.SerializeToNode(s.GetValue(v), s.ValueType, KernelJson.Settings));

        private static JsonNode? Find(JsonObject raw, string path)
        {
            JsonNode? node = raw;
            foreach (var part in path.Split('.'))
            {
                if (node is not JsonObject o) return null;
                // 键名不挑大小写（手改时写成 QuickMaxPerDay 也认）
                node = o.FirstOrDefault(kv => string.Equals(kv.Key, part, StringComparison.OrdinalIgnoreCase)).Value;
                if (node == null) return null;
            }
            return node;
        }
    }
}
