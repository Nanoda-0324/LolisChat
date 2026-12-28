#nullable enable
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using LolisChat.Features.Bond;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 一件样子的小样，高 92，宽随格子：皮肤是缩小的一页聊天，气泡是个小气泡，特效是一小把图案和配套的那行字，贴纸样式是一小张纸，对话框是一来一回两句。
    /// 没给是哪件就画原来的。
    /// </summary>
    internal static class LookPreview
    {
        public const double High = 92;

        public static FrameworkElement Of(LookKind kind, LookItem? look = null) => kind == LookKind.Panel ? Panel(Wardrobe.Panel(look?.Id) ?? PanelDress.Plain) : new Border
        {
            Height = High, CornerRadius = new CornerRadius(8), Background = SettingsTheme.Background,
            Child = kind switch
            {
                LookKind.Bubble => Bubble(Wardrobe.Bubble(look?.Id)),
                LookKind.Pat => Pat(Wardrobe.Pat(look?.Id)),
                LookKind.Paper => Paper(Wardrobe.Paper(look?.Id) ?? Wardrobe.PlainPaper(PanelDress.Plain)),
                _ => Chat(Wardrobe.Chat(look?.Id)),
            },
        };

        /// <summary>给角落卡片里的一行用：缩成 width 宽的一小块。</summary>
        public static FrameworkElement Tiny(LookItem look, double width) => new Viewbox { Width = width, Child = new Border { Width = 146, Child = Of(look.Kind, look) } };

        private static FrameworkElement Bubble(BubbleDress? dress)
        {
            var box = new Border
            {
                Width = 92, Height = 40, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(2),
                Background = dress?.Fill ?? BubbleSkin.Plain.fill ?? SettingsTheme.Solid(0x81, 0xD4, 0xFA), BorderBrush = dress?.Edge ?? BubbleSkin.Plain.edge ?? SettingsTheme.Solid(0x02, 0x90, 0xD5),
                Child = new TextBlock { Text = "喵~", FontSize = 14, Foreground = dress?.Name ?? SettingsTheme.Text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 1) },
            };
            return Corner(box, dress?.Mark, 24, -9, -11);
        }

        private static FrameworkElement Pat(PatDress? pat)
        {
            var shapes = pat?.Set.Select(s => s.art.Shape).ToArray() ?? System.Array.Empty<Drawing>();
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            for (int i = 0; i < 3; i++)
            {
                double size = i == 1 ? 32 : 22;
                FrameworkElement one = shapes.Length == 0 ? FloatBlocks.Label("♥", FloatBlocks.Pink, size * 0.8) : Wardrobe.Icon(shapes[i % shapes.Length], size);
                if (shapes.Length == 0) { one.Effect = null; one.Opacity = 1; }
                one.VerticalAlignment = VerticalAlignment.Center;
                one.Margin = new Thickness(4, 0, 4, i == 1 ? 10 : 0);
                row.Children.Add(one);
            }
            var words = FloatBlocks.Patted(pat, "摸摸头 ×3", 12);
            words.HorizontalAlignment = HorizontalAlignment.Center;
            words.Margin = new Thickness(0, 1, 0, 0);
            return new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { row, words } };
        }

        private static FrameworkElement Paper(PaperDress paper)
        {
            var sheet = PaperCard.Sheet(paper, new TextBlock { Text = "贴纸", FontSize = 12, Foreground = SettingsTheme.SubText }, paper.Edge, new Thickness(9, 6, 9, 6), band: 4);
            sheet.Width = 112;
            sheet.Height = 62;
            return Corner(sheet, paper.Mark, 26, -7, -9);
        }

        private static FrameworkElement Chat(ChatDress? dress)
        {
            FrameworkElement Say(string text, bool mine)
            {
                var b = new Border
                {
                    CornerRadius = mine ? new CornerRadius(12, 4, 12, 12) : new CornerRadius(4, 12, 12, 12), Padding = new Thickness(11, 4, 11, 5), BorderThickness = new Thickness(1), VerticalAlignment = mine ? VerticalAlignment.Bottom : VerticalAlignment.Top,
                    HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left, Background = mine ? PanelDress.Plain.Side : Brushes.White, BorderBrush = PanelDress.Plain.Edge,
                    Child = new TextBlock { Text = text, FontSize = 12, Foreground = SettingsTheme.Text },
                };
                return ChatRows.Dress(b, mine, dress, TalkParts.All);
            }
            return new Grid { Width = 124, Height = 64, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Children = { Say("喵~", false), Say("在的", true) } };
        }

        /// <summary>框住的一块，右上角压一枚小图。</summary>
        private static Grid Corner(FrameworkElement box, Drawing? mark, double size, double right, double top)
        {
            var all = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Children = { box } };
            if (mark == null) return all;
            var icon = PaperCard.Stamp(mark, size);
            icon.Margin = new Thickness(0, top, right, 0);
            all.Children.Add(icon);
            return all;
        }

        // ---------------- 一页聊天，缩小了 ----------------

        private static FrameworkElement Panel(PanelDress d)
        {
            static Border Block(double w, double h, double round, Brush fill, double left, double top, Brush? edge = null) => new Border
            {
                Width = w, Height = h, CornerRadius = new CornerRadius(round), Background = fill, BorderBrush = edge, BorderThickness = new Thickness(edge == null ? 0 : 1),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(left, top, 0, 0),
            };
            var all = new Grid { Children = { Block(12, 12, 4, Brushes.White, 6, 14), Block(6, 2, 1, d.Accent, 9, 19), Block(6, 2, 1, d.Dot, 9, 34), Block(6, 2, 1, d.Dot, 9, 45) } };
            if (d.Mark is { } mark)
            {
                var low = Wardrobe.Icon(mark, 16);
                low.HorizontalAlignment = HorizontalAlignment.Left;
                low.VerticalAlignment = VerticalAlignment.Bottom;
                low.Margin = new Thickness(4, 0, 0, 5);
                all.Children.Add(low);
            }
            var page = new Grid();
            if (LiveStill.Page(d.Live) is { } behind) page.Children.Add(behind);
            foreach (var one in new FrameworkElement[]
                {
                    new Rectangle { Margin = new Thickness(8, 0, 0, 0), Height = d.TrimHigh * 0.7, VerticalAlignment = VerticalAlignment.Top, Fill = Wardrobe.Shrunk(d.Trim, 0.7) },
                    Block(36, 4, 2, d.Accent, 10, 18),
                    new Image { Source = d.Knob, Width = 12, Height = 12, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(38, 14, 0, 0) },
                    Block(52, 11, 5.5, Brushes.White, 10, 31, d.Edge),
                    new Border { Width = 40, Height = 11, CornerRadius = new CornerRadius(5.5), Background = d.Side, BorderBrush = d.Edge, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 45, 8, 0) },
                    new Border
                    {
                        Height = 26, CornerRadius = new CornerRadius(9), Background = Brushes.White, BorderBrush = d.Edge, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(7, 0, 7, 5),
                        Child = new Grid
                        {
                            Children =
                            {
                                new Image { Source = d.Scene, Width = 72, Height = 18, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(5, 0, 0, 0) },
                                new Border { Width = 24, Height = 11, CornerRadius = new CornerRadius(5.5), Background = d.Accent, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 4, 4) },
                            },
                        },
                    },
                }) page.Children.Add(one);
            if (LiveStill.Card(d.Live) is { } above) { (above.Height, above.Margin, above.VerticalAlignment) = (26, new Thickness(7, 0, 7, 5), VerticalAlignment.Bottom); page.Children.Add(above); }
            all.Children.Add(new Border { Margin = new Thickness(24, 8, 0, 0), CornerRadius = new CornerRadius(8, 0, 8, 0), BorderThickness = new Thickness(1, 1, 0, 0), BorderBrush = d.Edge, Background = Wardrobe.Shrunk(d.Page, 0.6), Child = page });
            return new Border { Height = High, CornerRadius = new CornerRadius(8), Background = d.Side, Child = all };
        }
    }
}
