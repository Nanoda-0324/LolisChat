#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LolisChat.Kernel.Settings
{
    /// <summary>
    /// 设置页眼里的「一节设置」：有说明（<see cref="Descriptor"/>），能读当前值，能按路径改几项。
    /// settings.json 里的节就是 <see cref="SettingsSection{T}"/>；别的文件（config.json）由界面层自己实现一个。
    /// </summary>
    public interface ISettingsSource
    {
        SectionDescriptor Descriptor { get; }

        /// <summary>当前值（配置类的对象，没写的项是默认值）。只读，别改它的属性。</summary>
        object Current { get; }

        /// <summary>
        /// 全是默认值的那一份（设置页标「改过」、恢复默认前比对用）。通常就是 new 一个；
        /// 读出来要先整理一遍的文件（config.json 的旧思考开关），默认值也照样整理，不然没改过的项会被当成改过。
        /// </summary>
        object Defaults { get; }

        /// <summary>文件里这一项写的原样（副本）；没写过是 null。撤销时靠它还原。</summary>
        JsonNode? Written(string path);

        /// <summary>按路径改几项，改完写盘、通知；值是 null 的删掉这个键（回到代码默认值）。</summary>
        void Write(IReadOnlyDictionary<string, JsonNode?> values);

        /// <summary>
        /// 这一项在这次开着时写过几回（谁写的都算）。撤销时靠它认出「后来在别处改过又改回了一样的」，光比值看不出来。
        /// 数不了的一直是 0，那就只比值。
        /// </summary>
        long Writes(string path) => 0;

        /// <summary>这一节变了（谁改的都算）。在改动的那个线程上触发。</summary>
        event Action? Changed;

        /// <summary>和别的节住在同一个文件里的，给出那个文件：一次改好几节时合成一次写。自己一个文件的是 null。</summary>
        ISettingsFile? File => null;
    }

    /// <summary>好几节住在一起的一个文件（settings.json）。一次给几节，要么都写进去，要么都没动。</summary>
    public interface ISettingsFile
    {
        void Write(IReadOnlyList<(ISettingsSource source, IReadOnlyDictionary<string, JsonNode?> values)> parts);
    }

    /// <summary>
    /// 设置页的改动记录：每次改动（一项、一根档位、一张卡恢复默认）先记下文件里原来写的样子，再写；
    /// 「撤销」把最近一次改动原样还回去（原来没写的键删掉，还是跟着代码默认值走）；写完以后别处又改过的那几项不动。
    /// 同一个文件里的几节合成一次写：写不进去就一项都没变，也不多出一条记录。
    /// </summary>
    public sealed class SettingsHistory
    {
        private sealed class Entry
        {
            public string What = "";
            /// <summary>写了几个文件就有几份，每份是那几节的改动。</summary>
            public List<List<Part>> Files = new();
            public int Kept;
        }

        /// <summary>一节里改的几项：改之前、写完时各是什么样子，那时各写过几回。</summary>
        private sealed record Part(ISettingsSource Source, IReadOnlyDictionary<string, Mark> Before, Dictionary<string, Mark> After);

        private readonly record struct Mark(JsonNode? Value, long Writes);

        private readonly object _sync = new object();
        private readonly List<Entry> _done = new List<Entry>();
        private bool _undoing;
        private readonly int _keep;

        public SettingsHistory(int keep = 30) { _keep = Math.Max(1, keep); }

        /// <summary>能撤销几步。</summary>
        public int Count { get { lock (_sync) return _done.Count; } }

        /// <summary>最近一次改动是什么（「黏人程度 → 黏人」）；没有是 null。</summary>
        public string? Last { get { lock (_sync) return _done.Count == 0 ? null : _done[^1].What; } }

        /// <summary>改一项：值按这一项的类型转好、夹住上下限再写。</summary>
        public void Set(ISettingsSource source, SettingDescriptor setting, object? value, string? what = null) =>
            Apply(what ?? $"{setting.Label} → {setting.Display(setting.Coerce(value))}", (source, new Dictionary<string, JsonNode?> { [setting.Path] = ToJson(setting, value) }));

        /// <summary>
        /// 一次改动可以跨几节（一张卡里有两节的项）：每节给出要写的键（null = 删掉回默认）。
        /// 先记下原样再写，一个文件写一次。写不进去就抛出去：那个文件里的都没变；前面已经写好的别的文件照样记下，撤销时还原。
        /// </summary>
        public void Apply(string what, params (ISettingsSource source, Dictionary<string, JsonNode?> values)[] parts)
        {
            var entry = new Entry { What = what };
            try
            {
                foreach (var file in parts.Where(p => p.values.Count > 0).GroupBy(p => (object?)p.source.File ?? p.source))
                {
                    var before = file.Select(p => (p.source, now: Now(p.source, p.values.Keys))).ToList();
                    Write(file.Select(p => (p.source, (IReadOnlyDictionary<string, JsonNode?>)p.values)).ToList());
                    entry.Files.Add(before.Select(b => new Part(b.source, b.now, Now(b.source, b.now.Keys))).ToList());
                }
            }
            finally
            {
                if (entry.Files.Count > 0)
                    lock (_sync)
                    {
                        _done.Add(entry);
                        if (_done.Count > _keep) _done.RemoveAt(0);
                    }
            }
        }

        /// <summary>这几项现在文件里写的样子。</summary>
        private static Dictionary<string, Mark> Now(ISettingsSource source, IEnumerable<string> paths) => paths.ToDictionary(k => k, k => new Mark(source.Written(k), source.Writes(k)));

        /// <summary>写同一个文件里的几节。</summary>
        private static void Write(IReadOnlyList<(ISettingsSource source, IReadOnlyDictionary<string, JsonNode?> values)> parts)
        {
            if (parts[0].source.File is ISettingsFile file) file.Write(parts);
            else foreach (var (source, values) in parts) source.Write(values);
        }

        /// <summary>撤销最近一次改动；返回撤销的是什么（后来又改过、没动的有几项也写在里面），没有可撤销的返回 null。</summary>
        public string? Undo()
        {
            Entry? last;
            lock (_sync)
            {
                if (_done.Count == 0 || _undoing) return null;
                last = _done[^1];
                _undoing = true;
            }
            try
            {
                // 还原一个文件就从记录里拿掉一份；中途写失败（文件被占着）抛出去，没还原的那几份和这条记录都留着，再点一次撤销接着还原
                for (int i = last.Files.Count - 1; i >= 0; i--)
                {
                    var back = last.Files[i].Select(p => (p.Source, (IReadOnlyDictionary<string, JsonNode?>)p.Before
                        .Where(kv => Untouched(p.Source, kv.Key, p.After[kv.Key])).ToDictionary(kv => kv.Key, kv => kv.Value.Value))).ToList();
                    int kept = last.Files[i].Sum(p => p.Before.Count) - back.Sum(p => p.Item2.Count);
                    back.RemoveAll(p => p.Item2.Count == 0);
                    if (back.Count > 0) Write(back);
                    foreach (var p in last.Files[i]) Rewound(p, back.Where(b => ReferenceEquals(b.Source, p.Source)).SelectMany(b => b.Item2.Keys).Where(p.Before.ContainsKey));
                    last.Kept += kept;
                    last.Files.RemoveAt(i);
                }
                lock (_sync) _done.Remove(last);
                return last.What + (last.Kept > 0 ? $"（后来改过的 {last.Kept} 项没有变动）" : "");
            }
            finally { lock (_sync) _undoing = false; }
        }

        /// <summary>写完以后别处没再动过这一项。</summary>
        private static bool Untouched(ISettingsSource source, string path, Mark after) =>
            source.Writes(path) == after.Writes && JsonNode.DeepEquals(source.Written(path), after.Value);

        /// <summary>撤销自己也算写了一回：更早的那次改动要是正好接着这一次，把它的回数对上，接着撤销才认得出没被别处动过。</summary>
        private void Rewound(Part undone, IEnumerable<string> paths)
        {
            foreach (string path in paths)
            {
                long before = undone.Before[path].Writes, now = undone.Source.Writes(path);
                Entry[] earlier;
                lock (_sync) earlier = _done.ToArray();
                foreach (var part in earlier.SelectMany(e => e.Files).SelectMany(f => f))
                    if (!ReferenceEquals(part, undone) && ReferenceEquals(part.Source, undone.Source) && part.After.TryGetValue(path, out var after) && after.Writes == before)
                        part.After[path] = after with { Writes = now };
            }
        }

        /// <summary>一项设置的值写进文件时的 JSON（按类型转好、夹住上下限；枚举写成名字）。</summary>
        public static JsonNode? ToJson(SettingDescriptor setting, object? value) =>
            JsonSerializer.SerializeToNode(setting.Coerce(value), setting.ValueType, KernelJson.Settings);
    }
}
