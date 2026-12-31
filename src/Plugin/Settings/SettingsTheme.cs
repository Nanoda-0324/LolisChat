using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using Panuon.WPF.UI;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 设置页的设计规范（只写这一份）：浅灰底、白卡片；强调色只有五种低饱和的蓝灰、淡金、灰粉、灰绿、灰紫，只用在小记号上。
    /// 字号三档（标题 / 正文 / 小字），间距统一。组件：卡片、小标签、开关、档位、文字按钮。
    /// 以后主面板、回忆册也用这一份。
    /// </summary>
    internal static class SettingsTheme
    {
        public static readonly Brush Background = Solid(0xF4, 0xF5, 0xF7);
        public static readonly Brush CardBg = Solid(0xFF, 0xFF, 0xFF);
        public static readonly Brush CardBorder = Solid(0xE6, 0xE8, 0xEC);
        public static readonly Brush Divider = Solid(0xEE, 0xF0, 0xF3);
        public static readonly Brush Text = Solid(0x2E, 0x32, 0x38);
        public static readonly Brush SubText = Solid(0x86, 0x8C, 0x96);
        public static readonly Brush Faint = Solid(0xB0, 0xB5, 0xBD);
        public static readonly Brush InputBorder = Solid(0xDC, 0xE0, 0xE5);
        public static readonly Brush Hover = Solid(0xEC, 0xEE, 0xF2);
        public static readonly Brush Hit = Solid(0xFB, 0xF5, 0xE6);

        // 五种强调色（只用在小记号上）
        public static readonly Brush BlueGray = Solid(0x8A, 0xA0, 0xB6);
        public static readonly Brush PaleGold = Solid(0xCC, 0xB6, 0x84);
        public static readonly Brush GrayPink = Solid(0xCD, 0x9F, 0xAE);
        public static readonly Brush GrayGreen = Solid(0x8F, 0xB2, 0x9C);
        public static readonly Brush GrayPurple = Solid(0xA7, 0x9E, 0xC4);

        public static readonly Brush Ok = Solid(0x6E, 0x9E, 0x80);
        public static readonly Brush Bad = Solid(0xC0, 0x6A, 0x6A);

        public const double TitleSize = 18;
        public const double BodySize = 13.5;
        public const double SmallSize = 12;
        public const double Gap = 12;
        public static readonly FontFamily Font = new FontFamily("Microsoft YaHei UI, Segoe UI");
        public static readonly FontFamily Mono = new FontFamily("Consolas, Microsoft YaHei UI");

        /// <summary>一种颜色的画笔。冻住的：哪个线程建的都能用，静态的画笔都从这里来。</summary>
        internal static SolidColorBrush Solid(byte r, byte g, byte b)
        {
            var s = new SolidColorBrush(Color.FromRgb(r, g, b));
            s.Freeze();
            return s;
        }

        // ---------------- 文字 ----------------

        public static TextBlock Title(string text) =>
            new TextBlock { Text = text, FontSize = TitleSize, FontWeight = FontWeights.SemiBold, Foreground = Text, Margin = new Thickness(2, 0, 0, Gap) };

        public static TextBlock Body(string text, Brush color = null) =>
            new TextBlock { Text = text, FontSize = BodySize, Foreground = color ?? Text, TextWrapping = TextWrapping.Wrap };

        public static TextBlock Small(string text, Brush color = null) =>
            new TextBlock { Text = text, FontSize = SmallSize, Foreground = color ?? SubText, TextWrapping = TextWrapping.Wrap };

        /// <summary>小标签：淡色底的一两个字（「¥」「改过」）。</summary>
        public static Border Chip(string text, Brush accent, string tip = null) => new Border
        {
            Background = Tint(accent, 0.18), CornerRadius = new CornerRadius(3), Padding = new Thickness(5, 0, 5, 1), Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center, ToolTip = tip,
            Child = new TextBlock { Text = text, FontSize = 11, Foreground = Darken(accent) },
        };

        /// <summary>一种强调色的浅色版（叠在白底上的效果，不用半透明：真窗口里半透明会透黑）。</summary>
        public static Brush Tint(Brush accent, double amount)
        {
            var c = ((SolidColorBrush)accent).Color;
            byte Mix(byte v) => (byte)Math.Round(255 - (255 - v) * amount);
            var s = new SolidColorBrush(Color.FromRgb(Mix(c.R), Mix(c.G), Mix(c.B)));
            s.Freeze();
            return s;
        }

        public static Brush Darken(Brush accent, double k = 0.62)
        {
            var c = ((SolidColorBrush)accent).Color;
            var s = new SolidColorBrush(Color.FromRgb((byte)(c.R * k), (byte)(c.G * k), (byte)(c.B * k)));
            s.Freeze();
            return s;
        }

        // ---------------- 卡片 ----------------

        public static Border Card(UIElement child) => new Border
        {
            Background = CardBg, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(18, 14, 18, 14), Margin = new Thickness(0, 0, 0, Gap), Child = child,
        }.Follow(Border.BorderBrushProperty, nameof(PanelDress.Edge));

        // ---------------- 按钮 ----------------

        /// <summary>像链接一样的文字按钮（「细调 ▸」「恢复默认」「撤销」）。</summary>
        public static Button LinkButton(string text, Brush color = null, double size = SmallSize)
        {
            var b = new Button
            {
                Content = text, FontSize = size, Foreground = color ?? SubText, Cursor = Cursors.Hand, Padding = new Thickness(0),
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), Focusable = false,
                Template = PlainButton,
            };
            b.MouseEnter += (_, __) => b.Foreground = Text;
            b.MouseLeave += (_, __) => b.Foreground = color ?? SubText;
            return b;
        }

        /// <summary>点了去哪儿、做一步的文字按钮（「回到今天」「详情 ▾」）：跟着主面板皮肤的颜色。</summary>
        public static Button GoLink(string text, double size = SmallSize)
        {
            var b = LinkButton(text, null, size);
            void Rest() => b.Follow(Control.ForegroundProperty, nameof(PanelDress.Ink));
            Rest();
            b.MouseLeave += (_, __) => Rest();
            return b;
        }

        /// <summary>两头圆的小按钮（「打开文件夹」「连通测试」）：白底细边；primary = 强调色的底。</summary>
        public static Button Button(string text, bool primary = false)
        {
            var b = new Button
            {
                Content = text, FontSize = BodySize - 0.5, Padding = new Thickness(12, 4, 12, 5), Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand,
                BorderThickness = new Thickness(1), Template = RoundButton,
            };
            Paint(b, primary);
            b.MouseEnter += (_, __) => Paint(b, primary);
            b.MouseLeave += (_, __) => Paint(b, primary);
            b.IsEnabledChanged += (_, __) => b.Opacity = b.IsEnabled ? 1 : 0.5;
            return b;
        }

        /// <summary>按钮的颜色：primary 强调色的底、白字；平常的白底、细边。鼠标停着时深一点。</summary>
        internal static void Paint(Button b, bool primary)
        {
            b.Foreground = primary ? Brushes.White : Text;
            b.BorderThickness = new Thickness(primary ? 0 : 1);   // 底和边一个颜色时，两层之间会露一圈浅线
            if (primary)
            {
                string color = b.IsMouseOver ? nameof(PanelDress.AccentHover) : nameof(PanelDress.Accent);
                b.Follow(Control.BackgroundProperty, color).Follow(Control.BorderBrushProperty, color);
                return;
            }
            b.Follow(Control.BorderBrushProperty, nameof(PanelDress.Edge));
            if (b.IsMouseOver) b.Follow(Control.BackgroundProperty, nameof(PanelDress.Paper)); else b.Background = CardBg;
        }

        private static ControlTemplate _plain, _round, _toggle, _bare, _roundText;

        /// <summary>什么框都没有的输入框：只剩字（打字的卡片里、聊天的话里用）。</summary>
        internal static ControlTemplate BareText => _bare ??= Parse<ControlTemplate>(
            "<ControlTemplate TargetType='TextBox'><ScrollViewer x:Name='PART_ContentHost' Focusable='False' Background='Transparent'/></ControlTemplate>");

        /// <summary>圆角的输入框。</summary>
        private static ControlTemplate RoundText => _roundText ??= Parse<ControlTemplate>(
            "<ControlTemplate TargetType='TextBox'><Border Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='8' SnapsToDevicePixels='True'>"
            + "<ScrollViewer x:Name='PART_ContentHost' Focusable='False' Background='Transparent'/></Border>"
            + "<ControlTemplate.Triggers><Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.55'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");

        private static ControlTemplate PlainButton => _plain ??= Parse<ControlTemplate>(
            "<ControlTemplate TargetType='Button'><ContentPresenter Margin='{TemplateBinding Padding}' VerticalAlignment='Center'/></ControlTemplate>");

        private static ControlTemplate RoundButton => _round ??= Pill.Template();

        /// <summary>开关：圆角小滑块，开着是强调色（借 Foreground 传进去）。</summary>
        public static ToggleButton Switch(bool on)
        {
            _toggle ??= Parse<ControlTemplate>(
                "<ControlTemplate TargetType='ToggleButton'><Grid Width='38' Height='22' Background='Transparent'>"
                + "<Border x:Name='Track' CornerRadius='11' Background='#D8DCE2'/>"
                + "<Ellipse x:Name='Knob' Width='16' Height='16' Fill='White' HorizontalAlignment='Left' Margin='3,0,0,0'/></Grid>"
                + "<ControlTemplate.Triggers><Trigger Property='IsChecked' Value='True'>"
                + "<Setter TargetName='Track' Property='Background' Value='{Binding Foreground, RelativeSource={RelativeSource TemplatedParent}}'/>"
                + "<Setter TargetName='Knob' Property='HorizontalAlignment' Value='Right'/>"
                + "<Setter TargetName='Knob' Property='Margin' Value='0,0,3,0'/></Trigger>"
                + "<Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.5'/></Trigger>"
                + "</ControlTemplate.Triggers></ControlTemplate>");
            return new ToggleButton { IsChecked = on, Template = _toggle, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, Focusable = true }.Follow(Control.ForegroundProperty, nameof(PanelDress.Accent));
        }

        /// <summary>
        /// 档位：一枚白胶囊里一排小格子（「很独立 | 有点独立 | 平常 | 黏人 | 超黏人」），选中的那格是强调色的底。
        /// selected = 0 表示跟哪档都对不上（细项改过），右边标「自定」。
        /// </summary>
        public static FrameworkElement Segments(IReadOnlyList<string> levels, int selected, Action<int> pick)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var box = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(15), Padding = new Thickness(2), Child = row, Background = CardBg }.Follow(Border.BorderBrushProperty, nameof(PanelDress.Edge));
            for (int i = 0; i < levels.Count; i++)
            {
                int level = i + 1;
                bool on = level == selected;
                var t = new TextBlock { Text = levels[i], FontSize = SmallSize + 0.5, Foreground = on ? Brushes.White : Text, Margin = new Thickness(12, 2, 12, 4) };
                var cell = new Border
                {
                    Child = t, Background = Brushes.Transparent, Cursor = Cursors.Hand, CornerRadius = new CornerRadius(12), Margin = new Thickness(i == 0 ? 0 : 2, 0, 0, 0),
                };
                if (on) cell.Follow(Border.BackgroundProperty, nameof(PanelDress.Accent));
                else
                {
                    cell.MouseEnter += (_, __) => cell.Background = Hover;
                    cell.MouseLeave += (_, __) => cell.Background = Brushes.Transparent;
                }
                cell.MouseLeftButtonUp += (_, __) => { if (level != selected) pick(level); };
                row.Children.Add(cell);
            }
            var wrap = new StackPanel { Orientation = Orientation.Horizontal };
            wrap.Children.Add(box);
            if (selected == 0) wrap.Children.Add(new TextBlock { Text = "自定", FontSize = SmallSize, Foreground = SubText, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), ToolTip = "细调里的项已修改，与预设档位都不同" });
            return wrap;
        }

        // ---------------- 输入框 ----------------

        public static TextBox Input(string text, double width = double.NaN, bool mono = false)
        {
            var tb = new TextBox
            {
                Template = RoundText, Text = text, FontSize = BodySize, Padding = new Thickness(6, 3, 6, 3), BorderBrush = InputBorder, BorderThickness = new Thickness(1),
                Foreground = Text, Background = CardBg, VerticalContentAlignment = VerticalAlignment.Center,
            };
            tb.GotKeyboardFocus += (_, _) => tb.Follow(Control.BorderBrushProperty, nameof(PanelDress.Focus));   // 点着时边是强调色
            tb.LostKeyboardFocus += (_, _) => tb.BorderBrush = InputBorder;
            if (!double.IsNaN(width)) tb.Width = width;
            if (mono) tb.FontFamily = Mono;
            return tb;
        }

        public static TextBox MultiLine(string text, int rows, bool mono = false)
        {
            var tb = Input(text, mono: mono);
            tb.AcceptsReturn = true;
            tb.TextWrapping = TextWrapping.Wrap;
            tb.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            tb.VerticalContentAlignment = VerticalAlignment.Top;
            tb.Height = Math.Max(2, rows) * 19 + 10;
            return tb;
        }

        /// <summary>下拉框：圆角的框，展开是一张圆角小卡，有几项就多高（VPet 那种会在下面空出一大块）。</summary>
        public static ComboBox Choice(double min = 150)
        {
            var box = new ComboBox
            {
                MinWidth = min, FontSize = BodySize, VerticalAlignment = VerticalAlignment.Center, Foreground = Text, Background = CardBg, BorderBrush = InputBorder, BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 4, 8, 5), MaxDropDownHeight = 320, Template = DropBox, ItemContainerStyle = DropItem, Cursor = Cursors.Hand,
            };
            box.DropDownOpened += (_, _) => box.Follow(Control.BorderBrushProperty, nameof(PanelDress.Focus));
            box.DropDownClosed += (_, _) => box.BorderBrush = InputBorder;
            return box;
        }

        private static ControlTemplate _dropBox;
        private static Style _dropItem;

        private static ControlTemplate DropBox => _dropBox ??= Parse<ControlTemplate>(
            "<ControlTemplate TargetType='ComboBox'><Grid>"
            + "<ToggleButton Focusable='False' ClickMode='Press' IsChecked='{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}'>"
            + "<ToggleButton.Template><ControlTemplate TargetType='ToggleButton'><Border Background='Transparent'/></ControlTemplate></ToggleButton.Template></ToggleButton>"
            + "<Border IsHitTestVisible='False' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='8'>"
            + "<DockPanel Margin='{TemplateBinding Padding}'>"
            + "<Path DockPanel.Dock='Right' Data='M0,0 L4,4 L8,0' Stroke='#A0A6AF' StrokeThickness='1.4' StrokeStartLineCap='Round' StrokeEndLineCap='Round' VerticalAlignment='Center' Margin='12,2,2,0'/>"
            + "<ContentPresenter Content='{TemplateBinding SelectionBoxItem}' ContentTemplate='{TemplateBinding SelectionBoxItemTemplate}' VerticalAlignment='Center'/></DockPanel></Border>"
            + "<Popup x:Name='PART_Popup' IsOpen='{TemplateBinding IsDropDownOpen}' Placement='Bottom' AllowsTransparency='True' Focusable='False' PopupAnimation='Fade'>"
            + "<Border Background='White' BorderBrush='#E0E3E8' BorderThickness='1' CornerRadius='10' Padding='4' Margin='6,3,6,8' MinWidth='{Binding ActualWidth, RelativeSource={RelativeSource TemplatedParent}}' MaxHeight='{TemplateBinding MaxDropDownHeight}'>"
            + "<Border.Effect><DropShadowEffect BlurRadius='10' ShadowDepth='1' Opacity='0.14'/></Border.Effect>"
            + "<ScrollViewer VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Disabled'><ItemsPresenter KeyboardNavigation.DirectionalNavigation='Contained'/></ScrollViewer></Border></Popup>"
            + "</Grid><ControlTemplate.Triggers><Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.55'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");

        private static Style DropItem => _dropItem ??= Parse<Style>(
            "<Style TargetType='ComboBoxItem'><Setter Property='Foreground' Value='#2E3238'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Template'><Setter.Value>"
            + "<ControlTemplate TargetType='ComboBoxItem'><Border x:Name='Back' Background='Transparent' CornerRadius='7' Padding='10,5,14,6'><ContentPresenter/></Border>"
            + "<ControlTemplate.Triggers><Trigger Property='IsSelected' Value='True'><Setter TargetName='Back' Property='Background' Value='#F1F3F6'/><Setter Property='FontWeight' Value='SemiBold'/></Trigger>"
            + "<Trigger Property='IsHighlighted' Value='True'><Setter TargetName='Back' Property='Background' Value='#ECEEF2'/></Trigger></ControlTemplate.Triggers></ControlTemplate>"
            + "</Setter.Value></Setter></Style>");

        /// <summary>
        /// 把一块现成界面（模型档案、记忆面板这种用 VPet 样式搭的）里输入框、下拉框的粗蓝边换成细的淡灰圆角边，和设置页一个调子。
        /// 只改边，别的不动。
        /// </summary>
        public static void Soften(DependencyObject root)
        {
            if (root is TextBox || root is PasswordBox || root is ComboBox || root is ListBox)
            {
                var c = (Control)root;
                c.BorderBrush = InputBorder;
                c.BorderThickness = new Thickness(1);
                if (c is TextBox t) TextBoxHelper.SetCornerRadius(t, new CornerRadius(8));
                if (c is PasswordBox p) PasswordBoxHelper.SetCornerRadius(p, new CornerRadius(8));
                if (c is ComboBox b) ComboBoxHelper.SetCornerRadius(b, new CornerRadius(8));
                if (c is ListBox) return;   // 里头是一行行的内容
            }
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()) Soften(child);
        }

        /// <summary>写成 XAML 的样式、模板读成对象。</summary>
        internal static T Parse<T>(string xaml) where T : class
        {
            var ctx = new ParserContext();
            ctx.XmlnsDictionary.Add("", "http://schemas.microsoft.com/winfx/2006/xaml/presentation");
            ctx.XmlnsDictionary.Add("x", "http://schemas.microsoft.com/winfx/2006/xaml");
            return (T)XamlReader.Parse(xaml, ctx);
        }
    }
}
