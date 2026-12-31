#nullable enable
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using LolisChat.Core;
using LolisChat.Features.Expression;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 跨年零点那一场烟花的窗口：比伴随层宽，透明、鼠标穿透、不抢焦点，跟着她的窗口走。放的时候才开，放完就关，什么都不留。
    /// 放到一半他进了全屏、她藏起来了：马上收。任意线程可调。
    /// </summary>
    internal sealed class FireworkSky
    {
        private readonly LolisChatPlugin _host;
        private readonly Random _roll = new Random();
        private Window? _win, _pet;
        private DispatcherTimer? _watch;
        private double _left, _top;   // 离她的窗口多远
        private bool _closed;

        public FireworkSky(LolisChatPlugin host) => _host = host;

        /// <summary>放一场。全屏、她藏着时不放；上一场还没放完就重来。</summary>
        public void Show() => _host.MW.Dispatcher.BeginInvoke(new Action(() =>
        {
            try { Open(); }
            catch (Exception ex) { Log.Write("烟花：放不出来 " + ex.Message); Shut(); }
        }));

        private void Open()
        {
            if (_closed) return;
            Shut();
            _pet = PetPlace.Pet(_host);
            if (!PetPlace.CanPopUp(_pet)) return;
            double wide = _pet.ActualWidth, high = _pet.ActualHeight;
            var h = PetPlace.Head(_host) ?? new Rect(wide * 0.33, high * 0.12, wide * 0.34, high * 0.2);
            var head = new BubblePlace.Box(h.X, h.Y, h.Width, h.Height);
            var room = PetPlace.WorkArea(_pet);
            room.Offset(-_pet.Left, -_pet.Top);
            if (!room.IntersectsWith(h)) room = new Rect(-2000, -2000, 5000, 5000);   // 她的头在屏幕外面：不按屏幕收
            var sky = Firework.Sky(head, new BubblePlace.Box(room.X, room.Y, room.Width, room.Height));
            var show = Firework.Show(head, sky, above: !_host.Settings.Bubble.Value.OwnBubble, _roll);
            if (show.Count == 0) { Log.Write("烟花：她身边没地方，没放"); return; }

            var canvas = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
            // 画布从那一片的左上角起；花心照着她的窗口算，整层挪过去
            var inside = new Canvas { RenderTransform = new TranslateTransform(-sky.X, -sky.Y) };
            canvas.Children.Add(inside);
            var win = new Window
            {
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize, Topmost = _pet.Topmost,
                ShowInTaskbar = false, ShowActivated = false, Focusable = false, IsHitTestVisible = false, Content = canvas, Title = "LolisChat 烟花", Width = sky.W, Height = sky.H,
            };
            PetPlace.NoActivate(win, clickThrough: true);
            try { win.Owner = _pet; } catch { }
            (_win, _left, _top) = (win, sky.X, sky.Y);
            Follow(null, EventArgs.Empty);
            _pet.LocationChanged += Follow;
            win.Show();
            int left = show.Count;
            foreach (var bloom in show) FireworkBloom.Put(inside, bloom, () => { if (--left == 0 && _win == win) Shut(); });
            _watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _watch.Tick += (_, _) => { if (!PetPlace.CanPopUp(_pet)) Shut(); };
            _watch.Start();
            Log.Write(Num.Format($"烟花：放了一场，{show.Count} 朵"));
        }

        private void Follow(object? sender, EventArgs e)
        {
            if (_win == null || _pet == null) return;
            _win.Left = _pet.Left + _left;
            _win.Top = _pet.Top + _top;
        }

        private void Shut()
        {
            _watch?.Stop();
            _watch = null;
            if (_pet != null) _pet.LocationChanged -= Follow;
            var win = _win;
            _win = null;
            try { win?.Close(); } catch { }
        }

        /// <summary>插件收尾：关掉，以后也不再开。</summary>
        public void Dispose()
        {
            try { _host.MW.Dispatcher.Invoke(() => { _closed = true; Shut(); }); } catch { }
        }
    }
}
