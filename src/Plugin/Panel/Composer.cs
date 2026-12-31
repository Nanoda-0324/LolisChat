#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 打字的那张圆角卡（聊天、工作台共用）：上面打字，右下「＋」选文件、别的小键（<see cref="AddKey"/>，聊天页的表情）和发送键，左下是这身皮肤的一小幅景（没有就空着）。
    /// 回车发送，Shift+回车换行。
    /// </summary>
    internal sealed class Composer : Border
    {
        private const string How = "Enter 发送，Shift+Enter 换行";
        private readonly Button _send;
        private readonly StackPanel _keys;
        private LiveStage? _on;   // 现在站在哪张会动的页面上
        private Action? _stop;

        public TextBox Box { get; }

        /// <summary>左下那幅景（垫在字和按钮后头），会动的归 <see cref="LiveStage"/> 带着走。</summary>
        internal CardScene Scene { get; } = new CardScene();

        /// <summary>她正忙着：发送键变成「停下」，点了做这个，回车也不发；null 变回发送。</summary>
        public Action? Stop
        {
            set
            {
                _stop = value;
                _send.Content = value != null ? "停止" : "发送";
                _send.ToolTip = value != null ? null : How;
                SettingsTheme.Paint(_send, value == null);
            }
        }

        /// <param name="hint">空着时的淡字。</param>
        /// <param name="folder">「＋」从哪个文件夹开始选。</param>
        /// <param name="go">回车、点发送键。</param>
        /// <param name="above">打字的地方上面还要放的东西（工作台的几行提示）。</param>
        public Composer(string hint, Func<string> folder, Action go, params UIElement[] above)
        {
            SetBinding(MarginProperty, new System.Windows.Data.Binding { Path = new PropertyPath(LiveStage.RoomProperty), RelativeSource = System.Windows.Data.RelativeSource.Self, Converter = Skin.Turned(room => new Thickness(14, room is double high ? high : 0, 14, 14)) });
            CornerRadius = new CornerRadius(18);
            BorderThickness = new Thickness(1);
            Background = Brushes.White;
            Rim(false);

            Box = Writing();
            var water = Water(Box, hint);
            water.Margin = new Thickness(18, 12, 18, 0);
            water.VerticalAlignment = VerticalAlignment.Top;
            Box.IsKeyboardFocusWithinChanged += (_, _) => Rim(Box.IsKeyboardFocusWithin);
            Box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0) { e.Handled = true; if (_stop == null) go(); } };

            _send = SettingsTheme.Button("发送", primary: true);
            _send.Width = 72;
            _send.Height = 34;
            _send.FontWeight = FontWeights.SemiBold;
            _send.Padding = new Thickness(0, 0, 0, 1);
            _send.Margin = new Thickness(8, 0, 0, 0);
            _send.ToolTip = How;
            _send.Click += (_, _) => (_stop ?? go)();
            _send.MouseEnter += (_, _) => SettingsTheme.Paint(_send, _stop == null);   // 「停下」是白底的
            _send.MouseLeave += (_, _) => SettingsTheme.Paint(_send, _stop == null);
            _keys = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 10, 10), Children = { Attach(folder), _send } };

            var writing = new Grid { Children = { Box, water } };
            var rows = new DockPanel();
            DockPanel.SetDock(_keys, Dock.Bottom);
            rows.Children.Add(_keys);
            foreach (var one in above) { DockPanel.SetDock(one, Dock.Top); rows.Children.Add(one); }
            rows.Children.Add(writing);
            Child = new Grid { MinHeight = 102, Children = { Scene, rows } };
            IsVisibleChanged += (_, _) =>
            {
                _on?.Leave(this);   // 记着站在哪儿：换下来的时候已经问不到了
                _on = IsVisible ? (LiveStage?)GetValue(LiveStage.HereProperty) : null;
                _on?.Stand(this);
            };
        }

        /// <summary>空着时垫在输入框里的淡字，打上字就不见。放的人自己摆位置；输入框要写明 Padding = 0，VPet 的样式默认左右各留 5，光标会压在淡字上。</summary>
        public static TextBlock Water(TextBox box, string hint)
        {
            var water = new TextBlock { Text = hint, FontSize = box.FontSize, Foreground = SettingsTheme.SubText, IsHitTestVisible = false };
            void Fit() => water.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            box.TextChanged += (_, _) => Fit();
            TextCompositionManager.AddPreviewTextInputStartHandler(box, (_, _) => water.Visibility = Visibility.Collapsed);   // 拼音还没上屏时，淡字别垫在底下
            box.LostKeyboardFocus += (_, _) => Fit();
            return water;
        }

        private void Rim(bool on) => this.Follow(BorderBrushProperty, on ? nameof(PanelDress.Focus) : nameof(PanelDress.Edge));

        /// <summary>打字的地方：没有框、没有底，光标和选中的颜色跟着皮肤。</summary>
        private static TextBox Writing()
        {
            var box = new TextBox
            {
                Template = SettingsTheme.BareText, FocusVisualStyle = null, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontSize = 14, Foreground = SettingsTheme.Text, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Padding = new Thickness(0), Margin = new Thickness(16, 12, 12, 4), MinHeight = 42, MaxHeight = 140, VerticalContentAlignment = VerticalAlignment.Top,
            };
            return box.Follow(System.Windows.Controls.Primitives.TextBoxBase.CaretBrushProperty, nameof(PanelDress.Accent)).Follow(System.Windows.Controls.Primitives.TextBoxBase.SelectionBrushProperty, nameof(PanelDress.Accent));
        }

        /// <summary>「＋」：选文件，把路径插到光标处（多个就一行一个；带空格的加引号）。</summary>
        private Button Attach(Func<string> folder)
        {
            var b = Small("M7,0 V14 M0,7 H14", 15, "选择文件，把路径填进输入框");
            b.Click += (_, _) => Pick(folder);
            return b;
        }

        /// <summary>在「＋」和发送键中间添一个小键。</summary>
        /// <param name="icon">线条图（<paramref name="size"/> 见方）。</param>
        public Button AddKey(string icon, double size, string tip)
        {
            var b = Small(icon, size, tip);
            b.Margin = new Thickness(2, 0, 0, 0);
            _keys.Children.Insert(_keys.Children.IndexOf(_send), b);
            return b;
        }

        /// <summary>小键只有一幅线条图，没有边（笑脸自己就是个圆，再套一圈就重了）；鼠标停着时垫一层淡底。</summary>
        private static Button Small(string icon, double size, string tip)
        {
            var line = new System.Windows.Shapes.Path { Data = Geometry.Parse(icon), StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Width = size, Height = size, Stretch = Stretch.None, Margin = new Thickness(1, 1, 0, 0) };
            line.Follow(Shape.StrokeProperty, nameof(PanelDress.Accent));
            var b = SettingsTheme.Button("");
            b.Content = line;
            b.Width = b.Height = 34;
            b.Padding = new Thickness(0);
            b.Margin = new Thickness(0);
            b.ToolTip = tip;
            void Bare()
            {
                b.BorderThickness = new Thickness(0);
                if (!b.IsMouseOver) b.Background = Brushes.Transparent;
            }
            b.MouseEnter += (_, _) => Bare();
            b.MouseLeave += (_, _) => Bare();
            Bare();
            return b;
        }

        private void Pick(Func<string> folder)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = "选择文件" };
            try { string d = folder(); if (!string.IsNullOrWhiteSpace(d) && Directory.Exists(d)) dlg.InitialDirectory = d; } catch { }
            if (dlg.ShowDialog(Window.GetWindow(this)) != true || dlg.FileNames.Length == 0) return;
            string text = string.Join("\n", dlg.FileNames.Select(f => f.Contains(' ') ? "\"" + f + "\"" : f));
            int at = Box.CaretIndex;
            string before = Box.Text.Substring(0, at);
            if (before.Length > 0 && !char.IsWhiteSpace(before[^1])) text = " " + text;
            Box.Text = before + text + Box.Text.Substring(at);
            Box.CaretIndex = at + text.Length;
            Box.Focus();
        }
    }
}
