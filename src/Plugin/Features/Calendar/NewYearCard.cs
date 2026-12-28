#nullable enable
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using LolisChat.Core;
using LolisChat.Features.Calendar;

namespace LolisChat.Plugin
{
    /// <summary>她身边那张跨年倒数的小卡片：还有几分几秒，最后十秒是大数字，到点变成「新年快乐」，过一会儿自己收起。只在界面线程上用。</summary>
    internal sealed class NewYearCard : SideCard
    {
        private readonly LolisChatPlugin _host;
        private readonly DispatcherTimer _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        private readonly TextBlock _big = new TextBlock { TextAlignment = TextAlignment.Center, FontWeight = FontWeights.SemiBold, Foreground = SettingsTheme.Darken(SettingsTheme.PaleGold, 0.72) };
        private readonly TextBlock _year = SettingsTheme.Small("");
        private DateTime _to;
        private double _stay;
        private Action? _zero;
        private bool _past;   // 数到过零了：电脑这时校准时间往回拨几秒，也不再数一遍

        public NewYearCard(LolisChatPlugin host) : base(host, "LolisChat 跨年")
        {
            _host = host;
            _year.TextAlignment = TextAlignment.Center;
            _tick.Tick += (_, __) => Tick();
        }

        /// <summary>开始倒数。</summary>
        /// <param name="staySeconds">到点以后再摆多久。</param>
        /// <param name="zero">数到零那一下。</param>
        public void Count(DateTime to, int year, double staySeconds, Action zero)
        {
            (_to, _stay, _zero, _past) = (to, staySeconds, zero, false);
            _year.Text = Num.Format($"{year}");
            Paint("一起跨年", "", new StackPanel { Margin = new Thickness(0, 6, 0, 2), MinHeight = 66, Children = { Loose(_big), Loose(_year) } }, new Grid());
            _tick.Start();
            Tick();
        }

        /// <summary>重新画时先从上一次的格子里拿出来。</summary>
        private static UIElement Loose(FrameworkElement e)
        {
            (e.Parent as Panel)?.Children.Remove(e);
            return e;
        }

        private void Tick()
        {
            var now = _host.Now;
            if (_past && now < _to) now = _to;
            _past = now >= _to;
            var (text, big) = NewYear.Countdown(_to, now);
            if (_big.Text != text)
            {
                _big.Text = text;
                _big.FontSize = big ? now < _to ? 40 : 28 : 20;
                _big.Margin = new Thickness(0, big ? 0 : 12, 0, 2);
                _year.Visibility = now < _to ? Visibility.Collapsed : Visibility.Visible;
            }
            if (now < _to) return;
            var zero = _zero;
            _zero = null;
            zero?.Invoke();
            if ((now - _to).TotalSeconds >= _stay) Close();
        }

        public override void Close()
        {
            _tick.Stop();
            base.Close();
        }
    }
}
