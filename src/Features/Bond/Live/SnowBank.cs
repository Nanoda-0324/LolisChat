#nullable enable
using System;

namespace LolisChat.Features.Bond
{
    /// <summary>输入卡片上沿积的一层雪：落一片厚一点，自己慢慢摊平、慢慢化，越厚化得越快，所以停在差不多的厚度。x 从卡片左边算。</summary>
    public sealed class SnowBank
    {
        public const double Cell = 8;

        private readonly double _high;
        private double[] _deep = Array.Empty<double>();
        private double _wide, _moved;

        /// <param name="high">最厚多少像素。</param>
        public SnowBank(double high) => _high = high;

        /// <summary>从左到右每格多厚。变了就重画（<see cref="Version"/>）。</summary>
        public double[] Deep => _deep;
        public int Version { get; private set; }

        public double Top(double x) => _deep.Length == 0 ? 0 : _deep[Math.Clamp((int)(x / Cell), 0, _deep.Length - 1)];

        /// <summary>卡片多宽。头一回先积上薄薄一层，不用等。</summary>
        public void Fit(double wide)
        {
            if (Math.Abs(wide - _wide) < 0.5) return;
            var old = _deep;
            _wide = wide;
            _deep = new double[Math.Max(2, (int)Math.Ceiling(wide / Cell) + 1)];
            for (int i = 0; i < _deep.Length; i++) _deep[i] = i < old.Length ? old[i] : First(i);
            Version++;
        }

        /// <summary>起起伏伏的一层，两种长短的波叠着，看不出是重复的。</summary>
        private double First(int i) => _high * (0.42 + 0.12 * Math.Sin(i * 0.31) + 0.1 * Math.Sin(i * 0.137 + 2) + 0.05 * Math.Sin(i * 0.83 + 1));

        public void Add(double x, double size)
        {
            int at = (int)(x / Cell);
            if (at < 0 || at >= _deep.Length) return;
            for (int i = -2; i <= 2; i++)
                if (at + i >= 0 && at + i < _deep.Length)
                    _deep[at + i] = Math.Min(_high, _deep[at + i] + size * 0.22 * (i == 0 ? 1 : Math.Abs(i) == 1 ? 0.7 : 0.3) * (1 - _deep[at + i] / _high));
            Version++;
        }

        public void Step(double seconds)
        {
            if (_deep.Length < 3) return;
            double spread = Math.Min(0.25, 0.012 * seconds), melt = 0.0045 * seconds;
            double before = _deep[0], most = 0;
            for (int i = 0; i < _deep.Length; i++)
            {
                double here = _deep[i], next = i + 1 < _deep.Length ? _deep[i + 1] : here;
                _deep[i] = Math.Max(0, here + (before - here + next - here) * spread - here * melt);
                most = Math.Max(most, Math.Abs(_deep[i] - here));
                before = here;
            }
            if ((_moved += most) < 0.25) return;   // 变得看得出来了才重画
            _moved = 0;
            Version++;
        }
    }
}
