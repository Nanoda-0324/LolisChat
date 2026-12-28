using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using LolisChat.Kernel.Settings;

namespace LolisChat.Plugin
{
    /// <summary>设置页里折起来的卡（<see cref="SettingsCard.Fold"/>）：平时一行，标题、一句说明、总开关；点开才搭里面的内容。</summary>
    internal sealed partial class SettingsView
    {
        /// <summary>展开着的卡：这次开着 VPet 期间记着，换页回来还是原样。</summary>
        private static readonly HashSet<string> _unfolded = new HashSet<string>();

        /// <summary>手搭的内容也要跟着这张卡「恢复默认」：返回改过几样，和要写回去的键。一张卡里可以有几块。换页时清空。</summary>
        private readonly List<(string card, ISettingsSource source, Func<(int changed, Dictionary<string, JsonNode> values)> reset)> _alsoReset =
            new List<(string, ISettingsSource, Func<(int, Dictionary<string, JsonNode>)>)>();

        /// <summary>手搭的内容登记「恢复默认」怎么做。搭内容的时候叫。</summary>
        public void AlsoReset(string page, string card, ISettingsSource source, Func<(int changed, Dictionary<string, JsonNode> values)> reset) => _alsoReset.Add((page + "/" + card, source, reset));

        /// <param name="found">是搜到的：直接展开。</param>
        /// <param name="head">标题那一行，里面已经有总开关了。</param>
        /// <param name="fill">搭里面的内容，只叫一次。</param>
        private FrameworkElement Folded(SettingsCard card, bool found, DockPanel head, FrameworkElement title, TextBlock sum, StackPanel body, Action fill)
        {
            string key = card.Page + "/" + card.Title;
            bool any = card.HandBuilt || card.Presets.Count > 0 || card.Settings.Count > (card.Switch == null ? 0 : 1);   // 只有一个总开关的，没什么可点开
            var turn = new RotateTransform();
            var arrow = new Path
            {
                Data = Geometry.Parse("M0,0 L4.5,4.5 L9,0"), Stroke = SettingsTheme.Faint, StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                Margin = new Thickness(14, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center, RenderTransform = turn, RenderTransformOrigin = new Point(0.5, 0.5), Visibility = any ? Visibility.Visible : Visibility.Hidden,
            };
            DockPanel.SetDock(arrow, Dock.Right);
            head.Children.Insert(0, arrow);
            DockPanel.SetDock(title, Dock.Left);
            head.Children.Add(title);
            sum.TextWrapping = TextWrapping.NoWrap;
            sum.TextTrimming = TextTrimming.CharacterEllipsis;
            sum.Foreground = SettingsTheme.Faint;
            sum.VerticalAlignment = VerticalAlignment.Center;
            sum.Margin = new Thickness(12, 1, 12, 0);
            head.Children.Add(sum);
            head.Background = Brushes.Transparent;   // 空白处也点得到
            var all = new StackPanel { Children = { head, body } };
            var view = SettingsTheme.Card(all);
            view.Padding = new Thickness(18, 11, 14, 11);
            view.Margin = new Thickness(0, 0, 0, 8);
            bool filled = false;
            void Show(bool open)
            {
                if (open && !filled) { filled = true; fill(); }
                body.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                turn.Angle = open ? 0 : -90;
            }
            Show(any && (_expandAll || found || _unfolded.Contains(key)));
            if (!any) return view;
            head.Cursor = Cursors.Hand;
            head.MouseLeftButtonUp += (_, _) =>
            {
                bool open = body.Visibility != Visibility.Visible;
                if (open) _unfolded.Add(key); else _unfolded.Remove(key);
                Show(open);
            };
            return view;
        }
    }
}
