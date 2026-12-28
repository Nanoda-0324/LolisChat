#nullable enable
using System;
using System.Collections.Generic;

namespace LolisChat.Features.Bond
{
    /// <summary>随处亮一下、又暗下去的星星：各亮各的，暗了换个地方再来。X、Y 是 0~1，占页面的几成。只算不画。</summary>
    public sealed class Twinkle
    {
        public sealed class Star
        {
            public double X, Y;
            public int Kind;
            /// <summary>这会儿多亮，0~1。</summary>
            public double Glow;
            internal double Clock, Wait, Span, Peak;
        }

        /// <summary>多少平方像素一颗。</summary>
        private const double Room = 13000;
        private const int Fewest = 5, Most = 40;

        private readonly int _kinds;
        private readonly Random _roll;
        private readonly List<Star> _stars = new List<Star>();

        public Twinkle(int kinds, int seed) => (_kinds, _roll) = (kinds, new Random(seed));

        public IReadOnlyList<Star> Stars => _stars;

        public void Step(double seconds, double wide, double high)
        {
            int want = (int)Math.Clamp(wide * high / Room, Fewest, Most);
            while (_stars.Count < want) { var s = Fresh(new Star()); s.Clock = _roll.NextDouble() * (s.Wait + s.Span); _stars.Add(s); }
            if (_stars.Count > want) _stars.RemoveRange(want, _stars.Count - want);
            foreach (var s in _stars)
            {
                s.Clock += seconds;
                double t = (s.Clock - s.Wait) / s.Span;
                if (t >= 1) { Fresh(s); t = 0; }
                double wave = t <= 0 ? 0 : Math.Sin(t * Math.PI);
                s.Glow = wave * wave * s.Peak;
            }
        }

        private Star Fresh(Star s)
        {
            s.Kind = _roll.Next(Math.Max(1, _kinds));
            s.Clock = 0;
            s.Wait = 0.4 + _roll.NextDouble() * 5;
            s.Span = 2.2 + _roll.NextDouble() * 3;
            s.Peak = 0.65 + _roll.NextDouble() * 0.35;
            // 挑离亮着的几颗最远的地方，别挤在一起
            double far = -1;
            for (int i = 0; i < 6; i++)
            {
                double x = 0.02 + _roll.NextDouble() * 0.96, y = 0.03 + _roll.NextDouble() * 0.94, near = double.MaxValue;
                foreach (var o in _stars) if (o != s) near = Math.Min(near, (o.X - x) * (o.X - x) + (o.Y - y) * (o.Y - y));
                if (near > far) (far, s.X, s.Y) = (near, x, y);
            }
            return s;
        }
    }
}
