#nullable enable
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using LolisChat.Features.Expression;

namespace LolisChat.Plugin
{
    /// <summary>画布上的一朵烟花（怎么走在 <see cref="Firework"/> 里算）：一段动画从升空走到散完，走完把自己从画布上拿掉。只在界面线程上用。</summary>
    internal sealed class FireworkBloom : FrameworkElement
    {
        /// <summary>金、橘、粉、紫、蓝、薄荷。浅色、深色桌面上都看得见。</summary>
        private static readonly Color[] Hues =
        {
            Color.FromRgb(0xFF, 0xB6, 0x2E), Color.FromRgb(0xFF, 0x86, 0x4F), Color.FromRgb(0xFF, 0x6F, 0x9F), Color.FromRgb(0xA0, 0x78, 0xF5), Color.FromRgb(0x42, 0xAA, 0xF8), Color.FromRgb(0x35, 0xC9, 0xAE),
        };
        /// <summary>四角的小星星，半径一格。</summary>
        private static readonly Geometry Star = Frozen(Geometry.Parse("M0,-1 Q0.16,-0.16 1,0 Q0.16,0.16 0,1 Q-0.16,0.16 -1,0 Q-0.16,-0.16 0,-1Z"));
        /// <summary>一帧几百粒，每粒浓淡、颜色都不一样：用过的画笔留着，分成几十档，不每粒现做，也不一粒叠一层透明。</summary>
        private static readonly Dictionary<int, Brush> Brushes = new();
        private const int Shades = 32, Steps = 8;
        /// <summary>连着边上化开的那圈光，一粒画成几倍大。</summary>
        private const double Glow = 2.4;

        private static readonly DependencyProperty ClockProperty = DependencyProperty.Register("Clock", typeof(double), typeof(FireworkBloom), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

        private readonly Firework.Bloom _bloom;

        private FireworkBloom(Firework.Bloom bloom) => _bloom = bloom;

        /// <param name="gone">散完、拿掉以后。</param>
        public static void Put(Canvas on, Firework.Bloom bloom, Action gone)
        {
            var one = new FireworkBloom(bloom) { IsHitTestVisible = false };
            Canvas.SetLeft(one, bloom.X);
            Canvas.SetTop(one, bloom.Y);
            on.Children.Add(one);
            double whole = bloom.Lift + bloom.Seconds;
            var clock = new DoubleAnimation(0, whole, TimeSpan.FromSeconds(whole)) { BeginTime = TimeSpan.FromSeconds(bloom.Wait) };
            clock.Completed += (_, _) => { on.Children.Remove(one); gone(); };
            one.BeginAnimation(ClockProperty, clock);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double clock = (double)GetValue(ClockProperty), age = (clock - _bloom.Lift) / _bloom.Seconds;
            if (clock <= 0 || age >= 1) return;   // 还没轮到它
            if (clock < _bloom.Lift + Firework.TailSeconds)   // 升空：尾巴从远到近画，最亮的那一点压在上面
                for (int i = Firework.Tail; i >= 0; i--)
                {
                    var dot = Firework.Streak(_bloom, clock, i);
                    if (dot.Opacity >= 0.02) dc.DrawEllipse(Paint(0, 1, dot.Turned, dot.Opacity, i < 3 ? Look.Hot : Look.Spark), null, new Point(dot.X, dot.Y), dot.Size / 2 * Glow, dot.Size / 2 * Glow);
                }
            if (age <= 0) return;
            int main = _bloom.Grains[0].Hue;
            if (age < 0.24)   // 炸开：一个亮点猛地胀开，照亮周围一圈，跟着就暗下去
            {
                double lit = 1 - age / 0.24, grow = 1 - Math.Pow(lit, 4), flash = _bloom.Radius * (0.12 + 0.5 * grow), glow = _bloom.Radius * (0.5 + 0.8 * grow);
                dc.DrawEllipse(Paint(main, main, 0, lit * lit * 0.55, Look.Halo), null, new Point(), glow, glow);
                dc.DrawEllipse(Paint(main, main, 0, Math.Pow(lit, 5), Look.Hot), null, new Point(), flash, flash);
            }
            bool hot = age < 0.14;   // 刚绽开时白亮，再显出颜色
            foreach (var grain in _bloom.Grains)
            {
                var dot = Firework.At(_bloom, grain, age);
                if (dot.Opacity < 0.02) continue;
                double half = dot.Size / 2;
                dc.DrawEllipse(Paint(grain.Hue, grain.Later, dot.Turned, dot.Opacity, hot ? Look.Hot : Look.Spark), null, new Point(dot.X, dot.Y), half * Glow, half * Glow);
                if (!grain.Star) continue;
                dc.PushTransform(new MatrixTransform(half * 2, 0, 0, half * 2, dot.X, dot.Y));
                dc.DrawGeometry(Paint(grain.Hue, grain.Later, dot.Turned, dot.Opacity, Look.Flat), null, Star);
                dc.Pop();
            }
        }

        /// <summary>平涂；一粒光（芯子亮、边上化开）；刚炸开的那一下（芯子更白更大）；照亮的一圈，越往外越淡。</summary>
        private enum Look { Flat, Spark, Hot, Halo }

        private static Brush Paint(int from, int to, double turned, double opacity, Look look)
        {
            int shade = Math.Clamp((int)Math.Round(opacity * Shades), 0, Shades), step = from == to ? 0 : (int)Math.Round(turned * Steps);
            int key = (((from * Firework.Hues + to) * (Steps + 1) + step) * (Shades + 1) + shade) * 4 + (int)look;
            if (Brushes.TryGetValue(key, out var brush)) return brush;
            double mix = (double)step / Steps;
            Color x = Hues[from], y = Hues[to];
            Color Of(double strong, double white)
            {
                byte One(byte a, byte b) { double c = a + (b - a) * mix; return (byte)(c + (255 - c) * white); }
                return Color.FromArgb((byte)(255 * strong * shade / Shades), One(x.R, y.R), One(x.G, y.G), One(x.B, y.B));
            }
            if (look == Look.Flat) return Brushes[key] = Frozen(new SolidColorBrush(Of(1, 0)));
            if (look == Look.Halo) return Brushes[key] = Frozen(new RadialGradientBrush(new GradientStopCollection { new(Of(1, 0.3), 0), new(Of(0.5, 0), 0.3), new(Of(0.16, 0), 0.65), new(Of(0, 0), 1) }));
            double white = look == Look.Hot ? 0.65 : 0.22, core = look == Look.Hot ? 0.3 : 0.14;
            return Brushes[key] = Frozen(new RadialGradientBrush(new GradientStopCollection
            {
                new(Of(1, white), 0), new(Of(1, white * 0.7), core), new(Of(1, 0), core + 0.12), new(Of(0.9, 0), 0.44), new(Of(0.28, 0), 0.58), new(Of(0, 0), 1),
            }));
        }

        private static T Frozen<T>(T one) where T : Freezable
        {
            one.Freeze();
            return one;
        }
    }
}
