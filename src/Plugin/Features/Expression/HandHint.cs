#nullable enable
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LolisChat.Features.Expression;

namespace LolisChat.Plugin
{
    /// <summary>她伸着手时，鼠标放到她身上变成手形，停一下有一句「点一下，和她击掌」；手放下就拿掉。只在 UI 线程上调。</summary>
    internal sealed class HandHint
    {
        private readonly LolisChatPlugin _host;
        private ToolTip? _tip;
        private Hand? _now;

        public HandHint(LolisChatPlugin host) { _host = host; }

        /// <summary>null = 没伸手。</summary>
        public void Show(Hand? hand)
        {
            if (hand == _now) return;
            _now = hand;
            if (_tip != null) _tip.IsOpen = false;   // 正开着的不会自己收
            _tip = hand == null ? null : new ToolTip { Content = hand.Invite };
            foreach (var grid in new FrameworkElement[] { _host.MW.Main.PetGrid, _host.MW.Main.PetGrid2 })   // VPet 两层轮着放动画
            {
                if (_tip == null) { grid.ClearValue(FrameworkElement.ToolTipProperty); grid.ClearValue(FrameworkElement.CursorProperty); }
                else { grid.ToolTip = _tip; grid.Cursor = Cursors.Hand; }
            }
        }
    }
}
