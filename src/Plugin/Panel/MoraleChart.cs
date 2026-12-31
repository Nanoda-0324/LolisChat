#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using LolisChat.Features.Companion;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 近 30 天的心气小图：一天一根淡色竖条，从最低画到最高，圆点是大多时候；没记录的那天空着。今天在最右。
    /// 悬停看那天的三个数，点一下翻到那天。换算都在 <see cref="MoraleHistory"/>。
    /// </summary>
    internal static class MoraleChart
    {
        private const int Days = 30, NeedDays = 3;
        private const double Height = 96, Foot = 20, Bar = 10, Dot = 8, Left = 30, Right = 12;

        /// <param name="range">某一天的区间，没记过是 null。</param>
        /// <param name="shown">正在看的那天，底下垫一条浅色。</param>
        public static Border Card(Func<DateTime, MoraleRange?> range, DateTime today, DateTime shown, string style, Action<DateTime> open)
        {
            var days = MoraleHistory.Window(range, today, Days);
            if (days.Count(d => d.range != null) < NeedDays)
                return PanelParts.Card("近 30 天的心气", null, SettingsTheme.Small("再过几天这里会有一张图。", SettingsTheme.Faint));
            return PanelParts.Card("近 30 天的心气", "竖条表示当天最低到最高，圆点表示大多数时候。点击竖条可以查看那一天。", Fit(slot => Plot(days, slot, shown, style, open), days.Count));
        }

        /// <summary>按这一刻的宽度排，拖窗口时跟着重排。</summary>
        private static Border Fit(Func<double, Canvas> plot, int days)
        {
            var box = new Border { Height = Height + Foot };
            double drawn = 0;
            box.SizeChanged += (_, e) =>
            {
                double slot = MoraleHistory.Slot(e.NewSize.Width - Left - Right, days);
                if (slot == drawn) return;
                drawn = slot;
                box.Child = plot(slot);
            };
            return box;
        }

        private static Canvas Plot(IReadOnlyList<(DateTime day, MoraleRange? range)> days, double slot, DateTime shown, string style, Action<DateTime> open)
        {
            var c = new Canvas { Width = Left + days.Count * slot, Height = Height + Foot, HorizontalAlignment = HorizontalAlignment.Left };
            double Y(double v) => MoraleHistory.Y(v, Height);
            double wide = Math.Min(Bar, slot - 4);
            // 三道刻度：0、50、100
            foreach (int v in new[] { 0, 50, 100 })
            {
                Put(c, new Rectangle { Width = days.Count * slot, Height = 1, Fill = SettingsTheme.Divider }, Left, Y(v));
                Put(c, SettingsTheme.Small(v.ToString(CultureInfo.InvariantCulture), SettingsTheme.Faint), 0, Math.Clamp(Y(v) - 8, 0, Height - 14));
            }
            for (int i = 0; i < days.Count; i++)
            {
                var (day, r) = days[i];
                var cell = new Canvas { Width = slot, Height = c.Height, Background = day == shown ? SettingsTheme.Hover : Brushes.Transparent };
                if (r != null)
                {
                    var (top, height) = MoraleHistory.Span(r, Height, Bar);
                    Put(cell, new Rectangle { Width = wide, Height = height, RadiusX = 4, RadiusY = 4, Fill = SettingsTheme.Tint(SettingsTheme.GrayPurple, 0.45) }, (slot - wide) / 2, top);
                    Put(cell, new Ellipse { Width = Dot, Height = Dot, Fill = SettingsTheme.Darken(SettingsTheme.GrayPurple, 0.8) }, (slot - Dot) / 2, Y(r.Typical) - Dot / 2);
                    cell.Cursor = Cursors.Hand;
                    cell.MouseLeftButtonUp += (_, __) => open(day);
                }
                // 日期隔 7 天写一个，从今天往前数
                if ((days.Count - 1 - i) % 7 == 0)
                {
                    var label = SettingsTheme.Small(day.ToString("MM-dd", CultureInfo.InvariantCulture), SettingsTheme.Faint);
                    label.Width = 44;
                    label.TextAlignment = TextAlignment.Center;
                    label.IsHitTestVisible = false;
                    Put(cell, label, (slot - 44) / 2, Height + 2);
                }
                cell.ToolTip = PanelParts.DayLabel(day) + "\n" + (r == null ? "没有记录" : DayParts.MoraleText(r, style));
                ToolTipService.SetInitialShowDelay(cell, 80);
                Put(c, cell, Left + i * slot, 0);
            }
            return c;
        }

        private static void Put(Canvas c, UIElement e, double x, double y)
        {
            Canvas.SetLeft(e, x);
            Canvas.SetTop(e, y);
            c.Children.Add(e);
        }
    }
}
