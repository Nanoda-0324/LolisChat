#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Box = LolisChat.Features.Expression.BubblePlace.Box;

namespace LolisChat.Features.Expression
{
    /// <summary>
    /// 跨年零点那一场烟花：什么时候开哪一朵、开在哪、每一粒怎么走。开场一对大的，中间高高低低接着开，最后一波压轴，十五秒上下。
    /// 每一朵先在低处淡淡亮起一点光，拖着尾巴升上去，越升越慢，到顶暗一下，从一个亮点炸开，停一停，边闪边淡。从头到尾不碰她的脸和身子（手举起来也碰不到），开在头顶上的从她旁边绕上去；她贴着屏幕边就都开在宽的那一侧。
    /// 只算位置（往下为正），画的人照着放。
    /// </summary>
    public static class Firework
    {
        /// <summary>两层颜色的大牡丹、球外斜着套一圈星星的土星、一边闪一边往下垂的金柳。</summary>
        public enum Kind { Peony, Saturn, Willow }

        /// <summary>一粒：散开后在哪（几成半径）、多大、闪的先后、开时和快没时第几种颜色、是小星星还是圆点；Born 大于 0 的是后来才闪一下的碎光。</summary>
        public readonly record struct Grain(double X, double Y, double Size, double Phase, int Hue, int Later, bool Star, double Born);

        /// <summary>某一刻的一粒：离花心多远、多大、多浓、颜色变过去几成。</summary>
        public readonly record struct Dot(double X, double Y, double Size, double Opacity, double Turned);

        /// <summary>一朵：花心在哪、散开多大、等几秒升空、升几秒、从炸开到没几秒、往下垂多少（几成半径）、从哪儿升上来。</summary>
        public sealed record Bloom(double X, double Y, double Radius, double Wait, double Lift, double Seconds, double Sag, double FromX, double FromY, IReadOnlyList<Grain> Grains)
        {
            /// <summary>第几秒炸开。</summary>
            public double Opens => Wait + Lift;
        }

        /// <summary>颜色有几种：金、橘、粉、紫、蓝、薄荷（<see cref="Grain.Hue"/> 从 0 起，挨着的颜色相近，变过去不发灰）。</summary>
        public const int Hues = 6;
        /// <summary>举起手来左右各到头宽的几倍（从头的正中算）：烟花不进这个范围。</summary>
        public const double Arms = 1.1;
        /// <summary>再大的她，一个头宽最多按这么算：不会铺满屏幕。</summary>
        public const double BiggestHead = 125;
        /// <summary>粒子散得最开时到半径的几倍。</summary>
        private const double Spill = 1.06;
        /// <summary>升空那道光的尾巴分几段画、拖几秒长。</summary>
        public const int Tail = 26;
        public const double TailSeconds = 0.3;

        /// <summary>曲谱：头一对炸开以后第几秒、多大（几个头宽）、哪一种、什么颜色、是不是左右一对。</summary>
        private static readonly (double At, double Wide, Kind Kind, int Hue, bool Pair)[] Score =
        {
            (0, 1.4, Kind.Peony, 0, true), (0.9, 0.9, Kind.Saturn, 4, false), (1.6, 1.1, Kind.Peony, 2, false), (2.4, 0.95, Kind.Saturn, 3, true),
            (3.3, 1.35, Kind.Peony, 5, false), (3.9, 0.9, Kind.Peony, 1, false), (4.5, 1.2, Kind.Willow, 0, true), (5.6, 1.05, Kind.Peony, 4, false),
            (6.1, 0.9, Kind.Saturn, 2, false), (6.7, 1.2, Kind.Peony, 3, true), (7.7, 0.9, Kind.Saturn, 5, false), (8.2, 1.05, Kind.Peony, 1, false),
            // 压轴
            (9.3, 1.6, Kind.Willow, 0, true), (9.6, 1.3, Kind.Peony, 2, false), (9.9, 1, Kind.Peony, 4, true), (10.3, 0.85, Kind.Saturn, 1, true), (10.7, 1.2, Kind.Peony, 3, false), (11.1, 0.95, Kind.Peony, 5, true),
        };

        /// <summary>她身边能放烟花的那一片：左右、头顶往上各多宽，再收到屏幕里。底边在她胸口上下，倒数的卡片、她的气泡都在这下面。</summary>
        /// <param name="screen">屏幕（和 head 同一套坐标）。</param>
        public static Box Sky(Box head, Box screen)
        {
            double unit = Math.Min(head.W, BiggestHead), half = head.W * Arms + unit * 5.6;
            double left = Math.Max(screen.X, head.CenterX - half), right = Math.Min(screen.Right, head.CenterX + half);
            double top = Math.Max(screen.Y, head.Y - unit * 4.2), bottom = Math.Min(screen.Bottom, head.Y + head.H * 1.3);
            return new Box(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
        }

        /// <summary>放一场。按炸开的先后排，头一对马上升空。</summary>
        /// <param name="sky">能画的地方（<see cref="Sky"/>）。</param>
        /// <param name="above">头顶正上方能不能开：她自己的气泡摆在头顶时不开。</param>
        public static IReadOnlyList<Bloom> Show(Box head, Box sky, bool above, Random roll)
        {
            var all = new List<Bloom>();
            double unit = Math.Min(head.W, BiggestHead), middle = head.CenterX;
            foreach (var (at, wide, kind, hue, pair) in Score)
            {
                if (pair && Spot(unit * wide, true) is { } two)
                {
                    var one = Make(two.x, two.y, unit * wide, hue, true);
                    all.Add(one);
                    all.Add(one with { Wait = one.Wait + (at == 0 ? 0 : 0.06 + roll.NextDouble() * 0.14), X = middle * 2 - one.X, FromX = middle * 2 - one.FromX, Grains = one.Grains.Select(g => g with { X = -g.X }).ToList() });
                    continue;
                }
                for (int i = pair ? 2 : 1; i > 0; i--)
                    foreach (double smaller in new[] { 1, 0.7, 0.45 })   // 地方窄：开小一点的
                        if (Spot(unit * wide * smaller, false) is { } spot) { all.Add(Make(spot.x, spot.y, unit * wide * smaller, hue + i - 1, false)); break; }

                Bloom Make(double x, double y, double radius, int color, bool mirror)
                {
                    var (fromX, fromY) = Launch(x, y, mirror);
                    double lift = Math.Clamp(0.65 + (fromY - y) / unit * 0.15, 0.8, 1.3) * (0.88 + roll.NextDouble() * 0.24);   // 升得高的久一点，快慢也各不一样
                    return new Bloom(x, y, radius, at - lift, lift, kind == Kind.Willow ? 4.8 : 2.7 + wide * 0.7, Sag(kind), fromX, fromY, Grains(kind, radius, color, roll));
                }

                // 试几十个地方，挑离正开着的那几朵最远的
                (double x, double y)? Spot(double radius, bool mirror)
                {
                    double reach = radius * Spill + 6, drop = radius * Sag(kind), under = Math.Max(reach + drop, Math.Min(unit * 1.5, sky.H * 0.45)), best = double.NegativeInfinity;   // under：底下留一截给它升
                    if (sky.W < reach * 2 || sky.H < reach + under) return null;
                    (double x, double y)? found = null;
                    var open = all.Where(b => b.Opens + b.Seconds * 0.75 > at).ToList();
                    double lean = open.Sum(b => Math.Clamp((b.X - middle) / unit, -1, 1) * b.Radius);   // 左右哪边正热闹：下一朵往另一边开
                    for (int i = 0; i < 48; i++)
                    {
                        double x = sky.X + reach + roll.NextDouble() * (sky.W - reach * 2), y = sky.Y + reach + roll.NextDouble() * (sky.H - reach - under);
                        if (mirror && x > middle) x = middle * 2 - x;
                        if (Math.Abs(x - middle) - reach <= head.W * Arms && !(above && y + reach + drop < head.Y)) continue;
                        if (mirror && (middle * 2 - x + reach > sky.Right || middle - x < radius * 1.1)) continue;   // 一对的两朵不叠在一起
                        double score = Math.Min(1.3, open.Count == 0 ? 1.3 : open.Min(b => Math.Sqrt((b.X - x) * (b.X - x) + (b.Y - y) * (b.Y - y)) / (b.Radius + radius)));
                        if ((x - middle) * lean < 0) score += 0.4;
                        if (score > best) (best, found) = (score, (x, y));
                    }
                    return found;
                }
            }
            if (all.Count == 0) return all;
            double first = all.Min(b => b.Wait);
            return all.Select(b => b with { Wait = b.Wait - first }).ToList();

            // 从底下哪儿升上来：差不多在正下方，稍微斜一点；正下方是她，就往旁边挪到不碰她为止
            (double x, double y) Launch(double x, double y, bool mirror)
            {
                double low = sky.Bottom - 6, slant = (roll.NextDouble() - 0.5) * unit * 0.7;
                int side = x < middle ? -1 : 1;
                foreach (double from in Enumerable.Range(0, 60).Select(i => x + side * i * unit * 0.1).Prepend(x + slant).Concat(Enumerable.Range(0, 60).Select(i => x - side * i * unit * 0.1)))
                {
                    if (!In(from) || mirror && !In(middle * 2 - from)) continue;
                    if (Enumerable.Range(0, 25).All(i => { var (px, py) = Way(from, low, x, y, i / 24.0); return Math.Abs(px - middle) > head.W * Arms + 6 || py < head.Y - 6; })) return (from, low);
                }
                return (x, Math.Min(low, head.Y - 8));   // 两边都没地方绕：从她头顶上起
                bool In(double from) => from > sky.X + 8 && from < sky.Right - 8;
            }
        }

        /// <summary>升空走到几成时在哪：起身轻，蹿上去，越来越慢，快到顶才往花心拐。</summary>
        private static (double x, double y) Way(double fromX, double fromY, double x, double y, double u) => (fromX + (x - fromX) * u * u, fromY + (y - fromY) * (1 - Math.Pow(1 - Math.Pow(u, 1.3), 1.9)));

        /// <summary>升空后第几秒，那道光的第几段在哪（0 是最前头那一点，越往后越细越淡）；到了顶，尾巴跟上来就没了。位置从花心算。</summary>
        public static Dot Streak(Bloom bloom, double seconds, int part)
        {
            double back = (double)part / Tail, u = (seconds - back * TailSeconds) / bloom.Lift;
            if (u is < 0 or > 1) return default;
            var (x, y) = Way(bloom.FromX, bloom.FromY, bloom.X, bloom.Y, u);
            double dim = 1 - 0.75 * Math.Clamp((seconds / bloom.Lift - 0.78) / 0.22, 0, 1);   // 炸开前暗一下
            return new Dot(x - bloom.X, y - bloom.Y, Math.Clamp(bloom.Radius * 0.08, 4, 9) * (1 - 0.7 * back) * (0.5 + 0.5 * dim), Math.Pow(1 - back, 1.4) * Math.Min(1, u * 3.5) * dim, back);
        }

        private static double Sag(Kind kind) => kind == Kind.Willow ? 0.4 : 0.14;

        private static List<Grain> Grains(Kind kind, double radius, int hue, Random roll)
        {
            double R(double from, double to) => from + roll.NextDouble() * (to - from);
            double size = Math.Clamp(radius * 0.062, 2.8, 7);
            int main = hue % Hues, other = (hue + 2 + roll.Next(3)) % Hues, late = (hue + (roll.Next(2) == 0 ? 1 : Hues - 1)) % Hues;
            var all = new List<Grain>();
            // 一个球面上散得匀匀的，正对着看过去：外边密、里头疏，近的大、远的小，真烟花就是这样
            void Ball(int n, double reach, double big, int from, int to, double stars)
            {
                double turn = R(0, Math.PI * 2);
                for (int i = 0; i < n; i++)
                {
                    double z = 1 - (i + 0.5) * 2 / n, angle = turn + i * 2.399963 + R(-0.12, 0.12), out_ = Math.Sqrt(1 - z * z) * reach * R(0.9, 1);
                    all.Add(new Grain(Math.Cos(angle) * out_, Math.Sin(angle) * out_, size * big * (0.86 + 0.24 * z) * R(0.85, 1.15), R(0, Math.PI * 2), from, to, roll.NextDouble() < stars, 0));
                }
            }
            void Glitter(int n, int color)
            {
                for (int i = 0; i < n; i++)
                {
                    double angle = R(0, Math.PI * 2), out_ = Math.Sqrt(R(0.04, 1));
                    all.Add(new Grain(Math.Cos(angle) * out_, Math.Sin(angle) * out_, size * R(0.9, 1.5), 0, color, color, true, R(0.3, 0.8)));
                }
            }
            switch (kind)
            {
                case Kind.Peony: Ball(74, 1, 1, main, late, 0.1); Ball(30, 0.52, 0.95, other, other, 0); Glitter(22, main); break;
                case Kind.Saturn:
                    Ball(46, 0.62, 1.05, main, main, 0);
                    double lean = R(-0.5, 0.5);
                    for (int i = 0; i < 26; i++)
                    {
                        double angle = i * Math.PI * 2 / 26, x = Math.Cos(angle), y = Math.Sin(angle) * 0.34;
                        all.Add(new Grain(x * Math.Cos(lean) - y * Math.Sin(lean), x * Math.Sin(lean) + y * Math.Cos(lean), size * 1.25, R(0, Math.PI * 2), other, other, i % 2 == 0, 0));
                    }
                    Glitter(12, other);
                    break;
                default: Ball(96, 1, 0.95, 0, 1, 0.12); Ball(34, 0.6, 0.9, 0, 0, 0); Glitter(40, 0); break;
            }
            return all;
        }

        /// <summary>炸开以后走到几成（0~1）时这一粒在哪。</summary>
        public static Dot At(Bloom bloom, Grain grain, double p)
        {
            p = Math.Clamp(p, 0, 1);
            double open = 0.04 + 0.96 * (1 - Math.Pow(1 - Math.Min(1, p / 0.32), 4)) + 0.06 * p, far = bloom.Radius * open;
            double x = grain.X * far, y = grain.Y * far + bloom.Radius * bloom.Sag * p * p;
            if (grain.Born > 0)
            {
                double flash = Math.Sin(Math.PI * Math.Clamp((p - grain.Born) / 0.18, 0, 1));
                return new Dot(x, y, grain.Size * (0.6 + 0.4 * flash), Math.Max(0, flash), 0);
            }
            double gone = Math.Max(0, p - 0.5) / 0.5, twinkle = 1 - Math.Min(1, gone * 2.5) * 0.55 * (0.5 + 0.5 * Math.Sin(grain.Phase + p * 46));   // 快没时一粒粒闪
            return new Dot(x, y, grain.Size * (p < 0.12 ? 0.5 + 0.5 * p / 0.12 : 1 - 0.3 * gone), (p < 0.01 ? p / 0.01 : Math.Pow(1 - gone, 1.15)) * twinkle, Math.Clamp((p - 0.3) / 0.3, 0, 1));
        }
    }
}
