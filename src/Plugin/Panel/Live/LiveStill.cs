#nullable enable
using System;
using System.Windows;
using System.Windows.Media;
using LolisChat.Features.Bond;

namespace LolisChat.Plugin
{
    /// <summary>会动的那几样，停住的一眼：小铺里皮肤的小样用，都缩小了。一层垫在页面上，一层摆在输入卡片上沿。</summary>
    internal sealed class LiveStill : FrameworkElement
    {
        private const double Small = 0.55;

        private readonly LiveDress _live;
        private readonly bool _onCard;

        private LiveStill(LiveDress live, bool onCard)
        {
            (_live, _onCard) = (live, onCard);
            IsHitTestVisible = false;
        }

        /// <summary>飘着的、闪着的、飞着的，铺满页面。不会动的皮肤是 null。</summary>
        public static FrameworkElement? Page(LiveDress? live) => live == null ? null : new LiveStill(live, onCard: false) { ClipToBounds = true };

        /// <summary>坐着的小猫、堆着的花瓣：和输入卡片摆在同一个地方、一样大，画在它的上沿。</summary>
        public static FrameworkElement? Card(LiveDress? live) => live == null ? null : new LiveStill(live, onCard: true);

        protected override void OnRender(DrawingContext dc)
        {
            if (ActualWidth < 20) return;
            dc.PushTransform(new ScaleTransform(Small, Small));
            if (_onCard) OnCard(dc, ActualWidth / Small); else OnPage(dc, ActualWidth / Small, ActualHeight / Small);
            dc.Pop();
        }

        private void OnPage(DrawingContext dc, double wide, double high)
        {
            if (_live.Light is { } light)
                LightBit.Still(dc, light, wide, high);
            void Strew(System.Collections.Generic.IReadOnlyList<Art> art, int count, bool turned)
            {
                foreach (var p in FallPlan.Scatter(count, art.Count, wide, high, seed: 7)) Draw(dc, art[p.Kind], Flock.At(art[p.Kind], p.X, p.Y, p.Scale, turned ? p.Turn : 0));
            }
            if (_live.Stars.Count > 0) Strew(_live.Stars, 9, turned: false);
            if (_live.Fall.Count > 0) Strew(_live.Fall, 14, turned: true);
            if (_live.Flyer is { } plane) Draw(dc, plane, Flock.At(plane, wide * 0.66, high * 0.24, 1, -14));
        }

        private void OnCard(DrawingContext dc, double wide)
        {
            if (FallBit.Still(_live, wide) is { } heap) dc.DrawDrawing(heap);
            if (_live.Walker is { } cat) Draw(dc, cat.Sit[0], WalkerBit.Standing(cat.Sit[0], true, wide * 0.7, 0));
        }

        private static void Draw(DrawingContext dc, Art art, Matrix at)
        {
            dc.PushTransform(new MatrixTransform(at));
            dc.DrawDrawing(art.Shape);
            dc.Pop();
        }
    }
}
