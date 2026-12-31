#nullable enable
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using LolisChat.Core;
using LolisChat.Features.Expression;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 她头边冒出来的一张表情：圆角小卡片，一条弯尾巴指着她的头，穿他给气泡选的那一身（<see cref="BubbleSkin"/>）。
    /// 从尾巴尖那儿弹出来，停几秒淡掉；鼠标放上去不收，点一下就收。跟着她走，不抢焦点，全屏时不弹。同时只有一张。只在 UI 线程上用。
    /// </summary>
    internal sealed class StickerPop
    {
        /// <summary>图四周的白边、尾巴多长、圆角、窗口四周给阴影和弹出来那一下留的空。</summary>
        private const double Pad = 7, Tail = 13, Round = 19, Room = 34, Line = 1.5;

        private static readonly Brush PlainFill = Brushes.White, PlainEdge = SettingsTheme.Solid(0x9F, 0xD3, 0xF2);

        private readonly LolisChatPlugin _host;
        private readonly DispatcherTimer _watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        private readonly ScaleTransform _scale = new ScaleTransform();
        private readonly RotateTransform _turn = new RotateTransform();
        private readonly TranslateTransform _bob = new TranslateTransform();
        private Window? _win, _pet;
        private Canvas? _stage;
        private Path? _card;
        private Border? _picture;
        private Image? _mark;
        private double _wide, _high;   // 卡片，不连尾巴
        private long _until;
        private TimeSpan _stay;
        private bool _leaving, _disposed;
        private int _shown;   // 摆过几张：排着的那次弹出，已经换了图就不算

        public StickerPop(LolisChatPlugin host)
        {
            _host = host;
            _watch.Tick += (_, _) =>
            {
                if (!PetPlace.CanPopUp(_pet)) { Gone(); return; }   // 他切到全屏、她藏起来了
                if (!_aside && BarOpen) { _aside = true; Place(); }
                if (_win?.IsMouseOver == true) _until = Math.Max(_until, Environment.TickCount64 + 2000);
                else if (Environment.TickCount64 >= _until) Leave();
            };
        }

        /// <summary>正摆着（淡出的不算）。</summary>
        public bool IsOpen => _win?.IsVisible == true && !_leaving;

        /// <summary>那个窗口里画的东西（检查、出图用）。</summary>
        internal FrameworkElement? Stage => _stage;

        /// <summary>冒一张；已经有一张就换掉。她看不见、全屏时不冒，返回 false。</summary>
        /// <param name="size">设置里的大小。</param>
        public bool Show(PicArt art, string name, string? size, TimeSpan stay)
        {
            if (_disposed) return false;
            Follow();
            if (!PetPlace.CanPopUp(_pet)) return false;
            Build();
            _aside = BarOpen;
            Dress(art, name, DeskPics.Side(size, Head().W));
            (_leaving, _stay, _until) = (false, stay, Environment.TickCount64 + (long)stay.TotalMilliseconds);
            _stage!.BeginAnimation(UIElement.OpacityProperty, null);
            if (!_win!.IsVisible) { _win.Topmost = _pet!.Topmost; _win.Show(); }
            Place();
            // 头一次建窗口要顿一下：等它画好了再弹，不然那几格正好被跳过去
            int turn = ++_shown;
            _win.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => { if (turn == _shown && IsOpen) Enter(art.Moves); }));
            _watch.Start();
            return true;
        }

        // ---------------- 样子 ----------------

        private void Follow()
        {
            if (_pet != null || (_pet = PetPlace.Pet(_host)) == null) return;
            _pet.LocationChanged += Moved;
            _pet.SizeChanged += Moved;
        }

        private void Build()
        {
            if (_win != null) return;
            _card = new Path { StrokeThickness = Line, StrokeLineJoin = PenLineJoin.Round, Effect = new DropShadowEffect { Color = Color.FromRgb(0x4A, 0x6A, 0x8A), BlurRadius = 14, ShadowDepth = 2, Direction = 270, Opacity = 0.24 } };
            _picture = new Border { CornerRadius = new CornerRadius(Round - Pad), SnapsToDevicePixels = true };
            RenderOptions.SetBitmapScalingMode(_picture, BitmapScalingMode.HighQuality);
            _stage = new Canvas { Opacity = 0, Children = { _card, _picture }, RenderTransform = new TransformGroup { Children = { _scale, _turn, _bob } }, Cursor = Cursors.Hand };
            _win = new Window
            {
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false, ShowActivated = false, Title = "LolisChat 桌面表情", Content = _stage,
            };
            PetPlace.NoActivate(_win);
            try { _win.Owner = _pet; } catch (InvalidOperationException) { }   // 她的窗口还没显示过
            _stage.MouseLeftButtonDown += (_, _) => Leave(poked: true);
        }

        private void Dress(PicArt art, string name, double side)
        {
            double times = side / Math.Max(art.Wide, art.High);
            // 特别长、特别扁的：短边留够，不然成了一条线
            double w = Math.Max(art.Wide * times, side * 0.45), h = Math.Max(art.High * times, side * 0.45);
            (_wide, _high) = (Math.Round(w) + Pad * 2, Math.Round(h) + Pad * 2);
            var brush = new ImageBrush(art.Frames[0]) { Stretch = Stretch.Uniform };
            if (art.Play() is { } play) brush.BeginAnimation(ImageBrush.ImageSourceProperty, play);
            (_picture!.Width, _picture.Height, _picture.Background, _stage!.ToolTip) = (_wide - Pad * 2, _high - Pad * 2, brush, name);
            var dress = BubbleSkin.Now;
            (_card!.Fill, _card.Stroke) = (dress?.Fill ?? PlainFill, dress?.Edge ?? PlainEdge);
            if (_mark != null) _stage.Children.Remove(_mark);
            _mark = dress?.Mark == null ? null : BubbleSkin.Mark(dress.Mark, 20);
            if (_mark != null) _stage.Children.Add(_mark);
        }

        /// <summary>卡片连着尾巴的轮廓，一笔画成：卡片从 (x, y) 起，尾巴朝着她。返回尾巴尖。</summary>
        private Point Outline(double x, double y, BubblePlace.Side side, double toward)
        {
            const double Half = 8;
            // 小号窄图的短边可能放不下两边的圆角和尾巴，此时尾巴居中。
            double Along(double start, double length) => length <= 2 * (Round + Half)
                ? start + length / 2 : Math.Clamp(toward, start + Round + Half, start + length - Round - Half);
            var box = new RectangleGeometry(new Rect(x, y, _wide, _high), Round, Round);
            Point a, b, tip, bendA, bendB;
            if (side == BubblePlace.Side.Above)
            {
                double at = Along(x, _wide);
                (a, b, tip) = (new Point(at - Half, y + _high - 2), new Point(at + Half, y + _high - 2), new Point(at + 4, y + _high + Tail));
                (bendA, bendB) = (new Point(at - 3, y + _high + Tail * 0.55), new Point(at + Half - 1, y + _high + Tail * 0.45));
            }
            else
            {
                bool right = side == BubblePlace.Side.Left;   // 卡片在她左边：尾巴在卡片右沿
                double edge = right ? x + _wide - 2 : x + 2, dir = right ? 1 : -1, out0 = right ? x + _wide : x;
                double at = Along(y, _high);
                (a, b, tip) = (new Point(edge, at - Half), new Point(edge, at + Half), new Point(out0 + dir * Tail, at - 5));
                (bendA, bendB) = (new Point(out0 + dir * Tail * 0.4, at - Half + 1), new Point(out0 + dir * Tail * 0.6, at + 4));
            }
            var tail = new PathGeometry(new[] { new PathFigure(a, new PathSegment[] { new QuadraticBezierSegment(bendA, tip, true), new QuadraticBezierSegment(bendB, b, true) }, true) });
            var whole = Geometry.Combine(box, tail, GeometryCombineMode.Union, null);
            whole.Freeze();
            _card!.Data = whole;
            return tip;
        }

        // ---------------- 位置 ----------------

        private BubblePlace.Box Head(bool aside = false)
        {
            var head = PetPlace.Head(_host) ?? new Rect(_pet!.ActualWidth * 0.33, _pet.ActualHeight * 0.12, _pet.ActualWidth * 0.34, _pet.ActualHeight * 0.2);
            if (aside) head = new Rect(0, head.Y, _pet!.ActualWidth, head.Height);
            return Box(PetPlace.OnScreen(_pet!, head));
        }

        /// <summary>VPet 的菜单和输入框开着：输入框横在她头那儿，图要摆到她窗口外面去。让开了就不再挪回来，别跳来跳去。</summary>
        private bool BarOpen => _host.MW.Main.ToolBar?.Visibility == Visibility.Visible;
        private bool _aside;

        private static BubblePlace.Box Box(Rect r) => new BubblePlace.Box(r.X, r.Y, r.Width, r.Height);

        private void Place()
        {
            if (_win == null || _pet == null) return;
            var head = Head(_aside);
            var work = Box(PetPlace.WorkArea(_pet));
            double? ceiling = BubbleHoldModule.OwnOpen?.Invoke() == true ? head.Y : null;   // 我们自己的气泡开在头顶：图往下让
            var (x, y, side) = DeskPics.Place(head, _wide + Tail, _high, work, ceiling);
            if (side == BubblePlace.Side.Above) (x, y, _) = DeskPics.Place(head, _wide, _high + Tail, work, ceiling);
            double cardX = Room + (side == BubblePlace.Side.Right ? Tail : 0);
            var tip = Outline(cardX, Room, side, side == BubblePlace.Side.Above ? head.CenterX - x + Room : Room + _high * DeskPics.TailAt);
            Canvas.SetLeft(_picture!, cardX + Pad);
            Canvas.SetTop(_picture!, Room + Pad);
            if (_mark != null) { Canvas.SetLeft(_mark, cardX + _wide - 14); Canvas.SetTop(_mark, Room - 8); }
            (_scale.CenterX, _scale.CenterY, _turn.CenterX, _turn.CenterY) = (tip.X, tip.Y, tip.X, tip.Y);
            _win.Width = _stage!.Width = _wide + Room * 2 + (side == BubblePlace.Side.Above ? 0 : Tail);
            _win.Height = _stage.Height = _high + Room * 2 + (side == BubblePlace.Side.Above ? Tail : 0);
            (_win.Left, _win.Top) = (x - Room, y - Room);
            _lean = side == BubblePlace.Side.Right ? -1 : 1;
        }

        private int _lean = 1;   // 弹出来时往哪边歪：从她那边甩出来

        private void Moved(object? sender, EventArgs e) { if (_win?.IsVisible == true) Place(); }

        // ---------------- 进、出 ----------------

        private void Enter(bool moves)
        {
            var spring = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.55 };
            var grow = new DoubleAnimation(0.25, 1, TimeSpan.FromSeconds(0.42)) { EasingFunction = spring };
            _scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            _scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            _turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(14 * _lean, 0, TimeSpan.FromSeconds(0.5)) { EasingFunction = spring });
            _stage!.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.14)));
            // 图自己不动的，卡片轻轻浮两下；会动的就别再添乱
            _bob.BeginAnimation(TranslateTransform.YProperty, moves ? null : new DoubleAnimation(0, -4, TimeSpan.FromSeconds(1.3)) { BeginTime = TimeSpan.FromSeconds(0.5), AutoReverse = true, RepeatBehavior = new RepeatBehavior(Math.Max(1, Math.Floor(_stay.TotalSeconds / 2.6))), EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
        }

        /// <summary>收起来。poked：他点的，先往里缩一下再弹开。</summary>
        private void Leave(bool poked = false)
        {
            if (_leaving || _win?.IsVisible != true) return;
            _leaving = true;
            _watch.Stop();
            var dur = TimeSpan.FromSeconds(poked ? 0.26 : 0.5);
            var shrink = new DoubleAnimation(poked ? 0.4 : 0.9, dur) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseIn, Amplitude = poked ? 0.6 : 0 } };
            var fade = new DoubleAnimation(0, dur) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } };
            fade.Completed += (_, _) => { if (_leaving) Gone(); };
            _scale.BeginAnimation(ScaleTransform.ScaleXProperty, shrink);
            _scale.BeginAnimation(ScaleTransform.ScaleYProperty, shrink);
            _stage!.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        /// <summary>马上没了，图也放掉。</summary>
        public void Gone()
        {
            _watch.Stop();
            _leaving = false;
            if (_win == null) return;
            _win.Hide();
            _picture!.Background = null;   // 会动的那几十格一起放掉
            _bob.BeginAnimation(TranslateTransform.YProperty, null);
        }

        public void Dispose()
        {
            _disposed = true;
            _watch.Stop();
            if (_pet != null) { _pet.LocationChanged -= Moved; _pet.SizeChanged -= Moved; }
            try { _win?.Close(); } catch (InvalidOperationException) { }
            _win = null;
        }
    }
}
