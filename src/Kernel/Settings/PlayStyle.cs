#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace LolisChat.Kernel.Settings
{
    /// <summary>一套玩法：名字和一句说明。</summary>
    public sealed record PlayStyle(string Name, string Hint);

    /// <summary>换一套玩法时要改的一项：给他看的「名字：现在 → 换成」，和真的要写进文件的那几个键。</summary>
    public sealed record PlayStyleChange(ISettingsSource Source, string Label, string From, string To, Dictionary<string, JsonNode?> Values);

    /// <summary>
    /// 几套玩法的对照表：一行管一件事（一项、几项一组、一根档位滑条），每套在这一行各写各的值。
    /// 按行写，所以每套管的是同一批项，来回换不会留下上一套的尾巴；表里没有的项谁都不碰，他自己细调过的留着。
    /// 例外是 <see cref="OffIn{T}"/> 那种只关不开的行：省钱的那套把它关掉，换回别的不替他打开（分不清是上一套关的还是他自己关的），只提一句。
    ///
    /// 写错节、键、档位在建表时就抛出来（CoreTest 里会建一遍）。表本身在插件层（一张表要提到好几个领域），界面拿它列出要改什么、套用、认出现在是哪一套。
    /// </summary>
    public sealed class PlayStyleTable
    {
        private sealed record Row(Type Section, string Label, IReadOnlyList<SettingDescriptor> Settings, PresetDescriptor? Preset, bool OnlyOff, string? Paid,
            IReadOnlyList<IReadOnlyList<object?>?> Targets);   // 每套一份：每一项该是什么（null = 代码默认值）；整份 null = 这一套不管这一行；Paid = 只在选着这个时才改

        private readonly List<Row> _rows = new List<Row>();

        public PlayStyleTable(params PlayStyle[] styles) { Styles = styles; }

        public IReadOnlyList<PlayStyle> Styles { get; }

        /// <summary>表里提到的几节（配置类），界面按它们找来源、听变化。</summary>
        public IEnumerable<Type> Sections => _rows.Select(r => r.Section).Distinct();

        /// <summary>一项：每套各是什么，null = 代码默认值。</summary>
        public PlayStyleTable Value<T>(string path, params object?[] perStyle)
        {
            var s = Find(typeof(T), path);
            return Add(new Row(typeof(T), s.Label, new[] { s }, null, false, null, perStyle.Select(v => (IReadOnlyList<object?>)new[] { v }).ToList()));
        }

        /// <summary>几项合成一行显示（自言自语的三个几率）：每套给一组值，整组写 null = 都用代码默认值。</summary>
        public PlayStyleTable Group<T>(string label, string[] paths, params object[]?[] perStyle)
        {
            var settings = paths.Select(p => Find(typeof(T), p)).ToList();
            if (perStyle.Any(v => v != null && v.Length != paths.Length)) throw new ArgumentException($"「{label}」每组要给 {paths.Length} 个值");
            return Add(new Row(typeof(T), label, settings, null, false, null, perStyle.Select(v => (IReadOnlyList<object?>)(v ?? new object?[paths.Length])).ToList()));
        }

        /// <summary>一根现成的档位滑条：每套在第几档（1 起）。数值只在滑条那边写一份。</summary>
        public PlayStyleTable Level<T>(string preset, params int[] perStyle)
        {
            var p = SettingsCatalog.Describe(typeof(T)).Presets.FirstOrDefault(x => x.Label == preset) ?? throw new ArgumentException($"{typeof(T).Name} 没有「{preset}」这根滑条");
            if (perStyle.Any(lv => lv < 1 || lv > p.Levels.Length)) throw new ArgumentException($"「{preset}」只有 {p.Levels.Length} 档");
            return Add(new Row(typeof(T), p.Label, p.Keys.Select(k => k.setting).ToList(), p, false, null,
                perStyle.Select(lv => (IReadOnlyList<object?>)p.Keys.Select(k => (object?)k.values[lv - 1]).ToList()).ToList()));
        }

        /// <summary>会花钱的一项：叫 style 的那一套把它关掉（开关关上、比例归 0），别的几套不碰。几选一的写上 paid 是哪个要花钱：选着它才换成第一个，选着别的不动。</summary>
        public PlayStyleTable OffIn<T>(string style, string path, string? paid = null)
        {
            if (Styles.All(s => s.Name != style)) throw new ArgumentException($"没有「{style}」这一套");
            var s = Find(typeof(T), path);
            object off = s.Kind switch { SettingKind.Bool => false, SettingKind.Number or SettingKind.Integer => 0.0, SettingKind.Choice when paid != null => s.Options[0].value, _ => throw new ArgumentException($"「{s.Label}」关不了") };
            return Add(new Row(typeof(T), s.Label, new[] { s }, null, true, paid, Styles.Select(x => x.Name == style ? new[] { (object?)off } : null).ToList()));
        }

        private PlayStyleTable Add(Row row)
        {
            if (row.Targets.Count != Styles.Count) throw new ArgumentException($"「{row.Label}」要给每一套各写一个值");
            var twice = _rows.Where(r => r.Section == row.Section).SelectMany(r => r.Settings).Select(s => s.Path).Intersect(row.Settings.Select(s => s.Path)).FirstOrDefault();
            if (twice != null) throw new ArgumentException($"{row.Section.Name}.{twice} 在表里写了两遍");
            _rows.Add(row);
            return this;
        }

        private static SettingDescriptor Find(Type section, string path) =>
            SettingsCatalog.Describe(section).Find(path) ?? throw new ArgumentException($"{section.Name} 没有「{path}」这一项");

        /// <summary>换成第 style 套（0 起）要改哪些；已经一样的不列。空的 = 现在就是这一套。</summary>
        public IReadOnlyList<PlayStyleChange> Changes(int style, Func<Type, ISettingsSource> source)
        {
            var list = new List<PlayStyleChange>();
            foreach (var row in _rows)
            {
                if (row.Targets[style] is not { } wanted) continue;
                var src = source(row.Section);
                object now = src.Current, defaults = src.Defaults;
                if (row.Paid != null && !row.Settings[0].Same(row.Settings[0].GetValue(now), row.Paid)) continue;
                var target = row.Settings.Select((s, i) => s.Coerce(wanted[i] ?? s.GetValue(defaults))).ToList();
                var values = new Dictionary<string, JsonNode?>();
                for (int i = 0; i < row.Settings.Count; i++)
                {
                    var s = row.Settings[i];
                    if (s.Same(s.GetValue(now), target[i])) continue;
                    values[s.Path] = s.Same(target[i], s.GetValue(defaults)) ? null : SettingsHistory.ToJson(s, target[i]);   // 等于默认值就不写死，以后默认改了跟着走
                }
                if (values.Count > 0) list.Add(new PlayStyleChange(src, row.Label, Text(row, row.Settings.Select(s => s.GetValue(now)).ToList()), Text(row, target), values));
            }
            return list;
        }

        /// <summary>现在是第几套（0 起）；哪套都对不上是 -1。</summary>
        public int Current(Func<Type, ISettingsSource> source)
        {
            for (int i = 0; i < Styles.Count; i++) if (Changes(i, source).Count == 0) return i;
            return -1;
        }

        /// <summary>第 style 套不管、现在又关着的那几样会花钱的（换过来以前提一句）。</summary>
        public IReadOnlyList<string> StillOff(int style, Func<Type, ISettingsSource> source) =>
            _rows.Where(r => r.OnlyOff && r.Targets[style] == null && r.Settings[0].Same(r.Settings[0].GetValue(source(r.Section).Current), r.Targets.First(t => t != null)![0]))
                .Select(r => r.Label).ToList();

        private static string Text(Row row, IReadOnlyList<object?> values)
        {
            if (row.Preset == null) return string.Join(" / ", row.Settings.Select((s, i) => s.Display(values[i])));
            for (int lv = 0; lv < row.Preset.Levels.Length; lv++)
                if (row.Settings.Select((s, i) => s.Same(values[i], s.Coerce(row.Preset.Keys[i].values[lv]))).All(x => x)) return row.Preset.Levels[lv];
            return "自定";
        }
    }
}
