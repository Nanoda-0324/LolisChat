#nullable enable
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LolisChat.Features.Bond;

namespace LolisChat.Plugin
{
    /// <summary>往下飘的（<see cref="Drift"/>），落在输入卡片上沿堆起来（<see cref="Heap"/>）或者积成雪（<see cref="SnowBank"/>）。飘的在内容后头，堆着的在前头。</summary>
    internal sealed class FallBit : LiveBit
    {
        /// <summary>头一回看见输入卡片时先算好一阵子：上面已经落了一层（够躺多久的几成、至少几秒）。</summary>
        private const double WarmShare = 0.55, WarmLeast = 40, WarmStep = 0.25;
        /// <summary>正中离落脚面还有这么远，边就碰着了。</summary>
        private const double Touching = 3;
        private readonly LiveDress _dress;
        private readonly Drawing[] _art;
        private readonly Drift _drift;
        private readonly Heap? _heap;
        private readonly SnowBank? _snow;
        private readonly Flock _air = new Flock(), _down = new Flock();
        private readonly SnowCap? _cap;
        private Rect? _ledge;
        private bool _warm;

        public FallBit(LiveDress dress)
        {
            _dress = dress;
            _art = dress.Fall.Select(Stamp).ToArray();
            var plan = dress.Plan;
            _drift = new Drift(dress.Fall.Select(a => Math.Max(a.Box.Width, a.Box.Height)).ToArray(), plan.Many, plan.Pile == PileKind.Snow, seed: 7) { Landed = Land };
            if (plan.Pile == PileKind.Heap) _heap = new Heap(plan.PileHigh, plan.PileSeconds, seed: 11);
            if (plan.Pile == PileKind.Snow) (_snow, _cap) = (new SnowBank(plan.PileHigh), new SnowCap(dress.Rim));
            RenderOptions.SetBitmapScalingMode(_down, BitmapScalingMode.HighQuality);   // 躺着的压得扁，细一点缩；飘着的一直在变，不值当
            Back = _air;
            Front = new Grid { IsHitTestVisible = false, Children = { _down } };
            if (_cap != null) ((Grid)Front).Children.Add(_cap);
        }

        /// <summary>飘着几片、躺着几片。测试看。</summary>
        internal int Aloft => _drift.Bits.Count;
        internal int Lying => _heap?.Pieces.Count ?? 0;

        public override void Step(double seconds, LiveRoom room)
        {
            if (!_warm && room is { High: > 60, Ledge: not null }) { _warm = true; for (double t = Math.Max(WarmLeast, _dress.Plan.PileSeconds * WarmShare); t > 0; t -= WarmStep) Move(WarmStep, room); }
            Move(seconds, room);
            Draw();
        }

        private void Move(double seconds, LiveRoom room)
        {
            _ledge = room.Ledge;
            if (_ledge is { } on) { _heap?.Fit(on.Width); _snow?.Fit(on.Width); }
            _drift.Step(seconds, room.Wide, room.High, Floor);
            if (_ledge == null) return;   // 在别的栏：堆着的留着，回来接着堆
            _heap?.Step(seconds);
            _snow?.Step(seconds);
        }

        private double? Floor(double x)
        {
            if (_heap == null && _snow == null || _ledge is not { } on || x < on.Left + 4 || x > on.Right - 4) return null;
            double at = x - on.Left;
            return on.Top + Ledge.Dip(at, on.Width) - (_heap?.Top(at) ?? _snow!.Top(at)) - (_heap == null ? 0 : Touching);
        }

        private bool Land(Drift.Bit b)
        {
            if (_ledge is not { } on) return false;
            double x = b.X - on.Left;
            if (_heap != null) return _heap.Add(x, on.Top + Ledge.Dip(x, on.Width) - b.Y, b.Kind, b.Scale, _dress.Fall[b.Kind].Drawn.Width * b.Scale, _dress.Fall[b.Kind].Drawn.Height * b.Scale, b.Turn, b.Flip);
            _snow?.Add(x, b.Size);
            return true;
        }

        private void Draw()
        {
            foreach (var b in _drift.Bits) _air.Put(b, _art[b.Kind], Flock.At(_dress.Fall[b.Kind], b.X, b.Y, b.Scale, b.Turn, b.Flip), b.Opacity);
            _air.Sweep();
            _cap?.Draw(_snow!, _ledge);
            if (_heap == null) return;
            if (_ledge is { } on)
                foreach (var p in _heap.Pieces) _down.Put(p, _art[p.Kind], Resting(_dress.Fall[p.Kind], p, on), Math.Clamp(p.Fade, 0, 1));
            _down.Sweep();
        }

        /// <summary>几百片一起挪：每种先印成一张小位图，比每片都重画线条省。两倍大：转了、屏幕放大了也清楚，再大缩小时边会发毛。</summary>
        private static Drawing Stamp(Art art)
        {
            const double sharp = 2;
            var at = new DrawingVisual();
            using (var dc = at.RenderOpen())
            {
                dc.PushTransform(new ScaleTransform(sharp, sharp));
                dc.PushTransform(new TranslateTransform(1 - art.Box.X, 1 - art.Box.Y));   // 四周留一圈空的，转起来边是柔的
                dc.DrawDrawing(art.Shape);
            }
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling((art.Box.Width + 2) * sharp), (int)Math.Ceiling((art.Box.Height + 2) * sharp), 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(at);
            bitmap.Freeze();
            var image = new ImageDrawing(bitmap, new Rect(art.Box.X - 1, art.Box.Y - 1, bitmap.PixelWidth / sharp, bitmap.PixelHeight / sharp));
            image.Freeze();
            return image;
        }

        private static Matrix Resting(Art art, Heap.Piece p, Rect on) =>
            Flock.At(art, on.Left + p.X, on.Top + Ledge.Dip(p.X, on.Width) - p.Up, p.Scale, p.Turn, p.Flip, Heap.Flat);

        /// <summary>一层已经堆着的，不动，给小样用：画在 wide 宽的一条上沿上，(0, 0) 是上沿左头。</summary>
        public static Drawing? Still(LiveDress dress, double wide)
        {
            var all = new DrawingGroup();
            if (dress.Fall.Count == 0 || dress.Plan.Pile == PileKind.None) return null;
            if (dress.Plan.Pile == PileKind.Snow)
            {
                var bank = new SnowBank(dress.Plan.PileHigh);
                bank.Fit(wide);
                all.Children.Add(new GeometryDrawing(Brushes.White, new Pen(dress.Rim, 1), SnowCap.Shape(bank.Deep, wide)));
            }
            else
            {
                var (heap, roll) = (new Heap(dress.Plan.PileHigh, 1000, seed: 3), new Random(3));
                heap.Fit(wide);
                for (int i = 0; i < wide / 5; i++)
                {
                    int kind = roll.Next(dress.Fall.Count);
                    double scale = 0.8 + roll.NextDouble() * 0.3;
                    heap.Add(8 + roll.NextDouble() * (wide - 16), 0, kind, scale, dress.Fall[kind].Drawn.Width * scale, dress.Fall[kind].Drawn.Height * scale, roll.NextDouble() * 360, 1);
                }
                for (int i = 0; i < 40; i++) heap.Step(0.1);
                foreach (var p in heap.Pieces)
                    all.Children.Add(new DrawingGroup { Transform = new MatrixTransform(Resting(dress.Fall[p.Kind], p, new Rect(0, 0, wide, 40))), Children = { dress.Fall[p.Kind].Shape } });
            }
            all.Freeze();
            return all;
        }
    }

    /// <summary>输入卡片上沿那层积雪：上面起伏，下沿搭在卡片边上一点。变厚了才重画，一秒最多几回。</summary>
    internal sealed class SnowCap : FrameworkElement
    {
        private const int Skip = 6;   // 隔几步才看一眼要不要重画

        private readonly DrawingVisual _snow = new DrawingVisual();
        private readonly TranslateTransform _place = new TranslateTransform();
        private readonly Pen _rim;
        private int _version = -1, _step;
        private double _wide;

        public SnowCap(Brush rim)
        {
            _rim = new Pen(rim, 1);
            _rim.Freeze();
            IsHitTestVisible = false;
            _snow.Transform = _place;
            AddVisualChild(_snow);
        }

        protected override int VisualChildrenCount => 1;
        protected override Visual GetVisualChild(int index) => _snow;

        public void Draw(SnowBank bank, Rect? ledge)
        {
            _snow.Opacity = ledge == null ? 0 : 1;
            if (ledge is not { } on) return;
            if (_place.X != on.Left) _place.X = on.Left;
            if (_place.Y != on.Top) _place.Y = on.Top;
            if (_wide == on.Width && (_version == bank.Version || ++_step % Skip != 0)) return;
            (_wide, _version) = (on.Width, bank.Version);
            using var dc = _snow.RenderOpen();
            dc.DrawGeometry(Brushes.White, _rim, Shape(bank.Deep, on.Width));
        }

        /// <summary>从左到右一条起伏的雪，两头收到圆角上；(0, 0) 是卡片上沿左头。</summary>
        public static Geometry Shape(double[] deep, double wide)
        {
            const double from = 5;
            int n = Math.Max(4, (int)(wide / SnowBank.Cell));
            var up = new Point[n + 1];
            var low = new Point[n + 1];
            for (int i = 0; i <= n; i++)
            {
                double x = from + (wide - from * 2) * i / n, end = Math.Min(x - from, wide - from - x), taper = Math.Sin(Math.Clamp(end / 26, 0, 1) * Math.PI / 2);
                double dip = Ledge.Dip(x, wide), snow = deep.Length == 0 ? 0 : deep[Math.Clamp((int)(x / SnowBank.Cell), 0, deep.Length - 1)];
                up[i] = new Point(x, dip - snow * taper);
                low[n - i] = new Point(x, dip + (2.2 + 1.3 * Math.Sin(x * 0.13) + 0.9 * Math.Sin(x * 0.047 + 1)) * taper);
            }
            var shape = new StreamGeometry();
            using (var g = shape.Open())
            {
                g.BeginFigure(up[0], isFilled: true, isClosed: true);
                Smooth(g, up);
                g.LineTo(low[0], true, true);
                Smooth(g, low);
            }
            shape.Freeze();
            return shape;
        }

        /// <summary>过每两点的中点连成一条圆滑的线。</summary>
        private static void Smooth(StreamGeometryContext g, Point[] p)
        {
            for (int i = 1; i < p.Length - 1; i++) g.QuadraticBezierTo(p[i], new Point((p[i].X + p[i + 1].X) / 2, (p[i].Y + p[i + 1].Y) / 2), true, true);
            g.LineTo(p[^1], true, true);
        }
    }
}
