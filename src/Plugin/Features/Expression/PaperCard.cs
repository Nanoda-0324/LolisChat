#nullable enable
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using LolisChat.Core;

namespace LolisChat.Plugin
{
    /// <summary>一张角落卡片是哪一种：一般的；她写的小纸条（贴着胶带、撕线上签着名）；她说过的话（底下一个小尾巴，一句一个话框）。</summary>
    internal enum CardLook { Plain, Note, Said }

    /// <summary>
    /// 写在纸上的东西都从这里搭：右下角的卡片、回忆册里的贴纸和纸条。同一张底子（<see cref="PaperDress"/>：底、边、圆角、字号都一样，跟着他选的贴纸样式走），
    /// 种类之间只差一点：小纸条更像一张纸，补看的更像她的话。
    /// </summary>
    internal static class PaperCard
    {
        /// <summary>角落卡片多宽；四周留多少透明的边（阴影、胶带、小尾巴都在里头）。</summary>
        public const double Wide = 360, Around = 14;

        /// <summary>一张纸：最外一道细边，有两色斜条的里面再一圈。rim：细边什么颜色（摆在桌面上的深一点）。</summary>
        public static Border Sheet(PaperDress paper, UIElement inside, Brush rim, Thickness pad, double band = 5)
        {
            var page = new Border { Background = paper.Page, CornerRadius = new CornerRadius(paper.Band == null ? 9 : 5), Padding = pad, Child = inside };
            var body = paper.Band == null ? page : new Border { Background = paper.Band, CornerRadius = new CornerRadius(9), Padding = new Thickness(band), Child = page };
            var sheet = new Border { Background = paper.Band ?? paper.Fill, BorderBrush = rim, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Child = body };
            Skin.Put(sheet, paper.Inside);
            return sheet;
        }

        /// <summary>纸角上那一枚。</summary>
        public static Image Stamp(Drawing shape, double size) => new Image
        {
            Source = Wardrobe.Icon(shape, size).Source, Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
        };

        /// <summary>小纸条顶上中间贴的一截胶带。</summary>
        public static Border Tape(PaperDress paper) => new Border
        {
            Width = 68, Height = 17, CornerRadius = new CornerRadius(2), Background = paper.Tape, Opacity = 0.78, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -8, 0, 0), RenderTransform = new RotateTransform(-2.5, 34, 8),
        };

        // ---------------- 字 ----------------

        public static TextBlock Body(string text) => new TextBlock { Text = text, FontSize = 13, LineHeight = 20, Foreground = SettingsTheme.Text, TextWrapping = TextWrapping.Wrap };

        /// <summary>灰的小字，深浅跟着纸。</summary>
        public static TextBlock Small(string text, double size = 11.5) => new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap }.Gray();

        /// <summary>纸上的字写成灰的。</summary>
        public static TextBlock Gray(this TextBlock t) => t.Follow(TextBlock.ForegroundProperty, nameof(PanelDress.Gray));

        /// <summary>她写的一段：标题（可以没有）、正文。</summary>
        public static StackPanel Written(string? title, string text)
        {
            var p = new StackPanel();
            if (title != null) p.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = SettingsTheme.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });
            p.Children.Add(new TextBlock { Text = text, FontSize = 13.5, LineHeight = 22, Foreground = SettingsTheme.Text, TextWrapping = TextWrapping.Wrap });
            return p;
        }

        /// <summary>小纸条上的字：最后一行是「——她」就签在右下角。</summary>
        public static StackPanel Letter(string text)
        {
            var lines = text.Trim().Split('\n').ToList();
            string? sign = lines.Count > 1 && lines[^1].TrimStart().StartsWith("——", StringComparison.Ordinal) ? lines[^1].Trim() : null;
            if (sign != null) lines.RemoveAt(lines.Count - 1);
            var p = new StackPanel { Children = { new TextBlock { Text = string.Join("\n", lines).TrimEnd(), FontSize = 14, LineHeight = 24, Foreground = SettingsTheme.Text, TextWrapping = TextWrapping.Wrap } } };
            if (sign != null) p.Children.Add(new TextBlock { Text = sign, FontSize = 13, LineHeight = 22, Foreground = SettingsTheme.Text, TextAlignment = TextAlignment.Right, Margin = new Thickness(0, 2, 2, 0) });
            return p;
        }

        /// <summary>她说过的一句：白底的小话框，时刻写在旁边。</summary>
        public static FrameworkElement Said(string text, string? time)
        {
            var bubble = new Border { Background = Brushes.White, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4, 12, 12, 12), Padding = new Thickness(11, 5, 11, 5), MaxWidth = time == null ? double.PositiveInfinity : time.Length > 5 ? 240 : 268, Child = Body(text) }
                .Follow(Border.BorderBrushProperty, nameof(PanelDress.Edge));
            if (time == null) return bubble;
            var when = Small(time, 11);
            when.VerticalAlignment = VerticalAlignment.Bottom;
            when.Margin = new Thickness(8, 0, 0, 2);
            return new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6), Children = { bubble, when } };
        }

        // ---------------- 角落卡片 ----------------

        /// <summary>一张角落卡片：顶上小图、一行小字、「还有 N 张」、×；内容；回话框；底下的入口。</summary>
        /// <param name="close">收起。</param>
        public static FrameworkElement Build(CornerCard card, int waiting, Action close)
        {
            var paper = Outfit.Paper;
            var inside = new StackPanel { Children = { Head(card, waiting, close) } };
            if (card.Body?.Invoke() is { } body)
            {
                if (card.Look == CardLook.Note) body.Margin = new Thickness(0, 4, 0, 0);
                inside.Children.Add(body);
            }
            if (card.Reply != null) inside.Children.Add(Reply(card, close));
            if (card.Link != null) inside.Children.Add(Foot(card, close));

            var sheet = Sheet(paper, inside, paper.Rim, new Thickness(16, 12, 16, 12));
            var shadow = new Border { Background = paper.Fill, CornerRadius = new CornerRadius(10), Effect = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 3, Direction = 270, Opacity = 0.18 } };
            var all = new Grid { Width = Wide, Margin = new Thickness(Around), Children = { shadow, sheet } };
            if (card.Look == CardLook.Note) all.Children.Add(Tape(paper));
            if (card.Look == CardLook.Said) all.Children.Add(Tail(paper));
            TextElement.SetFontFamily(all, SettingsTheme.Font);
            return all;
        }

        private static FrameworkElement Head(CornerCard card, int waiting, Action close)
        {
            var bar = new DockPanel { Height = 20, Margin = new Thickness(0, 0, 0, 6) };
            FrameworkElement icon = Outfit.Paper.Mark is { } mark ? Wardrobe.Icon(mark, 14) : new Rectangle { Width = 5, Height = 5, Margin = new Thickness(2, 0, 2, 0), RenderTransform = new RotateTransform(45, 2.5, 2.5) }.Follow(Shape.FillProperty, nameof(PanelDress.Accent));
            icon.VerticalAlignment = VerticalAlignment.Center;
            bar.Children.Add(icon);
            var x = new TextBlock { Text = "×", FontSize = 15, Padding = new Thickness(8, 0, 0, 0), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, ToolTip = "收起（算作已读）" }.Gray();
            x.MouseLeftButtonDown += (_, e) => { e.Handled = true; close(); };
            DockPanel.SetDock(x, Dock.Right);
            bar.Children.Add(x);
            if (waiting > 0)
            {
                var more = new TextBlock { Text = $"还有 {waiting} 张", FontSize = 11, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = "收起这张后会接着显示" }.Gray();
                DockPanel.SetDock(more, Dock.Right);
                bar.Children.Add(more);
            }
            bar.Children.Add(new TextBlock { Text = card.Head ?? "", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis }.Gray());
            return bar;
        }

        /// <summary>回她一句：回车发送，Esc 关掉卡片。</summary>
        private static FrameworkElement Reply(CornerCard card, Action close)
        {
            var input = new TextBox { Template = SettingsTheme.BareText, Padding = new Thickness(0), FontSize = 13, Foreground = SettingsTheme.Text, Background = Brushes.Transparent, BorderThickness = new Thickness(0), VerticalContentAlignment = VerticalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            input.Follow(System.Windows.Controls.Primitives.TextBoxBase.CaretBrushProperty, nameof(PanelDress.Accent));
            // 换了纸、后面又排了一张都会重画：打了一半的字接着在
            input.Text = card.Draft;
            input.TextChanged += (_, _) => card.Draft = input.Text;
            input.Loaded += (_, _) => { if (card.Draft.Length > 0 && Window.GetWindow(input)?.IsActive == true) { input.Focus(); input.CaretIndex = input.Text.Length; } };
            input.KeyDown += (_, e) =>
            {
                try
                {
                    if (e.Key == Key.Escape) { e.Handled = true; close(); return; }
                    if (e.Key != Key.Enter) return;
                    e.Handled = true;
                    string text = input.Text;
                    close();
                    if (!string.IsNullOrWhiteSpace(text)) card.Reply(text.Trim());
                }
                catch (Exception ex) { Log.Write("角落卡片：回话出错 " + ex.Message); }
            };
            // 卡片是不抢焦点弹出的，点输入框时先激活窗口才能打字
            input.PreviewMouseDown += (_, _) => { var h = Window.GetWindow(input); if (h != null && !h.IsActive) h.Activate(); };
            var how = new TextBlock { Text = "Enter 发送", FontSize = 11, Foreground = SettingsTheme.SubText, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 14, 0), ToolTip = "Esc 收起" };
            DockPanel.SetDock(how, Dock.Right);
            var water = Composer.Water(input, "回她一句…");
            water.Margin = new Thickness(14, 0, 0, 1);
            water.VerticalAlignment = VerticalAlignment.Center;
            var line = new DockPanel { Children = { how, new Grid { Background = Brushes.Transparent, Children = { water, input } } } };
            return new Border { Height = 34, CornerRadius = new CornerRadius(17), Background = Brushes.White, BorderThickness = new Thickness(1), Margin = new Thickness(0, 4, 0, 0), Child = line }.Follow(Border.BorderBrushProperty, nameof(PanelDress.Edge));
        }

        /// <summary>底下一个入口；小纸条上面隔一道撕线，右边盖一枚小图。</summary>
        private static FrameworkElement Foot(CornerCard card, Action close)
        {
            var link = new TextBlock { Text = (card.LinkText ?? "打开看看") + " ›", FontSize = 11.5, Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center }.Gray();
            link.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                close();
                try { card.Link(); } catch (Exception ex) { Log.Write("角落卡片：打开失败 " + ex.Message); }
            };
            link.MouseEnter += (_, _) => link.Follow(TextBlock.ForegroundProperty, nameof(PanelDress.Accent));
            link.MouseLeave += (_, _) => link.Gray();
            if (card.Look != CardLook.Note) { link.Margin = new Thickness(0, 8, 0, 0); return link; }
            var row = new Grid { Height = 22, Margin = new Thickness(0, 6, 0, 0), Children = { link } };
            if (Outfit.Paper.Mark is { } mark) row.Children.Add(Stamp(mark, 22));
            var cut = new Line { X2 = 1, Stretch = Stretch.Fill, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 4, 3 }, SnapsToDevicePixels = true, Margin = new Thickness(0, 6, 0, 0) }.Follow(Shape.StrokeProperty, nameof(PanelDress.Edge));
            return new StackPanel { Children = { cut, row } };
        }

        /// <summary>话框底下的小尾巴。</summary>
        private static FrameworkElement Tail(PaperDress paper) => new Grid
        {
            Width = 16, Height = 9, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(26, 0, 0, -8), IsHitTestVisible = false,
            Children =
            {
                new Path { Data = Geometry.Parse("M0,0 H16 L5,8 Z"), Fill = paper.Fill },
                new Path { Data = Geometry.Parse("M0.5,0.5 L5,8 L15.5,0.5"), Stroke = paper.Rim, StrokeThickness = 1 },
            },
        };
    }
}
