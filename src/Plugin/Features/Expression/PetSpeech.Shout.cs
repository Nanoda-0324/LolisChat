#nullable enable
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using LolisChat.Kernel.Voice;
using VPet_Simulator.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 喊：气泡还是平常那个，收成刚好包住字的大小，字放大、一下子全出来，整个气泡猛地变大再弹回去；嘴一直张着，喊一声重新张一次。只有跨年倒数用。UI 线程。
    /// 嘴什么时候合上归 VPet 管：最后一声的字打完一秒多，它自己收。
    /// </summary>
    internal sealed partial class PetSpeech
    {
        /// <summary>转过身来、开始张嘴要多久（秒）：第一声之前先 <see cref="FaceHim"/>。</summary>
        public const double TurnSeconds = 0.9;
        private const double StopSeconds = 3;   // 这么久没喊下一声：不喊了，把嘴合上

        private string? _crying;
        private long _criedAt;

        /// <summary>要开始喊了：转过来面对他。她正忙着别的（干活、被拎着）就不转，光冒气泡。</summary>
        public void FaceHim()
        {
            if (SayGraph("闪亮") is not string graph) return;
            _criedAt = Environment.TickCount64;
            Turn(() =>
            {
                _crying = graph;
                MW.Main.Display(graph, GraphInfo.AnimatType.A_Start, (Action)(() => Mouth(graph)));
            });
        }

        /// <summary>手头的先放下，换成 go 那段；她正忙着别的就不换。返回换了没有（蹲着的要先起来，也算换了）。</summary>
        private bool Turn(Action go)
        {
            bool turned = false;
            void Now(bool force)
            {
                if (!force && !Interruptible(MW)) return;
                _own = null;
                turned = true;
                go();
            }
            if (_host.Pose?.Rise(Now) == true) return true;   // 蹲着待着的先起来
            Now(_host.Pose?.Release() == true || OwnAct);
            return turned;
        }

        /// <summary>张着嘴，一轮接一轮；换了别的动画就到此为止。动画的线程上也会来。</summary>
        private void Mouth(string graph)
        {
            var main = MW.Main;
            main.Display(graph, GraphInfo.AnimatType.B_Loop, (Action)(() =>
            {
                if (!string.Equals(main.DisplayType?.Name, graph, StringComparison.OrdinalIgnoreCase)) return;
                if (Environment.TickCount64 - _criedAt < StopSeconds * 1000) Mouth(graph); else main.DisplayCEndtoNomal(graph);
            }));
        }

        /// <summary>喊一声。</summary>
        /// <param name="loud">多使劲（0~1）：字多大、气泡弹到几倍大。</param>
        /// <param name="receipt">给了就是正经的一句话：经过 VPet 说出去（读出声的 mod 听得到），照平常的句子停留；不给是数数，下一声一来就换掉。</param>
        public void Shout(string text, double loud, IShowReceipt? receipt = null)
        {
            _criedAt = Environment.TickCount64;
            Cried = null;
            var main = MW.Main;
            if (_crying != null && main.DisplayType is { Animat: GraphInfo.AnimatType.B_Loop } now && string.Equals(now.Name, _crying, StringComparison.OrdinalIgnoreCase)) Mouth(_crying);
            if (receipt != null) { Speak(text, null, false, null, new Loudly(this, receipt, text, loud)); return; }
            BubbleHoldModule.Mark(text, hold: false);
            Quick(() => main.MsgBar?.Show(MW.Core.Save?.Name ?? "", text, null, null));
            Bounce(text, loud);
        }

        /// <summary>气泡一开就弹。</summary>
        private sealed class Loudly : IShowReceipt
        {
            private readonly PetSpeech _speech;
            private readonly IShowReceipt _inner;
            private readonly string _text;
            private readonly double _loud;
            public Loudly(PetSpeech speech, IShowReceipt inner, string text, double loud) => (_speech, _inner, _text, _loud) = (speech, inner, text, loud);

            public bool Before(bool last)
            {
                if (!_inner.Before(last)) return false;
                if (last) { _speech.Quick(null); _speech.MW.Dispatcher.BeginInvoke(new Action(() => _speech.Bounce(_text, _loud))); }
                return true;
            }

            public bool After(bool shown) => _inner.After(shown);
        }

        /// <summary>这一声的字一下子出全：VPet 平时 150 毫秒打两个字，喊的时候打快一点，过一会儿调回来。</summary>
        private void Quick(Action? show)
        {
            if (MW.Main.MsgBar is not MessageBar bar) { show?.Invoke(); return; }
            _pace ??= bar.ShowTimer.Interval;
            bar.ShowTimer.Interval = 15;
            show?.Invoke();
            int mine = ++_quick;
            _ = System.Threading.Tasks.Task.Delay(600).ContinueWith(_ => MW.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (mine != _quick || _pace is not double pace) return;
                bar.ShowTimer.Interval = pace;
                _pace = null;
            })));
        }
        private double? _pace;
        private int _quick;

        /// <summary>最近喊的那一声；还没画出来时是 null。</summary>
        public string? Cried { get; private set; }

        /// <summary>气泡猛地变大，再弹回原样。换成我们自己的气泡时弹那一个。</summary>
        private void Bounce(string text, double loud)
        {
            Cried = text;
            if (BubbleHoldModule.OwnOpen?.Invoke() == true) { BubbleHoldModule.OwnBounce?.Invoke(loud); return; }
            if (MW.Main.MsgBar is not MessageBar bar || bar.FindName("BorderMain") is not Border card) return;
            if (_loudBar?.Bar != bar) { _loudBar?.Dispose(); _loudBar = new LoudBar(bar, card, () => _loudBar = null); }
            var move = Spring(_loudBar.Fit(text, 58 + 24 * loud, 1.2 + 0.3 * loud));
            var scale = new ScaleTransform(1, 1);
            card.RenderTransformOrigin = new Point(0.5, card.VerticalAlignment == VerticalAlignment.Top ? 0 : 1);   // 气泡贴着窗口底边：从底边往上弹；放在窗口下面的往下弹
            card.RenderTransform = scale;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, move);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, move);
        }

        private LoudBar? _loudBar;

        /// <summary>喊着的那个气泡：VPet 的气泡平常横贯整个窗口，喊的时候收窄、字放大居中、名字先藏起来。气泡收了、换成别的话了，原样还回去。</summary>
        private sealed class LoudBar : IDisposable
        {
            public MessageBar Bar { get; }
            private readonly Border _card;
            private readonly Action _gone;
            private readonly System.Collections.Generic.List<(DependencyObject on, DependencyProperty what, object was)> _before = new();
            private string _text = "";

            public LoudBar(MessageBar bar, Border card, Action gone)
            {
                (Bar, _card, _gone) = (bar, card, gone);
                Put(card, FrameworkElement.MinWidthProperty, 0.0);
                Put(card, FrameworkElement.MinHeightProperty, 0.0);
                Put(card, FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
                Put(card, UIElement.RenderTransformProperty, Transform.Identity);
                Put(card, UIElement.RenderTransformOriginProperty, new Point(0.5, 1));
                if (bar.FindName("LName") is UIElement name) Put(name, UIElement.VisibilityProperty, Visibility.Collapsed);
                if (bar.FindName("sv") is ScrollViewer sv) Put(sv, ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
                Put(bar.TText, Control.FontWeightProperty, FontWeights.Bold);
                Put(bar.TText, TextBox.TextWrappingProperty, TextWrapping.NoWrap);
                Put(bar.TText, Control.FontSizeProperty, bar.TText.FontSize);
                bar.TText.TextChanged += Changed;
                bar.IsVisibleChanged += Hidden;
            }

            /// <summary>换成这几个字。返回能弹到几倍大：她的窗口就这么宽，再大两边要切掉，长的那句先少弹一点，还不够就把字收小。</summary>
            public double Fit(string text, double size, double times)
            {
                _text = text;
                Bar.TText.Text = text;   // 字还要一两拍才打出来：先摆上，框照着全句定下大小，不闪一个空的
                double Wide(double font)
                {
                    (Bar.TText.FontSize, _card.MinWidth, _card.MinHeight) = (font, 0, 0);
                    Bar.UpdateLayout();
                    return _card.ActualWidth;
                }
                double room = Bar.ActualWidth - 8, wide = Wide(size);
                if (room > 0 && wide * times > room) times = Math.Max(1.3, room / wide);
                if (room > 0 && wide * times > room) { wide = Wide(size * room / (wide * times)); times = Math.Min(times, room / wide); }
                (_card.MinWidth, _card.MinHeight) = (_card.ActualWidth, _card.ActualHeight);
                return Math.Max(1, times);
            }

            private void Put(DependencyObject on, DependencyProperty what, object value)
            {
                _before.Add((on, what, on.ReadLocalValue(what)));
                on.SetValue(what, value);
            }

            // 新的一句开出来会先清空字：马上还回去，别让平常的话也顶着大字；是下一声的话，跟着又摆上
            private void Changed(object sender, TextChangedEventArgs e) { if (Bar.TText.Text.Length == 0 || !_text.StartsWith(Bar.TText.Text, StringComparison.Ordinal)) Dispose(); }
            private void Hidden(object sender, DependencyPropertyChangedEventArgs e) { if (!Bar.IsVisible) Dispose(); }

            public void Dispose()
            {
                Bar.TText.TextChanged -= Changed;
                Bar.IsVisibleChanged -= Hidden;
                foreach (var (on, what, was) in _before) if (was == DependencyProperty.UnsetValue) on.ClearValue(what); else on.SetValue(what, was);
                _before.Clear();
                _gone();
            }
        }

        /// <summary>一下变大，弹回来时稍微缩过头一点。</summary>
        internal static DoubleAnimationUsingKeyFrames Spring(double loud)
        {
            var a = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(0.46) };
            void At(double seconds, double value, EasingMode mode) => a.KeyFrames.Add(new EasingDoubleKeyFrame(value, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(seconds)), new CubicEase { EasingMode = mode }));
            At(0, 1, EasingMode.EaseOut);
            At(0.09, loud, EasingMode.EaseOut);
            At(0.32, 1 - (loud - 1) * 0.12, EasingMode.EaseInOut);
            At(0.46, 1, EasingMode.EaseInOut);
            return a;
        }
    }
}
