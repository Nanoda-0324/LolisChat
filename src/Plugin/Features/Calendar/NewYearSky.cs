#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 跨年倒数卡片的画面：入夜的天、会眨的星星、一轮大月亮（倒数写在月亮上，外圈是走着的进度），底下一排盖着雪的小屋，越近零点亮着的窗越多；
    /// 数到零全亮，两边喷一阵彩纸。只管画，开着时每秒三十帧，<see cref="Stop"/> 以后不再动。只在界面线程上用。
    /// </summary>
    internal sealed class NewYearSky : FrameworkElement
    {
        public const double Wide = 232, High = 206, MoonX = Wide / 2, MoonY = 94, Moon = 53;
        private const double Ring = Moon + 8, PaperSeconds = 5;

        private static readonly Color Cream = Color.FromRgb(0xFF, 0xF3, 0xD2), Gold = Color.FromRgb(0xFF, 0xD0, 0x7A);
        private static readonly Brush Night = Frozen(new LinearGradientBrush(new GradientStopCollection
        {
            new(Color.FromRgb(0x2C, 0x35, 0x5C), 0), new(Color.FromRgb(0x4B, 0x55, 0x86), 0.45), new(Color.FromRgb(0x8B, 0x82, 0xAA), 0.74), new(Color.FromRgb(0xDF, 0xB4, 0xAC), 1),
        }, 90));
        private static readonly Brush MoonFace = Frozen(new RadialGradientBrush(new GradientStopCollection { new(Color.FromRgb(0xFF, 0xFB, 0xEE), 0), new(Color.FromRgb(0xFF, 0xF4, 0xD8), 0.7), new(Color.FromRgb(0xFB, 0xE6, 0xBC), 1) }));
        private static readonly Brush Halo = Frozen(new RadialGradientBrush(new GradientStopCollection { new(Fade(Cream, 0.55), 0), new(Fade(Cream, 0.5), 0.5), new(Fade(Cream, 0.16), 0.72), new(Fade(Cream, 0), 1) }));
        private static readonly Brush Far = Solid(Color.FromRgb(0x56, 0x59, 0x86)), Near = Solid(Color.FromRgb(0x30, 0x37, 0x5F)), Dark = Solid(Color.FromRgb(0x47, 0x4F, 0x7C)), Snow = Solid(Color.FromRgb(0xEE, 0xF0, 0xFA)), Star = Solid(Cream), Lamp = Solid(Color.FromRgb(0xFF, 0xDD, 0x94));
        private static readonly Pen Track = FrozenPen(new Pen(Solid(Fade(Colors.White, 0.22)), 3)), Run = FrozenPen(new Pen(Solid(Gold), 3.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
        private static readonly Brush[] Papers = new[] { Gold, Color.FromRgb(0xF2, 0x9C, 0xA6), Color.FromRgb(0x9E, 0xC6, 0xEE), Color.FromRgb(0xC3, 0xAE, 0xEC), Cream }.Select(Solid).ToArray();
        private static readonly Geometry Edge = Frozen(new RectangleGeometry(new Rect(0, 0, Wide, High), 11, 11));

        private static readonly DependencyProperty ClockProperty = DependencyProperty.Register("Clock", typeof(double), typeof(NewYearSky), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        /// <summary>最后十秒，每跳一个数月亮亮一下：从 1 落到 0。</summary>
        private static readonly DependencyProperty BeatProperty = DependencyProperty.Register("Beat", typeof(double), typeof(NewYearSky), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

        private readonly List<(double x, double y, double size, double phase, double pace)> _stars = new();
        private readonly List<(Rect wall, bool gable, bool far)> _houses = new();
        private readonly List<Rect> _windows = new();
        private readonly List<(double x, double vx, double vy, double spin, Brush brush, double size, double late)> _papers = new();
        private double _zero = -1;

        public NewYearSky()
        {
            (Width, Height, IsHitTestVisible) = (Wide, High, false);
            var roll = new Random(2027);
            double R(double from, double to) => from + roll.NextDouble() * (to - from);
            while (_stars.Count < 26)
            {
                double x = R(8, Wide - 8), y = R(26, 138);
                if (Math.Sqrt((x - MoonX) * (x - MoonX) + (y - MoonY) * (y - MoonY)) > Ring + 7 && _stars.All(s => Math.Abs(s.x - x) + Math.Abs(s.y - y) > 13)) _stars.Add((x, y, R(0.8, 2.1), R(0, 6.3), R(1.1, 2.4)));
            }
            for (double x = -6; x < Wide;) { double w = R(20, 32); _houses.Add((new Rect(x, High - R(34, 46), w, 60), roll.Next(3) > 0, true)); x += w + R(-2, 3); }
            for (double x = -4; x < Wide - 8;)
            {
                double w = R(27, 38), h = R(20, 33);
                var wall = new Rect(x, High - h, w, h + 4);
                _houses.Add((wall, roll.Next(4) > 0, false));
                int across = w > 32 ? 3 : 2;
                for (double y = wall.Y + 5; y < High - 9; y += 10)
                    for (int i = 0; i < across; i++) _windows.Add(new Rect(x + w * (i + 1) / (across + 1) - 2.6, y, 5.2, 5.6));
                x += w + R(1, 5);
            }
            _windows = _windows.Where(r => r.X > 3 && r.Right < Wide - 3).OrderBy(_ => roll.Next()).ToList();
            for (int i = 0; i < 54; i++)
            {
                bool left = i % 2 == 0;
                _papers.Add((left ? -4 : Wide + 4, (left ? 1 : -1) * R(28, 128), -R(150, 292), R(-7, 7), Papers[roll.Next(Papers.Length)], R(3.4, 5.6), R(0, 0.5)));
            }
        }

        /// <summary>走了几成（0~1）。</summary>
        public Func<double> Gone { get; set; } = () => 0;

        public void Start()
        {
            _zero = -1;
            BeginAnimation(ClockProperty, Moving(new DoubleAnimation(0, 7200, TimeSpan.FromHours(2)) { RepeatBehavior = RepeatBehavior.Forever }));
        }

        public void Stop() => BeginAnimation(ClockProperty, null);

        public void Beat() => BeginAnimation(BeatProperty, Moving(new DoubleAnimation(1, 0, TimeSpan.FromSeconds(0.7))));

        /// <summary>零点：窗全亮，喷彩纸。</summary>
        public void Zero()
        {
            _zero = (double)GetValue(ClockProperty);
            Beat();
        }

        private static DoubleAnimation Moving(DoubleAnimation a)
        {
            Timeline.SetDesiredFrameRate(a, 30);
            return a;
        }

        protected override void OnRender(DrawingContext dc)
        {
            double clock = (double)GetValue(ClockProperty), beat = (double)GetValue(BeatProperty), gone = _zero >= 0 ? 1 : Math.Clamp(Gone(), 0, 1);
            dc.PushClip(Edge);
            dc.DrawRectangle(Night, null, new Rect(0, 0, Wide, High));
            foreach (var (x, y, size, phase, pace) in _stars)
            {
                double lit = 0.35 + 0.65 * Math.Pow(0.5 + 0.5 * Math.Sin(phase + clock * pace), 2);
                dc.PushOpacity(lit);
                if (size > 1.5) dc.DrawGeometry(Star, null, Spark(x, y, size * 1.9)); else dc.DrawEllipse(Star, null, new Point(x, y), size * 0.7, size * 0.7);
                dc.Pop();
            }

            var moon = new Point(MoonX, MoonY);
            double glow = Moon * (1.62 + 0.04 * Math.Sin(clock * 0.9) + 0.3 * beat);
            dc.PushOpacity(Math.Min(1, 0.7 + 0.3 * gone + 0.3 * beat));
            dc.DrawEllipse(Halo, null, moon, glow, glow);
            dc.Pop();
            dc.DrawEllipse(null, Track, moon, Ring, Ring);
            if (gone >= 0.999) dc.DrawEllipse(null, Run, moon, Ring, Ring);
            else if (gone > 0.002) dc.DrawGeometry(null, Run, Arc(moon, Ring, gone));
            dc.DrawEllipse(MoonFace, null, moon, Moon, Moon);

            foreach (var (wall, gable, far) in _houses) House(dc, wall, gable, far ? Far : Near, far);
            for (int i = 0; i < _windows.Count; i++)
            {
                double on = Math.Clamp(gone * (_windows.Count + 1) - i, 0, 1);
                dc.DrawRoundedRectangle(Dark, null, _windows[i], 1, 1);
                if (on <= 0) continue;
                dc.PushOpacity(on * (0.13 + 0.05 * Math.Sin(clock * 1.7 + i)));
                dc.DrawRoundedRectangle(Lamp, null, Rect.Inflate(_windows[i], 2.6, 2.6), 3.4, 3.4);
                dc.Pop();
                dc.PushOpacity(on);
                dc.DrawRoundedRectangle(Lamp, null, _windows[i], 1, 1);
                dc.Pop();
            }

            if (_zero >= 0 && clock - _zero is var t && t < PaperSeconds)
                foreach (var (x, vx, vy, spin, brush, size, late) in _papers)
                {
                    double s = t - late;
                    if (s <= 0) continue;
                    // 喷出来很快被风兜住，再慢慢飘下来
                    double drag = (1 - Math.Exp(-1.5 * s)) / 1.5, px = x + vx * drag + 5 * Math.Sin(s * 2.4 + spin), py = High - 24 + (vy - 46) * drag + 46 * s;
                    double fade = Math.Clamp((PaperSeconds - t) / 1.4, 0, 1);
                    dc.PushOpacity(fade);
                    dc.PushTransform(new MatrixTransform(Turned(spin * 40 + s * spin * 55, 0.3 + 0.7 * Math.Abs(Math.Cos(s * (2 + Math.Abs(spin) * 0.6))), px, py)));
                    dc.DrawRoundedRectangle(brush, null, new Rect(-size / 2, -size * 0.32, size, size * 0.64), 1, 1);
                    dc.Pop();
                    dc.Pop();
                }
            dc.Pop();
        }

        private static void House(DrawingContext dc, Rect wall, bool gable, Brush brush, bool far)
        {
            dc.DrawRectangle(brush, null, wall);
            double over = far ? 1 : 2, high = gable ? wall.Width * 0.36 : 0;
            if (gable)
            {
                dc.DrawGeometry(brush, null, Shape(new Point(wall.X - over, wall.Y + 0.5), new Point(wall.X + wall.Width / 2, wall.Y - high), new Point(wall.Right + over, wall.Y + 0.5)));
                if (far) return;
                // 屋顶上的雪：沿着两边斜坡一条
                dc.DrawGeometry(Snow, null, Shape(new Point(wall.X - over, wall.Y + 0.8), new Point(wall.X + wall.Width / 2, wall.Y - high - 1), new Point(wall.Right + over, wall.Y + 0.8), new Point(wall.Right + over - 3.2, wall.Y + 0.8), new Point(wall.X + wall.Width / 2, wall.Y - high + 2.6), new Point(wall.X - over + 3.2, wall.Y + 0.8)));
            }
            else if (!far) dc.DrawRoundedRectangle(Snow, null, new Rect(wall.X - 1, wall.Y - 1.6, wall.Width + 2, 3), 1.5, 1.5);
        }

        private static Geometry Shape(params Point[] at)
        {
            var g = new StreamGeometry();
            using (var c = g.Open()) { c.BeginFigure(at[0], true, true); c.PolyLineTo(at.Skip(1).ToList(), true, true); }
            return Frozen(g);
        }

        private static Geometry Spark(double x, double y, double r)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(x, y - r), true, true);
                foreach (var (dx, dy) in new[] { (1.0, 0.0), (0, 1), (-1, 0), (0, -1) }) c.QuadraticBezierTo(new Point(x, y), new Point(x + dx * r, y + dy * r), true, true);
            }
            return Frozen(g);
        }

        private static Geometry Arc(Point center, double r, double part)
        {
            double end = part * Math.PI * 2;
            var g = new StreamGeometry();
            using (var c = g.Open()) { c.BeginFigure(new Point(center.X, center.Y - r), false, false); c.ArcTo(new Point(center.X + r * Math.Sin(end), center.Y - r * Math.Cos(end)), new Size(r, r), 0, part > 0.5, SweepDirection.Clockwise, true, true); }
            return Frozen(g);
        }

        private static Matrix Turned(double degrees, double thin, double x, double y)
        {
            var m = Matrix.Identity;
            m.Scale(1, thin); m.Rotate(degrees); m.Translate(x, y);
            return m;
        }

        private static Color Fade(Color c, double a) => Color.FromArgb((byte)(255 * a), c.R, c.G, c.B);
        private static Brush Solid(Color c) => Frozen(new SolidColorBrush(c));
        private static T Frozen<T>(T one) where T : Freezable { one.Freeze(); return one; }
        private static Pen FrozenPen(Pen one) => Frozen(one);
    }
}
