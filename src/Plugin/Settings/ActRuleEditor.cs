#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LolisChat.Core;
using LolisChat.Features.Companion;

namespace LolisChat.Plugin
{
    /// <summary>点开一条规矩后的那几行：什么时候算；预设（点一下整套换掉）和重置；现在做的几样（点名字试做，点 × 拿掉，再加一个）；要隔开的，至少隔多久。</summary>
    internal sealed class ActRuleEditor
    {
        private readonly ActRulesPanel _panel;
        private readonly ActOccasion _o;
        private readonly Grid _grid = new Grid { Margin = new Thickness(13, 6, 0, 4) };

        public FrameworkElement Root => _grid;

        public ActRuleEditor(ActRulesPanel panel, ActOccasion o, ActRules rules)
        {
            _panel = panel;
            _o = o;
            _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            _grid.ColumnDefinitions.Add(new ColumnDefinition());
            var when = SettingsTheme.Small(ActRulesPanel.Shown(o.When) + "。" + (o.Group == ActBook.Heard ? "排在前面的优先做，刚做过的排到后面。" : rules.Chosen(o).Count(panel.Can) > 1 ? "每回随便挑一样。" : ""), SettingsTheme.Faint);
            when.Margin = new Thickness(0, 0, 0, 8);
            Grid.SetColumnSpan(when, 2);
            _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _grid.Children.Add(when);
            Line("预设", Presets(rules));
            Line("动作", Chips(rules));
            if (o.GapMinutes != null) Line("间隔", Gap(rules.Gap(o)));
        }

        private void Line(string label, FrameworkElement what)
        {
            int row = _grid.RowDefinitions.Count;
            _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var name = SettingsTheme.Small(label);
            name.Margin = new Thickness(0, 5, 0, 0);
            what.Margin = new Thickness(0, 0, 0, 6);
            Grid.SetRow(name, row);
            Grid.SetRow(what, row);
            Grid.SetColumn(what, 1);
            _grid.Children.Add(name);
            _grid.Children.Add(what);
        }

        private FrameworkElement Presets(ActRules rules)
        {
            var sets = _o.Presets.Where(p => p.Name == ActPresets.Usual || p.Acts.Count == 0 || p.Acts.Any(_panel.Can)).ToList();
            var chosen = rules.Chosen(_o);
            int now = Enumerable.Range(0, sets.Count).FirstOrDefault(i => sets[i].Matches(chosen), -1);
            var pick = SettingsTheme.Segments(sets.Select(p => p.Name).ToList(), now + 1, n => _panel.Save(_o, $"「{ActRulesPanel.Title(_o)}」换成「{sets[n - 1].Name}」", acts: sets[n - 1].Acts));
            var reset = SettingsTheme.LinkButton("重置");
            reset.ToolTip = "动作、间隔和开关都恢复默认";
            reset.VerticalAlignment = VerticalAlignment.Center;
            reset.Margin = new Thickness(12, 0, 8, 0);
            reset.Visibility = rules.Touched(_o) ? Visibility.Visible : Visibility.Hidden;
            reset.Click += (_, _) => _panel.Save(_o, $"「{ActRulesPanel.Title(_o)}」恢复默认", on: true, acts: _o.Acts, gap: _o.GapMinutes);
            DockPanel.SetDock(reset, Dock.Right);
            pick.HorizontalAlignment = HorizontalAlignment.Left;
            return new DockPanel { Children = { reset, pick } };
        }

        /// <summary>「VPet 原版」在这一条里是什么。</summary>
        private string Stock => _o.Own is { } own ? $"VPet 自带的「{own}」" : "使用 VPet 原本的动作";

        private FrameworkElement Chips(ActRules rules)
        {
            var chosen = rules.Chosen(_o);
            var chips = new WrapPanel();
            foreach (string tag in chosen.Where(_panel.Can))
            {
                bool native = tag == ActBook.Native;
                chips.Children.Add(ActChip.Make(ActRulesPanel.ActName(tag), native ? Stock : "点击后，她会做一遍", true,
                    native ? _o.Own is { } own ? () => _panel.Rehearse(own, _o) : null : () => _panel.Rehearse(tag, _o),
                    () => _panel.Save(_o, $"「{ActRulesPanel.Title(_o)}」不做「{ActRulesPanel.ActName(tag)}」", acts: rules.ForEdit(_o).Where(t => t != tag).ToList())));
            }
            // 本来就有 VPet 原版可照的才给选：说话、有事时它什么都不做，躺下前也没有
            var more = _panel.Host.Speech.Catalog.Where(e => e.Addable && (e.Shelf != ActShelf.Stock || ActBook.Shows(e.Name)) && !chosen.Contains(e.Name)).OrderBy(e => e.Shelf == ActShelf.Low).ToList();
            if ((_o.Own != null || _o.Group is ActBook.Idle or ActBook.Touch && _o.Name != ActBook.Bed) && !chosen.Contains(ActBook.Native))
                more.Insert(0, new ActEntry(ActPresets.Stock, ActBook.Native, "", ActShelf.Stock, Stock, false, true));
            chips.Children.Add(new ActPicker(more, e =>
                _panel.Save(_o, $"「{ActRulesPanel.Title(_o)}」加上「{e.Name}」", acts: rules.ForEdit(_o).Append(e.Shelf == ActShelf.Stock && e.Graph == ActBook.Native ? ActBook.Native : e.Name).ToList())).Root);
            return chips;
        }

        /// <summary>「至少 30 分钟」：回车、点别处时存。</summary>
        private FrameworkElement Gap(double now)
        {
            var box = SettingsTheme.Input(now.ToString(Num.Culture), 64);
            void Commit()
            {
                if (!double.TryParse(box.Text, System.Globalization.NumberStyles.Float, Num.Culture, out double v) || v < 0 || !double.IsFinite(v)) { box.Text = now.ToString(Num.Culture); return; }
                v = ActRule.LimitGap(v) ?? now;
                box.Text = v.ToString(Num.Culture);
                if (v != now) _panel.Save(_o, $"「{ActRulesPanel.Title(_o)}」最短间隔 {box.Text} 分钟", gap: v);
            }
            box.LostKeyboardFocus += (_, _) => Commit();
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Commit(); };
            TextBlock Word(string text, double left) => new TextBlock { Text = text, FontSize = SettingsTheme.SmallSize + 0.5, Foreground = SettingsTheme.SubText, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(left, 0, 8, 0) };
            return new StackPanel { Orientation = Orientation.Horizontal, Children = { Word("两次最短间隔", 0), box, Word("分钟", 8) } };
        }
    }

    /// <summary>动作的小圆角牌子：点名字做一件事；给了「拿掉」的，后面带个 ×。</summary>
    internal static class ActChip
    {
        public static Border Make(string text, string tip, bool have, Action? click, Action? remove = null)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(Part(text, tip, have ? SettingsTheme.Text : SettingsTheme.Faint, click, new Thickness(10, 3, remove == null ? 10 : 4, 4)));
            if (remove != null) line.Children.Add(Part("×", "移除", SettingsTheme.Faint, remove, new Thickness(3, 3, 9, 4)));
            return new Border
            {
                Child = line, Background = SettingsTheme.CardBg, BorderBrush = SettingsTheme.InputBorder, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
                Margin = new Thickness(0, 0, 6, 6), VerticalAlignment = VerticalAlignment.Center,
            };
        }

        private static Border Part(string text, string tip, Brush color, Action? click, Thickness pad)
        {
            var word = new TextBlock { Text = text, FontSize = SettingsTheme.SmallSize + 0.5, Foreground = color };
            var part = new Border { Child = word, Background = Brushes.Transparent, Padding = pad, ToolTip = tip };
            if (click == null) return part;
            part.Cursor = Cursors.Hand;
            part.MouseEnter += (_, _) => word.Follow(TextBlock.ForegroundProperty, nameof(PanelDress.Ink));
            part.MouseLeave += (_, _) => word.Foreground = color;
            part.MouseLeftButtonUp += (_, _) => click();
            return part;
        }
    }
}
