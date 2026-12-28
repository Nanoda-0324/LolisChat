#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using LolisChat.Features.Bond;

namespace LolisChat.Plugin
{
    /// <summary>页面上随处亮一下的星星（<see cref="Twinkle"/>）。</summary>
    internal sealed class StarsBit : LiveBit
    {
        private readonly IReadOnlyList<Art> _art;
        private readonly Twinkle _sky;
        private readonly Flock _draw = new Flock();

        public StarsBit(IReadOnlyList<Art> art)
        {
            (_art, _sky) = (art, new Twinkle(art.Count, seed: 5));
            Back = _draw;
        }

        public override void Step(double seconds, LiveRoom room)
        {
            _sky.Step(seconds, room.Wide, room.High);
            foreach (var s in _sky.Stars) _draw.Put(s, _art[s.Kind].Shape, Flock.At(_art[s.Kind], s.X * room.Wide, s.Y * room.High, 0.55 + 0.45 * s.Glow), s.Glow);
            _draw.Sweep();
        }
    }

    /// <summary>一拨一拨飞过页面的纸飞机（<see cref="Flight"/>），身后拖着几道慢慢淡掉的流线。在飞的时候要快一点的节拍，不然看着一跳一跳。</summary>
    internal sealed class FlyerBit : LiveBit
    {
        private readonly Art _art;
        private readonly Flight _path = new Flight(seed: Environment.TickCount);
        private readonly Flock _draw = new Flock();
        private readonly Trails _trails;

        public FlyerBit(Art art, Color ink)
        {
            (_art, _trails) = (art, new Trails(ink));
            Back = new System.Windows.Controls.Grid { Children = { _trails, _draw } };
        }

        public override bool Lively => _path.Planes.Count > 0;

        /// <summary>天上几架。测试看。</summary>
        internal int Aloft => _path.Planes.Count;

        public override void Step(double seconds, LiveRoom room)
        {
            _path.Step(seconds, room.Wide, room.High);
            foreach (var p in _path.Planes) _draw.Put(p, _art.Shape, Placed(_art, p.X, p.Y, p.Size, p.Pitch, p.Right), 1);
            _draw.Sweep();
            _trails.Draw(_path.Planes);
        }

        public static Matrix Placed(Art art, double x, double y, double size, double pitch, bool right)
        {
            var at = Flock.At(art, 0, 0, size, -pitch);
            if (!right) at.Scale(-1, 1);
            at.Translate(x, y);
            return at;
        }

        /// <summary>流线：中间一道长的，两边翅膀各一道短的、细的；离飞机越远越淡越细。</summary>
        private sealed class Trails : FrameworkElement
        {
            /// <summary>一道线分几截，每截一支笔；三道线各离中间多远、多粗、多浓、多长（占记着的几成）。</summary>
            private const int Bands = 7;
            private static readonly (double off, double thick, double deep, double reach)[] Lines = { (0, 1.7, 0.6, 1), (-7, 1.1, 0.4, 0.55), (6, 1.1, 0.4, 0.5) };

            private readonly DrawingVisual _lines = new DrawingVisual();
            private readonly Pen[,] _pens = new Pen[Lines.Length, Bands];
            private bool _empty = true;

            public Trails(Color ink)
            {
                IsHitTestVisible = false;
                AddVisualChild(_lines);
                for (int k = 0; k < Lines.Length; k++)
                    for (int i = 0; i < Bands; i++)
                    {
                        double left = 1 - (i + 0.5) / Bands;   // 0 是最新的那截
                        var paint = new SolidColorBrush(ink) { Opacity = Lines[k].deep * left };
                        _pens[k, i] = new Pen(paint, Lines[k].thick * (0.45 + 0.55 * left)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                        _pens[k, i].Freeze();
                    }
            }

            protected override int VisualChildrenCount => 1;
            protected override Visual GetVisualChild(int index) => _lines;

            public void Draw(IReadOnlyList<Glider> planes)
            {
                if (planes.Count == 0 && _empty) return;
                _empty = planes.Count == 0;
                using var dc = _lines.RenderOpen();
                foreach (var p in planes)
                {
                    var dots = p.Trail.ToList();
                    if (dots.Count < 3) continue;
                    for (int k = 0; k < Lines.Length; k++) Line(dc, dots, k);
                }
            }

            private void Line(DrawingContext dc, List<Glider.Dot> dots, int k)
            {
                var (off, _, _, reach) = Lines[k];
                Point At(int i)
                {
                    var (a, b) = (dots[Math.Max(0, i - 1)], dots[Math.Min(dots.Count - 1, i + 1)]);
                    double dx = b.X - a.X, dy = b.Y - a.Y, far = Math.Max(0.01, Math.Sqrt(dx * dx + dy * dy));
                    return new Point(dots[i].X - dy / far * off, dots[i].Y + dx / far * off);
                }
                int Band(int i) => (int)(dots[i].Age / reach * Bands);
                // 最新的两点在机身底下，不画
                for (int i = dots.Count - 3; i > 0;)
                {
                    int band = Band(i);
                    if (band >= Bands) break;
                    var one = new StreamGeometry();
                    using (var g = one.Open())
                    {
                        g.BeginFigure(At(i), false, false);
                        do g.LineTo(At(--i), true, true); while (i > 0 && Band(i) == band);
                    }
                    one.Freeze();
                    dc.DrawGeometry(null, _pens[k, band], one);
                }
            }
        }
    }
}
