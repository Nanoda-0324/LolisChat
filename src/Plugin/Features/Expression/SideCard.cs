#nullable enable
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using LolisChat.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 她身边的小卡片（小游戏、她想去干活来问他）共用的底子：一行标题带 ×、中间、底下一排按钮。
    /// 穿主面板的皮肤。贴着她的窗口外沿放（平常在左边：飘字在右边；左边放不下就去右边），气泡、状态条、菜单都在她窗口里，不会挡着。
    /// 不抢焦点；他在全屏、她藏起来时先收着，回来再出来。同时只有一张：后开的让先开的收起。只在界面线程上用。
    /// </summary>
    internal abstract class SideCard
    {
        private const double Wide = 212, Shadow = 8, Round = 12, TrimSmall = 0.6;   // 花边在这么窄的卡片上缩小几成
        private static SideCard? _front;

        private readonly LolisChatPlugin _host;
        private readonly string _title;
        private readonly DispatcherTimer _watch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private readonly StackPanel _body = new StackPanel();
        private Window? _win, _pet;
        private bool _gone, _bare;
        private Point? _put;   // 他拖到哪儿了：这一回就待在那儿，不再跟着她

        /// <param name="title">窗口名（看不见，给读屏和测试认）。</param>
        protected SideCard(LolisChatPlugin host, string title)
        {
            _host = host;
            _title = title;
            _watch.Tick += (_, __) => Watch();
        }

        /// <summary>点了 ×、「收起」、「不了」。</summary>
        public Action Quit { get; init; } = () => { };
        /// <summary>别的卡片要开，让它收起；不给就当点了 ×。</summary>
        public Action? Replaced { get; init; }

        public bool Open { get; private set; }
        /// <summary>开着、这会儿也真露着面（没因为他在全屏、她藏起来而收着）。</summary>
        public bool Showing => Open && _win?.IsVisible == true;
        /// <summary>她身边已经有一张开着。</summary>
        public static bool AnyOpen => _front?.Open == true;

        /// <summary>卡片多宽。</summary>
        protected virtual double CardWide => Wide;
        /// <summary>按住能拖走。</summary>
        protected virtual bool Movable => false;

        /// <summary>整张卡片自己画，不穿主面板的皮肤（跨年倒数）。</summary>
        protected void Paint(FrameworkElement face)
        {
            if (_gone) return;
            _bare = true;
            Front();
            if (!_body.Children.Contains(face)) { _body.Children.Clear(); _body.Children.Add(face); }
            Show();
        }

        private void Front()
        {
            if (_front != this && _front?.Open == true) (_front.Replaced ?? _front.Quit)();
            _front = this;
            Build();
            Dress();
        }

        private void Show()
        {
            Open = true;
            _watch.Start();
            Watch();
        }

        protected void Paint(string title, string rule, UIElement middle, UIElement buttons)
        {
            if (_gone) return;
            Front();
            var head = new DockPanel();
            var close = SettingsTheme.LinkButton("✕", SettingsTheme.Faint, 12).Follow(Control.ForegroundProperty, nameof(PanelDress.Gray));
            close.ClickMode = ClickMode.Press;
            close.Padding = new Thickness(8, 0, 0, 2);
            close.ToolTip = "收起";
            close.Click += (_, __) => Quit();
            DockPanel.SetDock(close, Dock.Right);
            head.Children.Add(close);
            var name = SettingsTheme.Body(title);
            name.FontWeight = FontWeights.SemiBold;
            var bead = new Image { Width = 14, Height = 14, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            bead.Follow(Image.SourceProperty, nameof(PanelDress.Bead)).ShowIf(nameof(PanelDress.Bead));
            var small = SettingsTheme.Small(rule).Follow(TextBlock.ForegroundProperty, nameof(PanelDress.Gray));
            small.Margin = new Thickness(8, 0, 0, 0);
            small.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { bead, name, small } });
            _body.Children.Clear();
            _body.Children.Add(head);
            _body.Children.Add(middle);
            _body.Children.Add(buttons);
            Show();
        }

        public virtual void Close()
        {
            Open = false;
            _put = null;   // 下回还在她身边开
            _watch.Stop();
            _win?.Hide();
        }

        public void Dispose()
        {
            _gone = true;   // 还有没播完的动画、没到点的计时：别再把窗口开出来
            Close();
            try { _win?.Close(); } catch { }
            _win = null;
        }

        protected static UIElement Buttons(params (string text, Action act, bool primary)[] all)
        {
            var row = new UniformGrid { Rows = 1, Margin = new Thickness(-3, 0, -3, 0) };
            foreach (var (text, act, primary) in all) row.Children.Add(Button(text, act, primary, true));
            return row;
        }

        /// <summary>按下就算：不抢焦点的窗口，松开那一下有时收不到。</summary>
        protected static Button Button(object content, Action act, bool primary, bool enabled)
        {
            var b = SettingsTheme.Button(content as string ?? "", primary);
            b.Content = content;
            b.ClickMode = ClickMode.Press;
            b.Focusable = false;
            b.Padding = new Thickness(4, 4, 4, 5);
            b.Margin = new Thickness(3, 0, 3, 0);
            b.IsEnabled = enabled;
            b.Click += (_, __) => act();
            return b;
        }

        // ---------------- 窗口和位置 ----------------

        private void Build()
        {
            _pet ??= PetPlace.Pet(_host);
            if (_win != null) return;
            var trim = new Rectangle { VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
            trim.Follow(Shape.FillProperty, nameof(PanelDress.Trim), x => Wardrobe.Shrunk(x as Brush, TrimSmall)).Follow(FrameworkElement.HeightProperty, nameof(PanelDress.TrimHigh), x => x is double h ? h * TrimSmall : 0.0);
            var inside = new Grid { Children = { _body } };
            if (!_bare) inside.Children.Insert(0, trim);
            inside.SizeChanged += (_, e) => trim.Clip = new RectangleGeometry(new Rect(0, 0, e.NewSize.Width, e.NewSize.Height), Round - 1, Round - 1);
            _win = new Window
            {
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false, ShowActivated = false, SizeToContent = SizeToContent.WidthAndHeight, Title = _title,
                FontFamily = SettingsTheme.Font, UseLayoutRounding = true, SnapsToDevicePixels = true,
                Content = new Border
                {
                    Width = CardWide, Margin = new Thickness(Shadow), CornerRadius = new CornerRadius(Round), Child = inside,
                    BorderThickness = new Thickness(1),
                    Effect = new DropShadowEffect { Color = Color.FromRgb(0x5B, 0x7B, 0x9B), BlurRadius = 10, ShadowDepth = 1, Opacity = 0.22 },
                },
            };
            if (_bare) ((Border)_win.Content).BorderBrush = ((Border)_win.Content).Background = new SolidColorBrush(Color.FromRgb(0x5A, 0x62, 0x90));
            else ((Border)_win.Content).Follow(Border.BorderBrushProperty, nameof(PanelDress.Edge)).Follow(Border.BackgroundProperty, nameof(PanelDress.Page));
            if (Movable) Drag(_win);
            PetPlace.NoActivate(_win);
            try { _win.Owner = _pet; } catch { }
            _win.SizeChanged += (_, __) => Place();
            if (_pet == null) return;
            _pet.LocationChanged += (_, __) => { if (_win?.IsVisible == true) Place(); };
            _pet.SizeChanged += (_, __) => { if (_win?.IsVisible == true) Place(); };
        }

        /// <summary>穿上主面板现在那一身：底、花边、边、按钮。</summary>
        private void Dress()
        {
            var now = Outfit.Panel;
            if (_win == null || _bare || ReferenceEquals(_win.GetValue(Skin.NowProperty), now)) return;
            Skin.Put(_win, now);
            _body.Margin = new Thickness(12, 8 + now.TrimHigh * TrimSmall, 12, 12);
        }

        /// <summary>该露面就露面，该藏就藏。</summary>
        private void Watch()
        {
            if (_win == null || !Open) return;
            Dress();   // 开着的时候换了皮肤
            if (!PetPlace.CanPopUp(_pet)) { _win.Hide(); return; }
            if (_win.IsVisible) return;
            _win.Topmost = _pet!.Topmost;
            _win.Show();
            Place();
        }

        /// <summary>鼠标在屏幕上哪儿（像素）、左键还按着没有。直接问系统：窗口跟着挪的时候，WPF 记的位置是旧的，照它算会抖。测试里换掉。</summary>
        internal static Func<(Point at, bool held)> Cursor = () => GetCursorPos(out var at) ? (new Point(at.X, at.Y), Mouse.LeftButton == MouseButtonState.Pressed) : default;

        /// <summary>按住拖着走。自己跟着鼠标挪，不用系统的拖动：那个会把焦点抢过来。</summary>
        private void Drag(Window win)
        {
            Point from = default, was = default;
            bool on = false;
            win.MouseLeftButtonDown += (_, _) => { win.CaptureMouse(); (from, was, on) = (Cursor().at, new Point(win.Left, win.Top), true); };
            win.MouseMove += (_, _) =>
            {
                var (at, held) = Cursor();
                on &= held;
                if (!on || PresentationSource.FromVisual(win)?.CompositionTarget is not { } screen) return;
                var by = screen.TransformFromDevice.Transform(at - from);
                if (_put == null && by.Length < 3) return;   // 只是点了一下
                _put = was + by;
                Place();
            };
            win.MouseLeftButtonUp += (_, _) => { on = false; win.ReleaseMouseCapture(); };
            win.LostMouseCapture += (_, _) => on = false;
        }

        [StructLayout(LayoutKind.Sequential)] private struct Pixel { public int X, Y; }
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out Pixel at);

        private void Place()
        {
            if (_win == null || _pet == null) return;
            var room = PetPlace.WorkArea(_pet);
            double w = _win.ActualWidth, h = _win.ActualHeight;
            if (w <= 0 || h <= 0) return;
            if (_put is { } put)
            {
                // 哪块屏幕都能去，别拖得找不着就行
                room.Union(new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight));
                _win.Left = Math.Clamp(put.X, room.Left - Shadow, Math.Max(room.Left, room.Right - w + Shadow));
                _win.Top = Math.Clamp(put.Y, room.Top - Shadow, Math.Max(room.Top, room.Bottom - h + Shadow));
                return;
            }
            // 阴影那圈是空的，让它伸进她窗口里一点，看着就挨着
            double left = _pet.Left - w + Shadow, right = _pet.Left + _pet.ActualWidth - Shadow;
            double x = left >= room.Left ? left : right + w <= room.Right ? right : Math.Clamp(left, room.Left, Math.Max(room.Left, room.Right - w));
            _win.Left = x;
            _win.Top = Math.Clamp(_pet.Top + _pet.ActualHeight - h + Shadow, room.Top, Math.Max(room.Top, room.Bottom - h));
        }
    }
}
