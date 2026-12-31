#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using LolisChat.Features.Bond;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 聊天页顶上那条右边的「委托与心愿」：平时只有一个按钮，还有几件能做就带几；点开是一张卡片，今天的委托和她的心愿，
    /// 各自怎么算完成、做到哪、奖励、剩余时间都在上面（写什么见 <see cref="TodayBoard"/>）。开着时跟着顶上那条 5 秒刷一次，有变化才重画。
    /// </summary>
    internal sealed class TodayCard
    {
        private const double Wide = 348, MarkWide = 22;

        private readonly Popup _popup;
        private readonly StackPanel _page = new StackPanel { Width = Wide, Margin = new Thickness(16, 13, 14, 14) };
        private readonly TextBlock _count = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        private readonly Border _badge;
        private readonly RotateTransform _turn = new RotateTransform(0, 4, 2.25);
        private IReadOnlyList<TodayRow>? _quests;
        private TodayRow? _wish;
        private string _drawn = "";
        private long _shut;
        private Window? _over;

        /// <summary>按钮：摆在顶上那条的右边。</summary>
        public Border Key { get; }
        /// <summary>弹出来的那张（检查、出图用）。</summary>
        public FrameworkElement Card => (FrameworkElement)_popup.Child;
        public bool IsOpen => _popup.IsOpen;

        public TodayCard()
        {
            var name = new TextBlock { Text = "委托与心愿", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 1) }.Follow(TextBlock.ForegroundProperty, nameof(PanelDress.Ink));
            _badge = new Border { MinWidth = 14, Height = 14, CornerRadius = new CornerRadius(7), Padding = new Thickness(4, 0, 4, 0), Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = _count }.Follow(Border.BackgroundProperty, nameof(PanelDress.Accent));
            var arrow = new Path
            {
                Data = Geometry.Parse("M1,1 L4,4 L7,1"), StrokeThickness = 1.3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                Width = 8, Height = 5, RenderTransform = _turn, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0),
            }.Follow(Shape.StrokeProperty, nameof(PanelDress.Ink));
            Key = new Border
            {
                Height = 18, CornerRadius = new CornerRadius(9), Padding = new Thickness(9, 0, 8, 0), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center,
                Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { name, _badge, arrow } },
            }.Follow(Border.BackgroundProperty, nameof(PanelDress.Soft));
            Key.MouseEnter += (_, _) => Key.Opacity = 0.8;
            Key.MouseLeave += (_, _) => Key.Opacity = 1;

            var sheet = new Border
            {
                Background = Brushes.White, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Margin = new Thickness(12, 5, 12, 14),
                Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = 0.14 },
                Child = new ScrollViewer { Content = _page, MaxHeight = 460, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
            }.Follow(Border.BorderBrushProperty, nameof(PanelDress.Edge));
            sheet.Resources[typeof(ScrollBar)] = SlimScroll.Style;
            _popup = new Popup { PlacementTarget = Key, StaysOpen = false, AllowsTransparency = true, Child = sheet, Placement = PlacementMode.Custom };
            // 右边对齐按钮，往下摊开；下面放不下时翻到上面。size 不算外边那圈（留给影子的）
            _popup.CustomPopupPlacementCallback = (size, on, _) => new[]
            {
                new CustomPopupPlacement(new Point(on.Width - size.Width - 12, on.Height + 1), PopupPrimaryAxis.Horizontal),
                new CustomPopupPlacement(new Point(on.Width - size.Width - 12, -size.Height - 11), PopupPrimaryAxis.Horizontal),
            };
            _popup.Closed += (_, _) => { _shut = Environment.TickCount64; _turn.Angle = 0; };
            Key.MouseLeftButtonUp += (_, _) => { if (Environment.TickCount64 - _shut > 250) Open(); };   // 开着时点它，按下那一下就已经收起来了
        }

        /// <summary>有新的数：按钮上的件数跟着变，开着的话卡片也跟着变。两样都关着（都是 null）就整个不摆。</summary>
        public void Show(IReadOnlyList<TodayRow>? quests, TodayRow? wish)
        {
            (_quests, _wish) = (quests, wish);
            int open = quests?.Count(q => q.Mark == TodayMark.Open) ?? 0;
            _count.Text = open > 0 ? Core.Num.Format($"{open}") : "";
            _badge.Visibility = open > 0 ? Visibility.Visible : Visibility.Collapsed;
            Key.Visibility = quests != null || wish != null ? Visibility.Visible : Visibility.Collapsed;
            if (Key.Visibility != Visibility.Visible) Hide();
            else if (_popup.IsOpen) Draw();
        }

        public void Open()
        {
            if (_over == null && (_over = Window.GetWindow(Key)) != null) _over.StateChanged += (_, _) => { if (_over.WindowState == WindowState.Minimized) Hide(); };
            Skin.Put(Card, (PanelDress)Key.GetValue(Skin.NowProperty));   // 弹出来的不在主面板那棵树里，皮肤要自己给
            Draw();
            _turn.Angle = 180;
            _popup.IsOpen = true;
        }

        public void Hide() => _popup.IsOpen = false;

        /// <summary>照手上的数画（一样的不重画，免得滚到一半跳回去）。</summary>
        public void Draw()
        {
            string now = string.Join("\n", (_quests ?? Array.Empty<TodayRow>()).Append(_wish).Select(r => r?.ToString()));
            if (now == _drawn && _page.Children.Count > 0) return;
            _drawn = now;
            _page.Children.Clear();
            if (_quests != null)
            {
                _page.Children.Add(Head("今天的委托", "当日 24:00 结算"));
                if (_quests.Count == 0) _page.Children.Add(Line("今日暂无委托", SettingsTheme.SubText, 8));
                foreach (var q in _quests) _page.Children.Add(Row(q));
            }
            if (_wish != null)
            {
                if (_quests != null) _page.Children.Add(new Border { Height = 1, Margin = new Thickness(0, 14, 2, 12) }.Follow(Border.BackgroundProperty, nameof(PanelDress.Edge)));
                _page.Children.Add(Head("她的心愿", ""));
                _page.Children.Add(Row(_wish));
            }
            if ((_quests ?? Array.Empty<TodayRow>()).Append(_wish).Any(r => r is { Mark: TodayMark.Open } && r.Reward.StartsWith("心气", StringComparison.Ordinal)))
                _page.Children.Add(Line("心气越高，实际涨幅越小", SettingsTheme.Faint, 12));
        }

        private static FrameworkElement Head(string title, string side)
        {
            var name = new TextBlock { Text = title, FontSize = 13.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center }.Follow(TextBlock.ForegroundProperty, nameof(PanelDress.Ink));
            return Sides(name, new TextBlock { Text = side, FontSize = 11.5, Foreground = SettingsTheme.SubText, VerticalAlignment = VerticalAlignment.Center });
        }

        /// <summary>一件：左边一个记号，标题和剩余时间一行，底下是进度、怎么算、奖励。做完的、没赶上的淡下去。</summary>
        private static FrameworkElement Row(TodayRow r)
        {
            bool open = r.Mark == TodayMark.Open;
            var title = new TextBlock
            {
                Text = r.Title, FontSize = 13, FontWeight = open ? FontWeights.SemiBold : FontWeights.Normal, Foreground = open ? SettingsTheme.Text : SettingsTheme.SubText,
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            };
            var name = new DockPanel { HorizontalAlignment = HorizontalAlignment.Left };
            if (r.Tag.Length > 0)
            {
                var tag = SettingsTheme.Chip(r.Tag, SettingsTheme.PaleGold);
                DockPanel.SetDock(tag, Dock.Right);
                name.Children.Add(tag);
            }
            name.Children.Add(title);
            string missed = r.Mark == TodayMark.Missed && r.Progress.Length > 0 ? " · " + r.Progress : "";
            var side = new TextBlock { Text = r.Side + missed, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            if (open) side.Follow(TextBlock.ForegroundProperty, nameof(PanelDress.Ink)); else side.Foreground = SettingsTheme.SubText;

            var words = new StackPanel { Children = { Sides(name, side) } };
            if (open && r.Progress.Length > 0) words.Children.Add(Bar(r));
            if (r.How.Length > 0) words.Children.Add(Line(r.How, SettingsTheme.SubText, 4));
            if (r.Reward.Length > 0) words.Children.Add(Line((r.Mark == TodayMark.Done ? "已获得　" : "奖励　") + r.Reward, open ? SettingsTheme.Text : SettingsTheme.SubText, 4));

            var sign = Sign(r.Mark);
            sign.HorizontalAlignment = HorizontalAlignment.Left;
            sign.VerticalAlignment = VerticalAlignment.Top;
            sign.Margin = new Thickness(0, 3, 0, 0);
            DockPanel.SetDock(sign, Dock.Left);
            words.Margin = new Thickness(MarkWide - sign.Width, 0, 0, 0);
            return new DockPanel { Margin = new Thickness(0, 13, 0, 0), Children = { sign, words } };
        }

        private static FrameworkElement Bar(TodayRow r)
        {
            var fill = new ColumnDefinition { Width = new GridLength(r.Share, GridUnitType.Star) };
            var rest = new ColumnDefinition { Width = new GridLength(1 - r.Share, GridUnitType.Star) };
            var track = new Border { CornerRadius = new CornerRadius(2) }.Follow(Border.BackgroundProperty, nameof(PanelDress.Soft));
            Grid.SetColumnSpan(track, 2);
            var done = new Border { CornerRadius = new CornerRadius(2) }.Follow(Border.BackgroundProperty, nameof(PanelDress.Accent));
            var bar = new Grid { Height = 4, VerticalAlignment = VerticalAlignment.Center, ColumnDefinitions = { fill, rest }, Children = { track, done } };
            var number = new TextBlock { Text = r.Progress, FontSize = 11.5, Foreground = SettingsTheme.SubText, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(number, Dock.Right);
            return new DockPanel { Margin = new Thickness(0, 4, 0, 0), Children = { number, bar } };
        }

        /// <summary>记号：能做的是一个圈，完成的打勾，没赶上的一道横，还没出的是虚线圈。</summary>
        private static FrameworkElement Sign(TodayMark mark)
        {
            const double Size = 13;
            if (mark is TodayMark.Open or TodayMark.Waiting)
            {
                var ring = new Ellipse { Width = Size, Height = Size, StrokeThickness = 1.5 };
                if (mark == TodayMark.Open) return ring.Follow(Shape.StrokeProperty, nameof(PanelDress.Accent));
                ring.Stroke = SettingsTheme.Faint;
                ring.StrokeDashArray = new DoubleCollection { 1.6, 1.6 };
                return ring;
            }
            return new Path
            {
                Width = Size, Height = Size, Data = Geometry.Parse(mark == TodayMark.Done ? "M2,7 L5.2,10.2 L11,3.6" : "M3,6.5 L10,6.5"), StrokeThickness = 1.8,
                Stroke = mark == TodayMark.Done ? SettingsTheme.GrayGreen : SettingsTheme.Faint, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            };
        }

        private static TextBlock Line(string text, Brush color, double above) => new TextBlock { Text = text, FontSize = 12, Foreground = color, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, above, 0, 0) };

        /// <summary>一左一右摆一行，右边的写全，左边的放不下就省略。</summary>
        private static DockPanel Sides(FrameworkElement left, FrameworkElement right)
        {
            DockPanel.SetDock(right, Dock.Right);
            return new DockPanel { Children = { right, left } };
        }
    }
}
