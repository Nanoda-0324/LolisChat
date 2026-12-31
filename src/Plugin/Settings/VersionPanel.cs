using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LolisChat.Kernel;
using LolisChat.Kernel.Storage;
using LolisChat.Kernel.Time;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 大段文字编辑框下面的「旧版本」：挑一份旧的，和框里现在的逐行对比（淡绿 = 现在有、那版没有；淡红 = 那版有、现在没了），
    /// 满意就放回框里——点「保存」才算数，保存前框外文件里的那份也会再留一份，所以来回换不会丢。
    /// 旧版本是每次保存前自动留的（<see cref="TextVersions"/>），1.x 时代的旧备份也列着。
    /// </summary>
    internal sealed class VersionPanel
    {
        public FrameworkElement Root { get; }

        private readonly SettingsView _v;
        private readonly string _file;
        private readonly TextBox _box;
        private readonly Action<string, Action, Action> _replace;
        private readonly Button _toggle;
        private readonly StackPanel _body = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 0) };
        private readonly ComboBox _pick = SettingsTheme.Choice();
        private readonly StackPanel _diff = new StackPanel();
        private readonly Border _diffBox;

        /// <summary>旧版本存在数据目录的 backups 里。</summary>
        internal static TextVersions Store => new TextVersions(LolisChatPlugin.Layout.BackupsDir, SystemClock.Instance);

        /// <param name="file">文件的名字（1.x 的叫法，版本按它归类）。</param>
        /// <param name="box">编辑框：对比的「现在」是框里的字（没保存的也算），放回也是放进框里。</param>
        /// <param name="replace">把旧的放进框里（框里有没存的会先问）：文字、放进去以后做什么、他选了不放时做什么。渲染预览用不上，不给。</param>
        public VersionPanel(SettingsView v, string file, TextBox box, Action<string, Action, Action> replace = null)
        {
            _v = v; _file = file; _box = box; _replace = replace;
            _toggle = SettingsTheme.LinkButton("旧版本");
            _toggle.HorizontalAlignment = HorizontalAlignment.Left;
            _toggle.Margin = new Thickness(0, 6, 0, 0);
            _pick.MinWidth = 260;
            var compare = SettingsTheme.Button("和当前内容对比");
            compare.Margin = new Thickness(8, 0, 0, 0);
            var restore = SettingsTheme.LinkButton("放回框里");
            restore.Margin = new Thickness(8, 0, 0, 0);
            restore.VerticalAlignment = VerticalAlignment.Center;
            _diffBox = new Border
            {
                BorderBrush = SettingsTheme.CardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 8, 0, 0),
                Visibility = Visibility.Collapsed,
                Child = new ScrollViewer { MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _diff },
            };
            _body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { _pick, compare, restore } });
            _body.Children.Add(_diffBox);

            _toggle.Click += (_, __) =>
            {
                bool open = _body.Visibility != Visibility.Visible;
                _body.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                if (open) Refresh();
            };
            compare.Click += (_, __) => Compare();
            restore.Click += (_, __) => Restore();
            _pick.SelectionChanged += (_, __) => { if (_diffBox.Visibility == Visibility.Visible) Compare(); };
            Root = new StackPanel { Children = { _toggle, _body } };
            Refresh();
        }

        /// <summary>重新列一遍（保存以后调：多了一份）。</summary>
        public void Refresh()
        {
            var list = Store.List(_file);
            _toggle.Content = list.Count == 0 ? "旧版本：还没有（每次保存都会留一份）" : $"旧版本（{list.Count} 份）";
            _toggle.IsEnabled = list.Count > 0;
            int was = _pick.SelectedIndex;
            _pick.Items.Clear();
            foreach (var x in list) _pick.Items.Add(new ComboBoxItem { Content = Label(x), Tag = x });
            if (_pick.Items.Count > 0) _pick.SelectedIndex = was >= 0 && was < _pick.Items.Count ? was : 0;
        }

        private static string Label(TextVersion x) =>
            x.Legacy ? $"{x.When:MM-dd HH:mm} · 1.x 的旧备份（{x.Note}）" : $"{x.When:MM-dd HH:mm} 保存前的版本";

        private TextVersion Selected => (_pick.SelectedItem as ComboBoxItem)?.Tag as TextVersion;

        private void Compare()
        {
            var x = Selected;
            if (x == null) return;
            string old;
            try { old = x.Read(); }
            catch (Exception ex) { _v?.Toast("这个版本无法读取：" + ex.Message, undo: false, error: true); return; }
            var lines = TextDiff.Lines(old, _box.Text);
            var (added, removed) = TextDiff.Count(lines);
            _diff.Children.Clear();
            _diff.Children.Add(SettingsTheme.Small(added + removed == 0
                ? "和编辑框里的内容完全相同"
                : $"编辑框里的内容比这个版本多 {added} 行、少 {removed} 行（淡绿表示多出来的，淡红表示少了的）", SettingsTheme.SubText));
            foreach (var d in TextDiff.Fold(lines)) _diff.Children.Add(Row(d));
            _diffBox.Visibility = Visibility.Visible;
        }

        private static FrameworkElement Row(DiffLine d)
        {
            if (d.Kind == DiffKind.Folded)
                return new TextBlock { Text = $"…… 相同的 {d.Count} 行 ……", FontSize = SettingsTheme.SmallSize, Foreground = SettingsTheme.Faint, Margin = new Thickness(6, 3, 0, 3) };
            string mark = d.Kind == DiffKind.Added ? "+ " : d.Kind == DiffKind.Removed ? "− " : "   ";
            var text = new TextBlock
            {
                Text = mark + (d.Text.Length == 0 ? " " : d.Text),
                FontSize = SettingsTheme.SmallSize,
                TextWrapping = TextWrapping.Wrap,
                Foreground = d.Kind == DiffKind.Same ? SettingsTheme.SubText : SettingsTheme.Text,
            };
            return new Border
            {
                Child = text,
                Padding = new Thickness(6, 1, 6, 1),
                Background = d.Kind switch
                {
                    DiffKind.Added => SettingsTheme.Tint(SettingsTheme.GrayGreen, 0.2),
                    DiffKind.Removed => SettingsTheme.Tint(SettingsTheme.GrayPink, 0.22),
                    _ => Brushes.Transparent,
                },
            };
        }

        /// <summary>渲染预览用：拿 current 当框里的字，展开、和最老的那份比一下（不弹提示）。</summary>
        internal static FrameworkElement Demo(string file, string current)
        {
            var p = new VersionPanel(null, file, SettingsTheme.MultiLine(current, 4));
            p._body.Visibility = Visibility.Visible;
            if (p._pick.Items.Count > 0) { p._pick.SelectedIndex = p._pick.Items.Count - 1; p.Compare(); }
            return new Border { Background = SettingsTheme.CardBg, Padding = new Thickness(16, 10, 16, 14), Width = 780, Child = p.Root };
        }

        private void Restore()
        {
            var x = Selected;
            if (x == null) return;
            try
            {
                _replace?.Invoke(x.Read(), () =>
                {
                    _diffBox.Visibility = Visibility.Collapsed;
                    _v?.Toast("已把这个版本放入编辑框，点「保存」后才生效（保存前，文件里现在的内容也会留一份）", undo: false);
                }, null);
            }
            catch (Exception ex) { _v?.Toast("这个版本无法读取：" + ex.Message, undo: false, error: true); }
        }
    }
}
