#nullable enable
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using LolisChat.Features.Play;

namespace LolisChat.Plugin
{
    /// <summary>游戏里能出的那几样怎么画：骰子点数用图形画（字体里的骰子太细，看不清），别的照图标那个字符写。</summary>
    internal static class PlayFace
    {
        private const string Dice = "⚀⚁⚂⚃⚄⚅";
        /// <summary>三乘三的格子里哪几格有点（从左上往右数）。</summary>
        private static readonly int[][] Pips = { new[] { 4 }, new[] { 2, 6 }, new[] { 2, 4, 6 }, new[] { 0, 2, 6, 8 }, new[] { 0, 2, 4, 6, 8 }, new[] { 0, 2, 3, 5, 6, 8 } };
        private static readonly FontFamily Emoji = new FontFamily("Segoe UI Emoji, Segoe UI Symbol");

        /// <param name="part">颜色跟着皮肤的哪一样（<see cref="PanelDress"/> 里的名字）：开着的时候换皮肤也跟着变。</param>
        public static FrameworkElement Draw(GameFace face, double size, string part)
        {
            int n = Dice.IndexOf(face.Icon, System.StringComparison.Ordinal);
            if (n < 0) return new TextBlock { Text = face.Icon, FontFamily = Emoji, FontSize = size * 0.8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }.Follow(TextBlock.ForegroundProperty, part);
            double dot = size * 0.17, step = size * 0.25;
            var c = new Canvas { Width = size, Height = size };
            c.Children.Add(new Rectangle { Width = size, Height = size, RadiusX = size * 0.2, RadiusY = size * 0.2, StrokeThickness = size * 0.055, Fill = SettingsTheme.CardBg }.Follow(Shape.StrokeProperty, part));
            foreach (int at in Pips[n])
            {
                var p = new Ellipse { Width = dot, Height = dot, Fill = SettingsTheme.GrayPink };
                if (n != 0) p.Follow(Shape.FillProperty, part);
                Canvas.SetLeft(p, size / 2 + (at % 3 - 1) * step - dot / 2);
                Canvas.SetTop(p, size / 2 + (at / 3 - 1) * step - dot / 2);
                c.Children.Add(p);
            }
            return c;
        }
    }
}
