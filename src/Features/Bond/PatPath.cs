#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace LolisChat.Features.Bond
{
    /// <summary>
    /// 摸头特效一颗怎么走：往上飘的（<see cref="Rise"/>）从头边散开、摇摇摆摆地升；喷出来的（<see cref="Burst"/>）像礼炮，一下冲上去，再直直落下来。都是快没了才淡。
    /// 只算一串位置（从冒出来的地方算起，往下为正），画的人照着放。
    /// </summary>
    public static class PatPath
    {
        /// <summary>走到几成（0~1）时在哪、转了多少度、多大（1 = 原大）、多浓。</summary>
        public readonly record struct Spot(double At, double X, double Y, double Turn, double Scale, double Opacity);

        public sealed record Path(double Seconds, IReadOnlyList<Spot> Spots);

        private const int Spots = 26;
        /// <summary>喷的那一下多快、往下掉多快（像素每秒、每秒方）、空气拖多少。</summary>
        private const double Shot = 640, Gravity = 520, Drag = 2.6;

        /// <param name="aside">从头的哪儿冒出来：-1 最左，0 正中，1 最右。往那一边散开。</param>
        public static Path Rise(double aside, Random roll)
        {
            double R(double from, double to) => from + roll.NextDouble() * (to - from);
            double lean = (Math.Clamp(aside, -1, 1) * 34 + R(-18, 18)) * Math.PI / 180, far = R(72, 118), sway = R(6, 13), phase = R(0, Math.PI * 2), waves = R(0.9, 1.5);
            double start = R(-22, 22), rock = R(12, 26), full = R(0.6, 1);
            return Walk(R(1.35, 1.9), p =>
            {
                double up = 1 - Math.Pow(1 - p, 2), side = sway * Math.Sin(phase + p * waves * Math.PI * 2) * Math.Min(1, p * 4);
                return (Math.Sin(lean) * far * up + Math.Cos(lean) * side, -Math.Cos(lean) * far * up + Math.Sin(lean) * side, start + rock * Math.Sin(phase + p * waves * Math.PI * 2), full * Fade(p, 0.45));
            });
        }

        /// <param name="side">从头的哪边喷：-1 左，1 右。往那一边的上方去。</param>
        public static Path Burst(int side, Random roll)
        {
            double R(double from, double to) => from + roll.NextDouble() * (to - from);
            double lean = R(8, 56) * Math.PI / 180 * side, shot = Shot * R(0.6, 1.1), vx = Math.Sin(lean) * shot, vy = -Math.Cos(lean) * shot;
            double seconds = R(1.6, 2.2), start = R(0, 360), spin = R(120, 320) * (roll.Next(2) * 2 - 1), full = R(0.7, 1), fall = Gravity / Drag;
            return Walk(seconds, p =>
            {
                // 有空气拖着的抛物线：横着的很快就停，竖着的掉到一个稳的速度
                double t = p * seconds, slow = (1 - Math.Exp(-Drag * t)) / Drag;
                return (vx * slow, (vy - fall) * slow + fall * t, start + spin * slow * 2, full * Fade(p, 0.5));
            });
        }

        private static Path Walk(double seconds, Func<double, (double x, double y, double turn, double opacity)> at) => new Path(seconds, Enumerable.Range(0, Spots + 1).Select(i =>
        {
            double p = (double)i / Spots;
            var (x, y, turn, opacity) = at(p);
            return new Spot(p, x, y, turn, Pop(p), opacity);
        }).ToList());

        /// <summary>冒出来时弹一下。</summary>
        private static double Pop(double p) => p < 0.08 ? 0.3 + 0.85 * p / 0.08 : p < 0.16 ? 1.15 - 0.15 * (p - 0.08) / 0.08 : 1;

        /// <summary>前面一直是满的，过了 from 才慢慢没。</summary>
        private static double Fade(double p, double from) => p <= from ? 1 : Math.Pow(Math.Max(0, (1 - p) / (1 - from)), 1.2);
    }
}
