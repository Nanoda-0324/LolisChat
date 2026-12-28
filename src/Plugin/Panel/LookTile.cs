#nullable enable
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using LolisChat.Features.Bond;

namespace LolisChat.Plugin
{
    /// <summary>一件样子的一格：小样、名字、一句话，最下面一行左右各放一样（价钱、怎么得、换上……）。小铺和「装扮」都用它。</summary>
    internal static class LookTile
    {
        /// <param name="look">没给是「原来的」。</param>
        /// <param name="worn">正穿着：粗一点的强调色边。</param>
        /// <param name="dim">还没到手：小样淡着。</param>
        public static Border Build(LookKind kind, LookItem? look, FrameworkElement? left, FrameworkElement? right, bool worn = false, bool dim = false)
        {
            var name = new TextBlock { Text = look?.Name ?? "原来的", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = SettingsTheme.Text, Margin = new Thickness(4, 6, 4, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            string words = look?.About ?? "没换过的样子";
            var about = new TextBlock { Text = words, FontSize = 11, Foreground = SettingsTheme.SubText, Margin = new Thickness(4, 2, 4, 0), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = words };
            var foot = new DockPanel { MinHeight = 26, Margin = new Thickness(4, 6, 0, 0), LastChildFill = false };
            foreach (var (one, side) in new[] { (right, Dock.Right), (left, Dock.Left) })
            {
                if (one == null) continue;
                one.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(one, side);
                foot.Children.Add(one);
            }
            var sample = LookPreview.Of(kind, look);
            sample.Opacity = dim ? 0.55 : 1;
            var tile = Frame(new StackPanel { Children = { sample, name, about, foot } });
            if (!worn) return tile;
            tile.BorderThickness = new Thickness(2);
            tile.Padding = new Thickness(5, 5, 5, 7);
            return tile.Follow(Border.BorderBrushProperty, nameof(PanelDress.Accent));
        }

        /// <summary>空着的一格，中间两行字。</summary>
        public static Border Blank(string text, string more)
        {
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { SettingsTheme.Body(text, SettingsTheme.SubText), SettingsTheme.Small(more, SettingsTheme.Faint) } };
            foreach (FrameworkElement line in words.Children) line.HorizontalAlignment = HorizontalAlignment.Center;
            return Frame(words);
        }

        private static Border Frame(UIElement child) => new Border
        {
            Background = SettingsTheme.CardBg, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Padding = new Thickness(6, 6, 6, 8), Margin = new Thickness(0, 0, Shelf.Gap, Shelf.Gap), Child = child,
        }.Follow(Border.BorderBrushProperty, nameof(PanelDress.Edge));

        /// <summary>右下的小按钮；main：正穿着的那件。</summary>
        public static Button Key(string text, Action? click, bool main = false)
        {
            var b = SettingsTheme.Button(text, main);
            b.FontSize = 11.5;
            b.Height = 24;
            b.Padding = new Thickness(10, 0, 10, 1);
            b.Margin = new Thickness(0);
            if (click == null) { b.IsHitTestVisible = false; b.Focusable = false; }
            else b.Click += (_, _) => click();
            return b;
        }

        public static TextBlock Note(string text) => new TextBlock { Text = text, FontSize = 11, Foreground = SettingsTheme.SubText, TextWrapping = TextWrapping.Wrap };
    }

    /// <summary>一排排一样宽的格子：最多五列，窄了自己少几列。</summary>
    internal sealed class Shelf : UniformGrid
    {
        public const double Gap = 12;
        private const double Narrowest = 144;

        public Shelf() { Margin = new Thickness(0, 0, -Gap, 0); }

        protected override Size MeasureOverride(Size room)
        {
            Columns = double.IsInfinity(room.Width) ? 5 : Math.Clamp((int)(room.Width / (Narrowest + Gap)), 1, 5);
            return base.MeasureOverride(room);
        }
    }
}
