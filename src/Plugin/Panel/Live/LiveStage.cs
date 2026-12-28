#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using LolisChat.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 主面板皮肤会动的部分都归它管：照现在这一身（<see cref="PanelDress.Live"/>）摆出 <see cref="Back"/>（垫在内容后头）、<see cref="Front"/>（盖在前头）、<see cref="Hands"/>（前头点得着的几小块）、
    /// <see cref="Trim"/>（叠在上沿花边上），一个定时器带着大家一步一步走。
    /// 面板最小化、藏起来、他在全屏、熄屏走了（may 说不行）就停在原地；设置里关了、Windows 里关了动画就不画。
    /// 输入卡片自己来报到（<see cref="Stand"/>），走着的、堆着的都落在它的上沿。只在 UI 线程用。
    /// </summary>
    internal sealed class LiveStage
    {
        /// <summary>里面的控件从这儿找到它。</summary>
        public static readonly DependencyProperty HereProperty = DependencyProperty.RegisterAttached("Here", typeof(LiveStage), typeof(LiveStage), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));
        /// <summary>输入卡片上沿现在要空出多高（<see cref="LiveDress.Room"/>）；不动的时候是 0。</summary>
        public static readonly DependencyProperty RoomProperty = DependencyProperty.RegisterAttached("Room", typeof(double), typeof(LiveStage), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.Inherits));

        private static readonly DependencyProperty DressProperty = DependencyProperty.RegisterAttached("Dress", typeof(LiveDress), typeof(LiveStage),
            new PropertyMetadata(null, (d, _) => ((LiveStage?)d.GetValue(HereProperty))?.Rebuild()));

        /// <summary>隔多久走一步：慢慢动的东西，一秒二十来步够顺了；有动得快的（<see cref="LiveBit.Lively"/>）改成跟着屏幕刷新走。一步最多算多久（电脑卡住、睡过去以后别一下跳很远）。</summary>
        private static readonly TimeSpan Beat = TimeSpan.FromMilliseconds(40), Look = TimeSpan.FromSeconds(1);
        private const double LongestStep = 0.2, QuickStep = 0.012, TrimSeconds = 3.2;

        private readonly FrameworkElement _page;
        private readonly Func<bool> _wanted, _may;
        private readonly DispatcherTimer _beat = new DispatcherTimer(DispatcherPriority.Render) { Interval = Beat }, _look = new DispatcherTimer(DispatcherPriority.Background) { Interval = Look };
        private readonly Stopwatch _clock = new Stopwatch();
        private readonly List<LiveBit> _bits = new List<LiveBit>();
        private LiveDress? _on;   // 现在摆着的那一身；没在动是 null
        private LiveDress? _bad;   // 出过错的那一身
        private Composer? _card;
        private double _trim;
        private bool _quick;   // 正跟着屏幕刷新走

        public Grid Back { get; } = new Grid { IsHitTestVisible = false, ClipToBounds = true };
        public Grid Front { get; } = new Grid { IsHitTestVisible = false, ClipToBounds = true };
        public Grid Hands { get; } = new Grid { ClipToBounds = true };
        public Grid Trim { get; } = new Grid { IsHitTestVisible = false };

        /// <param name="page">整张页面：几层都在它里面，里面的控件都找得到这里。</param>
        /// <param name="wanted">他要不要动（设置）。</param>
        /// <param name="may">这会儿能不能动（没在全屏）。</param>
        public LiveStage(FrameworkElement page, Func<bool> wanted, Func<bool> may)
        {
            (_page, _wanted, _may) = (page, wanted, may);
            page.SetValue(HereProperty, this);
            page.Follow(DressProperty, nameof(PanelDress.Live));
            _look.Tick += (_, _) => Safe(Check);
            _beat.Tick += (_, _) => { if (!_quick) Safe(Step); };   // 跟着屏幕刷新走时它不插进来，不然步子一长一短
            page.Loaded += (_, _) => { Safe(Check); _look.Start(); };
            page.Unloaded += (_, _) => { _look.Stop(); Clear(); };
        }

        private void Frame(object? sender, EventArgs e) { if (_clock.Elapsed.TotalSeconds >= QuickStep) Safe(Step); }

        /// <summary>有动得快的就跟着屏幕刷新走，没有就回到平常的节拍。</summary>
        private void Pace(bool quick)
        {
            if (_quick == quick) return;
            _quick = quick;
            if (quick) CompositionTarget.Rendering += Frame; else CompositionTarget.Rendering -= Frame;
        }

        /// <summary>摆着的几样；正在动。测试看。</summary>
        internal IReadOnlyList<LiveBit> Bits => _bits;
        internal bool Moving => _beat.IsEnabled;
        internal bool Quick => _quick;

        /// <summary>这张输入卡片看得见了：东西落在它上面，它里面的景跟着动。</summary>
        public void Stand(Composer card)
        {
            _card = card;
            card.Scene.Live = _on;
        }

        /// <summary>这张卡片看不见了。</summary>
        public void Leave(Composer card)
        {
            card.Scene.Live = null;
            if (_card != card) return;
            _card = null;
            if (_beat.IsEnabled) Safe(Step);   // 马上收起它上面点得着的，别挡着换上来的那一栏
        }

        private void Rebuild()
        {
            Clear();
            if (_page.IsLoaded) Safe(Check);
        }

        /// <summary>哪一样画着画着出错了：这一身不动了，别的照常。</summary>
        private void Safe(Action what)
        {
            try { what(); }
            catch (Exception ex)
            {
                Log.Write("皮肤：动不起来，停下 " + ex.Message);
                _bad = _on ?? (LiveDress?)_page.GetValue(DressProperty);
                Clear();
            }
        }

        private void Clear()
        {
            _beat.Stop();
            Pace(false);
            _bits.Clear();
            Back.Children.Clear();
            Front.Children.Clear();
            Hands.Children.Clear();
            Trim.Children.Clear();
            _on = null;
            if (_card != null) _card.Scene.Live = null;
            _page.SetValue(RoomProperty, 0.0);
        }

        /// <summary>该不该摆着、该不该动，对一遍。</summary>
        private void Check()
        {
            var dress = (LiveDress?)_page.GetValue(DressProperty);
            if (dress == null || dress == _bad || !_wanted() || !SystemParameters.ClientAreaAnimation) { if (_on != null) Clear(); return; }
            if (_on == null) Build(dress);
            bool go = _page.IsVisible && Window.GetWindow(_page)?.WindowState != WindowState.Minimized && _may();
            if (go == _beat.IsEnabled) return;
            if (go) { _clock.Restart(); _beat.Start(); } else { _beat.Stop(); Pace(false); }
        }

        private void Build(LiveDress dress)
        {
            _on = dress;
            _bits.AddRange(LiveBit.Of(dress));
            foreach (var bit in _bits)
            {
                if (bit.Back != null) Back.Children.Add(bit.Back);
                if (bit.Front != null) Front.Children.Add(bit.Front);
                if (bit.Hand != null) Hands.Children.Add(bit.Hand);
            }
            foreach (var on in dress.Trim) Trim.Children.Add(new Rectangle { Fill = on, Opacity = 0 });
            if (_card != null) _card.Scene.Live = dress;
            _page.SetValue(RoomProperty, dress.Room);
        }

        private void Step()
        {
            double seconds = Math.Min(LongestStep, _clock.Elapsed.TotalSeconds);
            _clock.Restart();
            var room = new LiveRoom(Back.ActualWidth, Back.ActualHeight, Card());
            bool lively = false;
            foreach (var bit in _bits) { bit.Step(seconds, room); lively |= bit.Lively; }
            Pace(lively);
            if (room.Ledge != null) _card?.Scene.Step(seconds);
            _trim += seconds;
            // 几层彩灯轮着亮，前一层没暗透后一层就亮起来
            for (int i = 0; i < Trim.Children.Count; i++)
                Shine(Trim.Children[i], 0.15 + 0.85 * Math.Pow(0.5 + 0.5 * Math.Cos((_trim / TrimSeconds - (double)i / Trim.Children.Count) * Math.PI * 2), 1.5));
        }

        /// <summary>亮度差得看得出来才改：每改一次都要重画一遍。</summary>
        internal static void Shine(UIElement one, double to) { if (Math.Abs(one.Opacity - to) > 0.012) one.Opacity = to; }

        private Rect? Card() => _card is { IsVisible: true, ActualWidth: > 80 } card && card.IsDescendantOf(_page) && Back.ActualWidth > 0
            ? new Rect(card.TranslatePoint(default, Back), card.RenderSize) : null;
    }
}
