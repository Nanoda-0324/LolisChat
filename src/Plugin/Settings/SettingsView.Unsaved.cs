#nullable enable
using System;
using System.Windows;
using System.Windows.Controls;
using LolisChat.Kernel.Settings;

namespace LolisChat.Plugin
{
    /// <summary>设置页：改了还没存就要走（换页、搜设置、关窗口、在记忆里换一条）时，内容上面那一条「保存 / 不要了 / 留在这里」。</summary>
    internal sealed partial class SettingsView
    {
        /// <summary>这一页上改了还没存的东西。手搭的编辑框搭起来时登记，换页时一起清掉。</summary>
        public UnsavedWork Unsaved { get; } = new UnsavedWork();

        /// <summary>
        /// 主面板要关：有没存的就返回 false 并开始问，他选了「保存」或「不要了」再调 close。都存着返回 true，照常关。
        /// </summary>
        public bool MayClose(Action close) => !Unsaved.MustAsk(close, KeepSearch);

        /// <summary>他选了留下：搜索框退回和右边画的一致，正要搜的那次不搜了。</summary>
        private void KeepSearch()
        {
            _search.Text = _shownQuery;
            _searchTimer.Stop();
        }

        private FrameworkElement UnsavedBar() => UnsavedBar(Unsaved);

        internal static FrameworkElement UnsavedBar(UnsavedWork work)
        {
            var text = SettingsTheme.Body("");
            text.VerticalAlignment = VerticalAlignment.Center;
            text.TextWrapping = TextWrapping.Wrap;
            Button Key(string label, Action act, bool primary = false)
            {
                var b = SettingsTheme.Button(label, primary);
                b.Margin = new Thickness(8, 0, 0, 0);
                b.Click += (_, __) => act();
                return b;
            }
            var keys = new StackPanel
            {
                Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
                Children = { Key("保存", work.Save, primary: true), Key("不要了", work.Discard), Key("留在这里", work.Stay) },
            };
            var row = new DockPanel();
            DockPanel.SetDock(keys, Dock.Right);
            row.Children.Add(keys);
            row.Children.Add(text);
            var bar = new Border
            {
                Background = SettingsTheme.Hit, BorderBrush = SettingsTheme.CardBorder, BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(26, 9, 26, 10), Child = row, Visibility = Visibility.Collapsed,
            };
            work.Changed += () =>
            {
                bar.Visibility = work.Asking ? Visibility.Visible : Visibility.Collapsed;
                if (!work.Asking) return;
                text.Text = work.Question + (work.Trouble == null ? "" : "未能保存：" + work.Trouble);
                text.Foreground = work.Trouble == null ? SettingsTheme.Text : SettingsTheme.Bad;
            };
            return bar;
        }
    }
}
