using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using LolisChat.Kernel.Settings;

namespace LolisChat.Plugin
{
    /// <summary>设置页的卡片和每一行：标题 + 总开关、一句说明、档位、主项、「细调」、「恢复默认」。</summary>
    internal sealed partial class SettingsView
    {
        /// <summary>当前画出来的、跟着文件变的东西（一行、一根档位、一个总开关）。换页时清空。</summary>
        private sealed class Bound
        {
            public ISettingsSource Source;
            public Action Refresh;
        }

        private readonly List<Bound> _bound = new List<Bound>();

        /// <summary>手搭的内容搭失败了几块（自检用）。</summary>
        public int BlockErrors { get; private set; }
        private readonly HashSet<string> _openTune = new HashSet<string>();
        private bool _refreshing;

        private void RefreshSource(ISettingsSource source)
        {
            _refreshing = true;
            try
            {
                foreach (var b in _bound.Where(b => b.Source == source).ToList())
                {
                    try { b.Refresh(); } catch (Exception ex) { LolisChat.Core.Log.Write("设置页：刷新出错 " + ex.Message); }
                }
            }
            finally { _refreshing = false; }
        }

        private FrameworkElement BuildCard(SettingsCard card, SearchHit hit)
        {
            string cardKey = card.Page + "/" + card.Title;
            var hand = SettingsBlocks.For(card.Page, card.Title).ToList();
            var hits = new HashSet<SettingDescriptor>(hit?.Settings ?? Array.Empty<SettingDescriptor>());
            bool showLab = _labOpen || hits.Any(s => s.Level == SettingLevel.Lab);

            var body = new StackPanel();
            // 标题行：标题、¥、总开关
            var head = new DockPanel { LastChildFill = true };
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            titleRow.Children.Add(new TextBlock { Text = card.Title, FontSize = SettingsTheme.BodySize + 1.5, FontWeight = FontWeights.SemiBold, Foreground = SettingsTheme.Text });
            if (card.Costs) titleRow.Children.Add(SettingsTheme.Chip("¥", SettingsTheme.PaleGold, "开启会产生费用（按你的模型 / 绘画价格计算，受预算限制）"));
            var lead = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            var inner = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            // 用不上的整张变淡；还剩一部分的只多写一句（Limits）
            Limit Limited() => card.Switch is (SectionDescriptor ls, SettingDescriptor on) ? Limits.Of(ls.Key, on.Path, Host.Setbacks()) : null;
            string WhyMoot() => card.WhyMoot(sec => _sources.For(sec).Current) ?? (Limited() is { Locks: true } l ? l.Why : null);
            Action look = () => { };   // 总开关、「用不用得上」变了：该淡的淡
            if (card.Switch is (SectionDescriptor swSec, SettingDescriptor sw))
            {
                var src = _sources.For(swSec);
                var toggle = SettingsTheme.Switch(Convert.ToBoolean(sw.GetValue(src.Current)));
                toggle.ToolTip = sw.Hint == null ? sw.Label : sw.Label + "：" + sw.Hint;
                look = () => { toggle.IsEnabled = WhyMoot() == null; inner.Opacity = toggle.IsEnabled && toggle.IsChecked == true ? 1 : 0.5; };
                toggle.Checked += (_, __) => { look(); if (!_refreshing) Commit(src, sw, true); };
                toggle.Unchecked += (_, __) => { look(); if (!_refreshing) Commit(src, sw, false); };
                _bound.Add(new Bound { Source = src, Refresh = () => toggle.IsChecked = Convert.ToBoolean(sw.GetValue(src.Current)) });
                DockPanel.SetDock(toggle, Dock.Right);
                head.Children.Add(toggle);
            }
            var sum = SettingsTheme.Small(card.Summary ?? "");
            if (!card.Fold)
            {
                head.Children.Add(titleRow);
                body.Children.Add(head);
                sum.Margin = new Thickness(0, 3, 60, 0);
                body.Children.Add(sum);
            }
            foreach (var (sec, s) in card.Lead) lead.Children.Add(Row(_sources.For(sec), s, hits.Contains(s)));
            if (lead.Children.Count > 0) { body.Children.Add(lead); inner.Margin = new Thickness(0); }
            body.Children.Add(inner);
            void Look()
            {
                string why = WhyMoot();
                look();
                inner.IsEnabled = why == null;
                sum.Text = why ?? With(card.Summary, Limited());
                sum.Visibility = sum.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            Look();
            foreach (var sec in card.Settings.Select(x => x.section).Distinct()) _bound.Add(new Bound { Source = _sources.For(sec), Refresh = Look });
            if (card.Switch is (SectionDescriptor sws, SettingDescriptor swOn)) OnMode(sws.Key, swOn.Path, Look);

            if (card.Fold) return Folded(card, hit != null, head, titleRow, sum, body, Fill);
            Fill();
            return SettingsTheme.Card(body);

            // 卡里的内容；折着的卡点开才搭
            void Fill()
            {
                foreach (var (sec, preset) in card.Presets) inner.Children.Add(PresetRow(_sources.For(sec), preset));
                foreach (var h in hand.Where(h => h.Where == BlockPlace.Top)) AddBlock(inner, h);
                foreach (var (sec, s) in card.Main.Except(card.Lead)) inner.Children.Add(Row(_sources.For(sec), s, hits.Contains(s)));
                foreach (var h in hand.Where(h => h.Where == BlockPlace.Bottom)) AddBlock(inner, h);

                // 细调（实验室打开时，实验室的项也在这里，字浅一点）
                var tune = card.Tune.ToList();
                var lab = showLab ? card.Lab.ToList() : new List<(SectionDescriptor, SettingDescriptor)>();
                var tuneBlocks = hand.Where(h => h.Where == BlockPlace.Tune).ToList();
                if (tune.Count + lab.Count + tuneBlocks.Count > 0)
                {
                    bool open = _expandAll || _openTune.Contains(cardKey) || hits.Any(s => s.Level != SettingLevel.Main && !s.Switch);
                    var fold = new StackPanel { Margin = new Thickness(0, 4, 0, 0), Visibility = open ? Visibility.Visible : Visibility.Collapsed };
                    bool built = false;
                    void FillTune()
                    {
                        if (built) return;
                        built = true;
                        foreach (var h in tuneBlocks) AddBlock(fold, h);
                        foreach (var (sec, s) in tune) fold.Children.Add(Row(_sources.For(sec), s, hits.Contains(s)));
                        if (lab.Count > 0)
                        {
                            var mark = SettingsTheme.Small("实验室", SettingsTheme.GrayPurple);
                            mark.Margin = new Thickness(0, 10, 0, 2);
                            fold.Children.Add(mark);
                            foreach (var (sec, s) in lab) fold.Children.Add(Row(_sources.For(sec), s, hits.Contains(s), faint: true));
                        }
                    }
                    if (open) FillTune();
                    int n = tune.Count + lab.Count;
                    var toggle = SettingsTheme.LinkButton((open ? "细调 ▾" : "细调 ▸") + (n > 0 ? $"　{n} 项" : ""));
                    toggle.Margin = new Thickness(0, 10, 0, 0);
                    toggle.HorizontalAlignment = HorizontalAlignment.Left;
                    toggle.Click += (_, __) =>
                    {
                        bool show = fold.Visibility != Visibility.Visible;
                        if (show) { FillTune(); _openTune.Add(cardKey); } else _openTune.Remove(cardKey);
                        fold.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                        toggle.Content = (show ? "细调 ▾" : "细调 ▸") + (n > 0 ? $"　{n} 项" : "");
                    };
                    inner.Children.Add(toggle);
                    inner.Children.Add(fold);
                }

                // 恢复默认（不动总开关：关掉的花钱功能不会因为这一下又开起来）
                var resettable = card.Settings.Where(x => !x.setting.Switch && (x.setting.Level != SettingLevel.Lab || showLab)).ToList();
                if (resettable.Count > 0 || _alsoReset.Any(a => a.card == cardKey))
                {
                    var reset = SettingsTheme.LinkButton("恢复默认", SettingsTheme.Faint);
                    reset.ToolTip = "把这张卡片里的项恢复默认值（总开关不变），点错了可以撤销";
                    reset.HorizontalAlignment = HorizontalAlignment.Right;
                    reset.Margin = new Thickness(0, inner.Children.Count > 0 ? 6 : 2, 0, -2);
                    reset.Click += (_, __) => ResetCard(card, resettable);
                    body.Children.Add(reset);
                }
            }
        }

        private void AddBlock(Panel into, SettingsBlocks.Block block)
        {
            try
            {
                var el = block.Build(this);
                if (el == null) return;
                if (el.Margin == default) el.Margin = new Thickness(0, 6, 0, 6);
                into.Children.Add(el);
            }
            catch (Exception ex)
            {
                BlockErrors++;
                LolisChat.Core.Log.Write($"设置页：「{block.Decl.Card}」里的内容搭不出来：{ex}");
                into.Children.Add(SettingsTheme.Small("（这一块出错了：" + ex.Message + "）", SettingsTheme.Bad));
            }
        }

        private void ResetCard(SettingsCard card, List<(SectionDescriptor section, SettingDescriptor setting)> items)
        {
            int changed = items.Count(x => { var src = _sources.For(x.section); return !x.setting.Same(x.setting.GetValue(src.Current), x.setting.GetValue(src.Defaults)); });
            var parts = items.GroupBy(x => _sources.For(x.section)).ToDictionary(g => g.Key, g => g.ToDictionary(x => x.setting.Path, x => (JsonNode)null));
            foreach (var also in _alsoReset.Where(a => a.card == card.Page + "/" + card.Title))
            {
                var (n, values) = also.reset();
                if (n == 0) continue;
                changed += n;
                if (!parts.TryGetValue(also.source, out var into)) parts[also.source] = into = new Dictionary<string, JsonNode>();
                foreach (var (key, value) in values) into[key] = value;
            }
            if (changed == 0) { Toast("「" + card.Title + "」已经是默认值了", undo: false); return; }
            Apply($"「{card.Title}」恢复默认（{changed} 项）", parts.Select(p => (p.Key, p.Value)).ToArray());
        }

        // ---------------- 档位 ----------------

        private FrameworkElement PresetRow(ISettingsSource source, PresetDescriptor preset)
        {
            var holder = new ContentControl { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Focusable = false };
            void Draw()
            {
                int now = preset.Detect(source.Current);
                holder.Content = SettingsTheme.Segments(preset.Levels, now, level =>
                {
                    var values = preset.Keys.ToDictionary(k => k.setting.Path, k => SettingsHistory.ToJson(k.setting, k.values[level - 1]));
                    Apply($"{preset.Label} → {preset.Levels[level - 1]}", (source, values));
                });
            }
            Draw();
            _bound.Add(new Bound { Source = source, Refresh = Draw });
            return LabeledRow(preset.Label, preset.Hint ?? "选择档位会同时调整多项细调，手动修改细调后显示「自定」", holder, false, false, null, null);
        }

        // ---------------- 一行设置 ----------------

        /// <summary>
        /// 一项设置的一行：左边名字（改过的前面一个淡金点，花钱的标 ¥）和说明，右边控件；大段文字和列表放在下一行。
        /// 右键可以单项恢复默认。highlight = 搜索命中，底色淡金。alone = 不在自己那张卡里（概览的快捷）：那张卡用不上时，这一行自己变淡。
        /// </summary>
        private FrameworkElement Row(ISettingsSource source, SettingDescriptor s, bool highlight, bool faint = false, bool alone = false)
        {
            FrameworkElement editor;
            Action pull;
            bool below = s.Kind == SettingKind.Lines || (s.Kind == SettingKind.Text && s.Rows > 1);
            object Now() => s.GetValue(source.Current);

            switch (s.Kind)
            {
                case SettingKind.Bool:
                {
                    var t = SettingsTheme.Switch(Convert.ToBoolean(Now()));
                    t.Checked += (_, __) => { if (!_refreshing) Commit(source, s, true); };
                    t.Unchecked += (_, __) => { if (!_refreshing) Commit(source, s, false); };
                    editor = t;
                    pull = () => t.IsChecked = Convert.ToBoolean(Now());
                    break;
                }
                case SettingKind.Choice when Short(s):
                {
                    var holder = new ContentControl { Focusable = false };
                    void Draw()
                    {
                        int now = s.Options.ToList().FindIndex(o => s.Same(Now(), o.value));
                        holder.Content = SettingsTheme.Segments(s.Options.Select(o => o.label).ToList(), now + 1, n => Commit(source, s, s.Options[n - 1].value));
                    }
                    Draw();
                    editor = holder;
                    pull = Draw;
                    break;
                }
                case SettingKind.Choice:
                {
                    var box = SettingsTheme.Choice();
                    foreach (var (value, label) in s.Options) box.Items.Add(new ComboBoxItem { Content = label, Tag = value });
                    void Select()
                    {
                        string cur = Convert.ToString(Now(), CultureInfo.InvariantCulture) ?? "";
                        box.SelectedItem = box.Items.Cast<ComboBoxItem>().FirstOrDefault(i => string.Equals((string)i.Tag, cur, StringComparison.OrdinalIgnoreCase));
                    }
                    Select();
                    box.SelectionChanged += (_, __) => { if (!_refreshing && box.SelectedItem is ComboBoxItem it) Commit(source, s, it.Tag); };
                    editor = box;
                    pull = Select;
                    break;
                }
                default:
                {
                    bool number = s.Kind == SettingKind.Integer || s.Kind == SettingKind.Number;
                    bool time = s.Format is SettingFormat.Time or SettingFormat.OptionalTime;
                    TextBox tb = below
                        ? SettingsTheme.MultiLine(s.Display(Now()), s.Rows > 0 ? s.Rows : 4)
                        : SettingsTheme.Input(s.Display(Now()), number ? 84 : time ? 76 : 260);
                    if (number) tb.TextAlignment = TextAlignment.Right;
                    string shown = tb.Text;
                    void Save()
                    {
                        if (tb.Text == shown) return;
                        if (!s.TryParse(tb.Text, out var v, out var why))
                        {
                            tb.BorderBrush = SettingsTheme.Bad;
                            Toast($"「{s.Label}」{why}，未保存", undo: false, error: true);
                            return;
                        }
                        tb.BorderBrush = SettingsTheme.InputBorder;
                        Commit(source, s, v);
                        tb.Text = shown = s.Display(Now());
                    }
                    tb.LostKeyboardFocus += (_, __) => Save();
                    if (!below) tb.KeyDown += (_, e) => { if (e.Key == Key.Enter) Save(); else if (e.Key == Key.Escape) { tb.Text = shown; tb.BorderBrush = SettingsTheme.InputBorder; } };
                    pull = () =>
                    {
                        if (tb.IsKeyboardFocusWithin) return;   // 他正在填：不打断
                        tb.Text = shown = s.Display(Now());
                        tb.BorderBrush = SettingsTheme.InputBorder;
                    };
                    if (number && !string.IsNullOrEmpty(s.Unit))
                        editor = new StackPanel { Orientation = Orientation.Horizontal, Children = { tb, new TextBlock { Text = s.Unit, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = SettingsTheme.SubText, FontSize = SettingsTheme.SmallSize } } };
                    else editor = tb;
                    if (number) editor.ToolTip = "范围" + s.RangeText();
                    break;
                }
            }

            object def = s.GetValue(source.Defaults);
            var dot = new Ellipse { Width = 6, Height = 6, Fill = SettingsTheme.PaleGold, Margin = new Thickness(0, 0, 6, 1), VerticalAlignment = VerticalAlignment.Center };
            void Mark()
            {
                bool changed = !s.Same(Now(), def);
                dot.Visibility = changed ? Visibility.Visible : Visibility.Collapsed;
                dot.ToolTip = "已修改 · 默认：" + (s.Display(def) is { Length: > 0 } d ? d : "（空）");
            }
            Mark();
            var row = LabeledRow(s.Label, "", editor, below, faint, s.Costs ? "开启会产生费用" : null, dot);
            var note = (TextBlock)row.Tag;
            void Note()
            {
                var limit = Limits.Of(source.Descriptor.Key, s.Path, Host.Setbacks());
                string why = (alone ? source.Descriptor.WhyMoot(s.Card, source.Current) : null) ?? (limit is { Locks: true } ? limit.Why : null);
                if (s.Order < 0) why = null;
                row.IsEnabled = why == null;
                row.Opacity = why == null ? 1 : 0.5;
                note.Text = why ?? With(s.HintFor(Now()), limit);
                note.Visibility = note.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            Note();
            _bound.Add(new Bound { Source = source, Refresh = () => { pull(); Mark(); Note(); } });
            OnMode(source.Descriptor.Key, s.Path, Note);
            if (highlight) row.Background = SettingsTheme.Hit;
            var menu = new ContextMenu();
            var reset = new MenuItem { Header = "恢复默认（" + (s.Display(def) is { Length: > 0 } d0 ? d0 : "空") + "）" };
            reset.Click += (_, __) => Apply($"{s.Label} 恢复默认", (source, new Dictionary<string, JsonNode> { [s.Path] = null }));
            menu.Items.Add(reset);
            row.ContextMenu = menu;
            return row;
        }

        /// <summary>平常的说明；停了一部分的，下面再写一行为什么。</summary>
        private static string With(string hint, Limit limit) => string.Join("\n", new[] { hint, limit?.Why }.Where(x => !string.IsNullOrEmpty(x)));

        /// <summary>对话模式换了：会跟着停的那些重看一遍（companion 自己那节本来就会刷新）。</summary>
        private void OnMode(string section, string path, Action look)
        {
            if (section != "companion" && Limits.Any(section, path) && _sources.For("companion") is { } mode) _bound.Add(new Bound { Source = mode, Refresh = look });
        }

        /// <summary>几选一的名字都短：一排摆开，一眼看全，不用下拉。</summary>
        private static bool Short(SettingDescriptor s) => s.Options.Count <= 5 && s.Options.Sum(o => o.label.Length) <= 14;

        /// <summary>左名字 + 说明、右控件（below = 控件放到下一行，占满宽）。返回的 Tag 是说明那行字，要跟着变的拿它改。</summary>
        private static Border LabeledRow(string label, string hint, FrameworkElement editor, bool below, bool faint, string costTip, FrameworkElement mark)
        {
            var name = new StackPanel { Orientation = Orientation.Horizontal };
            if (mark != null) name.Children.Add(mark);
            name.Children.Add(new TextBlock { Text = label, FontSize = SettingsTheme.BodySize, Foreground = faint ? SettingsTheme.SubText : SettingsTheme.Text, VerticalAlignment = VerticalAlignment.Center });
            if (costTip != null) name.Children.Add(SettingsTheme.Chip("¥", SettingsTheme.PaleGold, costTip));
            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
            left.Children.Add(name);
            var h = SettingsTheme.Small(hint ?? "", SettingsTheme.Faint);
            h.Margin = new Thickness(0, 1, 0, 0);
            h.Visibility = string.IsNullOrWhiteSpace(hint) ? Visibility.Collapsed : Visibility.Visible;
            left.Children.Add(h);
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(left);
            if (below)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetColumnSpan(editor, 2);
                Grid.SetRow(editor, 1);
                editor.Margin = new Thickness(0, 6, 0, 0);
            }
            else
            {
                Grid.SetColumn(editor, 1);
                editor.VerticalAlignment = VerticalAlignment.Center;
            }
            grid.Children.Add(editor);
            return new Border { Child = grid, Padding = new Thickness(6, 6, 6, 6), Margin = new Thickness(-6, 1, -6, 1), CornerRadius = new CornerRadius(5), Background = Brushes.Transparent, Tag = h };
        }

        /// <summary>手搭的卡里嵌一行普通设置（概览的快捷开关用）：和别的行一样能撤销、跟着文件变。</summary>
        public FrameworkElement RowFor(string section, string path)
        {
            var src = _sources.For(section);
            var s = src?.Descriptor.Find(path);
            return s == null ? SettingsTheme.Small($"（没有 {section}.{path} 这一项）", SettingsTheme.Bad) : Row(src, s, false, alone: true);
        }

        /// <summary>手搭的一行：样子和别的行一样，右边放什么、说明写什么自己定。这几节变了就重看一遍说明；why = 用不上时一句为什么（整行变淡）。</summary>
        public FrameworkElement RowOf(string label, FrameworkElement editor, Func<string> hint, Func<string> why, Action draw, params string[] sections)
        {
            var row = LabeledRow(label, "", editor, false, false, null, null);
            var note = (TextBlock)row.Tag;
            void Look()
            {
                draw?.Invoke();
                string moot = why?.Invoke();
                (row.IsEnabled, row.Opacity) = (moot == null, moot == null ? 1 : 0.5);
                note.Text = moot ?? hint() ?? "";
                note.Visibility = note.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            Look();
            foreach (string s in sections) Watch(s, Look);
            return row;
        }

        public ISettingsSource SourceOf(SectionDescriptor section) => _sources.For(section);
        public ISettingsSource Source(string section) => _sources.For(section);

        /// <summary>手搭的内容改一项设置（比如拉取到绘画模型后挑一个）：和别的行一样能撤销。</summary>
        public void Set(string section, string path, object value)
        {
            var src = _sources.For(section);
            var s = src?.Descriptor.Find(path);
            if (s != null) Commit(src, s, value);
        }

        /// <summary>
        /// 手搭的内容一次写几个键（没有 [Setting] 的也行，比如斜杠指令表）：和别的改动一样记撤销、冒提示。
        /// what 是提示里那句（「新建指令 /晚安」）。返回 null = 存上了；否则是没存上的原因（提示已经冒过）。
        /// </summary>
        public string Write(string section, string what, Dictionary<string, JsonNode> values)
        {
            var src = _sources.For(section);
            return src == null ? $"没有「{section}」这一节设置" : Apply(what, (src, values));
        }

        /// <summary>手搭的内容跟着某一节的文件变（撤销、别处改了）：换页时自动解绑。</summary>
        public void Watch(string section, Action refresh)
        {
            var src = _sources.For(section);
            if (src != null && refresh != null) _bound.Add(new Bound { Source = src, Refresh = refresh });
        }

        /// <summary>单项恢复默认（实验室的参数表用）。</summary>
        public void Reset(string section, string path)
        {
            var src = _sources.For(section);
            if (src == null) return;
            Apply($"{src.Descriptor.Find(path)?.Label ?? path} 恢复默认", (src, new Dictionary<string, JsonNode> { [path] = null }));
        }

        /// <summary>手搭的卡里放一根档位（概览的「省钱档位」用不上，留给以后）。</summary>
        public FrameworkElement PresetFor(string section, string label)
        {
            var src = _sources.For(section);
            var p = src?.Descriptor.Presets.FirstOrDefault(x => x.Label == label);
            return p == null ? null : PresetRow(src, p);
        }
    }
}
