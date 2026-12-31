#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using LolisChat.Core;
using LolisChat.Features.Life;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 月历：每格写着日子、节日、用哪一套日程。点过去的一天去看她那天做了什么；点今天起一个月内的一天，下面显示那天的时刻表。
    /// 「自己选日期」时先只在月历上画着，点「好了」才一次改完。
    /// </summary>
    internal sealed class CalendarMonth : StackPanel
    {
        private const double CellHeight = 62;

        private readonly TimetableFace _face;
        private readonly Func<DateTime, IReadOnlyList<string>> _names;
        private readonly Action<DateTime> _openPast, _picked;
        private readonly HashSet<DateTime> _on = new HashSet<DateTime>(), _off = new HashSet<DateTime>();
        private int _brush;   // 正在给哪一套点日子；0 是没在点
        private DateTime _month;

        /// <param name="names">这天是什么日子。</param>
        /// <param name="openPast">点了过去的一天。</param>
        /// <param name="picked">选了今天起的一天。</param>
        public CalendarMonth(TimetableFace face, Func<DateTime, IReadOnlyList<string>> names, Action<DateTime> openPast, Action<DateTime> picked)
        {
            _face = face;
            _names = names;
            _openPast = openPast;
            _picked = picked;
            Selected = face.Today;
            _month = First(face.Today);
        }

        public DateTime Selected { get; private set; }

        private static DateTime First(DateTime d) => new DateTime(d.Year, d.Month, 1);

        /// <summary>回到今天所在的月、选中今天（切到这一栏时，选着的日子已经过去了）。</summary>
        public void Home()
        {
            Selected = _face.Today;
            _month = First(_face.Today);
        }

        /// <summary>开始给这一套点日子。</summary>
        public void PickDays(int plan)
        {
            _brush = plan;
            _on.Clear();
            _off.Clear();
            if (_month < First(_face.Today)) _month = First(_face.Today);
            Refresh();
            BringIntoView();
        }

        private TimetablePlan? Brushing => _brush == 0 ? null : _face.State.Plans.FirstOrDefault(p => p.Id == _brush);

        public void Refresh()
        {
            if (Brushing == null) _brush = 0;   // 正在点的那套删了
            Children.Clear();
            Children.Add(Head());
            if (Brushing is { } plan) Children.Add(BrushBar(plan));
            var week = new UniformGrid { Columns = 7 };
            foreach (char c in "一二三四五六日")
                week.Children.Add(new TextBlock { Text = c.ToString(), FontSize = SettingsTheme.SmallSize, Foreground = SettingsTheme.Faint, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 0, 4) });
            Children.Add(week);
            var grid = new UniformGrid { Columns = 7 };
            int lead = ((int)_month.DayOfWeek + 6) % 7, days = DateTime.DaysInMonth(_month.Year, _month.Month);
            for (int i = 0; i < lead; i++) grid.Children.Add(new Border { Height = CellHeight });
            for (int d = 0; d < days; d++) grid.Children.Add(Cell(_month.AddDays(d)));
            Children.Add(grid);
            Children.Add(Foot());
            if (TimetableParts.Undo(_face) is { } undo) Children.Add(undo);
        }

        private FrameworkElement Head()
        {
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var nav = new StackPanel { Orientation = Orientation.Horizontal };
            void Go(string text, Func<DateTime> to)
            {
                var b = SettingsTheme.LinkButton(text, SettingsTheme.SubText, SettingsTheme.BodySize);
                b.Margin = new Thickness(14, 0, 0, 0);
                b.Click += (_, _) => { _month = to(); Refresh(); };
                nav.Children.Add(b);
            }
            if (_month != First(_face.Today)) Go("回到本月", () => First(_face.Today));
            Go("‹ 上个月", () => _month.AddMonths(-1));
            Go("下个月 ›", () => _month.AddMonths(1));
            DockPanel.SetDock(nav, Dock.Right);
            head.Children.Add(nav);
            var title = SettingsTheme.Body(Num.Format($"{_month.Year} 年 {_month.Month} 月"));
            title.FontWeight = FontWeights.SemiBold;
            title.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(title);
            return head;
        }

        private FrameworkElement BrushBar(TimetablePlan plan)
        {
            var row = new DockPanel();
            var go = new StackPanel { Orientation = Orientation.Horizontal };
            var ok = SettingsTheme.Button("确定", primary: true);
            ok.IsEnabled = _on.Count + _off.Count > 0;
            ok.Click += (_, _) =>
            {
                var (on, off, now) = (_on.ToList(), _off.ToList(), _face.Now);
                if (_face.Change(b => { b.Paint(plan.Id, on, off, now); return null; }) != null) return;
                _brush = 0;
                Refresh();
            };
            var cancel = SettingsTheme.Button("取消");
            cancel.Click += (_, _) => { _brush = 0; Refresh(); };
            go.Children.Add(ok);
            go.Children.Add(cancel);
            DockPanel.SetDock(go, Dock.Right);
            row.Children.Add(go);
            var text = SettingsTheme.Small($"为「{plan.Name}」选日期：点一下套用，再点一下还原。" + (_on.Count + _off.Count == 0 ? "" : $"　选了 {_on.Count} 天" + (_off.Count > 0 ? $"，去掉 {_off.Count} 天" : "")), SettingsTheme.Text);
            text.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(text);
            return new Border { Background = SettingsTheme.Tint(TimetableParts.ColorOf(plan), 0.18), CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 6, 4, 6), Margin = new Thickness(0, 0, 0, 8), Child = row };
        }

        private Border Cell(DateTime day)
        {
            var today = _face.Today;
            bool past = day < today, open = TimetableBook.Allowed(day, today), brushing = _brush != 0;
            string? name = _names(day) is { Count: > 0 } names ? string.Join("、", names) : null;
            var plan = brushing && _on.Contains(day) ? Brushing : brushing && _off.Contains(day) ? null : Timetable.PlanOf(_face.State, day);
            int extra = Timetable.DayOf(_face.State, day)?.Extra.Count ?? 0;

            var cell = new DockPanel { LastChildFill = true };
            if (plan != null || extra > 0)
            {
                // 底下一条：用哪一套；单独加过的多一个「＋」
                var tint = plan == null ? SettingsTheme.SubText : TimetableParts.ColorOf(plan);
                var strip = new Border
                {
                    Background = SettingsTheme.Tint(tint, past ? 0.14 : 0.3), CornerRadius = new CornerRadius(4), Margin = new Thickness(6, 0, 6, 5), Padding = new Thickness(4, 0, 4, 1),
                    Child = new TextBlock { Text = plan == null ? $"单独安排 {extra} 条" : plan.Name + (extra > 0 ? " ＋" : ""), FontSize = 11, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = past ? SettingsTheme.SubText : SettingsTheme.Darken(tint) },
                };
                DockPanel.SetDock(strip, Dock.Bottom);
                cell.Children.Add(strip);
            }
            var top = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var number = new TextBlock
            {
                Text = Num.Format($"{day.Day}"), FontSize = SettingsTheme.BodySize, TextAlignment = TextAlignment.Center, FontWeight = day == today ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = open ? SettingsTheme.Text : SettingsTheme.SubText,
            };
            if (day == today) number.Follow(TextBlock.ForegroundProperty, nameof(PanelDress.Ink));
            top.Children.Add(number);
            if (name != null)
                top.Children.Add(new TextBlock { Text = name, FontSize = 11, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = SettingsTheme.Darken(SettingsTheme.PaleGold, 0.72) });
            cell.Children.Add(top);

            bool picked = brushing ? _on.Contains(day) || _off.Contains(day) : day == Selected;
            var box = new Border
            {
                Height = CellHeight, Margin = new Thickness(2), CornerRadius = new CornerRadius(8), Child = cell, ToolTip = name,
                BorderThickness = new Thickness(1.5), BorderBrush = Brushes.Transparent,
            };
            void Rest()
            {
                if (day == today) box.Follow(Border.BackgroundProperty, nameof(PanelDress.Side));
                else box.Background = name != null ? SettingsTheme.Hit : Brushes.Transparent;
            }
            Rest();
            if (picked) box.Follow(Border.BorderBrushProperty, nameof(PanelDress.Accent));
            if (brushing ? !open : !past && !open) return box;
            box.Cursor = Cursors.Hand;
            box.MouseEnter += (_, _) => box.Background = SettingsTheme.Hover;
            box.MouseLeave += (_, _) => Rest();
            box.MouseLeftButtonUp += (_, _) =>
            {
                if (brushing) Paint(day);
                else if (past) _openPast(day);
                else { Selected = day; Refresh(); _picked(day); }
            };
            return box;
        }

        private void Paint(DateTime day)
        {
            if (!_on.Remove(day) && !_off.Remove(day)) (Timetable.PlanOf(_face.State, day)?.Id == _brush ? _off : _on).Add(day);
            Refresh();
        }

        private FrameworkElement Foot()
        {
            var today = _face.Today;
            var until = TimetableBook.Until(_face.State, today);
            var foot = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            foot.Children.Add(SettingsTheme.Small("点过去的日期查看记录，点之后的日期安排日程。"
                + (until is { } u ? Num.Format($"日程排到 {u:MM-dd}，最远能排到 {TimetableBook.Last(today):MM-dd}。") : Num.Format($"最远能排到 {TimetableBook.Last(today):MM-dd}。"))));
            if (until is { } end && (end - today).Days <= 3)
                foot.Children.Add(TimetableParts.Link("按前一周继续往后排", "后面空着的日期，按上一周同一天的日程排，最多排一个月", () => _face.Change(b => b.Extend(_face.Now) > 0 ? null : "没有可以继续排的日程")));
            return foot;
        }
    }
}
