#nullable enable
using System;
using System.Collections.Generic;

namespace LolisChat.Features.Bond
{
    /// <summary>
    /// 从右上角斜着照进来的一两束光：一束一直在，另一束过一阵来、过一阵走。一束光里头亮得一样匀，两边慢慢化开。空气里浮着细尘，飘进光里才亮。只算不画。
    /// </summary>
    public sealed class Sunbeams
    {
        /// <summary>一束光。Angle：从正下方往左偏多少度；Near：在光源那头多宽，Spread：每远一个像素宽多少；Glow：来了没有，0~1。</summary>
        public sealed class Beam
        {
            public double Angle, Near, Spread, Glow;
            internal double Home, Clock, Until;
            internal bool On;
        }

        /// <summary>一粒浮尘，页面坐标。</summary>
        public sealed class Mote
        {
            public double X, Y, Size, Glow;
            internal double Speed, Side, Phase, Pace;
        }

        /// <summary>来、走各要几秒；慢慢摆一个来回几秒、摆多少度；两边化开的占一半宽的几成。</summary>
        private const double FadeSeconds = 5, SwaySeconds = 46, Sway = 1.6, Soft = 0.75, MoteRoom = 17000;

        private readonly Random _roll;
        private readonly List<Mote> _motes = new List<Mote>();
        private double _clock;

        public Sunbeams(int seed)
        {
            _roll = new Random(seed);
            Beams = new[]
            {
                new Beam { Home = 48, Angle = 48, Near = 90, Spread = 0.2, Glow = 1, On = true, Until = double.MaxValue },
                new Beam { Home = 70, Angle = 70, Near = 60, Spread = 0.12, Until = 6 },
            };
        }

        public IReadOnlyList<Beam> Beams { get; }
        public IReadOnlyList<Mote> Motes => _motes;

        /// <summary>光从哪儿来：页面右上角外面一点。</summary>
        public static (double x, double y) Source(double wide) => (wide + 40, -90);

        /// <summary>离一束光正中多远（0 正中，1 边上）的地方多亮：中间一大片一样匀，往两边慢慢没了。</summary>
        public static double Across(double off)
        {
            double t = Math.Clamp((1 - Math.Abs(off)) / Soft, 0, 1);
            return t * t * (3 - 2 * t);
        }

        public void Step(double seconds, double wide, double high)
        {
            _clock += seconds;
            foreach (var b in Beams)
            {
                b.Clock += seconds;
                if (b.Clock >= b.Until)
                {
                    b.On = !b.On;
                    (b.Clock, b.Until) = (0, 16 + _roll.NextDouble() * 12);
                    if (b.On && b.Glow <= 0) b.Home = _roll.NextDouble() < 0.5 ? 21 + _roll.NextDouble() * 5 : 68 + _roll.NextDouble() * 6;   // 在那一束的左边或右边，离开一点
                }
                b.Glow = Math.Clamp(b.Glow + (b.On ? seconds : -seconds) / FadeSeconds, 0, 1);
                b.Angle = b.Home + Sway * Math.Sin(_clock / SwaySeconds * Math.PI * 2 + b.Near);
            }
            int want = (int)Math.Clamp(wide * high / MoteRoom, 8, 40);
            while (_motes.Count < want) _motes.Add(Fresh(new Mote(), wide, _roll.NextDouble() * high));
            if (_motes.Count > want) _motes.RemoveRange(want, _motes.Count - want);
            foreach (var m in _motes)
            {
                m.Phase += seconds;
                m.Y -= m.Speed * seconds;
                m.X += (m.Side + 3 * Math.Sin(m.Phase / m.Pace * Math.PI * 2)) * seconds;
                if (m.Y < -6 || m.X < -10 || m.X > wide + 10) Fresh(m, wide, high + 4);
                double lit = 0;
                foreach (var b in Beams) lit = Math.Max(lit, b.Glow * Lit(b, m.X, m.Y, wide));
                m.Glow = 0.08 + 0.92 * lit * (0.7 + 0.3 * Math.Sin(m.Phase * 1.7));
            }
        }

        /// <summary>页面上 (x, y) 被这束光照得多亮。</summary>
        private static double Lit(Beam b, double x, double y, double wide)
        {
            var (sx, sy) = Source(wide);
            double turn = b.Angle * Math.PI / 180, dx = x - sx, dy = y - sy;
            double along = -Math.Sin(turn) * dx + Math.Cos(turn) * dy, side = Math.Cos(turn) * dx + Math.Sin(turn) * dy;
            return along <= 0 ? 0 : Across(side / ((b.Near + b.Spread * along) / 2));
        }

        private Mote Fresh(Mote m, double wide, double y)
        {
            m.X = _roll.NextDouble() * wide;
            m.Y = y;
            m.Size = 1.6 + _roll.NextDouble() * 2.2;
            m.Speed = 3 + _roll.NextDouble() * 5;
            m.Side = (_roll.NextDouble() - 0.6) * 4;
            m.Pace = 5 + _roll.NextDouble() * 6;
            m.Phase = _roll.NextDouble() * 10;
            return m;
        }
    }
}
