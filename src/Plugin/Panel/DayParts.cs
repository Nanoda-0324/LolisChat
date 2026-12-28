using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Features.Expression;

namespace LolisChat.Plugin
{
    /// <summary>「她的一天」和回忆册「那天」共用的小块：一天的心气区间、委托详情。</summary>
    internal static class DayParts
    {
        /// <summary>
        /// 心气这一行：一根 0~100 的淡色细条，涂出最低到最高、一道竖线标大多时候，后面写「最低 52（平常）· 大多 63（平常）· 最高 78（挺高兴）」。
        /// 那天没记区间（这个功能上线以前）就退回换档的写法「挺高兴 → 平常」；两样都没有返回 null。
        /// </summary>
        public static FrameworkElement MoraleLine(MoraleRange range, string style, DaySummary sum)
        {
            if (range == null)
            {
                if (sum?.FirstMood == null) return null;
                return SettingsTheme.Small(sum.FirstMood == sum.LastMood ? $"心气：{sum.FirstMood}" : $"心气：{sum.FirstMood} → {sum.LastMood}");
            }
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var label = SettingsTheme.Small("心气");
            label.VerticalAlignment = VerticalAlignment.Center;
            label.Margin = new Thickness(0, 0, 8, 0);
            row.Children.Add(label);
            var bar = Bar(range);
            bar.Margin = new Thickness(0, 1, 10, 0);
            row.Children.Add(bar);
            var t = SettingsTheme.Small(MoraleText(range, style));
            t.VerticalAlignment = VerticalAlignment.Center;
            t.ToolTip = $"这天记了 {Duration(range.Minutes)}";
            row.Children.Add(t);
            return row;
        }

        /// <summary>「最低 52（平常）· 大多 63（平常）· 最高 78（挺高兴）」；一整天没动就一句「一直在 63（平常）」。</summary>
        public static string MoraleText(MoraleRange range, string style)
        {
            string One(double v) => $"{v.ToString("0", CultureInfo.InvariantCulture)}（{MoraleBand.Of(v, style).Name}）";
            return Math.Abs(range.Max - range.Min) < 0.5 ? "一直在 " + One(range.Typical) : $"最低 {One(range.Min)}· 大多 {One(range.Typical)}· 最高 {One(range.Max)}";
        }

        private const double BarWidth = 120, BarHeight = 6;

        private static FrameworkElement Bar(MoraleRange r)
        {
            double X(double v) => Math.Clamp(v, 0, 100) / 100 * BarWidth;
            var canvas = new Canvas { Width = BarWidth, Height = BarHeight + 4, VerticalAlignment = VerticalAlignment.Center };
            var track = new Rectangle { Width = BarWidth, Height = BarHeight, RadiusX = 3, RadiusY = 3, Fill = SettingsTheme.Divider };
            Canvas.SetTop(track, 2);
            canvas.Children.Add(track);
            double from = X(r.Min), to = Math.Max(X(r.Max), from + 3);
            var span = new Rectangle { Width = to - from, Height = BarHeight, RadiusX = 3, RadiusY = 3, Fill = SettingsTheme.Tint(SettingsTheme.GrayPurple, 0.55) };
            Canvas.SetLeft(span, from);
            Canvas.SetTop(span, 2);
            canvas.Children.Add(span);
            var mid = new Rectangle { Width = 2, Height = BarHeight + 4, Fill = SettingsTheme.Darken(SettingsTheme.GrayPurple, 0.8) };
            Canvas.SetLeft(mid, Math.Clamp(X(r.Typical) - 1, 0, BarWidth - 2));
            canvas.Children.Add(mid);
            return canvas;
        }

        private static string Duration(double minutes) =>
            minutes >= 60 ? Num.Format($"{minutes / 60:0.#} 小时") : Num.Format($"{minutes:0} 分钟");

        /// <summary>委托详情：完成了哪些、错过了哪些，每条带时间和旁注（「今日委托 · 做到 8/16」）。</summary>
        public static FrameworkElement QuestDetails(IReadOnlyList<DayQuest> quests)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            void Group(string head, IEnumerable<DayQuest> list, Brush accent)
            {
                var items = list.ToList();
                if (items.Count == 0) return;
                var h = SettingsTheme.Small($"{head}（{items.Count}）", SettingsTheme.Darken(accent, 0.75));
                h.Margin = new Thickness(0, panel.Children.Count == 0 ? 0 : 6, 0, 2);
                panel.Children.Add(h);
                foreach (var q in items)
                {
                    var line = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = SettingsTheme.SmallSize + 0.5, Margin = new Thickness(10, 1, 0, 1) };
                    line.Inlines.Add(new System.Windows.Documents.Run(q.At.ToString("HH:mm", CultureInfo.InvariantCulture) + "　") { Foreground = SettingsTheme.Faint });
                    line.Inlines.Add(new System.Windows.Documents.Run(q.Title) { Foreground = SettingsTheme.Text });
                    if (q.Detail != null) line.Inlines.Add(new System.Windows.Documents.Run("　" + q.Detail) { Foreground = SettingsTheme.SubText });
                    panel.Children.Add(line);
                }
            }
            Group("完成了", quests.Where(q => q.Done), SettingsTheme.PaleGold);
            Group("错过了", quests.Where(q => !q.Done), SettingsTheme.GrayPink);
            if (panel.Children.Count == 0) panel.Children.Add(SettingsTheme.Small("这一天没有委托。", SettingsTheme.Faint));
            return panel;
        }
    }
}
