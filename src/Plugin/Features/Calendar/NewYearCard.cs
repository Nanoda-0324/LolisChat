#nullable enable
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using LolisChat.Core;
using LolisChat.Features.Calendar;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 她身边那张跨年倒数的小卡片：一片夜空（<see cref="NewYearSky"/>），月亮上写着还有几分几秒，到点变成新的一年，过一会儿自己收起。最后十秒由她喊（<see cref="NewYearModule"/>），月亮跟着一秒亮一下。
    /// 按住哪儿都能拖走。只在界面线程上用。
    /// </summary>
    internal sealed class NewYearCard : SideCard
    {
        /// <summary>月亮从多久以前开始走满一圈。</summary>
        private const double FullSeconds = 300;
        private static readonly Brush Ink = Tone(0x3A, 0x3F, 0x68), Warm = Tone(0xB0, 0x5A, 0x48), Pale = Tone(0xF3, 0xEE, 0xF6);

        private readonly LolisChatPlugin _host;
        private readonly DispatcherTimer _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        private readonly NewYearSky _sky = new NewYearSky();
        private readonly TextBlock _big = Line(40, Ink, FontWeights.SemiBold), _small = Line(11.5, Ink, FontWeights.Normal);
        private readonly ScaleTransform _pop = new ScaleTransform(1, 1);
        private readonly FrameworkElement _face;
        private DateTime _to;
        private double _stay, _span;
        private int _year;
        private bool _past;   // 数到过零了：电脑这时校准时间往回拨几秒，也不再数一遍

        public NewYearCard(LolisChatPlugin host) : base(host, "LolisChat 跨年")
        {
            _host = host;
            _tick.Tick += (_, __) => Tick();
            _sky.Gone = () => _past ? 1 : 1 - (_to - _host.Now).TotalSeconds / _span;
            _big.RenderTransform = _pop;
            _big.RenderTransformOrigin = new Point(0.5, 0.5);
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _small, _big } };
            var name = Line(12, Pale, FontWeights.SemiBold);
            (name.Text, name.HorizontalAlignment, name.VerticalAlignment, name.Margin) = ("一起跨年", HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(12, 8, 0, 0));
            var close = SettingsTheme.LinkButton("✕", Pale, 12);
            (close.ClickMode, close.Padding, close.ToolTip, close.Cursor) = (ClickMode.Press, new Thickness(8, 4, 8, 4), "收起", Cursors.Hand);
            (close.HorizontalAlignment, close.VerticalAlignment, close.Margin) = (HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, 3, 3, 0));
            close.Click += (_, __) => Quit();
            _face = new Grid
            {
                Width = NewYearSky.Wide, Height = NewYearSky.High, Background = Brushes.Transparent, Cursor = Cursors.SizeAll,
                Children = { _sky, new Grid { Width = NewYearSky.Moon * 2, Height = NewYearSky.Moon * 2, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, NewYearSky.MoonY - NewYearSky.Moon, 0, 0), Children = { words } }, name, close },
            };
        }

        protected override double CardWide => NewYearSky.Wide + 2;
        protected override bool Movable => true;

        /// <summary>开始倒数。</summary>
        /// <param name="staySeconds">到点以后再摆多久。</param>
        public void Count(DateTime to, int year, double staySeconds)
        {
            (_to, _year, _stay, _past) = (to, year, staySeconds, false);
            _span = Math.Clamp((to - _host.Now).TotalSeconds, 1, FullSeconds);
            _big.Text = "";
            Paint(_face);
            _sky.Start();
            _tick.Start();
            Tick();
        }

        private void Tick()
        {
            var now = _host.Now;
            if (_past && now < _to) now = _to;
            bool zeroNow = !_past && now >= _to;
            _past = now >= _to;
            var (text, last) = NewYear.Countdown(_to, now, _year);
            if (_big.Text != text)
            {
                _big.Text = text;
                (_big.FontSize, _big.Foreground) = (_past ? 38 : 33, last ? Warm : Ink);
                (_big.LineHeight, _big.Width) = (_past ? 44 : 38, NewYearSky.Moon * 2);
                _small.Text = _past ? "新的一年" : Num.Format($"离 {_year} 年还有");
                _small.Foreground = last ? Warm : Ink;
                if (last) Pop();
            }
            if (!_past) return;
            if (zeroNow) _sky.Zero();
            if ((now - _to).TotalSeconds >= _stay) Close();
        }

        /// <summary>最后十秒，每跳一个数轻轻弹一下，月亮跟着亮一亮。</summary>
        private void Pop()
        {
            var a = new DoubleAnimation(1.12, 1, TimeSpan.FromSeconds(0.38)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            _pop.BeginAnimation(ScaleTransform.ScaleXProperty, a);
            _pop.BeginAnimation(ScaleTransform.ScaleYProperty, a);
            _sky.Beat();
        }

        public override void Close()
        {
            _tick.Stop();
            _sky.Stop();
            base.Close();
        }

        private static TextBlock Line(double size, Brush ink, FontWeight weight) => new TextBlock
        {
            FontSize = size, Foreground = ink, FontWeight = weight, FontFamily = SettingsTheme.Font, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            TextWrapping = TextWrapping.Wrap, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, IsHitTestVisible = false,
        };

        private static Brush Tone(byte r, byte g, byte b)
        {
            var one = new SolidColorBrush(Color.FromRgb(r, g, b));
            one.Freeze();
            return one;
        }
    }
}
