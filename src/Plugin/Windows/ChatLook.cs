using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LolisChat.Plugin
{
    /// <summary>聊天、工作台、几个小窗口共用的几样：颜色、按钮、一句话的话框。字和按钮都是 <see cref="SettingsTheme"/> 的，跟着皮肤变的写在 <see cref="Skin"/>。</summary>
    internal static class ChatLook
    {
        public static readonly Brush WindowBg = SettingsTheme.Background;
        public static readonly Brush Divider = SettingsTheme.CardBorder;
        public static readonly Brush Text = SettingsTheme.Text;
        public static readonly Brush SubText = SettingsTheme.SubText;
        public static readonly Brush CardBg = SettingsTheme.CardBg;
        public static readonly Brush Ok = SettingsTheme.Ok;
        public static readonly Brush Bad = SettingsTheme.Bad;

        /// <summary>底是强调色的主按钮；secondary = 白底细边的。</summary>
        public static Button Button(string text, bool secondary = false)
        {
            var b = SettingsTheme.Button(text, primary: !secondary);
            b.MinWidth = 72;
            b.Margin = new Thickness(0);
            return b;
        }

        /// <summary>靠右一排两个按钮：左边次要的，右边主要的。</summary>
        public static StackPanel ActionRow(Button second, Button main)
        {
            main.Margin = new Thickness(8, 0, 0, 0);
            return new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0), Children = { second, main } };
        }

        /// <summary>一句话：自己的靠右、和侧栏一个颜色，她的靠左、白的；文字可选中复制。</summary>
        public static Border Bubble(string text, bool mine, double sideGap = 64)
        {
            var words = new TextBox
            {
                Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Template = SettingsTheme.BareText, BorderThickness = new Thickness(0),
                Background = Brushes.Transparent, Foreground = Text, FontSize = 14, Padding = new Thickness(0),
            }.Follow(System.Windows.Controls.Primitives.TextBoxBase.SelectionBrushProperty, nameof(PanelDress.Accent));
            TextBlock.SetLineHeight(words, 20);
            var bubble = new Border
            {
                Child = words, Background = CardBg, BorderThickness = new Thickness(1), CornerRadius = mine ? new CornerRadius(16, 4, 16, 16) : new CornerRadius(4, 16, 16, 16), Padding = new Thickness(12, 7, 12, 8),
                Margin = mine ? new Thickness(sideGap, 6, 0, 6) : new Thickness(0, 6, sideGap, 6),
                HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            }.Follow(Border.BorderBrushProperty, nameof(PanelDress.Edge));
            return mine ? bubble.Follow(Border.BackgroundProperty, nameof(PanelDress.Side)) : bubble;
        }
    }
}
