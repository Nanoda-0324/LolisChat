#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LolisChat.Features.Bond;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 斜着照进来的一两束光和光里的浮尘（<see cref="Sunbeams"/>），垫在内容后头，字不受影响。
    /// 一束光先算成一张小图：从头到尾一样亮，两边慢慢化开；之后只转它、改它的浓淡。
    /// </summary>
    internal sealed class LightBit : LiveBit
    {
        private const double Strength = 0.42;

        private readonly Sunbeams _sun = new Sunbeams(seed: 9);
        private readonly Shafts _shafts;
        private readonly Flock _dust = new Flock();
        private readonly Art _mote;

        public LightBit(Color color)
        {
            _shafts = new Shafts(_sun.Beams, color);
            Back = new Grid { Children = { _shafts, _dust } };
            var dot = new GeometryDrawing(new SolidColorBrush(Darker(color)), null, new EllipseGeometry(new Point(0, 0), 1, 1));
            dot.Freeze();
            _mote = new Art(dot, new Rect(-1, -1, 2, 2));
        }

        private static Color Darker(Color c) => Color.FromRgb((byte)(c.R * 0.94), (byte)(c.G * 0.82), (byte)(c.B * 0.6));

        public override void Step(double seconds, LiveRoom room)
        {
            _sun.Step(seconds, room.Wide, room.High);
            _shafts.Draw(_sun.Beams, room.Wide, room.High);
            foreach (var m in _sun.Motes) _dust.Put(m, _mote.Shape, Flock.At(_mote, m.X, m.Y, m.Size / 2), m.Glow);
            _dust.Sweep();
        }

        /// <summary>停住的一眼：小样用。</summary>
        public static void Still(DrawingContext dc, Color color, double wide, double high)
        {
            var beam = new Sunbeams(seed: 9).Beams[0];
            var (x, y) = Sunbeams.Source(wide);
            double far = Far(wide, high);
            dc.PushTransform(new TranslateTransform(x, y));
            dc.PushTransform(new RotateTransform(beam.Angle));
            dc.DrawImage(Shaft(beam, far, color), Span(beam, far));
            dc.Pop();
            dc.Pop();
        }

        private static double Far(double wide, double high) => Math.Sqrt(wide * wide + high * high) * 1.15 + 120;

        /// <summary>从 (0, 0) 往正下方照 far 那么远，占多大一块。</summary>
        private static Rect Span(Sunbeams.Beam b, double far) => new Rect(-(b.Near + b.Spread * far) / 2, 0, b.Near + b.Spread * far, far);

        private static BitmapSource Shaft(Sunbeams.Beam b, double far, Color color)
        {
            const int wide = 128, high = 96;
            var all = new byte[wide * high * 4];
            double most = b.Near + b.Spread * far;
            for (int y = 0; y < high; y++)
            {
                double half = (b.Near + b.Spread * far * y / (high - 1)) / most;   // 这一行占整张的几成
                for (int x = 0; x < wide; x++)
                {
                    double a = Strength * Sunbeams.Across(((x + 0.5) / wide * 2 - 1) / half);
                    int at = (y * wide + x) * 4;
                    (all[at], all[at + 1], all[at + 2], all[at + 3]) = ((byte)(color.B * a), (byte)(color.G * a), (byte)(color.R * a), (byte)(255 * a));
                }
            }
            var image = BitmapSource.Create(wide, high, 96, 96, PixelFormats.Pbgra32, null, all, wide * 4);
            image.Freeze();
            return image;
        }

        private sealed class Shafts : FrameworkElement
        {
            private readonly VisualCollection _all;
            private readonly RotateTransform[] _turn;
            private readonly TranslateTransform _from = new TranslateTransform();
            private readonly Color _color;
            private double _far;

            public Shafts(IReadOnlyList<Sunbeams.Beam> beams, Color color)
            {
                (_all, _color) = (new VisualCollection(this), color);
                IsHitTestVisible = false;
                _turn = beams.Select(_ => new RotateTransform()).ToArray();
                foreach (var turn in _turn) _all.Add(new DrawingVisual { Transform = new TransformGroup { Children = { turn, _from } } });
            }

            protected override int VisualChildrenCount => _all.Count;
            protected override Visual GetVisualChild(int index) => _all[index];

            public void Draw(IReadOnlyList<Sunbeams.Beam> beams, double wide, double high)
            {
                if (wide <= 0) return;
                (_from.X, _from.Y) = Sunbeams.Source(wide);
                double far = Far(wide, high);
                bool again = Math.Abs(far - _far) > 40;
                if (again) _far = far;
                for (int i = 0; i < beams.Count; i++)
                {
                    var one = (DrawingVisual)_all[i];
                    if (again) using (var dc = one.RenderOpen()) dc.DrawImage(Shaft(beams[i], _far, _color), Span(beams[i], _far));
                    if (Math.Abs(_turn[i].Angle - beams[i].Angle) > 0.015) _turn[i].Angle = beams[i].Angle;
                    if (Math.Abs(one.Opacity - beams[i].Glow) > 0.01) one.Opacity = beams[i].Glow;
                }
            }
        }
    }
}
