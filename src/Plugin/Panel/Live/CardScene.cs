#nullable enable
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using LolisChat.Features.Bond;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 输入卡片底下那幅景。平时是一张静止的小图；动起来时（<see cref="Live"/>）窗里的灯一明一暗，一层层浪横着铺满下沿、来回地淌，小船跟着浪摇，烟囱冒着烟。
    /// 按卡片的圆角裁好，垫在字和按钮后头。
    /// </summary>
    internal sealed class CardScene : Grid
    {
        private const double Left = 14, Wide = 160, High = 40;
        /// <summary>一层浪一秒淌多少像素（后面的慢，方向相反）；船在哪、多久晃一个来回。</summary>
        private static readonly double[] Flow = { 5, -9, 14 };
        private const double BoatAt = 62, BoatSwell = 4.4, BoatLift = 1.8, BoatRoll = 4.5, BoatDrift = 9, GlowSeconds = 6.5, PuffEach = 0.42;

        private readonly Image _scene = Picture(), _glow = Picture();
        private readonly List<(Rectangle water, TranslateTransform move, double flow, double tile)> _waves = new List<(Rectangle, TranslateTransform, double, double)>();
        private readonly RectangleGeometry _clip = new RectangleGeometry { RadiusX = Ledge.Corner - 1, RadiusY = Ledge.Corner - 1 };
        private readonly Wisps _smoke = new Wisps(seed: 5);
        private readonly Flock _puffs = new Flock();
        private Drawing? _puff;
        private double _next;
        private FrameworkElement? _boat;
        private RotateTransform? _roll;
        private TranslateTransform? _float;
        private LiveDress? _live;
        private double _clock;

        public CardScene()
        {
            IsHitTestVisible = false;
            Clip = _clip;
            SizeChanged += (_, e) => _clip.Rect = new Rect(e.NewSize);
            Lay();
        }

        /// <summary>只是垫着的：卡片多高由里面的字和按钮定，景不撑它。</summary>
        protected override Size MeasureOverride(Size constraint)
        {
            base.MeasureOverride(constraint);
            return default;
        }

        private static Image Picture() => new Image { Width = Wide, Height = High, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(Left, 0, 0, 0) };

        /// <summary>动起来时的那一身；null 就是平时那张。</summary>
        public LiveDress? Live
        {
            set
            {
                if (ReferenceEquals(_live, value)) return;
                _live = value;
                Lay();
            }
        }

        private void Lay()
        {
            Children.Clear();
            _waves.Clear();
            (_boat, _roll, _float) = (null, null, null);
            Children.Add(_scene);
            if (_live?.Scene is { } moving) _scene.Source = moving; else _scene.Follow(Image.SourceProperty, nameof(PanelDress.Scene));
            _puff = null;
            if (_live == null) return;
            if (_live.Waves.Count == 0 && _live.Boat is { } alone) Children.Add(_boat = Boat(alone));
            for (int i = 0; i < _live.Waves.Count; i++)
            {
                if (i == _live.Waves.Count - 1 && _live.Boat is { } boat) Children.Add(_boat = Boat(boat));
                var wave = _live.Waves[i];
                var move = new TranslateTransform();
                double tile = wave.Box.Width;
                var water = new Rectangle { Height = wave.Box.Height, Fill = wave.Paint, RenderTransform = move, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(-tile, 0, -tile, 0) };
                _waves.Add((water, move, Flow[Math.Min(i, Flow.Length - 1)], tile));
                Children.Add(water);
            }
            if (_live.Glow is { } glow)
            {
                _glow.Source = glow;
                _glow.Height = Math.Min(Wide * glow.Height / Math.Max(1, glow.Width), High * 2.5);   // 光可以比景高，往上照出去一点
                Children.Add(_glow);
            }
            if (_live.Smoke is not { } color) return;
            var soft = new RadialGradientBrush { GradientStops = { new GradientStop(color, 0), new GradientStop(color, 0.45), new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1) } };
            _puff = new GeometryDrawing(soft, null, new EllipseGeometry(new Point(0, 0), 0.6, 0.6));
            _puff.Freeze();
            Children.Add(_puffs);
        }

        private FrameworkElement Boat(Art art)
        {
            (_roll, _float) = (new RotateTransform(), new TranslateTransform());
            return new Border
            {
                Width = art.Box.Width, Height = art.Box.Height, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(BoatAt, 0, 0, 5),
                RenderTransformOrigin = new Point(0.5, 0.85), RenderTransform = new TransformGroup { Children = { _roll, _float } }, Background = new DrawingBrush(art.Shape) { Viewbox = art.Box, ViewboxUnits = BrushMappingMode.Absolute },
            };
        }

        public void Step(double seconds)
        {
            if (_live == null) return;
            _clock += seconds;
            foreach (var (_, move, flow, tile) in _waves) move.X = _clock * flow % tile;
            double swell = _clock / BoatSwell * Math.PI * 2;
            if (_roll != null) _roll.Angle = BoatRoll * Math.Sin(swell) + 1.2 * Math.Sin(swell * 0.37);
            if (_float != null) (_float.X, _float.Y) = (BoatDrift * Math.Sin(swell * 0.13), BoatLift * Math.Sin(swell - 0.9));   // 先抬起来，再歪过去
            if (_puff is { } puff && _live.Plan.Smoke is { } from)
            {
                if ((_next -= seconds) <= 0) { _next = PuffEach; _smoke.Add(Wisps.Smoke, 0, 0, 0); }
                _smoke.Step(seconds);
                foreach (var w in _smoke.All) _puffs.Put(w, puff, new Matrix(w.Size, 0, 0, w.Size, Left + from.X + w.X, ActualHeight - High + from.Y + w.Y), w.Opacity);
                _puffs.Sweep();
            }
            if (_live.Glow != null) LiveStage.Shine(_glow, 0.84 + 0.16 * Math.Sin(_clock / GlowSeconds * Math.PI * 2) * (0.85 + 0.15 * Math.Sin(_clock * 2.3)));
        }
    }
}
