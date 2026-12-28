#nullable enable
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using LolisChat.Features.Bond;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 摸摸时冒出来的：平时是一颗小心，他换了摸头特效就是那一件的图案（见 <see cref="Wardrobe"/>），一下冒几颗，大小、浓淡、方向都不一样。
    /// 往上飘的从头边散开；喷出来的（彩纸）从头顶两边像礼炮一样冲上去再落下来，不从脸前面过。怎么走在 <see cref="PatPath"/> 里算。
    /// </summary>
    internal static class PatSpark
    {
        private static readonly Color Rose = Color.FromRgb(0xFF, 0x7A, 0xA8);

        /// <summary>摸一下：往上飘的冒几颗、喷出来的每边几片；天上最多这么多，再多就先不冒。</summary>
        private const int Several = 3, Salvo = 5, Most = 90;
        /// <summary>图案占的地方和这么大的小心字看着一样大（按画着东西的那块算，画幅四周留多少空、是长是方都不影响）。</summary>
        private const double Same = 0.97;
        /// <summary>细长的图照面积放会很长：长边最多这么大。</summary>
        private const double Longest = 64;

        /// <param name="head">她头部那块。</param>
        /// <param name="x">从哪冒（往上飘的用）。</param>
        /// <param name="look">他换上的那一件；null 是原来的小心。</param>
        /// <param name="pat">摸的这一下；不是就是庆祝那一团里的一颗。</param>
        public static void Put(Canvas on, Rect head, double x, double y, string? look, Random roll, bool pat)
        {
            if (Wardrobe.Pat(look) is not { } wear) { Heart(on, x, y, roll); return; }
            int flying = on.Children.OfType<Image>().Count();
            int count = !pat ? 1 : !wear.Bursts ? Several : flying > Most / 2 ? 4 : Salvo * 2;   // 摸得快、天上已经不少了就少喷几片，别喷一阵停一阵
            count = Math.Min(count, Most - flying);
            for (int i = 0; i < count; i++)
            {
                var art = wear.Pick(roll.NextDouble());
                double size = Math.Min(Longest, Math.Max(art.Box.Width, art.Box.Height) * (14 + roll.NextDouble() * 12) * Same * wear.Size / Math.Sqrt(art.Drawn.Width * art.Drawn.Height)), middle = head.Left + head.Width / 2;
                if (wear.Bursts)
                {
                    int side = (pat ? i : roll.Next(2)) % 2 * 2 - 1;
                    Send(on, art.Shape, size, middle + side * head.Width * (0.3 + roll.NextDouble() * 0.12), head.Top + head.Height * (0.06 + roll.NextDouble() * 0.12), PatPath.Burst(side, roll), roll.NextDouble() * 0.06);
                }
                else
                {
                    // 头一颗从手那里，别的隔开了冒，不挤在一处
                    double from = i == 0 ? x : head.Left + head.Width * (0.06 + 0.88 * (((x - head.Left) / Math.Max(1, head.Width) + (i + roll.NextDouble() * 0.6 - 0.3) / count + 2) % 1));
                    Send(on, art.Shape, size, from, i == 0 ? y : head.Top + head.Height * roll.NextDouble() * 0.4, PatPath.Rise((from - middle) / Math.Max(1, head.Width / 2), roll), i * (0.05 + roll.NextDouble() * 0.09));
                }
            }
        }

        private static void Send(Canvas on, Drawing shape, double size, double x, double y, PatPath.Path path, double wait)
        {
            var one = Wardrobe.Icon(shape, size);
            Place(one, x - size / 2, y - size / 2);
            var (scale, turn, move) = Moves(one);
            DoubleAnimationUsingKeyFrames Along(Func<PatPath.Spot, double> what)
            {
                var all = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromSeconds(wait) };
                foreach (var s in path.Spots) all.KeyFrames.Add(new LinearDoubleKeyFrame(what(s), KeyTime.FromTimeSpan(TimeSpan.FromSeconds(s.At * path.Seconds))));
                return all;
            }
            one.Opacity = 0;
            on.Children.Add(one);
            move.BeginAnimation(TranslateTransform.XProperty, Along(s => s.X));
            move.BeginAnimation(TranslateTransform.YProperty, Along(s => s.Y));
            turn.BeginAnimation(RotateTransform.AngleProperty, Along(s => s.Turn));
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, Along(s => s.Scale));
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, Along(s => s.Scale));
            var fade = Along(s => s.Opacity);
            fade.Completed += (_, _) => on.Children.Remove(one);
            one.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        /// <summary>原来的小心。</summary>
        private static void Heart(Canvas on, double x, double y, Random roll)
        {
            double size = 14 + roll.NextDouble() * 12;
            FrameworkElement one = FloatBlocks.Label("♥", roll.NextDouble() < 0.3 ? Rose : FloatBlocks.Pink, size);
            one.Effect = null;   // 不用光晕，多了费劲
            one.Opacity = 1;
            Place(one, x - size / 2, y);
            var (scale, _, move) = Moves(one);
            var span = TimeSpan.FromSeconds(1.1 + roll.NextDouble() * 0.4);
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -(50 + roll.NextDouble() * 50), span) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
            move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, (roll.NextDouble() - 0.5) * 50, span));
            var pop = new DoubleAnimation(0.3, 1, TimeSpan.FromSeconds(0.18));
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
            on.Children.Add(one);
            var fade = new DoubleAnimation(1, 0, span) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } };
            fade.Completed += (_, _) => on.Children.Remove(one);
            one.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        private static void Place(FrameworkElement one, double left, double top)
        {
            one.RenderTransformOrigin = new Point(0.5, 0.5);
            Canvas.SetLeft(one, left);
            Canvas.SetTop(one, top);
        }

        private static (ScaleTransform, RotateTransform, TranslateTransform) Moves(FrameworkElement one)
        {
            var (scale, turn, move) = (new ScaleTransform(1, 1), new RotateTransform(), new TranslateTransform());
            one.RenderTransform = new TransformGroup { Children = { scale, turn, move } };
            return (scale, turn, move);
        }
    }
}
