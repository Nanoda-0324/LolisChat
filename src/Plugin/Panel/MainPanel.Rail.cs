using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace LolisChat.Plugin
{
    /// <summary>主面板左边那条栏目：图标加名字，收起来只剩图标（鼠标停上去看得到名字）；「设置」靠底。收没收起记着。</summary>
    internal sealed partial class MainPanel
    {
        private const double RailOpen = 132, RailFolded = 52;
        private const string FoldGlyph = "\uE700";
        internal static readonly FontFamily IconFont = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

        private readonly Border _railBox = new Border();
        private bool _folded;

        private void Fold(bool folded)
        {
            _folded = folded;
            DrawRail();
        }

        private void DrawRail()
        {
            _railBox.Width = _folded ? RailFolded : RailOpen;
            var rail = new DockPanel { Margin = new Thickness(0, 8, 0, 8) };
            var fold = RailRow(FoldGlyph, "", false, () => Fold(!_folded), _folded ? "展开侧栏" : "收起侧栏", 16);
            fold.HorizontalAlignment = HorizontalAlignment.Left;
            DockPanel.SetDock(fold, Dock.Top);
            rail.Children.Add(fold);
            var list = new StackPanel();
            foreach (var (tab, glyph) in Tabs)
            {
                if (!Has(_host, tab)) continue;
                var row = RailRow(glyph, tab, tab == _tab, () => Select(tab), _folded ? tab : null);
                if (tab == Settings) { DockPanel.SetDock(row, Dock.Bottom); rail.Children.Add(row); }
                else list.Children.Add(row);
            }
            if (Mark() is { } mark) { DockPanel.SetDock(mark, Dock.Bottom); rail.Children.Add(mark); }
            // 窗口很矮时栏目自己能滚
            rail.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false });
            _railBox.Child = rail;
        }

        /// <summary>一行：图标 + 名字（收起时没有名字）。</summary>
        private Border RailRow(string glyph, string label, bool on, System.Action click, string tip, double size = 17)
        {
            var icon = new TextBlock
            {
                Text = glyph, FontFamily = IconFont, FontSize = size, Width = 36, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Foreground = SettingsTheme.SubText,
            };
            if (on) icon.Follow(TextBlock.ForegroundProperty, nameof(PanelDress.Ink));
            var line = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon } };
            if (!_folded && label.Length > 0)
                line.Children.Add(new TextBlock
                {
                    Text = label, FontSize = SettingsTheme.BodySize - 0.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 8, 1),
                    Foreground = on ? SettingsTheme.Text : SettingsTheme.SubText, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
                });
            var row = new Border
            {
                Height = _folded ? 36 : 38, Margin = new Thickness(8, 0, 8, 4), CornerRadius = new CornerRadius(12), Cursor = Cursors.Hand, ToolTip = tip,
                Background = on ? SettingsTheme.CardBg : Brushes.Transparent, Child = line,
            };
            if (!on)
            {
                row.MouseEnter += (_, __) => row.Background = _dress.SideHover;
                row.MouseLeave += (_, __) => row.Background = Brushes.Transparent;
            }
            row.MouseLeftButtonUp += (_, __) => click();
            return row;
        }
    }
}
