#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using LolisChat.Kernel.Budget;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 分时段设置里的一份档案。平时一行：名字、时段、改了什么、上移下移、开关。
    /// 点开是名字和时段；每一项的值再收在「细调」里（<see cref="HoursTable"/>），点开才搭。
    /// </summary>
    internal sealed class HoursProfileRow
    {
        /// <summary>展开着的档案、展开着细调的档案：这次开着 VPet 期间记着，换页回来还是原样。</summary>
        private static readonly HashSet<string> _open = new HashSet<string>(StringComparer.Ordinal), _tuned = new HashSet<string>(StringComparer.Ordinal);

        public static void Open(string id) => _open.Add(id);

        private readonly SettingsView _v;
        private readonly string _id;
        private readonly Func<HourProfile?> _read;
        private readonly Action<string, Action<List<HourProfile>>> _save;

        private readonly TextBlock _name = SettingsTheme.Body(""), _when = SettingsTheme.Small("", SettingsTheme.SubText), _brief = SettingsTheme.Small("", SettingsTheme.Faint);
        private readonly TextBlock _behind = SettingsTheme.Small("", SettingsTheme.Darken(SettingsTheme.PaleGold, 0.75));
        private readonly ToggleButton _on = SettingsTheme.Switch(false);
        private readonly Button _up, _down;
        private readonly RotateTransform _turn = new RotateTransform();
        private readonly StackPanel _body = new StackPanel { Margin = new Thickness(21, 8, 0, 2) };

        // 点开以后才有
        private TextBox? _title;
        private readonly StackPanel _spans = new StackPanel();
        private readonly List<SpanRow> _rows = new List<SpanRow>();
        private readonly TextBlock _hint = SettingsTheme.Small("", SettingsTheme.Faint);
        private Button? _more, _again;
        private HoursTable? _table;

        public Border Root { get; }

        public HoursProfileRow(SettingsView v, string id, Func<HourProfile?> read, Action<string, Action<List<HourProfile>>> save)
        {
            (_v, _id, _read, _save) = (v, id, read, save);
            _name.FontWeight = FontWeights.SemiBold;
            foreach (var t in new[] { _name, _when, _brief }) { t.TextWrapping = TextWrapping.NoWrap; t.TextTrimming = TextTrimming.CharacterEllipsis; }
            _when.Margin = _brief.Margin = _behind.Margin = new Thickness(0, 2, 0, 0);
            _up = Move("上移", "M0,4.5 L4.5,0 L9,4.5", -1);
            _down = Move("下移", "M0,0 L4.5,4.5 L9,0", 1);
            _on.Margin = new Thickness(10, 0, 0, 0);
            _on.Click += (_, _) => Change(_on.IsChecked == true ? "开启" : "关闭", p => p.Enabled = _on.IsChecked == true);

            var arrow = Chevron("M0,0 L4.5,4.5 L9,0");
            (arrow.RenderTransform, arrow.RenderTransformOrigin, arrow.Margin) = (_turn, new Point(0.5, 0.5), new Thickness(0, 0, 12, 0));
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), Children = { _up, _down, _on }, Background = Brushes.Transparent, Cursor = Cursors.Arrow };
            right.MouseLeftButtonUp += (_, e) => e.Handled = true;   // 点到变灰的箭头、按钮之间的空处：不当成展开
            var head = new DockPanel { Background = Brushes.Transparent, Cursor = Cursors.Hand };
            DockPanel.SetDock(right, Dock.Right);
            DockPanel.SetDock(arrow, Dock.Left);
            foreach (var x in new FrameworkElement[] { right, arrow, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _name, _when, _brief, _behind } } }) head.Children.Add(x);
            head.MouseLeftButtonUp += (_, _) => Unfold(_body.Visibility != Visibility.Visible);
            Root = new Border { BorderThickness = new Thickness(1), BorderBrush = SettingsTheme.CardBorder, CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 12, 10), Margin = new Thickness(0, 4, 0, 4), Child = new StackPanel { Children = { head, _body } } };
            Unfold(v.ExpandsAll || _open.Contains(id));
        }

        public void Show(HourProfile p, bool first, bool last, string? behind)
        {
            _name.Text = p.Name;
            _when.Text = p.When();
            _brief.Text = p.Brief();
            _when.ToolTip = _when.Text;
            _behind.Text = behind == null ? "" : $"重叠部分以「{behind}」为准";
            _behind.Visibility = behind == null ? Visibility.Collapsed : Visibility.Visible;
            _on.IsChecked = p.Enabled;
            foreach (var t in new[] { _name, _when, _brief }) t.Opacity = p.Enabled ? 1 : 0.6;
            foreach (var (b, on) in new[] { (_up, !first), (_down, !last) }) { b.IsEnabled = on; b.Opacity = on ? 1 : 0.3; }
            Fill();
        }

        // ---------------- 展开 ----------------

        private void Unfold(bool open)
        {
            if (open) { if (!_v.ExpandsAll) _open.Add(_id); } else _open.Remove(_id);
            if (open && _body.Children.Count == 0) Build();
            _body.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            _turn.Angle = open ? 0 : -90;
            Fill();
        }

        private void Build()
        {
            _title = SettingsTheme.Input("", 200);
            _title.MaxLength = HourProfile.MostName;
            _title.HorizontalAlignment = HorizontalAlignment.Left;
            _title.LostKeyboardFocus += (_, _) => Rename();
            _title.KeyDown += (_, e) => { if (e.Key == Key.Enter) Rename(); else if (e.Key == Key.Escape) _title.Text = _read()?.Name ?? ""; };
            _more = SettingsTheme.Button("添加时段");
            _more.Click += (_, _) => { if (_read()?.Another() is { } one) Spans($"添加时段 {one.Words()}", s => s.Add(one)); };

            bool shipped = _read()?.Shipped() != null;
            _again = SettingsTheme.LinkButton(shipped ? "恢复预设" : "删除档案", SettingsTheme.Faint);
            _again.HorizontalAlignment = HorizontalAlignment.Right;
            _again.ToolTip = shipped ? "名称、时段与各项设置恢复为预设值，启用状态与顺序不变" : null;
            _again.Click += (_, _) =>
            {
                if (_read() is not { } p) return;
                _save((shipped ? "恢复预设：" : "删除档案：") + p.Name, all =>
                {
                    int i = all.FindIndex(x => x.Id == _id);
                    if (i < 0) return;
                    if (p.Shipped() is { } fresh) { fresh.Enabled = p.Enabled; all[i] = fresh; } else all.RemoveAt(i);
                });
            };

            var holder = new StackPanel();
            var fold = SettingsTheme.LinkButton("");
            fold.HorizontalAlignment = HorizontalAlignment.Left;
            fold.Margin = new Thickness(0, 10, 0, 0);
            void Tune(bool open)
            {
                if (open) { if (!_v.ExpandsAll) _tuned.Add(_id); } else _tuned.Remove(_id);
                if (open && _table == null) holder.Children.Add((_table = new HoursTable(_v, () => _read() ?? new HourProfile(), Change)).Root);
                holder.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                fold.Content = $"细调 {(open ? "▾" : "▸")}　{HoursTable.Items} 项";
            }
            fold.Click += (_, _) => Tune(holder.Visibility != Visibility.Visible);
            Tune(_v.ExpandsAll || _tuned.Contains(_id));

            var spans = HoursTable.Heading("时段");
            spans.Margin = new Thickness(0, 12, 0, 4);
            foreach (var x in new FrameworkElement[]
            {
                HoursTable.Heading("名称"), _title, spans, _spans, _hint, new WrapPanel { Margin = new Thickness(0, 6, 0, 0), Children = { _more } }, fold, holder, _again,
            }) _body.Children.Add(x);
        }

        /// <summary>里面的内容换成现在的值；没点开过就没有要换的。</summary>
        private void Fill()
        {
            if (_title == null || _read() is not { } p) return;
            if (!_title.IsKeyboardFocusWithin) _title.Text = p.Name;
            if (_rows.Count != p.Spans.Count)
            {
                _rows.Clear();
                _spans.Children.Clear();
                for (int i = 0; i < p.Spans.Count; i++) { _rows.Add(new SpanRow(this, i)); _spans.Children.Add(_rows[i].Root); }
            }
            for (int i = 0; i < _rows.Count; i++) _rows[i].Show(p.Spans[i]);
            bool peak = _id == HourProfile.PeakId && p.Spans.Count == 2 && p.When() == HourProfile.PeakHours().When();
            _hint.Text = p.Spans.Count == 0 ? "尚未添加时段，该档案不生效" : peak ? "默认为 DeepSeek 的高峰计价时段，以本机时间为准" : "以本机时间为准";
            _more!.IsEnabled = p.Spans.Count < HourProfile.MostSpans;
            _again!.Visibility = p.Shipped() is { } fresh && fresh.Same(p) ? Visibility.Collapsed : Visibility.Visible;
            _table?.Draw();
        }

        // ---------------- 存 ----------------

        private void Change(string what, Action<HourProfile> change) =>
            _save($"{_read()?.Name}：{what}", all => { if (all.FirstOrDefault(p => p.Id == _id) is { } mine) change(mine); });

        private void Spans(string what, Action<List<HourSpan>> change) => Change(what, p => change(p.Spans));

        private void Rename()
        {
            if (_read() is not { } p || _title == null) return;
            string? name = HourProfile.Named(_title.Text);
            if (name == p.Name) { _title.Text = name; return; }
            string? wrong = name == null ? "档案名称不能为空" : _v.Host.Settings.Hours.Value.Profiles.Any(x => x.Id != _id && x.Name == name) ? "已存在同名档案" : null;
            if (wrong != null) { _v.Toast(wrong + "，未保存", undo: false, error: true); _title.Text = p.Name; return; }
            _save($"「{p.Name}」更名为「{name}」", all => { if (all.FirstOrDefault(x => x.Id == _id) is { } mine) mine.Name = name!; });
        }

        // ---------------- 小零件 ----------------

        private static Path Chevron(string shape) => new Path
        {
            Data = Geometry.Parse(shape), Stroke = SettingsTheme.SubText, StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
        };

        private Button Move(string name, string shape, int step)
        {
            var b = SettingsTheme.LinkButton("");
            b.Content = new Border { Width = 24, Height = 24, Background = Brushes.Transparent, Child = Chevron(shape) };   // 箭头周围也点得到
            b.ToolTip = name;
            System.Windows.Automation.AutomationProperties.SetName(b, name);
            b.Click += (_, _) => _save($"{_read()?.Name}：{name}", all =>
            {
                int i = all.FindIndex(p => p.Id == _id), to = i + step;
                if (i >= 0 && to >= 0 && to < all.Count) (all[i], all[to]) = (all[to], all[i]);
            });
            return b;
        }

        private static void Say(TextBlock at, string? text)
        {
            at.Text = text ?? "";
            at.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>一段：哪几天、几点到几点、删除。</summary>
        private sealed class SpanRow
        {
            private readonly HoursProfileRow _at;
            private readonly int _index;
            private readonly ComboBox _days = SettingsTheme.Choice(118);
            private readonly TextBox _from = SettingsTheme.Input("", 58), _to = SettingsTheme.Input("", 58);
            private readonly TextBlock _next = SettingsTheme.Small("", SettingsTheme.Faint), _wrong = SettingsTheme.Small("", SettingsTheme.Bad);
            private HourSpan _shown = new HourSpan();
            private bool _filling;

            public StackPanel Root { get; } = new StackPanel { Margin = new Thickness(0, 3, 0, 3) };

            public SpanRow(HoursProfileRow at, int index)
            {
                _at = at;
                _index = index;
                foreach (var (days, label) in HourSpan.Labels) _days.Items.Add(new ComboBoxItem { Content = label, Tag = days });
                _days.SelectionChanged += (_, _) =>
                {
                    if (!_filling && _days.SelectedItem is ComboBoxItem { Tag: HourDays days, Content: string label }) Change("改为" + label, x => x.Days = days);
                };
                Wire(_from, x => x.From, (x, t) => x.From = t);
                Wire(_to, x => x.To, (x, t) => x.To = t);
                var gone = SettingsTheme.LinkButton("删除", SettingsTheme.Faint);
                gone.VerticalAlignment = VerticalAlignment.Center;
                gone.Click += (_, _) => _at.Spans("删除时段 " + _shown.Words(), s => { if (_index < s.Count) s.RemoveAt(_index); });
                var till = SettingsTheme.Small("至", SettingsTheme.SubText);
                foreach (var t in new[] { till, _next }) { t.VerticalAlignment = VerticalAlignment.Center; t.TextWrapping = TextWrapping.NoWrap; }
                var line = new WrapPanel();
                foreach (var (x, gap) in new (FrameworkElement, double)[] { (_days, 8), (_from, 6), (till, 6), (_to, 4), (_next, 10), (gone, 0) })
                {
                    x.Margin = new Thickness(0, 2, gap, 2);
                    line.Children.Add(x);
                }
                Root.Children.Add(line);
                Root.Children.Add(_wrong);
            }

            public void Show(HourSpan x)
            {
                _shown = x;
                _filling = true;
                try
                {
                    _days.SelectedItem = _days.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (HourDays)i.Tag == x.Days);
                    if (!_from.IsKeyboardFocusWithin) _from.Text = x.From;   // 正在填的那格不打断
                    if (!_to.IsKeyboardFocusWithin) _to.Text = x.To;
                }
                finally { _filling = false; }
                Say(_next, x.Overnight ? "次日" : null);
                Say(_wrong, x.Wrong() is { } why ? why + "，该时段未生效" : null);
            }

            private void Change(string what, Action<HourSpan> change) => _at.Spans($"{_shown.Words()} {what}", s => { if (_index < s.Count) change(s[_index]); });

            /// <summary>几点：离开这格、按回车就存；认不出的标红、不存；Esc 变回原来的。</summary>
            private void Wire(TextBox box, Func<HourSpan, string> read, Action<HourSpan, string> write)
            {
                void Keep()
                {
                    if (box.Text.Trim() == read(_shown)) { box.BorderBrush = SettingsTheme.InputBorder; return; }
                    if (HourSpan.Tidy(box.Text) is not { } time)
                    {
                        box.BorderBrush = SettingsTheme.Bad;
                        _at._v.Toast("时间格式应为 09:00，未保存", undo: false, error: true);
                        return;
                    }
                    box.BorderBrush = SettingsTheme.InputBorder;
                    box.Text = time;
                    if (time != read(_shown)) Change("改为 " + time, x => write(x, time));
                }
                box.TextAlignment = TextAlignment.Center;
                box.LostKeyboardFocus += (_, _) => Keep();
                box.KeyDown += (_, e) =>
                {
                    if (e.Key == Key.Enter) Keep();
                    else if (e.Key == Key.Escape) { box.Text = read(_shown); box.BorderBrush = SettingsTheme.InputBorder; }
                };
            }
        }
    }
}
