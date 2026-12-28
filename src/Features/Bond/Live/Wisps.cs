#nullable enable
using System;
using System.Collections.Generic;

namespace LolisChat.Features.Bond
{
    /// <summary>从一个地方冒出来、往上升、慢慢没了的小东西：烟囱的烟、睡着的 z、摸它时的小心。只算在哪、多大、多浓，不碰界面。</summary>
    public sealed class Wisps
    {
        /// <summary>一种冒法：活几秒、升多高、往右飘多远、左右晃多少、从多大长到多大、最浓多少、歪多少度。每一个各自差一点。</summary>
        public readonly record struct Way(double Life, double Rise, double Drift, double Sway, double From, double To, double Peak, double Lean = 0);

        public static readonly Way Smoke = new Way(5.6, 52, 26, 4.2, 3.4, 17, 0.8);
        public static readonly Way Snore = new Way(3.4, 27, 13, 2, 5.5, 11, 0.95, 12);
        public static readonly Way Heart = new Way(1.5, 26, 0, 4, 6, 10, 0.95, 16);

        public sealed class Wisp
        {
            public double X, Y, Size, Opacity, Turn;
            public int Kind;
            internal Way Way;
            internal double Age, FromX, FromY, Phase, Side;
        }

        private readonly Random _roll;
        private readonly List<Wisp> _all = new List<Wisp>();

        public Wisps(int seed) => _roll = new Random(seed);

        public IReadOnlyList<Wisp> All => _all;

        /// <param name="side">往哪边飘：1 往右，-1 往左。</param>
        public void Add(Way way, int kind, double x, double y, double side = 1)
        {
            double Near(double v) => v * (0.85 + _roll.NextDouble() * 0.3);
            var one = new Wisp
            {
                Kind = kind, FromX = x, FromY = y, Side = side, Phase = _roll.NextDouble() * Math.PI * 2, Turn = way.Lean * (_roll.NextDouble() * 2 - 1),
                Way = way with { Life = Near(way.Life), Rise = Near(way.Rise), Drift = Near(way.Drift), Sway = Near(way.Sway), To = Near(way.To) },
            };
            Place(one);
            _all.Add(one);
        }

        public void Step(double seconds)
        {
            foreach (var w in _all) { w.Age += seconds; Place(w); }
            _all.RemoveAll(w => w.Age >= w.Way.Life);
        }

        private static void Place(Wisp w)
        {
            double p = Math.Clamp(w.Age / w.Way.Life, 0, 1), up = 1 - Math.Pow(1 - p, 1.5);   // 先快后慢
            w.X = w.FromX + w.Side * w.Way.Drift * p * p + w.Way.Sway * p * Math.Sin(w.Phase + p * 7);
            w.Y = w.FromY - w.Way.Rise * up;
            w.Size = w.Way.From + (w.Way.To - w.Way.From) * Math.Sqrt(p);
            w.Opacity = w.Way.Peak * Math.Min(1, p / 0.12) * Math.Min(1, (1 - p) / 0.6);
        }
    }
}
