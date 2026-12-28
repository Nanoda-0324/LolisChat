#nullable enable
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using LolisChat.Features.Bond;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 主面板的皮肤（长什么样在 <see cref="Wardrobe"/>，现在穿哪一身在 <see cref="Outfit"/>）：系统标题栏和左边那条一个颜色，连成一个框；
    /// 右边是一张左上角圆的纸，上沿挂花边，左边底下一枚小图。各栏自己不刷底，透出这张纸来；要跟着变色的控件自己去拿（<see cref="Skin"/>）。只在 UI 线程用。
    /// </summary>
    internal sealed partial class MainPanel
    {
        /// <summary>窗口矮过这个就不摆小图案：留给栏目。</summary>
        private const double RoomForMark = 560;
        private const double PageCorner = 14;

        private PanelDress _dress = PanelDress.Plain;
        private FrameworkElement? _mark;
        private readonly DockPanel _root = new DockPanel();
        private readonly DockPanel _inner = new DockPanel();   // 纸上的东西：过节那条、现在这一栏
        private readonly Border _page = new Border { CornerRadius = new CornerRadius(PageCorner, 0, 0, 0), BorderThickness = new Thickness(1, 1, 0, 0) };

        /// <summary>左边那条、右边那张纸搭起来。颜色都是跟着走的，换皮肤不用重搭。</summary>
        private void BuildFrame()
        {
            this.Follow(BackgroundProperty, nameof(PanelDress.Side));
            _root.Follow(Panel.BackgroundProperty, nameof(PanelDress.Side));
            _railBox.Follow(Border.BackgroundProperty, nameof(PanelDress.Side));
            _page.Follow(Border.BackgroundProperty, nameof(PanelDress.Page)).Follow(Border.BorderBrushProperty, nameof(PanelDress.Edge));
            var trim = new Rectangle { Margin = new Thickness(PageCorner, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
            trim.Follow(Shape.FillProperty, nameof(PanelDress.Trim)).Follow(HeightProperty, nameof(PanelDress.TrimHigh));
            DockPanel.SetDock(_railBox, Dock.Left);
            _root.Children.Add(_railBox);
            DockPanel.SetDock(_festive, Dock.Top);
            _inner.Children.Add(_festive);
            _inner.Children.Add(_stage);
            var looks = _host.Kernel?.Settings.Section<LooksConfig>();
            var live = new LiveStage(_page, () => looks?.Value.Falling != false, May);
            (live.Trim.Margin, live.Trim.VerticalAlignment) = (trim.Margin, trim.VerticalAlignment);
            live.Trim.Follow(HeightProperty, nameof(PanelDress.TrimHigh));
            _page.Child = new Grid { Children = { live.Back, _inner, live.Front, live.Hands, trim, live.Trim } };
            _root.Children.Add(_page);
            Content = _root;
            Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = SlimScroll.Style;
            Dress(Outfit.Panel);
            void Redress() => Dress(Outfit.Panel);
            Outfit.Changed += Redress;
            Closed += (_, _) => Outfit.Changed -= Redress;
        }

        /// <summary>皮肤这会儿能不能动：他在全屏、熄屏走了、半小时没碰电脑（锁着屏、睡着了）就停住，不白费电。</summary>
        private bool May() => _host.Kernel?.World.Current is not { } w || !w.Fullscreen && w.Presence != LolisChat.Kernel.World.Presence.ScreenOff && w.IdleSeconds < 1800;

        private void Dress(PanelDress dress)
        {
            _dress = dress;
            Skin.Put(this, dress);
            MenuSkin.Recolor(this, dress);   // 设置里的下拉框、密钥框是 VPet 的样式，别留着一圈蓝
            Caption();
            UnderTrim();
            if (_tab != null) DrawRail();
        }

        /// <summary>花边占着上沿：里面的东西从它下面开始。</summary>
        private void UnderTrim() => _inner.Margin = new Thickness(0, _dress.TrimHigh, 0, 0);

        /// <summary>系统标题栏和侧栏一个颜色，连成一片。</summary>
        private void Caption() => CaptionColor.Set(this, _dress.Side.Color, ((SolidColorBrush)SettingsTheme.Text).Color);

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            Caption();
        }

        /// <summary>侧栏底下那枚；这一身没有图案是 null。</summary>
        private FrameworkElement? Mark()
        {
            _mark = null;
            if (_dress.Mark is not { } shape) return null;
            _mark = Wardrobe.Icon(shape, _folded ? 26 : 44);
            _mark.Margin = new Thickness(0, 6, 0, 6);
            RoomCheck();
            return _mark;
        }

        private void RoomCheck()
        {
            if (_mark != null) _mark.Visibility = (ActualHeight > 0 ? ActualHeight : Height) >= RoomForMark ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
