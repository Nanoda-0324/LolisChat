#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LolisChat.Core;
using LolisChat.Features.Life;

namespace LolisChat.Plugin
{
    /// <summary>「已保存的日程」：一套一块，能套用到一批日子、编辑、照着抄一套、删。每块是常驻的，刷新时不动他正在填的。</summary>
    internal sealed class TimetablePlansCard : StackPanel
    {
        private readonly TimetableFace _face;
        private readonly Action<int> _pickDays;
        private readonly StackPanel _top = new StackPanel(), _list = new StackPanel();
        private readonly Dictionary<int, TimetablePlanBlock> _blocks = new Dictionary<int, TimetablePlanBlock>();
        private readonly TextBlock _said = SettingsTheme.Small("", SettingsTheme.Bad);

        /// <param name="pickDays">到月历上自己点日子，用这一套。</param>
        public TimetablePlansCard(TimetableFace face, Action<int> pickDays)
        {
            _face = face;
            _pickDays = pickDays;
            _said.Visibility = Visibility.Collapsed;
            var add = SettingsTheme.Button("新建一套");
            add.HorizontalAlignment = HorizontalAlignment.Left;
            add.Margin = new Thickness(0, 10, 0, 0);
            add.Click += (_, _) => New(0);
            foreach (UIElement x in new UIElement[] { _top, _list, _said, add }) Children.Add(x);
        }

        public void Refresh()
        {
            var plans = _face.State.Plans;
            _top.Children.Clear();
            if (TimetableParts.Undo(_face) is { } undo) _top.Children.Add(undo);
            if (plans.Count == 0) _top.Children.Add(SettingsTheme.Small("还没有日程。新建一套，再套用到需要的日期。"));
            foreach (int gone in _blocks.Keys.Where(id => plans.All(p => p.Id != id)).ToList())
            {
                _list.Children.Remove(_blocks[gone]);
                _blocks.Remove(gone);
            }
            for (int i = 0; i < plans.Count; i++)
            {
                int id = plans[i].Id;
                if (!_blocks.TryGetValue(id, out var block)) _blocks[id] = block = new TimetablePlanBlock(_face, id, _pickDays, New);
                if (_list.Children.IndexOf(block) != i) { _list.Children.Remove(block); _list.Children.Insert(i, block); }   // 撤销会把删掉的插回中间
                block.Refresh();
            }
        }

        private void New(int copyOf)
        {
            int made = 0;
            _said.Text = _face.Change(b =>
            {
                var (plan, why) = b.New(_face.Now, copyOf);
                made = plan?.Id ?? 0;
                return why;
            }) ?? "";
            _said.Visibility = _said.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_said.Text.Length > 0) return;   // 没存上也算没建成：那个编号已经放回去了
            _face.Reload();
            Refresh();
            if (_blocks.TryGetValue(made, out var block)) block.OpenEditor();
        }

        /// <summary>重新读一遍能选的活。</summary>
        public void FillActs() { foreach (var b in _blocks.Values) b.FillActs(); }
    }

    /// <summary>存着的一套：一行名字和它用在几天，点开「套用到」选一批日子，点开「编辑」排它的每一条。</summary>
    internal sealed class TimetablePlanBlock : StackPanel
    {
        private readonly TimetableFace _face;
        private readonly int _id;
        private readonly Action<int> _pickDays, _copy;
        private readonly StackPanel _head = new StackPanel(), _apply = new StackPanel { Margin = new Thickness(18, 4, 0, 6) }, _edit = new StackPanel { Margin = new Thickness(18, 6, 0, 8) };
        private readonly StackPanel _rows = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        private readonly TextBox _name = SettingsTheme.Input("", 170);
        private readonly TextBlock _nameSaid = SettingsTheme.Small("", SettingsTheme.Bad), _where = SettingsTheme.Small("");
        private readonly TimetableEditor _editor;
        private string? _span;   // 选了哪一批，正在问要不要换掉别的

        public TimetablePlanBlock(TimetableFace face, int id, Action<int> pickDays, Action<int> copy)
        {
            _face = face;
            _id = id;
            _pickDays = pickDays;
            _copy = copy;
            Margin = new Thickness(0, 8, 0, 0);
            _apply.Visibility = _edit.Visibility = Visibility.Collapsed;

            _name.MaxLength = TimetableBook.NameChars;
            _name.KeyDown += (_, e) => { if (e.Key == Key.Enter) Rename(); };
            _name.LostFocus += (_, _) => Rename();
            _nameSaid.Margin = _where.Margin = new Thickness(10, 0, 0, 0);
            _nameSaid.VerticalAlignment = _where.VerticalAlignment = VerticalAlignment.Center;
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            var label = SettingsTheme.Small("名字");
            label.VerticalAlignment = VerticalAlignment.Center;
            label.Margin = new Thickness(0, 0, 8, 0);
            foreach (UIElement x in new UIElement[] { label, _name, _nameSaid, _where }) line.Children.Add(x);
            _editor = new TimetableEditor(face, "添加一条", () => TimetablePlace.In(_id));
            foreach (UIElement x in new UIElement[] { line, _rows, _editor }) _edit.Children.Add(x);
            foreach (UIElement x in new UIElement[] { _head, _apply, _edit }) Children.Add(x);
        }

        private TimetablePlan? Plan => _face.State.Plans.FirstOrDefault(p => p.Id == _id);
        private bool Editing => _edit.Visibility == Visibility.Visible;

        public void FillActs() => _editor.FillActs();

        public void OpenEditor()
        {
            _edit.Visibility = Visibility.Visible;
            Refresh();
            _name.Focus();
            _name.SelectAll();
        }

        public void Refresh()
        {
            if (Plan is not { } p) return;
            int used = TimetableBook.Used(_face.State, _id, _face.Today);
            _head.Children.Clear();
            var line = new DockPanel();
            var links = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            links.Children.Add(TimetableParts.Link(_apply.Visibility == Visibility.Visible ? "收起套用" : "套用到", "这一套用在哪几天", () => { _span = null; Toggle(_apply); }));
            links.Children.Add(TimetableParts.Link(Editing ? "收起" : "编辑", "修改名称和每一条内容", () => Toggle(_edit)));
            links.Children.Add(TimetableParts.Link("复制", "按这一套再新建一套", () => _copy(_id)));
            links.Children.Add(TimetableParts.Link("删", "删除这一套，用到它的日期会变为空白，可以撤销", () => _face.Change(b => b.Drop(_id, _face.Now))));
            DockPanel.SetDock(links, Dock.Right);
            line.Children.Add(links);
            var dot = PanelParts.Dot(TimetableParts.ColorOf(p), 10);
            dot.Margin = new Thickness(0, 0, 8, 0);
            dot.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(dot, Dock.Left);
            line.Children.Add(dot);
            var name = SettingsTheme.Body(p.Name);
            name.Inlines.Add(new System.Windows.Documents.Run($"　{p.Items.Count} 条 · " + (used == 0 ? "还没有使用" : $"用在 {used} 天")) { FontSize = SettingsTheme.SmallSize, Foreground = SettingsTheme.SubText });
            line.Children.Add(name);
            _head.Children.Add(line);
            var items = p.Items.OrderBy(i => i.At, StringComparer.Ordinal).ToList();
            if (!Editing && items.Count > 0)
            {
                var brief = SettingsTheme.Small(string.Join("　", items.Select(i => $"{i.At} {Txt.Brief(i.IsSay ? "提醒「" + i.Say + "」" : i.Do, 16)}")), SettingsTheme.SubText);
                brief.Margin = new Thickness(18, 3, 0, 0);
                _head.Children.Add(brief);
            }
            if (_apply.Visibility == Visibility.Visible) FillApply();
            if (Editing) FillEdit(p, items, used);
        }

        private void Toggle(StackPanel part)
        {
            part.Visibility = part.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            Refresh();
        }

        // ---------------- 套用到 ----------------

        private void FillApply()
        {
            _apply.Children.Clear();
            var row = new WrapPanel();
            foreach (var (id, label) in TimetableBook.Spans)
            {
                int days = TimetableBook.Span(id, _face.Today).Count;
                var b = SettingsTheme.Button($"{label}（{days} 天）");
                b.Margin = new Thickness(0, 4, 8, 0);
                b.IsEnabled = days > 0;
                b.Click += (_, _) => Apply(id);
                row.Children.Add(b);
            }
            var own = SettingsTheme.Button("自己选日期");
            own.Margin = new Thickness(0, 4, 8, 0);
            own.Click += (_, _) => { Toggle(_apply); _pickDays(_id); };
            row.Children.Add(own);
            _apply.Children.Add(row);
            if (_span == null) return;
            var ask = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            var text = SettingsTheme.Small($"{TimetableBook.Spans.First(x => x.id == _span).label}里有 {TimetableBook.Taken(_face.State, _id, TimetableBook.Span(_span, _face.Today))} 天已有其他安排：");
            text.VerticalAlignment = VerticalAlignment.Center;
            ask.Children.Add(text);
            ask.Children.Add(TimetableParts.Link("替换", "这几天也改用这一套", () => Go(false)));
            ask.Children.Add(TimetableParts.Link("只填空白日期", "已有安排的日期不变", () => Go(true)));
            ask.Children.Add(TimetableParts.Link("取消", null, () => { _span = null; FillApply(); }));
            _apply.Children.Add(ask);
        }

        private void Apply(string span)
        {
            _span = span;
            if (TimetableBook.Taken(_face.State, _id, TimetableBook.Span(span, _face.Today)) > 0) FillApply(); else Go(false);
        }

        private void Go(bool onlyEmpty)
        {
            string span = _span!;
            _span = null;
            _face.Change(b => { b.Apply(_id, TimetableBook.Span(span, _face.Now), _face.Now, onlyEmpty); return null; });
        }

        // ---------------- 编辑 ----------------

        private void FillEdit(TimetablePlan p, List<TimetableItem> items, int used)
        {
            if (!_name.IsKeyboardFocused) _name.Text = p.Name;
            _where.Text = used > 0 ? $"修改后，使用它的 {used} 天会一起改变" : "";
            _rows.Children.Clear();
            foreach (var i in items)
                _rows.Children.Add(TimetableParts.Row(_face, i, null, false, _face.Worry(i, items, _face.Today), false,
                    ("改", "改这一条", () => _editor.Edit(i, "改这一条")), ("删", "删除这一条", () => _face.Change(b => b.Remove(TimetablePlace.In(_id), i, _face.Now)))));
            if (_face.Passes(items, _face.Today) is string passes) _rows.Children.Add(TimetableParts.Warn(passes));
            if (_editor.Editing is { } old && items.All(i => i.Row != old.Row)) _editor.Stop();
        }

        private void Rename()
        {
            _nameSaid.Text = "";
            if (Plan is not { } p || Txt.OneLine(_name.Text) == p.Name) return;
            _nameSaid.Text = _face.Change(b => b.Rename(_id, _name.Text, _face.Now)) ?? "";
        }
    }
}
