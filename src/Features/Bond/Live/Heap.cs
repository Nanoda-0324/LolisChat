#nullable enable
using System;
using System.Collections.Generic;

namespace LolisChat.Features.Bond
{
    /// <summary>
    /// 落在输入卡片上沿的花瓣、叶子、彩纸：平平地躺在框上，一处最多叠两片，再来的往旁边找空的，找不着就不收。躺够了时间慢慢淡掉，上面那片跟着沉下来。
    /// x 从卡片左边算，高从上沿往上算。只算在哪，不碰界面。
    /// </summary>
    public sealed class Heap
    {
        /// <summary>躺着的一片。Up：正中比上沿高多少；Tall：躺平以后多高；Fade：1 是好好的，0 是没了。</summary>
        public sealed class Piece
        {
            public double X, Up, Fade = 1;
            public int Kind;
            public double Scale, Turn, Flip, Tall;
            internal double Wide, Lying, Rest, Left;
            internal bool Leaving;
        }

        /// <summary>躺着的看起来扁成几成；一处最多叠几片；上面那片陷进下面那片几成。</summary>
        public const double Flat = 0.62;
        public const int Layers = 2, Most = 260;
        private const double Cell = 3, FadeSeconds = 6, SinkPerSecond = 9, LieDown = 6, Sunk = 0.5, Lean = 14, Touch = 1;

        private readonly double _high, _seconds;
        private readonly Random _roll;
        private readonly List<Piece> _pieces = new List<Piece>();
        private double[] _tops = Array.Empty<double>();
        private int[] _count = Array.Empty<int>();
        private double _wide;

        /// <param name="high">最高多少像素（两片叠着也不许超过）。</param>
        /// <param name="seconds">一片躺多久（各自差一点）。</param>
        public Heap(double high, double seconds, int seed) => (_high, _seconds, _roll) = (high, seconds, new Random(seed));

        /// <summary>先落下的在前。</summary>
        public IReadOnlyList<Piece> Pieces => _pieces;

        /// <summary>x 那里堆了多高。</summary>
        public double Top(double x) => _tops.Length == 0 ? 0 : _tops[At(x)];

        /// <summary>x 那里叠了几片。</summary>
        public int Count(double x) => _count.Length == 0 ? 0 : _count[At(x)];

        /// <summary>卡片变宽、变窄了：多出来的空着，出去的没了。</summary>
        public void Fit(double wide)
        {
            if (Math.Abs(wide - _wide) < 0.5) return;
            _wide = wide;
            _pieces.RemoveAll(p => p.X > wide - 4);
            Settle();
        }

        /// <summary>落下来一片。附近都叠满了就不收，返回 false。</summary>
        /// <param name="up">这会儿正中比上沿高多少，从这儿沉下去。</param>
        /// <param name="wide">这一片多宽、多高（缩放以后，没转的时候）。</param>
        public bool Add(double x, double up, int kind, double scale, double wide, double high, double turn, double flip)
        {
            if (_wide < Ledge.Corner * 2 || x < 5 || x > _wide - 5 || _pieces.Count >= Most) return false;
            // 长的那边转到横着，离现在的角度最近的那个横着，再各歪一点
            double lying = (wide >= high ? 0 : 90) + (_roll.NextDouble() * 2 - 1) * Lean, rad = lying * Math.PI / 180;
            lying += Math.Round((turn - lying) / 180) * 180;
            double sin = Math.Abs(Math.Sin(rad)), cos = Math.Abs(Math.Cos(rad));
            var p = new Piece
            {
                Kind = kind, Scale = scale, Turn = turn, Flip = flip, Lying = lying, Wide = wide * cos + high * sin, Tall = (wide * sin + high * cos) * Flat,
                Left = _seconds * (0.7 + _roll.NextDouble() * 0.6),
            };
            if (Room(x, p.Wide) is not double at) return false;
            p.X = at;
            Lay(p);
            p.Up = Math.Max(Home(p), up);
            _pieces.Add(p);
            return true;
        }

        public void Step(double seconds)
        {
            bool gone = false;
            foreach (var p in _pieces)
            {
                if ((p.Left -= seconds) <= 0) p.Leaving = true;
                if (p.Leaving) p.Fade -= seconds / FadeSeconds;
                gone |= p.Fade <= 0;
                double home = Home(p), near = Math.Min(1, LieDown * seconds);
                p.Up = p.Up > home ? Math.Max(home, p.Up - SinkPerSecond * seconds) : home;
                p.Turn = Math.Abs(p.Lying - p.Turn) < 0.15 ? p.Lying : p.Turn + (p.Lying - p.Turn) * near;   // 差不多了就停稳，不用一直重画
                if (p.Flip < 0.9) p.Flip += (0.9 - p.Flip) * near;
            }
            if (!gone) return;
            _pieces.RemoveAll(p => p.Fade <= 0);
            Settle();
        }

        /// <summary>躺稳以后正中在多高：底边挨着框（或者下面那片），压进去一点点，不留缝。</summary>
        private static double Home(Piece p) => p.Rest + p.Tall / 2 - Math.Min(Touch, p.Tall * 0.25);

        private int At(double x) => Math.Clamp((int)(x / Cell), 0, _tops.Length - 1);

        /// <summary>左右都看看，挑最空的（一样空挑近的）；附近全叠满了是 null。</summary>
        private double? Room(double x, double size)
        {
            double step = Math.Max(Cell, size * 0.5);
            (double at, int count)? best = null;
            for (int i = 0; i <= 8; i++)
                foreach (double at in i == 0 ? new[] { x } : new[] { x + i * step, x - i * step })
                {
                    if (at < 5 || at > _wide - 5) continue;
                    int count = Under(at, size).count;
                    if (count < Layers && (best is not { } b || count < b.count)) best = (at, count);
                    if (best is { count: 0 } || best != null && i >= 3) return best.Value.at;
                }
            return best?.at;
        }

        /// <summary>这一段底下最多叠了几片、平均多高（只搭着一个角的就低一点，不悬着）。只看正中那七成宽，边上搭着一点不算叠。</summary>
        private (int count, double top) Under(double x, double size)
        {
            int from = At(x - size * 0.35), to = At(x + size * 0.35), count = 0;
            double all = 0;
            for (int i = from; i <= to; i++) (count, all) = (Math.Max(count, _count[i]), all + _tops[i]);
            return (count, all / (to - from + 1));
        }

        private void Lay(Piece p)
        {
            var (count, top) = Under(p.X, p.Wide);
            p.Rest = count == 0 ? 0 : Math.Clamp(top * Sunk, 0, Math.Max(0, _high - p.Tall));
            for (int i = At(p.X - p.Wide * 0.35); i <= At(p.X + p.Wide * 0.35); i++) { _count[i]++; _tops[i] = Math.Max(_tops[i], p.Rest + p.Tall); }
        }

        /// <summary>从最早的一片起重新叠一遍。</summary>
        private void Settle()
        {
            int cells = Math.Max(1, (int)Math.Ceiling(_wide / Cell));
            (_tops, _count) = (new double[cells], new int[cells]);
            foreach (var p in _pieces) Lay(p);
        }
    }
}
