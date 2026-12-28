#nullable enable
using System;
using System.Collections.Generic;

namespace LolisChat.Features.Bond
{
    /// <summary>
    /// 飘着的一片一片：远的小而淡、落得慢，近的大一点、落得快，各自晃、各自转。落到底的从上面再来，一直落不完。
    /// 近处的碰到输入卡片上沿就交给 <see cref="Landed"/>（堆起来），远处的从卡片后面落下去。只算在哪，不碰界面。
    /// </summary>
    public sealed class Drift
    {
        /// <summary>一片。Flip：翻面翻到哪（1 正对着，0 侧过去看不见），画的时候压扁。</summary>
        public sealed class Bit
        {
            public double X, Y, Turn, Flip = 1;
            public int Kind, Depth;
            public double Scale, Size, Opacity;
            internal double Home, Speed, Sway, Pace, Phase, Spin, Tumble;
        }

        private const int Fewest = 6, Most = 72;

        private readonly IReadOnlyList<double> _sizes;
        private readonly double _many, _biggest;
        private readonly bool _soft;
        private readonly Random _roll;
        private readonly List<Bit> _bits = new List<Bit>();

        /// <param name="sizes">每种图有多大（长边，像素）。</param>
        /// <param name="many">比平常多几倍。</param>
        /// <param name="soft">雪那样轻的：几乎不转、不翻面。</param>
        public Drift(IReadOnlyList<double> sizes, double many, bool soft, int seed)
        {
            (_sizes, _many, _soft, _roll) = (sizes, many, soft, new Random(seed));
            foreach (double s in sizes) _biggest = Math.Max(_biggest, Math.Min(s, FallPlan.MaxSize));
        }

        public IReadOnlyList<Bit> Bits => _bits;

        /// <summary>落在卡片上沿的一片。收下了（true）就从上面再来一片；不收就接着往下，从卡片后面落下去。</summary>
        public Func<Bit, bool>? Landed { get; set; }

        /// <summary>这么大一页飘几片。</summary>
        public int Count(double wide, double high) => (int)Math.Clamp(Math.Round(FallPlan.PerMillion(_biggest) * _many * wide * high / 1_000_000), Fewest, Most);

        /// <param name="floor">x 那里的落脚面在多高（往下为正）；没有是 null。</param>
        public void Step(double seconds, double wide, double high, Func<double, double?> floor)
        {
            if (wide <= 0 || high <= 0) return;
            int want = Count(wide, high);
            while (_bits.Count < want) _bits.Add(Fresh(new Bit(), _bits.Count, wide, _roll.NextDouble() * high));
            if (_bits.Count > want) _bits.RemoveRange(want, _bits.Count - want);
            foreach (var b in _bits)
            {
                double was = b.Y;
                b.Y += b.Speed * seconds;
                b.Phase += seconds;
                b.X = b.Home + b.Sway * Math.Sin(b.Phase * Math.PI * 2 / b.Pace);
                b.Turn += b.Spin * seconds;
                b.Flip = _soft ? 1 : 0.45 + 0.55 * Math.Abs(Math.Cos(b.Phase * b.Tumble));
                if (b.Depth > 0 && floor(b.X) is double y && was < y && b.Y >= y)
                {
                    if (Landed?.Invoke(b) == true) Fresh(b, -1, wide, -b.Size);
                }
                else if (b.Y > high + b.Size || b.X < -40 || b.X > wide + 40) Fresh(b, -1, wide, -b.Size);
            }
        }

        /// <summary>重新来一片。n：头一回按次序分远近，之后（-1）保持原来的远近。</summary>
        private Bit Fresh(Bit b, int n, double wide, double y)
        {
            if (n >= 0) b.Depth = n * 7 % 20 is var spot && spot < 7 ? 0 : spot < 14 ? 1 : 2;
            var d = FallPlan.Depths[b.Depth];
            b.Kind = _roll.Next(_sizes.Count);
            double size = Math.Max(_sizes[b.Kind], 1), heavy = 1 + Math.Min(size, FallPlan.MaxSize) / FallPlan.MaxSize;
            b.Scale = d.scale * (0.85 + _roll.NextDouble() * 0.3) * Math.Min(1, FallPlan.MaxSize / size);
            b.Size = size * b.Scale;
            b.Opacity = d.opacity;
            b.Speed = d.speed * heavy * (0.85 + _roll.NextDouble() * 0.4);
            b.Sway = d.sway * heavy * (0.7 + _roll.NextDouble() * 0.9) * (_soft ? 1 : 1.6);
            b.Pace = d.seconds * (0.6 + _roll.NextDouble() * 0.5);
            b.Phase = _roll.NextDouble() * b.Pace;
            b.Turn = _roll.NextDouble() * 360;
            b.Spin = (_roll.NextDouble() - 0.5) * (_soft ? 14 : 70);
            b.Tumble = 0.5 + _roll.NextDouble() * 0.9;
            b.Home = _roll.NextDouble() * wide;
            b.X = b.Home;
            b.Y = y;
            return b;
        }
    }
}
