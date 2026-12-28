#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using LolisChat.Features.Expression;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 她头边那一列飘字：一件事一块，一块里从上到下是心气、好感、数值（<see cref="FloatBlock"/>）。
    /// 连着来就在原地往上加、弹一下，停手一会儿再一起散。放哪一块、排在哪、往哪散都是算好的（<see cref="FloatRuns"/>、<see cref="SideColumn"/>），
    /// 这里只管画。只在界面线程上用；窗口和她头的位置由 <see cref="CompanionLayer"/> 给。
    /// </summary>
    internal sealed class FloatBlocks
    {
        private static readonly TimeSpan Fade = TimeSpan.FromSeconds(0.8);
        internal static readonly Color Pink = Color.FromRgb(0xFF, 0x4F, 0x86);
        private static readonly Color Slate = Color.FromRgb(0x5B, 0x6F, 0x91);
        private const double Size = 15, Between = 10;

        /// <summary>一块在界面上的样子。</summary>
        private sealed class View
        {
            public View(FloatBlock block) { Block = block; }
            public readonly FloatBlock Block;
            public readonly StackPanel Box = new StackPanel { IsHitTestVisible = false, RenderTransformOrigin = new Point(0.5, 0.5), Effect = Glow(5) };
            public readonly ScaleTransform Pop = new ScaleTransform(1, 1);
            public readonly TranslateTransform Move = new TranslateTransform();
            public readonly SideSlot Slot = new SideSlot();
            public readonly DispatcherTimer Stay = new DispatcherTimer { Interval = FloatRuns.Gap };
        }

        private readonly Func<Rect> _head;
        private readonly Func<(double Min, double Max)> _room;
        private readonly Func<PatDress?> _pat;
        private readonly FloatRuns _runs = new FloatRuns();
        private readonly List<View> _views = new List<View>();   // 按来的先后
        private bool _left;        // 这一列在头的左边（平常在右边）
        private double _width;     // 数值那格最宽多少

        /// <param name="head">她头那块在画布上的位置。</param>
        /// <param name="room">这一列左右最远能到哪（画布和屏幕里更近的）。</param>
        /// <param name="pat">他换上的摸头特效：摸的那块字跟着配套；null 是原来的粉色小心。</param>
        public FloatBlocks(Func<Rect> head, Func<(double, double)> room, Func<PatDress?> pat) { _head = head; _room = room; _pat = pat; }

        public void Morale(Canvas on, string why, double delta) => Show(on, _runs.Morale(why, delta, DateTime.Now));

        /// <summary>刚才那几下摸的心气晚到半拍：只改字，不弹、不重新计时。</summary>
        public void PatGain(double delta)
        {
            var b = _runs.PatGain(delta);
            var v = _views.Find(x => x.Block == b);
            if (v == null) return;
            Arrange(v);
        }

        public void Values(Canvas on, string from, IReadOnlyList<ValueDelta> items) => Show(on, _runs.Values(from, items, DateTime.Now));

        public void Line(Canvas on, string text, bool up) => Show(on, _runs.Line(text, up, DateTime.Now));

        /// <summary>她挪了、变大变小了。大小变了，头也不在原来的高度了：从头排一遍。</summary>
        public void Realign(bool resized)
        {
            if (_views.Count == 0) return;
            if (resized) foreach (var v in _views) { v.Slot.Top = double.NaN; v.Slot.Natural = Natural(v.Block); }
            Arrange();
        }

        /// <summary>全收掉（伴随层闲下来藏窗口、关掉时）。</summary>
        public void Clear() { foreach (var v in _views.ToList()) Remove(v); }

        private void Show(Canvas on, FloatBlock b)
        {
            var v = _views.Find(x => x.Block == b);
            bool fresh = v == null;
            if (v == null)
            {
                // 上一阵摸的正在淡掉：这一阵就在原地接着，不往下挪
                if (b.Still) foreach (var old in _views.Where(x => x.Block.Still).ToList()) Remove(old);
                v = new View(b);
                v.Box.RenderTransform = new TransformGroup { Children = { v.Pop, v.Move } };
                v.Slot.Natural = Natural(b);
                v.Stay.Tick += (_, __) => Leave(v);
                _views.Add(v);
                Panel.SetZIndex(v.Box, 1);   // 字在上，别让冒出来的小图盖住
                on.Children.Add(v.Box);
            }
            Arrange(v);
            var pop = new DoubleAnimation(fresh ? 0.6 : 1.25, 1, TimeSpan.FromSeconds(0.25)) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 } };
            v.Pop.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
            v.Pop.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
            v.Stay.Stop();
            v.Stay.Start();
        }

        /// <summary>只有它自己时该在的高度：摸的在头顶那条线上，别的靠下一点（和原来的心气飘字一样）。</summary>
        private double Natural(FloatBlock b)
        {
            var head = _head();
            return b.Still ? head.Top - 4 : head.Top + head.Height * (b.Down ? 0.6 : 0.4);
        }

        private void Fill(View v)
        {
            var box = v.Box;
            var b = v.Block;
            box.Children.Clear();
            var pat = b.Still ? _pat() : null;
            if (b.MoraleText is string morale) box.Children.Add(!b.MoraleUp ? Label(morale, Slate, Size) : Patted(pat, morale, Size));
            if (b.LikeText is string like) box.Children.Add(Label("♥ " + like, pat?.Word ?? Pink, Size));
            // 数值横着排，一行放不下就换行。不用 WrapPanel：换到左边时每一行都要靠右
            StackPanel? row = null;
            double used = 0;
            foreach (var (info, text) in b.Values)
            {
                var item = Item(info, text);
                item.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double wide = item.DesiredSize.Width;
                if (row == null || used + Between + wide > _width) { box.Children.Add(row = new StackPanel { Orientation = Orientation.Horizontal, Effect = Glow(3) }); used = wide; }
                else { item.Margin = new Thickness(Between, 0, 0, 0); used += Between + wide; }
                row.Children.Add(item);
            }
            foreach (FrameworkElement line in box.Children) line.HorizontalAlignment = _left ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        }

        private static FrameworkElement Item(PetValueInfo info, string text)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(info.Color));
            brush.Freeze();
            return Row(new Canvas { Width = 16, Height = 16, Children = { new Path { Data = Geometry.Parse(info.Icon), Fill = brush } } }, text, brush.Color, Size);
        }

        /// <summary>心气那行：平时是「♥ …」，换了摸头特效，前头那枚和字的颜色跟着它。</summary>
        internal static FrameworkElement Patted(PatDress? pat, string text, double size)
        {
            if (pat == null) return Label("♥ " + text, Pink, size);
            var row = Row(Wardrobe.Icon(pat.Sign, size * 1.25), text, pat.Word ?? Pink, size);
            row.Effect = Glow(3);
            return row;
        }

        /// <summary>一枚小图加几个字。光晕由外面一起加，不一个个加。</summary>
        private static StackPanel Row(FrameworkElement icon, string text, Color color, double size)
        {
            var words = Label(text, color, size);
            words.Effect = null;
            icon.Margin = new Thickness(0, 0, 3, 0);
            icon.VerticalAlignment = VerticalAlignment.Center;
            return new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, words } };
        }

        /// <summary>把还在的都重排；changed 是内容变了的那块。她挪了位置、该换边或变窄了，所有的都重写一遍。</summary>
        private void Arrange(View? changed = null)
        {
            var head = _head();
            var (min, max) = _room();
            var side = SideColumn.Side(head.Left - 2, head.Right + 2, min, max);
            bool moved = side != (_left, _width);
            (_left, _width) = side;
            foreach (var v in _views)
            {
                if (moved || v == changed) Fill(v);
                v.Box.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                v.Slot.Height = v.Box.DesiredSize.Height;
            }
            SideColumn.Stack(_views.Select(v => v.Slot));
            foreach (var v in _views)
            {
                Canvas.SetLeft(v.Box, SideColumn.X(_left, head.Left - 2, head.Right + 2, min, max, v.Box.DesiredSize.Width));
                Canvas.SetTop(v.Box, v.Slot.Top);
            }
        }

        /// <summary>停够了：一块一起散。</summary>
        private void Leave(View v)
        {
            v.Stay.Stop();
            _runs.Leave(v.Block);
            var way = SideColumn.Way(_views.Count(x => x.Slot.Top < v.Slot.Top), _views.Count, v.Block.Still, v.Block.Down);
            if (way != LeaveWay.Stay)
            {
                v.Slot.Sinking = way == LeaveWay.Down;
                v.Slot.Rising = way == LeaveWay.Up;
                v.Move.BeginAnimation(TranslateTransform.YProperty,
                    new DoubleAnimation(0, way == LeaveWay.Up ? -SideColumn.Rise : SideColumn.Sink, Fade) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } });
            }
            var fade = new DoubleAnimation(1, 0, Fade);
            fade.Completed += (_, __) => Remove(v);
            v.Box.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        private void Remove(View v)
        {
            v.Stay.Stop();
            _runs.Drop(v.Block);
            if (_views.Remove(v)) (v.Box.Parent as Canvas)?.Children.Remove(v.Box);
        }

        internal static TextBlock Label(string text, Color color, double size) => new TextBlock
        {
            Text = text,
            FontFamily = new FontFamily("Microsoft YaHei UI"),
            FontSize = size,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(color),
            Effect = Glow(3),
            IsHitTestVisible = false,
            RenderTransform = new ScaleTransform(1, 1),
            RenderTransformOrigin = new Point(0.5, 0.5),
        };

        /// <summary>白色光晕，字上一层、整块再一层：叠起来才够厚，深色桌面、她的头发上都看得清。</summary>
        private static Effect Glow(double radius) => new DropShadowEffect { Color = Colors.White, BlurRadius = radius, ShadowDepth = 0, Opacity = 1 };
    }
}
