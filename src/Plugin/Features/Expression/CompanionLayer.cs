using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using LolisChat.Core;
using LolisChat.Features.Expression;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 伴随层：贴着 VPet 窗口的一层透明、置顶、鼠标穿透的窗口，在她身边画东西。
    ///   · Pet：摸她——每摸一下马上从头顶冒一颗小心（位置、大小、飘向随机）
    ///   · 头边那一列字（心气、好感、数值）归 <see cref="FloatBlocks"/> 画，这里给它窗口和位置
    /// 比 VPet 窗口四周各大出 Pad。有东西时显示，闲下来 IdleHide 之后才藏（连着摸不用反复开窗）。
    /// Owner = VPet 主窗口：她最小化/隐藏时一起不见，叠放顺序始终在她上面。任意线程可调。
    /// </summary>
    internal sealed class CompanionLayer
    {
        private const double Pad = 160;
        private static readonly TimeSpan IdleHide = TimeSpan.FromSeconds(20);

        private readonly LolisChatPlugin _host;
        private readonly Random _rng = new Random();
        private Window _win;
        private bool _closed;
        private Canvas _canvas;
        private Window _pet;
        private DispatcherTimer _hideTimer;
        // 连着摸了几下：摸得快时多冒一颗
        private DateTime _lastPet = DateTime.MinValue;
        private int _petCount;
        private readonly FloatBlocks _blocks;

        private DateTime _lastClick = DateTime.MinValue;

        public CompanionLayer(LolisChatPlugin host) { _host = host; _blocks = new FloatBlocks(Head, Room, () => Wardrobe.Pat(host.PatLook)); }

        /// <summary>她头部那块（VPet 的摸头区域）在她窗口里的位置；拿不到返回 null，按窗口比例估。只在 UI 线程调。</summary>
        public Func<Rect?> HeadRect { get; set; }

        /// <summary>
        /// 他在她头上/身上点了一下（我们自己听的鼠标，松开就算）：马上冒心、连击 +1。
        /// VPet 自己的摸头事件要等长按判定（半秒左右）才发，摸头动画播着时再点也不发，所以连点只靠它会漏。
        /// </summary>
        public void ClickPet(string what) => OnUi(() => { _lastClick = DateTime.Now; ShowPet(what, 0); });

        /// <summary>
        /// VPet 的摸头事件到了（心气已经算过）：gain = 这一下心气实际加了多少（冷却里是 0）。
        /// 刚点过（那一下已经冒过心了）就只把心气加进连击那行；没点过（拎起来、别的 mod 触发的）才自己冒心。
        /// </summary>
        public void Pet(string what, int gain) => OnUi(() =>
        {
            if (DateTime.Now - _lastClick < TimeSpan.FromSeconds(2))
            {
                if (gain > 0) _blocks.PatGain(gain);
                return;
            }
            ShowPet(what, gain);
        });

        /// <summary>头部区域（伴随层坐标）。</summary>
        private Rect Head()
        {
            Rect? r = null;
            try { r = HeadRect?.Invoke(); } catch { }
            double w = _pet.ActualWidth, h = _pet.ActualHeight;
            var head = r is Rect hr && hr.Width > 4 && hr.Height > 4 ? hr : new Rect(w * 0.33, h * 0.12, w * 0.34, h * 0.2);
            head.Offset(Pad, Pad);
            return head;
        }

        /// <summary>那一列字左右最远能到哪（伴随层坐标）：伴随层窗口的边、屏幕的边，取更近的。</summary>
        private (double, double) Room()
        {
            double min = 4, max = _win.Width - 4;
            var wa = PetPlace.WorkArea(_pet);
            min = Math.Max(min, wa.Left - _win.Left + 4);
            max = Math.Min(max, wa.Right - _win.Left - 4);
            return max - min > SideColumn.MinRow ? (min, max) : (4, _win.Width - 4);   // 她大半在屏幕外面：照窗口算
        }

        /// <summary>飘一句写好的话：up = 粉色往上飘，否则灰蓝往下沉。</summary>
        public void Float(string text, bool up)
        {
            if (!string.IsNullOrWhiteSpace(text)) OnUi(() => { if (Ensure()) { _blocks.Line(_canvas, text, up); KeepAlive(); } });
        }

        /// <summary>心气被一件事挪动了（摸她的走 <see cref="Pet"/>）。</summary>
        public void Morale(string why, double delta) => OnUi(() => { if (Ensure()) { _blocks.Morale(_canvas, why, delta); KeepAlive(); } });

        /// <summary>数值、好感变了。只在界面线程上调；画得出来返回 true（她藏着、前台在全屏时画不出来）。</summary>
        public bool Values(string from, IReadOnlyList<ValueDelta> items)
        {
            if (!Ensure()) return false;
            _blocks.Values(_canvas, from, items);
            KeepAlive();
            return true;
        }

        private void OnUi(Action a)
        {
            try
            {
                _host.MW.Dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() =>
                {
                    try { a(); } catch (Exception ex) { Log.Write("伴随层：画不出来 " + ex.Message); }
                }));
            }
            catch { }
        }

        // ---------------- 摸摸：小心 ----------------

        private void ShowPet(string what, int gain)
        {
            if (!Ensure()) return;
            var now = DateTime.Now;
            _petCount = now - _lastPet < FloatRuns.Gap ? _petCount + 1 : 1;
            _lastPet = now;

            var head = Head();
            Heart(head.Left + head.Width * (0.15 + _rng.NextDouble() * 0.7), head.Top + head.Height * _rng.NextDouble() * 0.4, pat: true);
            // 摸得快：偶尔多冒一颗，显得热闹
            if (_petCount >= 4 && _rng.NextDouble() < 0.5)
                Heart(head.Left + head.Width * _rng.NextDouble(), head.Top + head.Height * _rng.NextDouble() * 0.5);

            _blocks.Morale(_canvas, what, Math.Max(0, gain));
            KeepAlive();
        }

        /// <summary>从 (x, y) 冒一颗。</summary>
        private void Heart(double x, double y, bool pat = false) => PatSpark.Put(_canvas, Head(), x, y, _host.PatLook, _rng, pat);

        // ---------------- 庆祝：一团爱心 ----------------

        /// <summary>头顶冒一团爱心（委托完成、贴贴成功）：n 颗，一秒多里陆续冒出来，比摸头的散。</summary>
        public void Burst(int n) => OnUi(() =>
        {
            if (!Ensure()) return;
            var head = Head();
            n = Math.Clamp(n, 1, 60);
            for (int i = 0; i < n; i++)
            {
                double delay = _rng.NextDouble() * 1.2;
                double x = head.Left - head.Width * 0.4 + _rng.NextDouble() * head.Width * 1.8;
                double y = head.Top - head.Height * 0.2 + _rng.NextDouble() * head.Height * 0.9;
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(delay) };
                t.Tick += (_, __) => { t.Stop(); try { if (Ensure()) Heart(x, y); } catch { } };
                t.Start();
            }
            KeepAlive();
        });

        // ---------------- 忙时开口：头顶冒个小表情 ----------------

        /// <summary>她开口了但 VPet 不播说话动作（在忙）：按表情标签在头顶冒个符号。</summary>
        public void Emote(string mood) => OnUi(() =>
        {
            if (!Ensure()) return;
            (string sym, Color c) = mood switch
            {
                "闪亮" => ("✦", Color.FromRgb(0xF5, 0xB8, 0x00)),
                "害羞" => ("///", Color.FromRgb(0xFF, 0x6F, 0x9C)),
                "认真" => ("!", Color.FromRgb(0x2A, 0x7B, 0xD4)),
                "比心" or "贴贴" => ("♥", Color.FromRgb(0xFF, 0x4F, 0x86)),
                // 动作标签（她在忙、做不了动作时冒这个）
                "打哈欠" => ("zZ", Color.FromRgb(0x8E, 0x9A, 0xB8)),
                "无聊" or "蹲下" => ("…", Color.FromRgb(0x8E, 0x9A, 0xB8)),
                "撇头" => ("哼", Color.FromRgb(0xE0, 0x7A, 0x8F)),
                "鼓脸" => ("＃", Color.FromRgb(0xE5, 0x5B, 0x5B)),
                "喵" => ("喵", Color.FromRgb(0xF0, 0x8C, 0xB0)),
                "盯着看" or "思考" => ("?", Color.FromRgb(0x2A, 0x7B, 0xD4)),
                "吹泡泡" => ("°o", Color.FromRgb(0x5F, 0xB3, 0xD9)),
                "乐" or "转圈" or "跳舞" => ("♪", Color.FromRgb(0xF5, 0xB8, 0x00)),
                "饿了" or "渴了" => ("~", Color.FromRgb(0xC9, 0x9A, 0x5B)),
                _ => ("♪", Color.FromRgb(0x2B, 0xA4, 0xA0)),
            };
            var head = Head();
            var tb = FloatBlocks.Label(sym, c, mood == "害羞" ? 16 : 22);
            tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(tb, head.Left + head.Width * 0.72 - tb.DesiredSize.Width / 2);
            Canvas.SetTop(tb, head.Top - tb.DesiredSize.Height * 0.6);
            _canvas.Children.Add(tb);
            var move = new TranslateTransform();
            var g = new TransformGroup();
            var scale = (ScaleTransform)tb.RenderTransform;
            g.Children.Add(scale);
            g.Children.Add(move);
            tb.RenderTransform = g;
            var dur = TimeSpan.FromSeconds(1.8);
            var pop = new DoubleAnimation(0.2, 1, TimeSpan.FromSeconds(0.35)) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.8 } };
            var rise = new DoubleAnimation(0, -16, dur) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
            var fade = new DoubleAnimationUsingKeyFrames { Duration = dur };
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.2))));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(dur)));
            fade.Completed += (_, __) => _canvas.Children.Remove(tb);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
            move.BeginAnimation(TranslateTransform.YProperty, rise);
            tb.BeginAnimation(UIElement.OpacityProperty, fade);
            KeepAlive();
        });

        // ---------------- 窗口 ----------------

        /// <summary>有东西在画：推迟藏窗口。</summary>
        private void KeepAlive()
        {
            if (_hideTimer == null)
            {
                _hideTimer = new DispatcherTimer { Interval = IdleHide };
                _hideTimer.Tick += (_, __) =>
                {
                    _hideTimer.Stop();
                    _blocks.Clear();
                    try { _win?.Hide(); } catch { }
                };
            }
            _hideTimer.Stop();
            _hideTimer.Start();
        }

        /// <summary>建窗口（第一次）、对齐她的窗口、显示出来。她的窗口看不见、前台在全屏时返回 false（见 <see cref="PetPlace.CanPopUp"/>）。只在 UI 线程调。</summary>
        private bool Ensure()
        {
            if (_closed) return false;   // 排队的飘字、爱心不能重建已关闭的层
            _pet ??= PetPlace.Pet(_host);
            if (!PetPlace.CanPopUp(_pet)) return false;
            if (_win == null)
            {
                _canvas = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
                _win = new Window
                {
                    WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
                    ShowInTaskbar = false, ShowActivated = false, Focusable = false, IsHitTestVisible = false,
                    ResizeMode = ResizeMode.NoResize, Content = _canvas, Title = "LolisChat 伴随层",
                };
                _win.SourceInitialized += (_, __) =>
                {
                    var hwnd = new WindowInteropHelper(_win).Handle;
                    long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
                    SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
                };
                try { _win.Owner = _pet; } catch { }
                _pet.LocationChanged += PetMoved;
                _pet.SizeChanged += PetResized;
                Log.Write("伴随层：建好了（透明、鼠标穿透，跟着她的窗口走）");
            }
            if (!_win.IsVisible)
            {
                _win.Topmost = _pet.Topmost;
                Align();
                _win.Show();
            }
            return true;
        }

        private void Realign(bool resized)
        {
            if (_win?.IsVisible != true) return;
            try { _blocks.Realign(resized); } catch (Exception ex) { Log.Write("伴随层：重排不了 " + ex.Message); }
        }

        private void Align()
        {
            if (_win == null || _pet == null) return;
            _win.Left = _pet.Left - Pad;
            _win.Top = _pet.Top - Pad;
            _win.Width = _pet.ActualWidth + Pad * 2;
            _win.Height = _pet.ActualHeight + Pad * 2;
        }

        private void PetMoved(object sender, EventArgs e) { Align(); Realign(false); }
        private void PetResized(object sender, SizeChangedEventArgs e) { Align(); Realign(true); }

        public void Close()
        {
            try
            {
                _host.MW.Dispatcher.Invoke(() =>
                {
                    _closed = true;
                    if (_pet != null)
                    {
                        _pet.LocationChanged -= PetMoved;
                        _pet.SizeChanged -= PetResized;
                    }
                    try { _hideTimer?.Stop(); _win?.Close(); } catch { }
                    _win = null;
                });
            }
            catch { }
        }

        private const int GWL_EXSTYLE = -20;
        private const long WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000;
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
    }
}
