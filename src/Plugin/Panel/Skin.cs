#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using LolisChat.Features.Bond;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 主面板的一身皮肤：一个底色、一个强调色，别的颜色都从这两个配出来（<see cref="Wardrobe"/>），再加几样小图。
    /// 没穿皮肤也是一身（<see cref="Plain"/>），主面板外头的窗口同样用它。
    /// </summary>
    internal sealed record PanelDress
    {
        /// <summary>页面的底（带花纹）；同一个颜色、不带花纹的。</summary>
        public required Brush Page { get; init; }
        public required SolidColorBrush Paper { get; init; }
        /// <summary>侧栏和系统标题栏的底；侧栏里鼠标停着的那一格。</summary>
        public required SolidColorBrush Side { get; init; }
        public required Brush SideHover { get; init; }
        /// <summary>分界线、卡片的细边。</summary>
        public required SolidColorBrush Edge { get; init; }
        /// <summary>强调色：发送键、选着的那一格、心气条。上面写白字。</summary>
        public required SolidColorBrush Accent { get; init; }
        /// <summary>强调色的按钮，鼠标停着时；当字写在页面上的；当底用的淡一层；输入框点着时的边。</summary>
        public required Brush AccentHover { get; init; }
        public required Brush Ink { get; init; }
        public required Brush Soft { get; init; }
        /// <summary>灰的小字：写在这种底上看得清的那种灰。</summary>
        public required Brush Gray { get; init; }
        public required Brush Focus { get; init; }
        /// <summary>日期两边的细线、小菱形。</summary>
        public required Brush Line { get; init; }
        public required Brush Dot { get; init; }

        /// <summary>心气条头上的小珠；这一身没有自己的就是一个圈。</summary>
        public required ImageSource Knob { get; init; }
        /// <summary>日期两边的小图；没有的画小菱形。</summary>
        public ImageSource? Bead { get; init; }
        /// <summary>输入框里的一小幅景。</summary>
        public ImageSource? Scene { get; init; }
        /// <summary>侧栏底下一枚。</summary>
        public Drawing? Mark { get; init; }
        /// <summary>页面上沿的花边：横着铺开的画刷，和它多高。</summary>
        public Brush? Trim { get; init; }
        public double TrimHigh { get; init; }
        /// <summary>会动的那几样；这一身不动是 null。</summary>
        public LiveDress? Live { get; init; }

        public static PanelDress Plain => Wardrobe.PlainPanel;
    }

    /// <summary>
    /// 主面板把现在这一身挂在窗口上，里面的控件都继承得到；要跟着变的写一句 <c>button.Follow(Control.BackgroundProperty, nameof(PanelDress.Accent))</c>，
    /// 换皮肤时自己跟着变。放在别的窗口里就是没穿皮肤的那一身，除非那个窗口也 <see cref="Put"/> 过。
    /// </summary>
    internal static class Skin
    {
        public static readonly DependencyProperty NowProperty = DependencyProperty.RegisterAttached("Now", typeof(PanelDress), typeof(Skin),
            new FrameworkPropertyMetadata(PanelDress.Plain, FrameworkPropertyMetadataOptions.Inherits));

        public static void Put(FrameworkElement on, PanelDress? dress) => on.SetValue(NowProperty, dress ?? PanelDress.Plain);

        /// <summary>part：<see cref="PanelDress"/> 里的哪一样。turn：拿到以后怎么变（比如有没有图 → 显不显示）。</summary>
        public static T Follow<T>(this T control, DependencyProperty what, string part, Func<object?, object?>? turn = null) where T : DependencyObject
        {
            BindingOperations.SetBinding(control, what, new Binding { Path = new PropertyPath("(0)." + part, NowProperty), RelativeSource = RelativeSource.Self, Converter = turn == null ? null : Turned(turn) });
            return control;
        }

        /// <summary>有这样图才显示；not 反过来：没有才显示。</summary>
        public static T ShowIf<T>(this T control, string part, bool not = false) where T : UIElement =>
            control.Follow(UIElement.VisibilityProperty, part, x => x != null != not ? Visibility.Visible : Visibility.Collapsed);

        /// <summary>给绑定用：拿到的值先变一下。</summary>
        public static IValueConverter Turned(Func<object?, object?> turn) => new Turn(turn);

        private sealed class Turn : IValueConverter
        {
            private readonly Func<object?, object?> _turn;
            public Turn(Func<object?, object?> turn) { _turn = turn; }
            public object? Convert(object? value, Type to, object? parameter, CultureInfo culture) => _turn(value);
            public object ConvertBack(object? value, Type to, object? parameter, CultureInfo culture) => throw new NotSupportedException();
        }
    }
}
