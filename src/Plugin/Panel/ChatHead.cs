#nullable enable
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace LolisChat.Plugin
{
    /// <summary>顶上那一行现在写什么：心气、她的心愿、开着的委托（没有就空着）。Numbers：开口欲、心情、他在不在；null = 这一行关着。</summary>
    internal sealed record ChatFace(double Morale, string Level, string? MoraleTip, string Wish, string? WishTip, string Quest, string? QuestTip, string? Numbers);

    /// <summary>
    /// 聊天栏顶上细细一条白卡片：心气条（头上一枚小珠）、档位、她惦记的心愿、现在的委托。和底下的输入框一样的白底细边，
    /// 上下两张夹着中间的话，一眼分得开。「开口欲」那一行平时收着，点档位后面的小箭头才摆出来，摆没摆记着。
    /// </summary>
    internal sealed class ChatHead : Border
    {
        private const double Long = 64, Bead = 12, High = 18;

        private readonly DockPanel _line = new DockPanel { Height = High };
        private readonly Border _fill = new Border { Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
        private readonly Image _knob = new Image { Width = Bead, Height = Bead, HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false };
        private readonly TextBlock _level = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 1) };
        private readonly TextBlock _wish = Words(), _quest = Words();
        private readonly Border _arrow;
        private readonly RotateTransform _turn = new RotateTransform(0, 4.5, 2.5);
        private readonly TextBlock _numbers = new TextBlock { FontSize = 12, Foreground = SettingsTheme.SubText, TextWrapping = TextWrapping.Wrap };
        private readonly Border _row;
        private readonly Action<bool> _keep;
        private bool _open;

        /// <param name="open">「开口欲」那一行上次摆着没有；keep：摆出来、收起来时记下。</param>
        public ChatHead(bool open, Action<bool> keep)
        {
            _open = open;
            _keep = keep;
            _knob.Follow(Image.SourceProperty, nameof(PanelDress.Knob));
            _fill.Follow(Border.BackgroundProperty, nameof(PanelDress.Accent));
            _level.Follow(TextBlock.ForegroundProperty, nameof(PanelDress.Ink));
            var track = new Border { Height = 4, CornerRadius = new CornerRadius(2) }.Follow(Border.BackgroundProperty, nameof(PanelDress.Soft));
            var bar = new Grid { Width = Long, Height = Bead, VerticalAlignment = VerticalAlignment.Center, Children = { track, _fill, _knob } };
            _arrow = Arrow();
            var mood = new StackPanel { Orientation = Orientation.Horizontal, Children = { bar, _level, _arrow } };
            DockPanel.SetDock(mood, Dock.Left);
            _line.Children.Add(mood);
            _wish.MaxWidth = 220;
            _line.Children.Add(After(_wish));
            _line.Children.Add(After(_quest));   // 最后一样占剩下的地方，放不下的省略
            // 细线隔开，还在这张卡片里
            _row = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 5, 0, 1), Margin = new Thickness(0, 5, 0, 0), Child = _numbers }.Follow(BorderBrushProperty, nameof(PanelDress.Edge));
            Child = new StackPanel { Children = { _line, _row } };
            Background = Brushes.White;
            CornerRadius = new CornerRadius(12);
            BorderThickness = new Thickness(1);
            Padding = new Thickness(12, 5, 12, 5);
            this.Follow(BorderBrushProperty, nameof(PanelDress.Edge));
            this.Follow(MarginProperty, nameof(PanelDress.TrimHigh), trim => new Thickness(14, trim is > 0.0 ? 3 : 10, 14, 4));   // 上沿有花边的，靠它近一点；左右和输入框对齐
        }

        /// <param name="line">顶上那一行摆不摆（设置里能关）。关了的话「开口欲」没有箭头可点，开着就一直摆着。</param>
        public void Show(ChatFace face, bool line)
        {
            double at = (Long - Bead) * Math.Clamp(face.Morale / 100, 0, 1);   // 小珠的左边：两头都整枚露在条里面
            _fill.Width = at + Bead / 2;
            _knob.Margin = new Thickness(at, 0, 0, 0);
            _level.Text = face.Level;
            _level.ToolTip = face.MoraleTip;
            Write(_wish, face.Wish, face.WishTip);
            Write(_quest, face.Quest, face.QuestTip);
            _numbers.Text = face.Numbers ?? "";
            _line.Visibility = line ? Visibility.Visible : Visibility.Collapsed;
            _arrow.Visibility = face.Numbers != null ? Visibility.Visible : Visibility.Collapsed;
            _row.Visibility = face.Numbers != null && (_open || !line) ? Visibility.Visible : Visibility.Collapsed;
            Visibility = line || face.Numbers != null ? Visibility.Visible : Visibility.Collapsed;
            _row.BorderThickness = new Thickness(0, line ? 1 : 0, 0, 0);
            _row.Padding = new Thickness(0, line ? 5 : 0, 0, line ? 1 : 0);
            _row.Margin = new Thickness(0, line ? 5 : 0, 0, 0);
            Turn();
        }

        private static TextBlock Words() => new TextBlock { FontSize = 12, Foreground = SettingsTheme.SubText, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 1), TextTrimming = TextTrimming.CharacterEllipsis };

        /// <summary>前面隔一条小竖线。</summary>
        private static DockPanel After(TextBlock words)
        {
            var split = new Border { Width = 1, Height = 10, Margin = new Thickness(9, 1, 9, 0) }.Follow(Border.BackgroundProperty, nameof(PanelDress.Edge));
            DockPanel.SetDock(split, Dock.Left);
            var part = new DockPanel { VerticalAlignment = VerticalAlignment.Center, Children = { split, words } };
            DockPanel.SetDock(part, Dock.Left);
            return part;
        }

        /// <summary>没有的那样连小竖线一起收起来。</summary>
        private static void Write(TextBlock words, string text, string? tip)
        {
            words.Text = text;
            words.ToolTip = tip;
            ((DockPanel)words.Parent).Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Turn()
        {
            _turn.Angle = _open ? 180 : 0;
            _arrow.Background = Brushes.Transparent;
            _arrow.ToolTip = _open ? "收起来" : "开口欲、心情、在不在";
        }

        private Border Arrow()
        {
            var tip = new Path { Data = Geometry.Parse("M1,1 L4.5,4.5 L8,1"), Stroke = SettingsTheme.SubText, StrokeThickness = 1.3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Width = 9, Height = 5.5, RenderTransform = _turn, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var box = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Margin = new Thickness(2, 0, 0, 0), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, Child = tip };
            box.MouseLeftButtonUp += (_, _) =>
            {
                _open = !_open;
                _keep(_open);
                _row.Visibility = _open ? Visibility.Visible : Visibility.Collapsed;
                Turn();
            };
            return box;
        }
    }
}
