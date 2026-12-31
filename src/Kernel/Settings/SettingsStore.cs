#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using LolisChat.Kernel.Time;

namespace LolisChat.Kernel.Settings
{
    /// <summary>
    /// 所有功能的设置都在一个 settings.json 里，一个功能一节：<c>{ "quests": { ... }, "paint": { ... } }</c>。
    ///
    /// · 读：<see cref="Section{T}"/> 拿到某一节的类型化访问；文件里没写的项用代码默认值（配置类属性的初始值）。
    /// · 热更新：别人（你手改、设置页改）改了文件，最多隔 <see cref="CheckInterval"/> 就重读。读不懂就沿用上一份，同一个错只记一次日志。
    /// · 写：<see cref="SettingsSection{T}.Update"/> 只改这一节，文件里不认识的键原样保留（别的版本加的、你手写的注释式键）。
    ///   设置页一项一项改用 <see cref="PatchSection"/>：只写改了的那几个键；值给 null 是把键删掉，回到代码默认值。
    /// · 存盘时把上一版留成 .bak；启动时文件读不懂就先用它顶着，读不懂的那份在第一次存盘前另存。
    /// · 数值按 [Setting] 的上下限夹住，夹了会记日志。
    /// · 线程安全。
    /// </summary>
    public sealed class SettingsStore : ISettingsFile
    {
        public static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(2);

        private readonly object _sync = new object();
        private readonly string _path;
        private readonly IClock _clock;
        private readonly ILog _log;
        private readonly Dictionary<string, ISectionCache> _sections = new Dictionary<string, ISectionCache>(StringComparer.OrdinalIgnoreCase);
        /// <summary>每一项这次开着时写过几回（「节/路径」）。</summary>
        private readonly Dictionary<string, long> _writes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        private JsonObject _root = new JsonObject();
        private DateTime _stamp = DateTime.MinValue;
        private DateTime _checkedAt = DateTime.MinValue;
        private string? _lastError;
        // 文件在、但读不懂（手改坏了、写了一半）：这时内存里是上一份好的（刚启动就是空的），直接写回会把他整份设置盖掉。
        // 所以读不懂期间不自动导入；真要写（他在设置页改了一项）先把读不懂的那份原样留个底，再写
        private bool _unreadable;
        /// <summary>读到过一次能用的（或者确定没有这个文件）：之后再读不懂就沿用内存里的，不去翻 .bak。</summary>
        private bool _loaded;
        /// <summary>settings.json 暂时读不到（被占着），或者它坏了、备份暂时读不到：沿用上一份、不写盘，下次刷新再读（跟读不懂不一样：那个是真坏了）。</summary>
        private bool _locked;

        public SettingsStore(string path, IClock clock, ILog? log = null)
        {
            _path = path;
            _clock = clock;
            _log = log ?? NullLog.Instance;
            Reload(force: true);
        }

        public string Path => _path;

        /// <summary>某一节变了（文件被改、或者有人 Update）：参数是节的键名。</summary>
        public event Action<string>? Changed;

        /// <summary>某一节的类型化访问。同一个类型拿到的是同一个对象。</summary>
        public SettingsSection<T> Section<T>() where T : class, new() => (SettingsSection<T>)Section(typeof(T));

        /// <summary>同上，不知道类型参数时用（设置页按配置类的 Type 一节一节搭）。</summary>
        public ISettingsSource Section(Type type)
        {
            var d = SettingsCatalog.Describe(type);
            lock (_sync)
            {
                if (_sections.TryGetValue(d.Key, out var existing))
                    return existing is ISettingsSource src && src.Descriptor.Type == type ? src : throw new InvalidOperationException($"节「{d.Key}」已经被别的类型占了");
                var s = (ISectionCache)Activator.CreateInstance(typeof(SettingsSection<>).MakeGenericType(type), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, new object[] { this, d }, null)!;
                _sections[d.Key] = s;
                return (ISettingsSource)s;
            }
        }

        /// <summary>按节名找已经打开的那一节（菜单栏的快捷开关只知道节名）；还没人打开过返回 null。</summary>
        public ISettingsSource? Find(string key)
        {
            lock (_sync) return _sections.TryGetValue(key, out var s) ? s as ISettingsSource : null;
        }

        /// <summary>这一节在文件里的原始 JSON（没写过返回空对象的副本）。</summary>
        internal JsonObject RawSection(string key)
        {
            lock (_sync) return (_root[key] as JsonObject)?.DeepClone() as JsonObject ?? new JsonObject();
        }

        /// <summary>文件里有没有这一节（迁移时判断要不要导入旧配置）。</summary>
        public bool Has(string key)
        {
            Refresh(now: true);
            lock (_sync) return _root[key] is JsonObject;
        }

        /// <summary>这一节的原始 JSON（副本，改了不影响文件；没有这一节返回空对象）。</summary>
        public JsonObject ReadSection(string key)
        {
            Refresh(now: true);
            return RawSection(key);
        }

        /// <summary>
        /// 迁移用：把一份旧配置整段收进这一节（连没写设置说明的键一起，比如自定义的斜杠指令）。
        /// 这一节已经有了就不动、返回 false。camelCaseKeys：把大写开头的键名改成驼峰（旧的 config.json 是 PascalCase）；
        /// 只在确定里面没有「键就是数据」的字典时用。
        /// </summary>
        public bool ImportSection(string key, JsonObject legacy, bool camelCaseKeys = false)
        {
            bool imported = false;
            Change(root =>
            {
                if (root.ContainsKey(key)) return false;   // 手改成非对象的节也在，不能当缺失补写
                if (_unreadable || _locked) { _log.Write("设置", $"settings.json {(_locked ? "暂时读不到" : "读不懂")}，先不导入「{key}」（免得盖掉原文件）"); return false; }
                var copy = (JsonObject)legacy.DeepClone();
                root[key] = camelCaseKeys ? CamelCase(copy) : copy;
                return imported = true;
            });
            if (imported) _log.Write("设置", $"旧配置收进 settings.json 的「{key}」");
            return imported;
        }

        /// <summary>
        /// 按「a.b」这样的路径改这一节里的几项（没写设置说明的键也能改，比如斜杠指令列表）；改完写盘、通知。
        /// 值给 null：把这个键删掉（回到代码默认值）。键名不挑大小写，手改时写成大写开头的那个也会被换掉。
        /// </summary>
        public void PatchSection(string key, IReadOnlyDictionary<string, JsonNode?> values) => PatchSections(new[] { (key, values) });

        /// <summary>
        /// 同上，一次改好几节：在同一份副本上改完、只写一次盘，写成了再逐节通知。写不进去就哪一节都没变，不会留下改了一半的。
        /// </summary>
        public void PatchSections(IReadOnlyList<(string key, IReadOnlyDictionary<string, JsonNode?> values)> parts)
        {
            if (parts.Count == 0) return;
            Change(root =>
            {
                foreach (var (key, values) in parts)
                {
                    if (root.ContainsKey(key) && root[key] is not JsonObject)
                        throw new JsonException($"请先把 settings.json 的「{key}」节改成对象");
                    var section = root[key] as JsonObject ?? new JsonObject();
                    Merge(section, Nest(values.Where(kv => kv.Value != null)));
                    foreach (var kv in values.Where(kv => kv.Value == null)) Remove(section, kv.Key);
                    root[key] = section;
                }
                return true;
            }, always: parts.Select(p => p.key).Distinct().ToList(), saved: () =>
            {
                // 值没变也算写过一回
                foreach (string id in parts.SelectMany(p => p.values.Keys.Select(k => p.key + "/" + k)).Distinct(StringComparer.OrdinalIgnoreCase)) Wrote(id);
            });
        }

        private void Wrote(string id) => _writes[id] = _writes.GetValueOrDefault(id) + 1;

        /// <summary>换了一份（整份导入、文件在外面改过、改了别的键）：里面变了的每一项都算写过一回，撤销才认得出后来有人动过。</summary>
        private void Tally(JsonObject old, JsonObject next)
        {
            void Walk(JsonNode? a, JsonNode? b, string section, string path)
            {
                if (JsonNode.DeepEquals(a, b)) return;
                if (path.Length > 0) Wrote(section + "/" + path);
                var x = a as JsonObject;
                var y = b as JsonObject;
                foreach (string key in Keys(x).Union(Keys(y))) Walk(x?[key], y?[key], section, path.Length > 0 ? path + "." + key : key);
            }
            IEnumerable<string> Keys(JsonObject? o) => o?.Select(kv => kv.Key) ?? Enumerable.Empty<string>();
            foreach (string section in Keys(old).Union(Keys(next))) Walk(old[section], next[section], section, "");
        }

        /// <summary>手上这份就是 settings.json 里写的（没有这个文件也算）；暂时读不到、坏了在用备份或默认值时是假。</summary>
        public bool Sure
        {
            get
            {
                Refresh(now: true);
                lock (_sync) return !_locked && !_unreadable;
            }
        }

        /// <summary>这一项写过几回（<see cref="ISettingsSource.Writes"/>）。</summary>
        internal long Writes(string key, string path) { lock (_sync) return _writes.GetValueOrDefault(key + "/" + path); }

        void ISettingsFile.Write(IReadOnlyList<(ISettingsSource source, IReadOnlyDictionary<string, JsonNode?> values)> parts) =>
            PatchSections(parts.Select(p => (p.source.Descriptor.Key, p.values)).ToList());

        /// <summary>「a.b」这样的路径 → 值，还原成一层套一层的对象。</summary>
        internal static JsonObject Nest(IEnumerable<KeyValuePair<string, JsonNode?>> values)
        {
            var root = new JsonObject();
            foreach (var kv in values)
            {
                var parts = kv.Key.Split('.');
                var owner = root;
                for (int i = 0; i < parts.Length - 1; i++)
                {
                    if (owner[parts[i]] is not JsonObject next) { next = new JsonObject(); owner[parts[i]] = next; }
                    owner = next;
                }
                owner[parts[^1]] = kv.Value?.DeepClone();
            }
            return root;
        }

        /// <summary>
        /// 设置换了归属（一项从这一节挪到那一节）时用：from 节里写过的 oldKey 搬到 to 节的 newKey。
        /// to 节还没有才搬（有了就听新的）；搬完、或者 to 节本来就有，都把 from 里的旧键删掉。返回搬动了哪些旧键（没写过就是空的）。
        /// 没搬成（文件读不懂）旧键留着，下次再搬。
        /// </summary>
        public IReadOnlyList<string> MoveKeys(string from, string to, params (string oldKey, string newKey)[] keys)
        {
            var old = ReadSection(from);
            var found = keys.Where(k => old.ContainsKey(k.oldKey)).ToList();
            if (found.Count == 0) return Array.Empty<string>();
            if (!Has(to))
            {
                var moved = new JsonObject();
                foreach (var (o, n) in found) moved[n] = old[o]?.DeepClone();
                if (!ImportSection(to, moved)) return Array.Empty<string>();
            }
            PatchSection(from, found.ToDictionary(k => k.oldKey, k => (JsonNode?)null));
            return found.Select(k => k.oldKey).ToList();
        }

        /// <summary>整份设置的副本（导出用；没写过的节不在里面）。</summary>
        public JsonObject Snapshot()
        {
            Refresh(now: true);
            lock (_sync) return (JsonObject)_root.DeepClone();
        }

        /// <summary>
        /// 整份换掉（导入设置、全部恢复默认）：root 里有的节照它，没有的节回到默认值。一次写盘，写成了再通知变了的节。
        /// 暂时读不到或损坏原件无法留底时不换。
        /// </summary>
        public void ReplaceAll(JsonObject root)
        {
            int changed = Change(now =>
            {
                now.Clear();
                foreach (var kv in root) now[kv.Key] = kv.Value?.DeepClone();
                return true;
            }, saved: () => Tally(new JsonObject(), root));   // 里面写着的每一项都是他定的，和原来一样的也算
            _log.Write("设置", $"整份换掉：{changed} 节变了");
        }

        private static JsonObject CamelCase(JsonObject o)
        {
            var result = new JsonObject();
            foreach (var kv in o.ToList())
            {
                o.Remove(kv.Key);
                var v = kv.Value is JsonObject child ? CamelCase(child) : kv.Value;
                result[JsonNamingPolicy.CamelCase.ConvertName(kv.Key)] = v;
            }
            return result;
        }

        /// <summary>看一眼文件变没变（平时最多隔 CheckInterval 一次；now = true 马上看），变了就重读、通知各节。</summary>
        public void Refresh(bool now = false)
        {
            var t = _clock.Now;
            lock (_sync)
            {
                if (!now && t >= _checkedAt && t - _checkedAt < CheckInterval) return;   // 时钟往回拨过就马上看
                _checkedAt = t;
            }
            // 手动刷新、取快照和撤销要读实际内容。复制回来的一份文件可能保留原时间戳。
            Reload(force: now);
        }

        /// <summary>写盘（调用方拿着 _sync）：写成功了 next 才成为内存里的那份。文件读不懂时先把那份原样复制成 settings.json.读不懂-时间，再写。</summary>
        private void SaveLocked(JsonObject next)
        {
            ValidateKeys(next);   // 导入的节还可能没展开，不能等写盘后的 Tally 才发现重名
            // 暂时读不到：内存里那份可能是空的，写下去就把原文件盖了。这次写失败，等读到了再说
            if (_locked && _unreadable) throw new IOException("损坏的 settings.json 暂时无法读取，未能备份，已停止保存");
            if (_locked) throw new IOException("settings.json 或它的备份暂时无法读取（被其他程序占用），这次先不写入");
            if (_unreadable)
            {
                try
                {
                    string keep = _path + ".读不懂-" + _clock.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
                    string stem = keep;
                    for (int n = 2; File.Exists(keep) || Directory.Exists(keep); n++) keep = $"{stem}-{n}";
                    File.Copy(_path, keep, overwrite: false);
                    _log.Write("设置", $"settings.json 读不懂，原文件留在 {System.IO.Path.GetFileName(keep)}，按现在的设置重写");
                }
                catch (Exception ex) { throw new IOException("损坏的 settings.json 未能备份，已停止保存", ex); }
            }
            // 读不懂的那份别留成 .bak：.bak 里是上一次能用的
            AtomicFile.Write(_path, next.ToJsonString(KernelJson.Settings), keepBackup: !_unreadable);
            _unreadable = false;
            _root = next;
            _stamp = File.GetLastWriteTimeUtc(_path);
        }

        /// <summary>
        /// 改文件只有这一条路：锁里先看一眼文件有没有被别人改过（改过就在新的那份上改），在副本上改，写成功了才换上。
        /// 写失败（文件被占着）时内存里不留这次的改动，免得跟着下一次保存别的节一起写进去。
        /// edit 返回 false = 这次不写。always：这几节就算内容没变也通知。返回这次改动让几节变了。
        /// </summary>
        private int Change(Func<JsonObject, bool> edit, IReadOnlyList<string>? always = null, Action? saved = null)
        {
            always ??= Array.Empty<string>();
            var notify = new List<ISectionCache>();
            int count = 0;
            bool wrote = false;
            try
            {
                lock (_sync)
                {
                    notify.AddRange(ReloadLocked(force: true));
                    var next = (JsonObject)_root.DeepClone();
                    if (edit(next))
                    {
                        var old = _root;
                        SaveLocked(next);
                        wrote = true;
                        Tally(old, next);
                        saved?.Invoke();
                        var changed = _sections.Values.Where(s => always.Contains(s.Key) || !JsonNode.DeepEquals(old[s.Key], next[s.Key])).ToList();
                        count = changed.Count;
                        foreach (var s in changed) s.Invalidate();
                        notify.AddRange(changed);
                    }
                }
            }
            finally
            {
                // 通知放在锁外：订阅者可能要去 UI 线程，或者再读别的节
                Notify(notify);
                if (wrote) foreach (string key in always.Where(k => notify.All(s => s.Key != k))) Changed?.Invoke(key);   // 还没人打开过的节
            }
            return count;
        }

        private void Reload(bool force)
        {
            List<ISectionCache> changed;
            lock (_sync) changed = ReloadLocked(force);
            Notify(changed);
        }

        private void Notify(IEnumerable<ISectionCache> sections)
        {
            foreach (var s in sections.Distinct()) { s.Notify(); Changed?.Invoke(s.Key); }
        }

        /// <summary>文件变了就重读（锁里调），返回变了的节：它们的缓存已经作废，通知由调用方到锁外去发。</summary>
        private List<ISectionCache> ReloadLocked(bool force)
        {
            var none = new List<ISectionCache>();
            DateTime stamp;
            try { stamp = File.Exists(_path) ? File.GetLastWriteTimeUtc(_path) : DateTime.MinValue; }
            catch { return none; }
            if (!force && stamp == _stamp) return none;
            try
            {
                string? text = AtomicFile.Read(_path);
                var changed = Swap(text == null ? new JsonObject() : Parse(text));
                _stamp = stamp;
                _lastError = null;
                _unreadable = false;
                _locked = false;
                _loaded = true;
                return changed;
            }
            catch (Exception ex) when (AtomicFile.IsTransient(ex))
            {
                // 不记 _stamp：下次刷新还会再读；读到之前不写盘
                if (!_locked) _log.Write("设置", $"settings.json 暂时读不到，沿用上一份、先不写盘：{ex.Message}");
                _locked = true;
                return none;
            }
            catch (Exception ex)
            {
                JsonObject? backup = null;
                if (!_loaded)
                {
                    try { backup = ReadBackup(); }
                    catch (Exception busy) when (AtomicFile.IsTransient(busy))
                    {
                        // 主文件坏了、备份只是暂时被占着：里面是唯一一份好的。读到它之前一个字都不写，不然存两次就把它盖掉了
                        if (!_locked) _log.Write("设置", $"settings.json 读不懂（{ex.Message}），备份暂时读不到，先按默认的来、先不写盘：{busy.Message}");
                        _locked = true;
                        return none;
                    }
                }
                if (_lastError != ex.Message) _log.Write("设置", $"settings.json 读不懂，{(backup != null ? "先用上一版备份（.bak）" : _loaded ? "沿用上一份" : "也没有能用的备份，先按默认的来")}：{ex.Message}");
                _lastError = ex.Message;
                _stamp = stamp;   // 同一份坏文件不反复重试
                _unreadable = true;
                _locked = false;
                if (backup == null) return none;
                _loaded = true;
                return Swap(backup);
            }
        }

        /// <summary>换成新的一份（锁里调），返回内容变了的节。</summary>
        private List<ISectionCache> Swap(JsonObject next)
        {
            var old = _root;
            var changed = _sections.Values.Where(s => !JsonNode.DeepEquals(old[s.Key], next[s.Key])).ToList();
            Tally(old, next);
            _root = next;
            foreach (var s in changed) s.Invalidate();
            return changed;
        }

        /// <summary>文件在、但是空的，也算读不懂：多半是被清空了，不是没设置过。</summary>
        private static JsonObject Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) throw new JsonException("文件是空的");
            var root = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject
                ?? throw new JsonException("最外层不是对象");
            ValidateKeys(root);
            return root;
        }

        // JsonObject 到第一次遍历才会检查重名，不能等设置生效后再发现。
        internal static void ValidateKeys(JsonNode? root)
        {
            try { CheckKeys(root); }
            catch (ArgumentException ex) { throw new JsonException("设置里有重复的键", ex); }

            static void CheckKeys(JsonNode? node)
            {
                if (node is JsonObject obj)
                    foreach (var item in obj) CheckKeys(item.Value);
                else if (node is JsonArray array)
                    foreach (var child in array) CheckKeys(child);
            }
        }

        /// <summary>上一版备份；没有、也坏了是 null。暂时读不到就抛出去：跟「没有」是两回事。</summary>
        private JsonObject? ReadBackup()
        {
            try { return AtomicFile.Read(_path + ".bak") is string text ? Parse(text) : null; }
            catch (JsonException) { return null; }
        }

        private static void Merge(JsonObject into, JsonObject from)
        {
            foreach (var kv in from.ToList())
            {
                if (kv.Value is JsonObject && into.Any(p => string.Equals(p.Key, kv.Key, StringComparison.OrdinalIgnoreCase) && p.Value is not JsonObject))
                    throw new JsonException($"请先把 settings.json 的「{kv.Key}」组改成对象");
                // 文件里同名不同大小写的键（手改成 QuickMaxPerDay）先去掉：读的时候不挑大小写，留着两个会读到旧的那个
                foreach (var twin in into.Select(x => x.Key).Where(k => k != kv.Key && string.Equals(k, kv.Key, StringComparison.OrdinalIgnoreCase)).ToList())
                {
                    if (kv.Value is JsonObject && into[twin] is JsonObject old && !into.ContainsKey(kv.Key)) into[kv.Key] = old.DeepClone();
                    into.Remove(twin);
                }
                if (kv.Value is JsonObject child && into[kv.Key] is JsonObject existing) Merge(existing, child);
                else into[kv.Key] = kv.Value?.DeepClone();
            }
        }

        /// <summary>删掉「a.b」这条路径上的键（不挑大小写）；路径不在就算了。</summary>
        private static void Remove(JsonObject section, string path)
        {
            var parts = path.Split('.');
            JsonObject? owner = section;
            for (int i = 0; i < parts.Length - 1 && owner != null; i++)
                owner = owner.FirstOrDefault(kv => string.Equals(kv.Key, parts[i], StringComparison.OrdinalIgnoreCase)).Value as JsonObject;
            if (owner == null) return;
            foreach (var k in owner.Select(kv => kv.Key).Where(k => string.Equals(k, parts[^1], StringComparison.OrdinalIgnoreCase)).ToList()) owner.Remove(k);
        }

        internal ILog Log => _log;

        internal interface ISectionCache
        {
            string Key { get; }
            /// <summary>丢掉缓存（在仓库的锁里调，只做这一件事）。</summary>
            void Invalidate();
            /// <summary>通知订阅者（在锁外调）。</summary>
            void Notify();
        }
    }
}
