#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using LolisChat.Core;
using LolisChat.Features.Bond;
using LolisChat.Features.Calendar;
using LolisChat.Features.Life;
using LolisChat.Kernel.World;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 主面板的「日历」一栏：下一个日子还有几天，月历，选中那天的时刻表，存着的几套日程，再往下是一年里的日子。
    /// 日子从 <see cref="SpecialDaysModule"/> 来，只写哪天、还有几天，她会做什么不写（留着当惊喜）；日程从 <see cref="TimetableModule"/> 来。
    /// 各块只搭一次，变了只刷新自己：切去别的栏再回来、到点了，正在填的那行都还在。
    /// </summary>
    internal sealed class CalendarView : Grid, IPanelTab
    {
        private readonly LolisChatPlugin _host;
        private readonly PanelSample? _sample;
        private readonly TimetableFace _face;
        private readonly StackPanel _content = new StackPanel { Margin = new Thickness(26, 20, 28, 40), MaxWidth = 860 };
        private readonly StackPanel _next = new StackPanel(), _year = new StackPanel();
        private readonly CalendarMonth _month;
        private readonly TimetableDayCard _day;
        private readonly TimetablePlansCard _plans;
        private DateTime _today;

        /// <param name="sample">截图用的样例；平时是 null。</param>
        public CalendarView(LolisChatPlugin host, PanelSample? sample = null)
        {
            _host = host;
            _sample = sample;
            _face = new TimetableFace(host, sample);
            _today = _face.Today;
            Background = System.Windows.Media.Brushes.Transparent;   // 底由主面板刷（皮肤）
            System.Windows.Documents.TextElement.SetFontFamily(this, SettingsTheme.Font);
            _month = new CalendarMonth(_face, NamesOf, day => { if (_sample == null) MainPanel.OpenDay(_host, day); }, day => _day!.Show(day));
            _day = new TimetableDayCard(_face);
            _plans = new TimetablePlansCard(_face, _month.PickDays);
            var note = SettingsTheme.Small("添加自己的日子：在数据目录的 persona\\holidays.txt 里加一行「2027-05-20 名字」。");
            note.Margin = new Thickness(4, 2, 0, 0);
            foreach (UIElement x in new UIElement[]
            {
                SettingsTheme.Title("日历"), _next, PanelParts.Card(null, null, _month), PanelParts.Card(null, null, _day),
                PanelParts.Card("已保存的日程", "存成一套日程，套用到哪天，她那天就按它行动。到时间在忙会稍等，错过不补。", _plans), _year, note,
            }) _content.Children.Add(x);
            Children.Add(new ScrollViewer { Content = _content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            _day.Show(_today);
            if (sample != null) return;
            if (host.Days != null) host.Days.Changed += DaysChanged;
            if (host.Timetable is { } t) { t.Edited += Edited; t.Walked += Walked; }
        }

        /// <summary>整页内容（渲染预览用）。</summary>
        public FrameworkElement PageContent => _content;

        /// <summary>一年里列了几个日子（自检用）。</summary>
        public int ItemCount { get; private set; }

        public void Shown()
        {
            if (_month.Selected < _face.Today || _today != _face.Today) _month.Home();   // 过了一夜：回到今天
            _today = _face.Today;
            Reload();
            _day.FillActs();
            _plans.FillActs();
            RenderDays();
            if (_day.Day != _month.Selected) _day.Show(_month.Selected); else _day.Refresh();
        }

        public void Detach()
        {
            if (_host.Days != null) _host.Days.Changed -= DaysChanged;
            if (_host.Timetable is { } t) { t.Edited -= Edited; t.Walked -= Walked; }
        }

        private void Later(Action a) => Dispatcher.BeginInvoke(new Action(() => { if (IsVisible) a(); }));   // 没在看：切回来时 Shown 会重来
        private void DaysChanged() => Later(RenderDays);
        private void Edited() => Later(() => { Reload(); _day.Refresh(); });
        private void Walked() => Later(() => { _face.Reload(); _day.Refresh(); });

        private void Reload()
        {
            _face.Reload();
            _month.Refresh();
            _plans.Refresh();
        }

        // ---------------- 日子 ----------------

        private IReadOnlyList<CalendarRow> Rows() => _sample != null ? SpecialDays.Ahead(_today, null, null, Milestones.DaysAhead(_sample.FirstDay, _today))
            : _host.Days?.Ahead() ?? Array.Empty<CalendarRow>();

        private IReadOnlyList<string> NamesOf(DateTime day) => _sample == null && _host.Days != null ? _host.Days.NamesOf(day) : Festivals.Names(day);

        private void RenderDays()
        {
            var rows = Rows();
            ItemCount = rows.Count;
            _next.Children.Clear();
            _year.Children.Clear();
            if (rows.Count > 0)
            {
                _next.Children.Add(Next(rows[0]));
                _year.Children.Add(PanelParts.Card("接下来一年", null, Year(rows)));
            }
            _month.Refresh();
        }

        private FrameworkElement Next(CalendarRow r)
        {
            var big = new TextBlock { Text = r.Name, FontSize = 24, FontWeight = FontWeights.SemiBold, Foreground = SettingsTheme.Darken(SettingsTheme.PaleGold, 0.72) };
            var line = SettingsTheme.Body(Date(r) + (r.From == _today ? "" : " · " + Left(r)), SettingsTheme.SubText);
            line.Margin = new Thickness(0, 4, 0, 0);
            return PanelParts.Card(null, null, new StackPanel { Children = { SettingsTheme.Small(r.From == _today ? "今天" : "下一个日子"), big, line } });
        }

        private FrameworkElement Year(IReadOnlyList<CalendarRow> rows)
        {
            var g = new Grid();
            foreach (var w in new[] { new GridLength(168), new GridLength(1, GridUnitType.Star), GridLength.Auto }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            foreach (var r in rows)
            {
                int at = g.RowDefinitions.Count;
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                void Put(int column, FrameworkElement e)
                {
                    e.Margin = new Thickness(0, 5, 12, 5);
                    e.VerticalAlignment = VerticalAlignment.Top;
                    SetRow(e, at); SetColumn(e, column);
                    g.Children.Add(e);
                }
                Put(0, SettingsTheme.Body(Date(r), SettingsTheme.SubText));
                var name = SettingsTheme.Body(r.Name);
                name.FontWeight = FontWeights.SemiBold;
                Put(1, name);
                Put(2, SettingsTheme.Small(Left(r), SettingsTheme.SubText));
            }
            return g;
        }

        private string Date(CalendarRow r)
        {
            string One(DateTime d) => d.Year == _today.Year ? Num.Format($"{d:MM-dd}") : Num.Format($"{d:yyyy-MM-dd}");
            return r.To > r.From ? One(r.From) + Num.Format($" ～ {r.To:MM-dd}") : One(r.From) + " " + Txt.WeekDay(r.From);
        }

        private string Left(CalendarRow r) => (r.From - _today).Days switch { <= 0 => "今天", 1 => "明天", 2 => "后天", var n => Num.Format($"还有 {n} 天") };
    }
}
