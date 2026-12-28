#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using LolisChat.Core;
using LolisChat.Features.Expression;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 晨间小报的版面，照一张小报纸排：报头（日期、天气），头条（昨天最值得说的一件，配昨天的画和她的一句），
    /// 底下「昨天」「今天」两栏，最后一行她的梦。写什么由 <see cref="MorningReport.Lay"/> 定，这里只管摆。
    /// </summary>
    internal static class MorningPaper
    {
        /// <summary>报头和她写的那几句用楷体，像手抄的；没有这个字体的电脑上退回平常的字。</summary>
        private static readonly FontFamily Hand = new FontFamily("KaiTi, STKaiti, Microsoft YaHei UI");

        public static FrameworkElement Build(MorningInput input, string? herLine, string? painting, DateTime now)
        {
            var lay = MorningReport.Lay(input);
            var page = new StackPanel { Children = { Masthead(now, MorningReport.Sky(input)), Lead(lay.Headline, herLine, painting) } };
            if (lay.Yesterday.Count + lay.Today.Count > 0) page.Children.Add(Columns(lay));
            if (lay.Dream != null)
            {
                page.Children.Add(Rule(new Thickness(0, 9, 0, 7), dashed: true));
                page.Children.Add(new TextBlock { Text = "昨晚的梦　" + lay.Dream, FontFamily = Hand, FontSize = 13, LineHeight = 19, TextWrapping = TextWrapping.Wrap }.Gray());
            }
            return page;
        }

        private static FrameworkElement Masthead(DateTime now, string? sky)
        {
            var title = new TextBlock { Text = "晨 间 小 报", FontFamily = Hand, FontSize = 25, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -4, 0, 5) }
                .Follow(TextBlock.ForegroundProperty, nameof(PanelDress.Accent));
            var line = new DockPanel { Margin = new Thickness(1, 4, 1, 4) };
            if (sky != null)
            {
                var weather = PaperCard.Small(sky);
                weather.TextAlignment = TextAlignment.Right;
                weather.MaxWidth = 190;
                DockPanel.SetDock(weather, Dock.Right);
                line.Children.Add(weather);
            }
            line.Children.Add(PaperCard.Small(now.ToString("M 月 d 日　", CultureInfo.InvariantCulture) + "星期" + "日一二三四五六"[(int)now.DayOfWeek]));
            return new StackPanel { Children = { title, Rule(default, thick: true), line, Rule(default) } };
        }

        /// <summary>头条：左边昨天的画，右边一行大字，底下她的一句。没有画就通栏。</summary>
        private static FrameworkElement Lead(string headline, string? herLine, string? painting)
        {
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(new TextBlock { Text = headline, FontSize = 15.5, FontWeight = FontWeights.SemiBold, LineHeight = 22, Foreground = SettingsTheme.Text, TextWrapping = TextWrapping.Wrap });
            if (!string.IsNullOrWhiteSpace(herLine))
                words.Children.Add(new TextBlock { Text = herLine.Trim(), FontFamily = Hand, FontSize = 14.5, LineHeight = 21, Foreground = SettingsTheme.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0) });
            var row = new DockPanel { Margin = new Thickness(0, 11, 0, 0) };
            if (painting != null && File.Exists(painting))
            {
                var art = PanelParts.Thumb(painting, 104, 104, "昨天的画");
                art.Margin = new Thickness(0, 0, 13, 0);
                art.VerticalAlignment = VerticalAlignment.Top;
                DockPanel.SetDock(art, Dock.Left);
                row.Children.Add(art);
            }
            row.Children.Add(words);
            return row;
        }

        private static FrameworkElement Columns(MorningLayout lay)
        {
            var grid = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            var both = new[] { ("昨天", lay.Yesterday), ("今天", lay.Today) }.Where(c => c.Item2.Count > 0).ToList();
            for (int i = 0; i < both.Count; i++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                var column = new StackPanel { Margin = new Thickness(i == 0 ? 0 : 13, 0, i == both.Count - 1 ? 0 : 13, 0) };
                column.Children.Add(new TextBlock { Text = both[i].Item1, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 3) }.Follow(TextBlock.ForegroundProperty, nameof(PanelDress.Accent)));
                foreach (string l in both[i].Item2)
                    column.Children.Add(new TextBlock { Text = l, FontSize = 12.5, LineHeight = 20, Foreground = SettingsTheme.Text, TextWrapping = TextWrapping.Wrap });
                Grid.SetColumn(column, i);
                grid.Children.Add(column);
                if (i == 0) continue;
                var between = new Border { Width = 1, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 2) }.Follow(Border.BackgroundProperty, nameof(PanelDress.Edge));
                Grid.SetColumn(between, i);
                grid.Children.Add(between);
            }
            return grid;
        }

        private static FrameworkElement Rule(Thickness margin, bool thick = false, bool dashed = false)
        {
            var line = new Line { X2 = 1, Stretch = Stretch.Fill, StrokeThickness = thick ? 2 : 1, SnapsToDevicePixels = true, Margin = margin };
            if (dashed) line.StrokeDashArray = new DoubleCollection { 4, 3 };
            return line.Follow(Shape.StrokeProperty, thick ? nameof(PanelDress.Accent) : nameof(PanelDress.Edge));
        }
    }
}
