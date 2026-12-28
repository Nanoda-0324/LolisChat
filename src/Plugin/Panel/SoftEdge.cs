#nullable enable
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 滚动的内容到了上下两头，慢慢淡进纸里，不齐刷刷切一刀。盖两条从纸色到透明的边，还有得滚的那头才有；不吃鼠标。
    /// 不用透明度蒙版：那样整页的字会变糊。
    /// </summary>
    internal static class SoftEdge
    {
        private const double High = 20;

        /// <summary>把 scroll 包起来，摆的时候摆返回的这个。</summary>
        public static Grid Around(ScrollViewer scroll)
        {
            Rectangle top = Edge(VerticalAlignment.Top), bottom = Edge(VerticalAlignment.Bottom);
            scroll.ScrollChanged += (_, _) =>
            {
                top.Visibility = scroll.VerticalOffset > 0.5 ? Visibility.Visible : Visibility.Hidden;
                bottom.Visibility = scroll.VerticalOffset < scroll.ScrollableHeight - 0.5 ? Visibility.Visible : Visibility.Hidden;
            };
            return new Grid { Children = { scroll, top, bottom } };
        }

        private static Rectangle Edge(VerticalAlignment side) =>
            new Rectangle { Height = High, VerticalAlignment = side, IsHitTestVisible = false, Visibility = Visibility.Hidden, Margin = new Thickness(0, 0, 12, 0) }   // 右边让开滚动条
                .Follow(Shape.FillProperty, nameof(PanelDress.Paper), paper => Fade(((SolidColorBrush)paper!).Color, side == VerticalAlignment.Top));

        private static Brush Fade(Color paper, bool down)
        {
            var clear = Color.FromArgb(0, paper.R, paper.G, paper.B);
            var brush = new LinearGradientBrush(down ? paper : clear, down ? clear : paper, 90);
            brush.Freeze();
            return brush;
        }
    }
}
