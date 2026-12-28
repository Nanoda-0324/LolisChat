#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using LolisChat.Core;

namespace LolisChat.Plugin
{
    /// <summary>规矩里的「加一个…」：点开是一张小卡，上面打字找（名字、意思、动画原名都认），下面点一个就加上；回车加头一个，Esc 收起。</summary>
    internal sealed class ActPicker
    {
        private readonly IReadOnlyList<ActEntry> _all;
        private readonly Action<ActEntry> _pick;
        private readonly Popup _popup;
        private readonly TextBox _find = SettingsTheme.Input("");
        private readonly StackPanel _list = new StackPanel();
        private readonly ScrollViewer _scroll;
        private IReadOnlyList<ActEntry> _hits = Array.Empty<ActEntry>();

        public FrameworkElement Root { get; }

        public ActPicker(IReadOnlyList<ActEntry> all, Action<ActEntry> pick)
        {
            _all = all;
            _pick = pick;
            Root = ActChip.Make("加一个…", "从动作库里找一个加上", false, Open);
            _scroll = new ScrollViewer { Content = _list, MaxHeight = 264, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 6, 0, 0) };
            var hint = new TextBlock { Text = "搜动作", FontSize = SettingsTheme.BodySize, Foreground = SettingsTheme.Faint, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            _find.TextChanged += (_, _) => { hint.Visibility = _find.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; Fill(); };
            var card = new Border
            {
                Width = 292, Padding = new Thickness(8), Margin = new Thickness(6, 3, 6, 8), CornerRadius = new CornerRadius(10),
                Background = SettingsTheme.CardBg, BorderBrush = SettingsTheme.InputBorder, BorderThickness = new Thickness(1),
                Child = new StackPanel { Children = { new Grid { Children = { _find, hint } }, _scroll } },
            };
            card.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) _popup!.IsOpen = false;
                else if (e.Key == Key.Enter && _hits.Count > 0) Take(_hits[0]);
                else return;
                e.Handled = true;
            };
            _popup = new Popup { PlacementTarget = Root, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, Child = card };
            Root.Tag = _popup;   // 自检从这儿找到它
        }

        private void Open()
        {
            _find.Clear();
            Fill();
            _popup.IsOpen = true;
            _find.Focus();
        }

        private void Take(ActEntry e)
        {
            _popup.IsOpen = false;
            _pick(e);
        }

        private void Fill()
        {
            _hits = ActCatalog.Search(_all, _find.Text);
            _list.Children.Clear();
            foreach (var e in _hits) _list.Children.Add(Row(e));
            if (_hits.Count == 0) _list.Children.Add(SettingsTheme.Small("没找到", SettingsTheme.Faint));
            _scroll.ScrollToTop();
        }

        private FrameworkElement Row(ActEntry e)
        {
            var name = SettingsTheme.Body(e.Name);
            name.TextWrapping = TextWrapping.NoWrap;
            var about = new TextBlock
            {
                Text = e.Shelf == ActShelf.Low ? "只在低落时 · " + e.About : e.About, FontSize = SettingsTheme.SmallSize, Foreground = SettingsTheme.Faint,
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 1, 0, 0),
            };
            DockPanel.SetDock(name, Dock.Left);
            var row = new Border { Child = new DockPanel { Children = { name, about } }, Padding = new Thickness(8, 4, 8, 5), CornerRadius = new CornerRadius(7), Background = Brushes.Transparent, Cursor = Cursors.Hand, Tag = e.Name };
            row.MouseEnter += (_, _) => row.Background = SettingsTheme.Hover;
            row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
            row.MouseLeftButtonUp += (_, _) => Take(e);
            return row;
        }
    }
}
