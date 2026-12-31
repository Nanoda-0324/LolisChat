using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using LolisChat.Core;
using LolisChat.Features.Expression;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 她自己的气泡：一个跟着她走的小窗口，放在头顶（放不下就头的旁边），不再盖在她身上。
    /// 逐字打出来；停够 holdSeconds 才淡出；鼠标放上去不消失、还会冒出 ×；双击或点 × 关掉；右键可复制。
    /// 带图的（画）图放在字下面，点图看大图。不抢焦点。只在 UI 线程调。
    /// </summary>
    internal sealed class PetBubble
    {
        private static readonly Brush Edge = SettingsTheme.Solid(0x8C, 0xCB, 0xF2);
        private static readonly Brush Fill = Brushes.White;

        private readonly LolisChatPlugin _host;
        private Window _win, _pet;
        private Border _card;
        private TextBlock _text;
        private ContentControl _extra;
        private TextBlock _close;
        private Polygon _tail;          // 尾巴的白色填充（盖住那一小段边框，接得上）
        private Polyline _tailEdge;     // 尾巴的两条边
        private Grid _root, _inner;
        private Image _mark;            // 换了样子时角上那一枚（BubbleSkin）
        private BubbleDress _dress;
        private DispatcherTimer _typer, _holder;
        private string _full = "";
        private int _shown;
        private DateTime _deadline;
        private double _hold;
        private bool _hover, _closing, _disposed;

        public PetBubble(LolisChatPlugin host) { _host = host; }

        public bool IsOpen => _win != null && _win.IsVisible && !_closing;

        /// <summary>这句的字还在打（true）、打完了（false）；没在显示这句是 null。</summary>
        public bool? IsTyping(string text) => IsOpen && _full == (text ?? "").Trim() ? _shown < _full.Length : null;

        /// <summary>返回弹没弹：全屏时不弹。</summary>
        public bool Show(string text, UIElement extra, double holdSeconds)
        {
            if (_disposed) return false;
            _pet ??= PetPlace.Pet(_host);
            if (!PetPlace.CanPopUp(_pet)) return false;   // 全屏时不弹（这句照样记进气泡补看）
            Build();
            Dress(BubbleSkin.Now);
            _closing = false;
            _full = (text ?? "").Trim();
            _shown = Math.Min(2, _full.Length);   // 头两个字跟着窗口一起出来：弹出来就算说过，不能先亮一个空的（马上又被下一句换掉，就成了没说却记账）
            _hold = Math.Max(3, holdSeconds);
            _text.Text = "";
            (_text.FontSize, _text.LineHeight, _text.FontWeight) = (14, 21, FontWeights.Normal);
            _extra.Content = extra;
            _extra.Visibility = extra == null ? Visibility.Collapsed : Visibility.Visible;
            // 先按全文量好尺寸再定位置（打字过程中窗口不跳）
            _text.Text = _full;
            Place();
            _text.Text = _full.Substring(0, _shown);
            _win.BeginAnimation(UIElement.OpacityProperty, null);
            _win.Opacity = 1;
            if (!_win.IsVisible) { _win.Topmost = _pet.Topmost; _win.Show(); }
            Place();
            _deadline = DateTime.MaxValue;
            _holder.Stop();
            _typer.Start();
            return true;
        }

        /// <summary>她在喊（0~1，多使劲）：字放大，整个气泡猛地变大再弹回去，尾巴尖不动。窗口就这么大，四周的留白撑开一点才不会切掉。</summary>
        public void Bounce(double loud)
        {
            if (!IsOpen) return;
            double times = 1.2 + 0.3 * loud, size = 26 + 10 * loud;
            _typer.Stop();
            (_text.FontSize, _text.LineHeight, _text.FontWeight, _text.Text, _shown) = (size, size * 1.3, FontWeights.Bold, _full, _full.Length);
            _deadline = DateTime.Now.AddSeconds(_hold);
            _holder.Start();
            _card.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            _root.Margin = new Thickness(Math.Max(_card.DesiredSize.Width, _card.DesiredSize.Height) * (times - 1) + 8);
            Place();
            var scale = new ScaleTransform(1, 1);
            var tip = _tail.Points.Count > 1 ? _tail.Points[1] : new Point();
            (scale.CenterX, scale.CenterY) = (tip.X, tip.Y);
            _root.RenderTransform = scale;
            var move = PetSpeech.Spring(times);
            move.Completed += (_, _) =>
            {
                if (!ReferenceEquals(_root.RenderTransform, scale)) return;
                _root.RenderTransform = Transform.Identity;
                _root.Margin = new Thickness(8);
                if (IsOpen) Place();
            };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, move);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, move);
        }

        private void Build()
        {
            if (_win != null) return;
            _text = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14, Foreground = new SolidColorBrush(Color.FromRgb(0x22, 0x22, 0x22)), MaxWidth = 300, LineHeight = 21 };
            _extra = new ContentControl { HorizontalAlignment = HorizontalAlignment.Center };
            var stack = new StackPanel();
            stack.Children.Add(_text);
            stack.Children.Add(_extra);
            _close = new TextBlock { Text = "×", FontSize = 14, Foreground = Brushes.Gray, Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -6, -6, 0), Visibility = Visibility.Hidden, ToolTip = "关闭（双击气泡也可以）" };
            _close.MouseLeftButtonUp += (_, __) => Close();
            _inner = new Grid();
            _inner.Children.Add(stack);
            _inner.Children.Add(_close);
            _card = new Border
            {
                Background = Fill, BorderBrush = Edge, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(12),
                Padding = new Thickness(13, 9, 13, 10), Child = _inner,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Color.FromRgb(0x5B, 0x9B, 0xD5), BlurRadius = 10, ShadowDepth = 1, Opacity = 0.25 },
            };
            _tail = new Polygon { Fill = Fill };
            _tailEdge = new Polyline { Stroke = Edge, StrokeThickness = 1.5, StrokeLineJoin = PenLineJoin.Round };
            _root = new Grid { Margin = new Thickness(8) };   // 给阴影留边
            _root.Children.Add(_card);
            _root.Children.Add(_tail);
            _root.Children.Add(_tailEdge);

            var menu = new ContextMenu();
            var copy = new MenuItem { Header = "复制这句" };
            copy.Click += (_, __) => { try { Clipboard.SetText(_full); } catch { } };
            var shut = new MenuItem { Header = "关闭" };
            shut.Click += (_, __) => Close();
            menu.Items.Add(copy); menu.Items.Add(shut);

            _win = new Window
            {
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false, ShowActivated = false, SizeToContent = SizeToContent.WidthAndHeight, Content = _root,
                Title = "LolisChat 气泡", ContextMenu = menu,
            };
            PetPlace.NoActivate(_win);
            try { _win.Owner = _pet; } catch { }
            _win.MouseEnter += (_, __) => { _hover = true; _close.Visibility = Visibility.Visible; if (_closing) Reopen(); };
            _win.MouseLeave += (_, __) =>
            {
                _hover = false; _close.Visibility = Visibility.Hidden;
                if (_shown >= _full.Length) _deadline = Max(_deadline, DateTime.Now.AddSeconds(6));
            };
            _win.MouseDoubleClick += (_, __) => Close();
            _pet.LocationChanged += PetMoved;

            // 逐字：每 40 毫秒两个字（和 VPet 自己的气泡差不多快）
            _typer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            _typer.Tick += (_, __) =>
            {
                _shown = Math.Min(_full.Length, _shown + 2);
                _text.Text = _full.Substring(0, _shown);
                if (_shown < _full.Length) return;
                _typer.Stop();
                _deadline = DateTime.Now.AddSeconds(_hold);
                _holder.Start();
            };
            _holder = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _holder.Tick += (_, __) => { if (!_hover && DateTime.Now >= _deadline) FadeOut(); };
        }

        /// <summary>换成他选着的样子；null = 原来的。</summary>
        private void Dress(BubbleDress dress)
        {
            if (Equals(dress, _dress)) return;
            _dress = dress;
            _card.Background = _tail.Fill = dress?.Fill ?? Fill;
            _card.BorderBrush = _tailEdge.Stroke = dress?.Edge ?? Edge;
            if (_mark != null) _inner.Children.Remove(_mark);
            _mark = dress?.Mark == null ? null : BubbleSkin.Mark(dress.Mark, 16);
            if (_mark == null) return;
            _mark.Margin = new Thickness(0, -16, -20, 0);   // 压在右上角的边上，不占字的地方
            _inner.Children.Insert(0, _mark);
        }

        private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

        /// <summary>按她现在的位置摆：头顶 → 右边 → 左边 → 下面；尾巴指着她的头。</summary>
        private void Place()
        {
            var head = PetPlace.Head(_host) ?? new Rect(_pet.ActualWidth * 0.33, _pet.ActualHeight * 0.12, _pet.ActualWidth * 0.34, _pet.ActualHeight * 0.2);
            var hs = PetPlace.OnScreen(_pet, head);
            var wa = PetPlace.WorkArea(_pet);
            _root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var card = _card.DesiredSize;
            const double T = 9;   // 尾巴长
            double m = _root.Margin.Left;
            // 先按头顶算（尾巴在下）；放不下再换边
            var pick = BubblePlace.Choose(new BubblePlace.Box(hs.X, hs.Y, hs.Width, hs.Height), card.Width + 2 * m, card.Height + T + 2 * m,
                new BubblePlace.Box(wa.X, wa.Y, wa.Width, wa.Height));
            bool vertical = pick.side == BubblePlace.Side.Above || pick.side == BubblePlace.Side.Below;
            if (!vertical)
                pick = BubblePlace.Choose(new BubblePlace.Box(hs.X, hs.Y, hs.Width, hs.Height), card.Width + T + 2 * m, card.Height + 2 * m,
                    new BubblePlace.Box(wa.X, wa.Y, wa.Width, wa.Height));

            switch (pick.side)
            {
                case BubblePlace.Side.Above:
                    _card.Margin = new Thickness(0, 0, 0, T);
                    break;
                case BubblePlace.Side.Below:
                    _card.Margin = new Thickness(0, T, 0, 0);
                    break;
                case BubblePlace.Side.Right:
                    _card.Margin = new Thickness(T, 0, 0, 0);
                    break;
                default:
                    _card.Margin = new Thickness(0, 0, T, 0);
                    break;
            }
            _root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var size = _root.DesiredSize;
            double left = pick.x, top = pick.y;
            // 尾巴尖对着头中间（在气泡边上能到的范围里）
            double w = size.Width - 2 * m, h = size.Height - 2 * m;
            double headCx = hs.X + hs.Width / 2 - (left + m), headCy = hs.Y + hs.Height * 0.4 - (top + m);
            switch (pick.side)
            {
                case BubblePlace.Side.Above:
                {
                    double cx = Math.Min(Math.Max(headCx, 18), w - 18);
                    Tail(new Point(cx - 8, h - T), new Point(cx, h), new Point(cx + 8, h - T), new Vector(0, -2));
                    break;
                }
                case BubblePlace.Side.Below:
                {
                    double cx = Math.Min(Math.Max(headCx, 18), w - 18);
                    Tail(new Point(cx - 8, T), new Point(cx, 0), new Point(cx + 8, T), new Vector(0, 2));
                    break;
                }
                case BubblePlace.Side.Right:
                {
                    double cy = Math.Min(Math.Max(headCy, 16), h - 16);
                    Tail(new Point(T, cy - 7), new Point(0, cy), new Point(T, cy + 7), new Vector(2, 0));
                    break;
                }
                default:
                {
                    double cy = Math.Min(Math.Max(headCy, 16), h - 16);
                    Tail(new Point(w - T, cy - 7), new Point(w, cy), new Point(w - T, cy + 7), new Vector(-2, 0));
                    break;
                }
            }
            _win.Left = left;
            _win.Top = top;
        }

        /// <summary>尾巴：a、c 在气泡边上，b 是尖；填充往气泡里多伸 inward 盖住那段边框。</summary>
        private void Tail(Point a, Point b, Point c, Vector inward)
        {
            _tail.Points = new PointCollection { a + inward, b, c + inward };
            _tailEdge.Points = new PointCollection { a, b, c };
        }

        private void FadeOut()
        {
            if (_closing || _win == null) return;
            _closing = true;
            _holder.Stop();
            var a = new DoubleAnimation(1, 0, TimeSpan.FromSeconds(1.2));
            a.Completed += (_, __) => { if (_closing) { try { _win.Hide(); } catch { } _extra.Content = null; } };
            _win.BeginAnimation(UIElement.OpacityProperty, a);
        }

        /// <summary>正在淡出时鼠标移上来：救回来。</summary>
        private void Reopen()
        {
            _closing = false;
            _win.BeginAnimation(UIElement.OpacityProperty, null);
            _win.Opacity = 1;
            _deadline = DateTime.Now.AddSeconds(6);
            _holder.Start();
        }

        public void Close()
        {
            if (_win == null) return;
            _typer?.Stop(); _holder?.Stop();
            _closing = true;
            _win.BeginAnimation(UIElement.OpacityProperty, null);
            try { _win.Hide(); } catch { }
            _extra.Content = null;
        }

        private void PetMoved(object sender, EventArgs e) { if (_win?.IsVisible == true) Place(); }

        public void Dispose()
        {
            _disposed = true;
            if (_pet != null) _pet.LocationChanged -= PetMoved;
            try { _typer?.Stop(); _holder?.Stop(); _win?.Close(); } catch { }
            _win = null;
        }
    }
}
