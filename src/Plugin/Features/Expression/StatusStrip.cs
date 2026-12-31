using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LolisChat.Core;
using LolisChat.Features.Companion;

namespace LolisChat.Plugin
{
    /// <summary>脚边状态条上的一个小标签（画画中、在读、馋什么）。</summary>
    internal sealed class StatusPill
    {
        public string Text, Tip;
        /// <summary>paint / book / wish：决定颜色。</summary>
        public string Kind;
    }

    /// <summary>
    /// 脚边一条小状态：一颗心（颜色跟着心气走，旁边一根细条）+ 她在做的事的小标签。
    /// 平时半透明，鼠标放上去变清楚、提示里写心气档位和原因；点一下打开聊天记录。
    /// 摆在她身体下面，屏幕下面放不下就压在脚上。跟着她的窗口走；她藏起来就不显示。只在 UI 线程调。
    /// </summary>
    internal sealed class StatusStrip
    {
        private readonly LolisChatPlugin _host;
        private Window _win, _pet;
        private StackPanel _row;
        private TextBlock _heart;
        private Border _bar, _barFill;
        private const double BarWidth = 36;

        public StatusStrip(LolisChatPlugin host) { _host = host; }

        /// <summary>刷新内容和位置（ShowModule 定时调）。show = false 就藏起来。</summary>
        public void Refresh(bool show, IEnumerable<StatusPill> pills)
        {
            if (_disposed) return;   // 关闭前排队的心跳可能还会到
            _pet ??= PetPlace.Pet(_host);
            if (!show || !PetPlace.CanPopUp(_pet) || MenuOpen()) { try { _win?.Hide(); } catch { } return; }
            Build();
            var m = _host.Morale;
            var mc = _host.ProactiveConfig.Morale;
            if (m != null && mc.Enabled)
            {
                double v = m.Value;
                var color = MoraleColor(v);
                _heart.Foreground = new SolidColorBrush(color);
                _barFill.Background = new SolidColorBrush(color);
                _barFill.Width = Math.Max(2, BarWidth * Math.Clamp(v / 100, 0, 1));
                _heart.Visibility = _bar.Visibility = Visibility.Visible;
                string reason = string.IsNullOrEmpty(m.Reason) ? "" : "\n原因：" + m.Reason;
                _heart.ToolTip = _bar.ToolTip = $"心气 {v:0} · {m.Level}{reason}{(m.ContentNote() is string calm ? "\n" + calm : "")}\n点一下看聊天记录";
            }
            else _heart.Visibility = _bar.Visibility = Visibility.Collapsed;

            while (_row.Children.Count > 2) _row.Children.RemoveAt(2);
            foreach (var p in pills)
            {
                if (p == null || string.IsNullOrWhiteSpace(p.Text)) continue;
                _row.Children.Add(Pill(p));
            }
            if (!_win.IsVisible) { _win.Topmost = _pet.Topmost; _win.Show(); }
            Place();
        }

        /// <summary>VPet 的菜单栏（投喂、面板……）弹出来时就在她脚下，跟状态条挤在一起：那时先藏起来。</summary>
        private bool MenuOpen()
        {
            try { return _host.MW.Main.ToolBar?.Visibility == Visibility.Visible; } catch { return false; }
        }

        private bool _hooked, _disposed;
        private FrameworkElement _menu, _barControl;

        private void MenuChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (_win == null || _disposed) return;
            if (MenuOpen()) _win.Hide();
            else if (_host.Settings.Bubble.Value.StatusStrip && PetPlace.CanPopUp(_pet)) { _win.Show(); Place(); }
        }

        // 等这一下做完再挪：气泡刚开的时候还不知道话是不是换到我们自己的气泡里去了
        private void BarChanged(object sender, DependencyPropertyChangedEventArgs e) => _win?.Dispatcher.BeginInvoke(new Action(() => PetMoved(sender, EventArgs.Empty)));
        private void PetResized(object sender, SizeChangedEventArgs e) => PetMoved(sender, e);
        private void PetMoved(object sender, EventArgs e) { if (_win?.IsVisible == true) Place(); }

        private void Build()
        {
            if (!_hooked)
            {
                _hooked = true;
                // 菜单一弹出就藏、一收起就回来（不等 3 秒一次的刷新）
                try
                {
                    _menu = _host.MW.Main.ToolBar;
                    _menu.IsVisibleChanged += MenuChanged;
                    // VPet 原版气泡出现/消失：跟着挪
                    if (_host.MW.Main.MsgBar is FrameworkElement bar)
                    {
                        _barControl = bar;
                        bar.IsVisibleChanged += BarChanged;
                        bar.SizeChanged += PetResized;
                    }
                }
                catch { }
            }
            if (_win != null) return;
            _heart = new TextBlock { Text = "♥", FontSize = 15, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand };
            _barFill = new Border { Height = 5, CornerRadius = new CornerRadius(2.5), HorizontalAlignment = HorizontalAlignment.Left };
            _bar = new Border
            {
                Width = BarWidth, Height = 5, CornerRadius = new CornerRadius(2.5), Background = new SolidColorBrush(Color.FromRgb(0xE3, 0xE7, 0xEE)),
                Margin = new Thickness(3, 1, 4, 0), VerticalAlignment = VerticalAlignment.Center, Child = _barFill, Cursor = Cursors.Hand,
            };
            _row = new StackPanel { Orientation = Orientation.Horizontal };
            _row.Children.Add(_heart);
            _row.Children.Add(_bar);
            var card = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF)), CornerRadius = new CornerRadius(11),
                Padding = new Thickness(7, 2, 5, 2), Child = _row, Margin = new Thickness(6),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Color.FromRgb(0x5B, 0x9B, 0xD5), BlurRadius = 8, ShadowDepth = 1, Opacity = 0.2 },
            };
            _win = new Window
            {
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false, ShowActivated = false, SizeToContent = SizeToContent.WidthAndHeight, Content = card,
                Title = "LolisChat 状态", Opacity = 0.75,
            };
            PetPlace.NoActivate(_win);
            try { _win.Owner = _pet; } catch { }
            _win.MouseEnter += (_, __) => _win.Opacity = 1;
            _win.MouseLeave += (_, __) => _win.Opacity = 0.75;
            // 按下就开（不抢焦点的窗口，松开那一下有时收不到）；开窗口放到下一拍，别在鼠标事件里同步弹
            card.PreviewMouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                _win.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try { MainPanel.Open(_host, MainPanel.Chat); Log.Write("状态条：点开了聊天"); }
                    catch (Exception ex) { Log.Write("打开主面板失败：" + ex.Message); }
                }));
            };
            _win.SizeChanged += (_, __) => Place();
            _pet.LocationChanged += PetMoved;
            _pet.SizeChanged += PetResized;
        }

        private static Border Pill(StatusPill p)
        {
            (Color bg, Color fg) = p.Kind switch
            {
                "paint" => (Color.FromRgb(0xFB, 0xF4, 0xEC), Color.FromRgb(0xB8, 0x92, 0x6A)),
                _ => (Color.FromRgb(0xEF, 0xF4, 0xFA), Color.FromRgb(0x7F, 0x9C, 0xBB)),
            };
            return new Border
            {
                Background = new SolidColorBrush(bg), CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 0, 6, 1), Margin = new Thickness(2, 1, 0, 1),
                VerticalAlignment = VerticalAlignment.Center, ToolTip = string.IsNullOrWhiteSpace(p.Tip) ? null : p.Tip + "\n点一下看聊天记录", Cursor = Cursors.Hand,
                Child = new TextBlock { Text = p.Text, FontSize = 11.5, Foreground = new SolidColorBrush(fg) },
            };
        }

        /// <summary>心气颜色：低的灰蓝 → 平常淡粉 → 高的玫红。</summary>
        public static Color MoraleColor(double v)
        {
            // 都偏淡：低的雾蓝、平常浅粉、高的柔玫红
            var low = Color.FromRgb(0xA9, 0xB5, 0xC8);
            var mid = Color.FromRgb(0xF0, 0xC2, 0xD0);
            var high = Color.FromRgb(0xE9, 0x8C, 0xAC);
            return v < 50 ? Mix(low, mid, Math.Clamp(v / 50, 0, 1)) : Mix(mid, high, Math.Clamp((v - 50) / 50, 0, 1));
        }

        private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
            (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

        /// <summary>
        /// 她脚下（VPet 的形象脚踩在窗口底边上；摸身体那块只到大腿，按它放会挡腿），水平对着身体中间；
        /// 屏幕下面放不下就往上压到脚上。
        /// </summary>
        private void Place()
        {
            if (_win == null || _pet == null) return;
            var body = PetPlace.Body(_host) ?? new Rect(_pet.ActualWidth * 0.3, _pet.ActualHeight * 0.4, _pet.ActualWidth * 0.4, _pet.ActualHeight * 0.45);
            var bs = PetPlace.OnScreen(_pet, body);
            var wa = PetPlace.WorkArea(_pet);
            double w = _win.ActualWidth > 0 ? _win.ActualWidth : 120, h = _win.ActualHeight > 0 ? _win.ActualHeight : 30;
            double left = Math.Min(Math.Max(bs.X + bs.Width / 2 - w / 2, wa.X), wa.Right - w);
            double top = _pet.Top + _pet.ActualHeight - 2;
            // VPet 原版气泡开着、而且伸到脚下这一带：挪到气泡下面，不压着它
            try
            {
                var bar = _host.MW.Main.MsgBar as FrameworkElement;
                if (bar != null && bar.IsVisible && !BubbleHoldModule.Covered(bar) && bar.ActualHeight > 0)
                {
                    var b = bar.TranslatePoint(new Point(0, bar.ActualHeight), _pet);
                    double barBottom = _pet.Top + b.Y;
                    if (barBottom > top - 4 && barBottom < top + 200) top = barBottom + 2;
                }
            }
            catch { }
            if (top + h > wa.Bottom) top = wa.Bottom - h;
            _win.Left = left;
            _win.Top = top;
        }

        public void Dispose()
        {
            _disposed = true;
            if (_pet != null)
            {
                _pet.LocationChanged -= PetMoved;
                _pet.SizeChanged -= PetResized;
            }
            if (_menu != null) _menu.IsVisibleChanged -= MenuChanged;
            if (_barControl != null)
            {
                _barControl.IsVisibleChanged -= BarChanged;
                _barControl.SizeChanged -= PetResized;
            }
            try { _win?.Close(); } catch { }
            _win = null;
        }
    }
}
