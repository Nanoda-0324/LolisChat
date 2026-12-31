#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.Json;

namespace LolisChat.Kernel.Settings
{
    /// <summary>一项设置在界面上用什么控件。</summary>
    public enum SettingKind
    {
        Bool,
        Integer,
        Number,
        Text,
        /// <summary>一行一个的列表（List&lt;string&gt;）。</summary>
        Lines,
        /// <summary>下拉选一个（字符串或枚举）。</summary>
        Choice,
    }

    /// <summary>一项设置的完整说明：从配置类的属性和 [Setting] 读出来，设置页、搜索、默认值、校验都靠它。</summary>
    public sealed class SettingDescriptor
    {
        internal SettingDescriptor(string section, string card, string path, PropertyInfo[] chain, SettingAttribute a, SettingKind kind, object? defaultValue, IReadOnlyList<(string value, string label)> options)
        {
            Section = section;
            Card = card;
            Path = path;
            _chain = chain;
            Label = a.Label;
            Hint = a.Hint;
            _notes = a.Notes?.Split('|') ?? Array.Empty<string>();
            Level = a.Level;
            Unit = a.Unit ?? Percent(a, defaultValue);
            Min = a.Min;
            Max = a.Max;
            Rows = a.Rows;
            Keywords = a.Keywords;
            Costs = a.Costs;
            Order = a.Order;
            Switch = a.Switch;
            Format = a.Format;
            Kind = kind;
            DefaultValue = defaultValue;
            Options = options;
        }

        private readonly PropertyInfo[] _chain;
        private readonly string[] _notes;

        /// <summary>所在的节（settings.json 里的键）。</summary>
        public string Section { get; }
        /// <summary>放在哪张卡上。</summary>
        public string Card { get; }
        /// <summary>节里的键名，嵌套用点分（「drive.threshold」）。</summary>
        public string Path { get; }
        public string Label { get; }
        public string? Hint { get; }
        /// <summary>名字下面写哪一句：选项各有说明的按现在选着的那个，别的就是 <see cref="Hint"/>。</summary>
        public string? HintFor(object? value)
        {
            if (_notes.Length == 0) return Hint;
            for (int i = 0; i < Options.Count; i++) if (Same(value, Options[i].value)) return _notes[i].Trim();
            return Hint;
        }
        public SettingLevel Level { get; }
        public string? Unit { get; }
        public double Min { get; }
        public double Max { get; }
        public int Rows { get; }
        public string? Keywords { get; }
        public bool Costs { get; }
        public int Order { get; }
        /// <summary>卡片的总开关（标题右边那个）。</summary>
        public bool Switch { get; }
        public SettingFormat Format { get; }
        public SettingKind Kind { get; }
        /// <summary>代码里的默认值（新建一个配置对象时的值）。</summary>
        public object? DefaultValue { get; }
        /// <summary>下拉选项（值，显示）。</summary>
        public IReadOnlyList<(string value, string label)> Options { get; }
        public Type ValueType => _chain[_chain.Length - 1].PropertyType;
        /// <summary>属性名点分（「Drive.Threshold」）：不按驼峰写键名的文件（config.json）用它。</summary>
        public string PropertyPath => string.Join(".", _chain.Select(p => p.Name));

        /// <summary>
        /// 设置页上填的一段文字能不能存成这一项：数字要是数字、时刻要写成 23:00……
        /// 能存就给出转好的值（数值超出上下限的夹住）；不能存给出一句为什么。
        /// </summary>
        public bool TryParse(string? text, out object? value, out string? error)
        {
            text ??= "";
            if (Kind != SettingKind.Lines) text = text.Trim();
            value = null;
            error = null;
            switch (Kind)
            {
                case SettingKind.Integer:
                case SettingKind.Number:
                    if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) || double.IsNaN(d) || double.IsInfinity(d))
                    {
                        error = "要填数字" + RangeText();
                        return false;
                    }
                    value = Coerce(d);
                    return true;
                case SettingKind.Lines:
                    value = Coerce(text);
                    return true;
                case SettingKind.Bool:
                    if (!bool.TryParse(text, out bool b)) { error = "要填 true 或 false"; return false; }
                    value = b;
                    return true;
                case SettingKind.Choice:
                    var hit = Options.FirstOrDefault(o => string.Equals(o.value, text, StringComparison.OrdinalIgnoreCase) || o.label == text);
                    if (hit.value == null && ValueType.IsEnum && Enum.GetNames(ValueType).Any(n => string.Equals(n, text, StringComparison.OrdinalIgnoreCase))) hit = (text, text);
                    if (hit.value == null) { error = "只能选：" + string.Join("、", Options.Select(o => o.label)); return false; }
                    value = Coerce(hit.value);
                    return true;
                default:
                    if ((Format == SettingFormat.Time || (Format == SettingFormat.OptionalTime && text.Length > 0))
                        && !TimeSpan.TryParseExact(text, @"h\:mm", CultureInfo.InvariantCulture, out _))
                    {
                        error = Format == SettingFormat.Time ? "请按 23:00 这样的格式填写" : "请按 23:00 这样的格式填写，也可以不填";
                        return false;
                    }
                    value = text;
                    return true;
            }
        }

        /// <summary>0～1 的比例没写单位：在框旁边拿默认值举个例子，免得有人把「四成」填成 4。</summary>
        private static string? Percent(SettingAttribute a, object? defaultValue)
        {
            if (!(a.Min >= 0 && a.Max <= 1)) return null;   // 没写上下限是 NaN，比不出真来
            double d = Convert.ToDouble(defaultValue ?? 0.0, CultureInfo.InvariantCulture) is > 0 and var x ? x : 0.3;
            return $"（{d.ToString("0.##", CultureInfo.InvariantCulture)} 就是 {(d * 100).ToString("0.#", CultureInfo.InvariantCulture)}%）";
        }

        /// <summary>「（15～1440）」这样的范围说明；没有上下限是空串。</summary>
        public string RangeText()
        {
            bool lo = !double.IsNaN(Min), hi = !double.IsNaN(Max);
            if (lo && hi) return $"（{Min.ToString(CultureInfo.InvariantCulture)}～{Max.ToString(CultureInfo.InvariantCulture)}）";
            if (lo) return $"（不小于 {Min.ToString(CultureInfo.InvariantCulture)}）";
            if (hi) return $"（不大于 {Max.ToString(CultureInfo.InvariantCulture)}）";
            return "";
        }

        /// <summary>一个值在界面上怎么写（列表一行一个，下拉写显示名）。</summary>
        public string Display(object? value)
        {
            if (value == null) return "";
            if (value is bool b) return b ? "开" : "关";
            if (Kind == SettingKind.Choice)
            {
                string raw = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
                var o = Options.FirstOrDefault(x => string.Equals(x.value, raw, StringComparison.OrdinalIgnoreCase));
                return o.label ?? raw;
            }
            if (value is IEnumerable<string> list) return string.Join("\n", list);
            if (value is double d) return d.ToString("0.####", CultureInfo.InvariantCulture);
            if (value is float f) return f.ToString("0.####", CultureInfo.InvariantCulture);
            return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        }

        /// <summary>两个值算不算一样（列表逐项比，数字差一点点不算）。</summary>
        public bool Same(object? a, object? b)
        {
            if (a is IEnumerable<string> la && b is IEnumerable<string> lb) return la.SequenceEqual(lb);
            if (a == null || b == null) return a == null && b == null;
            if (Kind == SettingKind.Integer || Kind == SettingKind.Number)
                return Math.Abs(Convert.ToDouble(a, CultureInfo.InvariantCulture) - Convert.ToDouble(b, CultureInfo.InvariantCulture)) < 1e-9;
            if (Kind == SettingKind.Choice) return string.Equals(Convert.ToString(a, CultureInfo.InvariantCulture), Convert.ToString(b, CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);
            return Equals(a, b);
        }

        /// <summary>从配置对象上读这一项的当前值。</summary>
        public object? GetValue(object root)
        {
            object? o = root;
            foreach (var p in _chain) { if (o == null) return null; o = p.GetValue(o); }
            return o;
        }

        /// <summary>往配置对象上写这一项（会按类型转换、按上下限夹住）。</summary>
        public void SetValue(object root, object? value)
        {
            object? owner = root;
            for (int i = 0; i < _chain.Length - 1; i++) owner = _chain[i].GetValue(owner!) ?? throw new InvalidOperationException($"「{Path}」的上一级是空的");
            _chain[_chain.Length - 1].SetValue(owner, Coerce(value));
        }

        /// <summary>按这一项的类型把值转过来；数值按上下限夹住。</summary>
        public object? Coerce(object? value)
        {
            var t = ValueType;
            if (value == null) return t.IsValueType ? Activator.CreateInstance(t) : null;
            if (value is JsonElement je) value = FromJson(je, t);
            if (t == typeof(bool)) return Convert.ToBoolean(value, CultureInfo.InvariantCulture);
            if (t == typeof(int)) return (int)Math.Round(Clamp(Convert.ToDouble(value, CultureInfo.InvariantCulture)));
            if (t == typeof(long)) return (long)Math.Round(Clamp(Convert.ToDouble(value, CultureInfo.InvariantCulture)));
            if (t == typeof(double)) return Clamp(Convert.ToDouble(value, CultureInfo.InvariantCulture));
            if (t == typeof(float)) return (float)Clamp(Convert.ToDouble(value, CultureInfo.InvariantCulture));
            if (t == typeof(string)) return Convert.ToString(value, CultureInfo.InvariantCulture);
            if (t.IsEnum) return value is string s ? Enum.Parse(t, s, ignoreCase: true) : Enum.ToObject(t, Convert.ToInt32(value, CultureInfo.InvariantCulture));
            if (t == typeof(List<string>) || t == typeof(string[]))
            {
                var lines = value is string text ? text.Replace("\r", "").Split('\n') : value as IEnumerable<string>;
                if (lines == null) return value;
                var list = lines.Where(x => !string.IsNullOrWhiteSpace(x))
                    .Select(x => Format == SettingFormat.VerbatimLines ? x : x.Trim()).ToList();
                return t == typeof(string[]) ? list.ToArray() : list;
            }
            return value;
        }

        /// <summary>数值是不是超出了上下限。</summary>
        public bool OutOfRange(double v) => (!double.IsNaN(Min) && v < Min) || (!double.IsNaN(Max) && v > Max);

        private double Clamp(double v)
        {
            if (!double.IsNaN(Min) && v < Min) v = Min;
            if (!double.IsNaN(Max) && v > Max) v = Max;
            return v;
        }

        private static object? FromJson(JsonElement je, Type t) => je.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => je.GetDouble(),
            JsonValueKind.String => je.GetString(),
            JsonValueKind.Array => je.EnumerateArray().Select(x => x.ToString()).ToList(),
            _ => null,
        };
    }

    /// <summary>一根档位滑条。</summary>
    public sealed class PresetDescriptor
    {
        internal PresetDescriptor(string card, string label, string? hint, int order, string[] levels, IReadOnlyList<(SettingDescriptor setting, double[] values)> keys)
        {
            Card = card;
            Label = label;
            Hint = hint;
            Order = order;
            Levels = levels;
            Keys = keys;
        }

        /// <summary>放在哪张卡上。</summary>
        public string Card { get; }
        public string Label { get; }
        public string? Hint { get; }
        public int Order { get; }
        /// <summary>每档的名字（「很少」「少」「适中」……）。</summary>
        public string[] Levels { get; }
        /// <summary>这根滑条管哪几项，以及每档对应的值。</summary>
        public IReadOnlyList<(SettingDescriptor setting, double[] values)> Keys { get; }

        /// <summary>按当前值认出是第几档（1 起）；跟哪档都对不上返回 0（「自定」）。</summary>
        public int Detect(object root)
        {
            for (int lv = 0; lv < Levels.Length; lv++)
                if (Keys.All(k => Math.Abs(Convert.ToDouble(k.setting.GetValue(root) ?? 0, CultureInfo.InvariantCulture) - k.values[lv]) < 1e-6)) return lv + 1;
            return 0;
        }

        /// <summary>把第 level 档（1 起）的值写进配置对象。</summary>
        public void Apply(object root, int level)
        {
            if (level < 1 || level > Levels.Length) throw new ArgumentOutOfRangeException(nameof(level));
            foreach (var (setting, values) in Keys) setting.SetValue(root, values[level - 1]);
        }
    }

    /// <summary>一节设置（一个配置类）：在哪页哪张卡、有哪些项和档位。</summary>
    public sealed class SectionDescriptor
    {
        internal SectionDescriptor(Type type, SettingsSectionAttribute a, IReadOnlyList<SettingDescriptor> settings, IReadOnlyList<PresetDescriptor> presets, IReadOnlyList<(string card, string? summary, string page, double order, bool fold)> cards,
            IReadOnlyDictionary<string, (SettingDescriptor on, object? value, string why)> moot)
        {
            Cards = cards;
            Type = type;
            Key = a.Key;
            Page = a.Page;
            Card = a.Card;
            Summary = a.Summary;
            Order = a.Order;
            Settings = settings;
            Presets = presets;
            _moot = moot;
        }

        private readonly IReadOnlyDictionary<string, (SettingDescriptor on, object? value, string why)> _moot;

        /// <summary>这张卡这会儿用不用得上（见 <see cref="SettingCardAttribute.When"/>）：用得上是 null，用不上是一句为什么。</summary>
        /// <param name="root">现在的配置对象。</param>
        public string? WhyMoot(string card, object root) =>
            _moot.TryGetValue(card, out var m) && !m.on.Same(m.on.GetValue(root), m.value) ? m.why : null;

        public Type Type { get; }
        public string Key { get; }
        public string Page { get; }
        public string Card { get; }
        public string? Summary { get; }
        public double Order { get; }
        public IReadOnlyList<SettingDescriptor> Settings { get; }
        public IReadOnlyList<PresetDescriptor> Presets { get; }
        /// <summary>
        /// 这一节占了哪几张卡（第一张是节自己的，后面是各组的），带每张卡的一句说明、所在的页、在页里的顺序
        /// （[SettingCard] 可以把卡放到别的页、指定顺序；没指定顺序是 NaN，紧跟着这一节）。
        /// </summary>
        public IReadOnlyList<(string card, string? summary, string page, double order, bool fold)> Cards { get; }

        /// <summary>某张卡在哪一页。</summary>
        public string PageOf(string card) => Cards.FirstOrDefault(c => c.card == card).page ?? Page;

        public SettingDescriptor? Find(string path) => Settings.FirstOrDefault(s => string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 从配置类读出设置说明（反射，结果缓存）。配置类的要求：有无参构造、属性可读写、标了 [SettingsSection]。
    /// 写错了（档位里的键不存在、档位数和值的个数对不上）会直接抛异常——这种错要在测试里就暴露，不能等到用户打开设置页。
    /// </summary>
    public static class SettingsCatalog
    {
        private static readonly ConcurrentDictionary<Type, SectionDescriptor> Cache = new ConcurrentDictionary<Type, SectionDescriptor>();

        public static SectionDescriptor Describe(Type type) => Cache.GetOrAdd(type, Build);

        public static SectionDescriptor Describe<T>() where T : class, new() => Describe(typeof(T));

        /// <summary>JSON 键名：属性名的 camelCase（和 settings.json 里写的一样）。</summary>
        public static string JsonName(string propertyName) => JsonNamingPolicy.CamelCase.ConvertName(propertyName);

        private static SectionDescriptor Build(Type type)
        {
            var sec = type.GetCustomAttribute<SettingsSectionAttribute>() ?? throw new InvalidOperationException($"{type.Name} 没标 [SettingsSection]");
            object sample = Activator.CreateInstance(type) ?? throw new InvalidOperationException($"{type.Name} 没有无参构造");
            var found = new List<SettingDescriptor>();
            var named = new List<(string card, string? summary)> { (sec.Card, sec.Summary) };
            Collect(type, sample, sec.Key, sec.Card, "", Array.Empty<PropertyInfo>(), found, named);
            // 属性级的卡没写说明的，用类上 [SettingCard] 给的；[SettingCard] 写了页的，卡放到那一页
            var cardNotes = type.GetCustomAttributes<SettingCardAttribute>().ToDictionary(c => c.Card);
            var cards = named.Select(c =>
            {
                cardNotes.TryGetValue(c.card, out var note);
                string page = string.IsNullOrWhiteSpace(note?.Page) ? sec.Page : note!.Page!;
                return (c.card, c.summary ?? note?.Summary, page, note?.Order ?? double.NaN, note?.Fold == true);
            }).ToList();
            // 按 Order 排，没写 Order 的保持声明顺序（稳定排序）
            var settings = found.Select((s, i) => (s, i)).OrderBy(x => x.s.Order).ThenBy(x => x.i).Select(x => x.s).ToList();
            var presets = type.GetCustomAttributes<SettingPresetAttribute>().Select(p => BuildPreset(type, sec.Card, p, settings)).OrderBy(p => p.Order).ToList();
            var moot = cardNotes.Values.Where(c => c.When != null).ToDictionary(c => c.Card, c =>
            {
                var kv = c.When!.Split('=', 2);
                var on = settings.FirstOrDefault(s => s.Path == kv[0].Trim()) ?? throw new InvalidOperationException($"{type.Name} 的卡「{c.Card}」写的 When 里没有「{kv[0].Trim()}」这一项");
                if (!on.TryParse(kv[^1], out var value, out var why)) throw new InvalidOperationException($"{type.Name} 的卡「{c.Card}」写的 When：{why}");
                return (on, value, c.Otherwise ?? "现在不生效");
            });
            return new SectionDescriptor(type, sec, settings, presets, cards, moot);
        }

        private static void Collect(Type type, object? sample, string section, string card, string prefix, PropertyInfo[] chain, List<SettingDescriptor> into, List<(string card, string? summary)> cards)
        {
            foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance).OrderBy(p => p.MetadataToken))
            {
                var path = prefix + JsonName(p.Name);
                var next = chain.Append(p).ToArray();
                var group = p.GetCustomAttribute<SettingGroupAttribute>();
                if (group != null)
                {
                    string groupCard = string.IsNullOrWhiteSpace(group.Card) ? card : group.Card!;
                    if (!cards.Any(c => c.card == groupCard)) cards.Add((groupCard, group.Summary));
                    Collect(p.PropertyType, sample == null ? null : p.GetValue(sample), section, groupCard, path + ".", next, into, cards);
                    continue;
                }
                var a = p.GetCustomAttribute<SettingAttribute>();
                if (a == null) continue;
                if (!p.CanRead || !p.CanWrite) throw new InvalidOperationException($"{type.Name}.{p.Name} 要能读能写");
                var options = ParseOptions(a.Options, p.PropertyType);
                var kind = KindOf(p.PropertyType, options.Count > 0);
                if (a.Notes != null && a.Notes.Split('|').Length != options.Count) throw new InvalidOperationException($"{type.Name}.{p.Name} 的 Notes 和选项对不上数");
                string ownCard = string.IsNullOrWhiteSpace(a.Card) ? card : a.Card!;
                if (!cards.Any(c => c.card == ownCard)) cards.Add((ownCard, null));
                into.Add(new SettingDescriptor(section, ownCard, path, next, a, kind, sample == null ? null : p.GetValue(sample), options));
            }
        }

        private static SettingKind KindOf(Type t, bool hasOptions)
        {
            if (hasOptions || t.IsEnum) return SettingKind.Choice;
            if (t == typeof(bool)) return SettingKind.Bool;
            if (t == typeof(int) || t == typeof(long)) return SettingKind.Integer;
            if (t == typeof(double) || t == typeof(float) || t == typeof(decimal)) return SettingKind.Number;
            if (t == typeof(List<string>) || t == typeof(string[])) return SettingKind.Lines;
            if (t == typeof(string)) return SettingKind.Text;
            throw new InvalidOperationException($"设置项不支持类型 {t.Name}");
        }

        private static IReadOnlyList<(string, string)> ParseOptions(string? spec, Type t)
        {
            if (!string.IsNullOrWhiteSpace(spec))
                return spec.Split('|').Select(x => x.Split('=', 2)).Select(x => (x[0].Trim(), x.Length > 1 ? x[1].Trim() : x[0].Trim())).ToList();
            if (t.IsEnum) return Enum.GetNames(t).Select(n => (n, n)).ToList();
            return Array.Empty<(string, string)>();
        }

        private static PresetDescriptor BuildPreset(Type type, string sectionCard, SettingPresetAttribute p, List<SettingDescriptor> settings)
        {
            var levels = p.Levels.Split('|').Select(x => x.Trim()).ToArray();
            var keys = new List<(SettingDescriptor, double[])>();
            foreach (var part in p.Values.Split(';').Select(x => x.Trim()).Where(x => x.Length > 0))
            {
                var kv = part.Split('=', 2);
                var setting = settings.FirstOrDefault(s => s.Path == kv[0].Trim())
                    ?? throw new InvalidOperationException($"{type.Name} 的档位「{p.Label}」里有不存在的设置项「{kv[0].Trim()}」");
                var values = kv[1].Split(',').Select(v => double.Parse(v.Trim(), CultureInfo.InvariantCulture)).ToArray();
                if (values.Length != levels.Length)
                    throw new InvalidOperationException($"{type.Name} 的档位「{p.Label}」：「{setting.Path}」给了 {values.Length} 个值，档位有 {levels.Length} 档");
                keys.Add((setting, values));
            }
            return new PresetDescriptor(string.IsNullOrWhiteSpace(p.Card) ? sectionCard : p.Card!, p.Label, p.Hint, p.Order, levels, keys);
        }
    }
}
