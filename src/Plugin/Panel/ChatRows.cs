#nullable enable
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using LolisChat.Core;

namespace LolisChat.Plugin
{
    /// <summary>聊天记录里的一行一行：日期、中间的小字、画好了的一张小卡、一来一回的话。颜色跟着皮肤，穿了对话框样式的跟着那一身。</summary>
    internal static class ChatRows
    {
        /// <summary>两边的细线、小图，中间「12 月 25 日 周五」。</summary>
        public static FrameworkElement Day(DateTime day)
        {
            Border Line() => new Border { Width = 36, Height = 1, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 1, 7, 0) }.Follow(Border.BackgroundProperty, nameof(PanelDress.Line));
            Grid Bead()
            {
                var icon = new Image { Width = 11, Height = 11 }.Follow(Image.SourceProperty, nameof(PanelDress.Bead));
                return new Grid { VerticalAlignment = VerticalAlignment.Center, Children = { icon, Dot().ShowIf(nameof(PanelDress.Bead), not: true) } };
            }
            var text = Small(day.ToString("M 月 d 日 ", CultureInfo.InvariantCulture) + Txt.WeekDay(day), 11);
            text.Margin = new Thickness(7, 0, 7, 1);
            return new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 8), Children = { Line(), Bead(), text, Bead(), Line() } };
        }

        /// <summary>中间一行小字，两边各一枚小菱形，没有底色。</summary>
        public static FrameworkElement Note(string text, string? tip = null)
        {
            var words = Small(text, 12);
            words.TextWrapping = TextWrapping.Wrap;
            words.TextAlignment = TextAlignment.Center;
            words.Margin = new Thickness(8, 0, 8, 1);
            var row = new Grid { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(24, 4, 24, 6), ToolTip = tip, Background = Brushes.Transparent };
            foreach (var width in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto }) row.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            var right = Dot();
            Grid.SetColumn(words, 1);
            Grid.SetColumn(right, 2);
            row.Children.Add(Dot());
            row.Children.Add(words);
            row.Children.Add(right);
            return row;
        }

        /// <summary>画好了：摆一张大的在中间，不写字；点了去相册里看。text 是「画作完成」或「怎么回事 · 画的什么」，停在图上才看得到。</summary>
        public static FrameworkElement Painting(string text, string file, string? tip, Action open)
        {
            var card = new Border
            {
                CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Background = Brushes.White, Padding = new Thickness(5), Margin = new Thickness(0, 4, 0, 14), HorizontalAlignment = HorizontalAlignment.Center,
                ToolTip = text + (tip == null ? "" : " · " + tip) + "\n点击打开相册", Cursor = System.Windows.Input.Cursors.Hand, Child = PanelParts.Picture(file, PaintingSize),
            }.Follow(Border.BorderBrushProperty, nameof(PanelDress.Edge));
            card.MouseLeftButtonUp += (_, _) => open();
            return card;
        }

        /// <summary>聊天里的画，长边多大。</summary>
        private const double PaintingSize = 300;

        /// <summary>她写给他的小纸条：中间一张纸，用他选的贴纸样式，和右下角弹出来的那张一个样；点了去回忆册。</summary>
        public static FrameworkElement Letter(string text, PaperDress paper, string? tip, Action open)
        {
            var sheet = PaperCard.Sheet(paper, PaperCard.Letter(text), paper.Edge, new Thickness(20, 16, 20, 12));
            sheet.MinWidth = 220;
            var all = new Grid { MaxWidth = LetterWidth, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(24, 14, 24, 18), Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = (tip == null ? "" : tip + "\n") + "点击打开回忆册", Children = { sheet, PaperCard.Tape(paper) } };
            if (paper.Mark is { } mark)
            {
                var stamp = PaperCard.Stamp(mark, 26);
                stamp.Margin = new Thickness(0, -9, -7, 0);
                all.Children.Add(stamp);
            }
            all.MouseLeftButtonUp += (_, _) => open();
            return all;
        }

        /// <summary>聊天里的小纸条最宽多少。</summary>
        private const double LetterWidth = 360;

        /// <summary>他发来的一张表情图：没有话框，靠右，时刻写在左边。</summary>
        public static FrameworkElement Sent(ChatLine line, FrameworkElement pic)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 0, 10), Children = { pic } };
            if (line.At == DateTime.MinValue) return row;
            var when = Small(line.At.ToString("HH:mm", CultureInfo.InvariantCulture), 11);
            when.VerticalAlignment = VerticalAlignment.Bottom;
            when.Margin = new Thickness(8, 0, 8, 1);
            row.Children.Insert(0, when);
            return row;
        }

        /// <summary>一句话，时刻写在旁边；她那会儿在做什么跟在时刻后面。above、below：上下多让几像素（话框上坐着、吊着东西）。link、pic：跟在话下面的链接、表情图。</summary>
        public static FrameworkElement Said(ChatLine line, Border bubble, double above = 0, double below = 0, FrameworkElement? pic = null, FrameworkElement? link = null)
        {
            if (pic != null || link != null)
            {
                var said = Said(line, bubble, above, below);
                said.Margin = new Thickness(0, above, 0, (link != null ? 3 : 6) + below);
                var all = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, Children = { said } };
                if (link != null)
                {
                    link.HorizontalAlignment = HorizontalAlignment.Left;
                    link.Margin = new Thickness(6, 0, 0, pic != null ? 6 : 12);
                    all.Children.Add(link);
                }
                if (pic != null)
                {
                    pic.Margin = new Thickness(4, 0, 0, 10);
                    all.Children.Add(pic);
                }
                return all;
            }
            bubble.Margin = new Thickness(0);
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = line.IsUser ? HorizontalAlignment.Right : HorizontalAlignment.Left, Margin = new Thickness(0, above, 0, 10 + below) };
            row.Children.Add(bubble);
            if (line.At == DateTime.MinValue) return row;
            var when = Small(line.At.ToString("HH:mm", CultureInfo.InvariantCulture) + (!line.IsUser && !string.IsNullOrEmpty(line.Doing) ? "　" + line.Doing : ""), 11);
            when.VerticalAlignment = VerticalAlignment.Bottom;
            when.Margin = new Thickness(8, 0, 8, 1);
            row.Children.Insert(line.IsUser ? 0 : 1, when);
            return row;
        }

        /// <summary>话框穿上他选的那一身（没选就原样）：底色、花纹、细边，身上的装点（<see cref="TalkTrim"/>）垫在字底下。</summary>
        public static Border Dress(Border bubble, bool mine, ChatDress? dress, TalkParts parts)
        {
            if (dress == null) return bubble;
            var side = mine ? dress.His : dress.Hers;
            bubble.Background = side.Page;
            bubble.BorderBrush = side.Edge;
            var words = (FrameworkElement)bubble.Child;
            bubble.Child = null;
            words.Margin = bubble.Padding;
            bubble.Padding = new Thickness(0);
            bubble.Child = new Grid { Children = { new TalkTrim(dress, mine, parts, bubble.CornerRadius, TalkFit.Bubble), words } };
            return bubble;
        }

        private static TextBlock Small(string text, double size) => new TextBlock { Text = text, FontSize = size, Foreground = SettingsTheme.SubText, VerticalAlignment = VerticalAlignment.Center };

        private static Rectangle Dot() => new Rectangle { Width = 4, Height = 4, RenderTransform = new RotateTransform(45, 2, 2), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center }.Follow(Shape.FillProperty, nameof(PanelDress.Dot));
    }
}
