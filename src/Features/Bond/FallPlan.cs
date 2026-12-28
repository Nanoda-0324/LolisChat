#nullable enable
using System;
using System.Collections.Generic;

namespace LolisChat.Features.Bond
{
    /// <summary>
    /// 往下飘的小东西（彩纸、花瓣、雪）共用的几个数：多密、多大、远近三层各什么样。真的在飘的是 <see cref="Drift"/>；
    /// 不动的小样用 <see cref="Scatter"/> 撒匀。
    /// </summary>
    public static class FallPlan
    {
        /// <summary>一款皮肤最多几种图、一片最大多少像素（再大就缩小）。</summary>
        public const int MaxKinds = 6;
        public const double MaxSize = 24;

        /// <summary>一片：在哪儿、是第几种图、多大（1 = 原大）、转了多少度。</summary>
        public readonly record struct Piece(double X, double Y, int Kind, double Scale, double Turn);

        /// <summary>远、中、近：缩到几成、一秒落多少像素、晃多远、晃一个来回几秒、多浓。</summary>
        internal static readonly (double scale, double speed, double sway, double seconds, double opacity)[] Depths =
        {
            (0.62, 8, 3, 13, 0.75), (0.8, 12, 5, 11, 0.9), (1, 17, 7, 9, 1),
        };

        /// <summary>一百万个像素里放几片：细碎的 150 上下，越大越稀，花瓣那么大的三十来片。</summary>
        public static double PerMillion(double size) => Math.Clamp(150 * Math.Pow(4 / Math.Max(size, 1), 1.4), 10, 170);

        /// <summary>不动的一把，撒得匀匀的。种子一样撒得就一样。</summary>
        public static IReadOnlyList<Piece> Scatter(int count, int kinds, double wide, double high, int seed)
        {
            var roll = new Random(seed);
            var on = new List<Piece>();
            for (int i = 0; i < count; i++)
            {
                // 试几个位置，挑离别的最远的：散得匀，不会挤成一堆
                (double x, double y, double far) best = (0, 0, -1);
                for (int t = 0; t < 8; t++)
                {
                    double x = roll.NextDouble() * wide, y = roll.NextDouble() * high, near = double.MaxValue;
                    foreach (var p in on) near = Math.Min(near, (p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y));
                    if (near > best.far) best = (x, y, near);
                }
                on.Add(new Piece(best.x, best.y, i % Math.Max(1, kinds), 0.75 + roll.NextDouble() * 0.35, roll.NextDouble() * 360));
            }
            return on;
        }
    }
}
