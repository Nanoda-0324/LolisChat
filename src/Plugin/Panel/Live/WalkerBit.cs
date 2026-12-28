#nullable enable
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LolisChat.Features.Bond;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 在输入卡片上沿溜达的小猫（<see cref="Stroll"/>）。睡着时冒 z；点它一下有反应：高兴得蹦一下、冒小心，睡着的哼一声，摸醒了伸懒腰，摸多了溜走。
    /// 这一栏没有输入卡片时不在。
    /// </summary>
    internal sealed class WalkerBit : LiveBit
    {
        private const double SnoreEach = 1.15;

        private static readonly Drawing Z = Line("M-0.36,-0.42 H0.36 L-0.36,0.42 H0.36", Color.FromRgb(0x8C, 0x7A, 0x6C), 0.17);
        private static readonly Drawing Heart = Filled("M0,0.42 C-0.1,0.34 -0.52,0.08 -0.52,-0.18 C-0.52,-0.4 -0.36,-0.5 -0.24,-0.5 C-0.12,-0.5 -0.04,-0.42 0,-0.32 C0.04,-0.42 0.12,-0.5 0.24,-0.5 C0.36,-0.5 0.52,-0.4 0.52,-0.18 C0.52,0.08 0.1,0.34 0,0.42 Z", Color.FromRgb(0xF0, 0x8C, 0xA6));

        private readonly LiveWalker _art;
        private readonly Stroll _cat;
        private readonly Wisps _wisps = new Wisps(seed: 3);
        private readonly Flock _draw = new Flock();
        private readonly Border _touch;
        private readonly TranslateTransform _at = new TranslateTransform();
        private double _snore;
        private Rect? _on;

        public WalkerBit(LiveWalker art)
        {
            (_art, _cat) = (art, art.Start(Environment.TickCount));
            Front = _draw;
            var box = art.Sit[0].Box;
            _touch = new Border { Width = box.Width, Height = box.Height, Background = Brushes.Transparent, Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, RenderTransform = _at, Visibility = Visibility.Collapsed };
            _touch.MouseLeftButtonDown += (_, e) => { e.Handled = true; Touch(); };
            Hand = _touch;
        }

        public override bool Lively => _on != null && (_cat.Lift > 0 || _wisps.All.Any(w => w.Kind == 1));   // 切到别的栏它就停在那儿，别白转

        /// <summary>在做什么、冒着几个。测试看。</summary>
        internal Stroll Cat => _cat;
        internal int Wisping => _wisps.All.Count;

        /// <summary>他点了它一下。</summary>
        internal void Touch()
        {
            if (_on is not { } on) return;
            var (x, y) = Head(on);
            int hearts = _cat.Touch() switch { Stroll.Answer.Happy => 3, Stroll.Answer.Purr => 1, _ => 0 };
            for (int i = 0; i < hearts; i++) _wisps.Add(Wisps.Heart, 1, x + (i - (hearts - 1) / 2.0) * 11, y + Math.Abs(i - 1) * 3);
        }

        /// <summary>脑袋顶上。</summary>
        private (double x, double y) Head(Rect on) => (on.Left + _cat.X + (_cat.Right ? 9 : -9), on.Top - (_cat.Does == Stroll.Doing.Nap ? 18 : 32));

        public override void Step(double seconds, LiveRoom room)
        {
            _on = room.Ledge;
            _touch.Visibility = _on == null ? Visibility.Collapsed : Visibility.Visible;
            if (_on is { } on)
            {
                _cat.Step(seconds, on.Width);
                var art = _art.Of(_cat);
                _draw.Put(this, art.Shape, Standing(art, _cat.Right, on.Left + _cat.X, on.Top - _cat.Lift), 1);
                (_at.X, _at.Y) = (on.Left + _cat.X - _touch.Width / 2, on.Top - _touch.Height + 1);
                if (_cat.Does != Stroll.Doing.Nap) _snore = SnoreEach * 0.5;
                else if ((_snore -= seconds) <= 0)
                {
                    _snore = SnoreEach;
                    var (x, y) = Head(on);
                    _wisps.Add(Wisps.Snore, 0, x, y, _cat.Right ? 1 : -1);
                }
                _wisps.Step(seconds);
                foreach (var w in _wisps.All) _draw.Put(w, w.Kind == 0 ? Z : Heart, Small(w), w.Opacity);
            }
            _draw.Sweep();
        }

        private static Matrix Small(Wisps.Wisp w)
        {
            var at = Matrix.Identity;
            at.Scale(w.Size, w.Size);
            at.Rotate(w.Turn);
            at.Translate(w.X, w.Y);
            return at;
        }

        private static Drawing Line(string path, Color ink, double thick) => Frozen(new GeometryDrawing(null, new Pen(new SolidColorBrush(ink), thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, Geometry.Parse(path)));
        private static Drawing Filled(string path, Color ink) => Frozen(new GeometryDrawing(new SolidColorBrush(ink), null, Geometry.Parse(path)));
        private static Drawing Frozen(Drawing d) { d.Freeze(); return d; }

        /// <summary>脚底正好踩在 (x, y)；脸朝左的左右翻过来。</summary>
        public static Matrix Standing(Art art, bool right, double x, double y)
        {
            var at = Matrix.Identity;
            at.Translate(-art.Box.X - art.Box.Width / 2, -art.Box.Bottom + 1);
            if (!right) at.Scale(-1, 1);
            at.Translate(x, y + 0.5);
            return at;
        }
    }
}
