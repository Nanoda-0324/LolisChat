#nullable enable
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using LolisChat.Core;
using LolisChat.Features.Life;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 月历下面那一天的时刻表：用哪一套（下拉里换）、每条几点做什么、走到哪了；那套里的能「只改这天」「这天不做」，底下一行只在这天加。
    /// </summary>
    internal sealed class TimetableDayCard : StackPanel
    {
        private readonly TimetableFace _face;
        private readonly TextBlock _title = SettingsTheme.Body("");
        private readonly ComboBox _plan = SettingsTheme.Choice();
        private readonly StackPanel _rows = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        private readonly TimetableEditor _editor;
        private bool _filling;

        public TimetableDayCard(TimetableFace face)
        {
            _face = face;
            Day = face.Today;
            _title.FontWeight = FontWeights.SemiBold;
            _title.FontSize = SettingsTheme.BodySize + 1.5;
            _title.VerticalAlignment = VerticalAlignment.Center;
            _plan.SelectionChanged += (_, _) =>
            {
                if (_filling || _plan.SelectedItem is not ComboBoxItem { Tag: int id }) return;
                _face.Change(b => { b.Apply(id, new[] { Day }, _face.Now); return null; });
            };
            var head = new DockPanel();
            DockPanel.SetDock(_plan, Dock.Right);
            head.Children.Add(_plan);
            head.Children.Add(_title);
            _editor = new TimetableEditor(face, "只在这天加一条", () => TimetablePlace.On(Day));
            Children.Add(head);
            Children.Add(_rows);
            Children.Add(_editor);
        }

        public DateTime Day { get; private set; }

        /// <summary>换一天看。</summary>
        public void Show(DateTime day)
        {
            if (day.Date != Day) _editor.Stop();
            Day = day.Date;
            if (Day == _face.Today) _editor.StartAt(_face.Now.Date.AddMinutes(Math.Min(23.5 * 60, Math.Ceiling((_face.Now.TimeOfDay.TotalMinutes + 1) / 30) * 30)));
            Refresh();
        }

        public void Refresh()
        {
            var s = _face.State;
            var now = _face.Now;
            var used = Timetable.PlanOf(s, Day);
            _title.Text = PanelParts.DayLabel(Day) + (Day == _face.Today ? "（今天）" : Day == _face.Today.AddDays(1) ? "（明天）" : "");

            _filling = true;
            _plan.Items.Clear();
            _plan.Items.Add(new ComboBoxItem { Content = "不排", Tag = 0 });
            foreach (var p in s.Plans) _plan.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p.Id });
            _plan.SelectedIndex = used == null ? 0 : s.Plans.IndexOf(used) + 1;
            _plan.Visibility = s.Plans.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            _filling = false;

            _rows.Children.Clear();
            if (Day == _face.Today && _face.Halted is string halted) _rows.Children.Add(TimetableParts.Warn(halted));
            var slots = Timetable.Of(s, Day);
            var items = slots.Select(x => x.Item).ToList();
            foreach (var x in slots)
            {
                var item = x.Item;
                bool ahead = x.State == RowState.Ahead;
                string? state = Day == _face.Today || !ahead ? Timetable.StateText(x, now) : null;
                (string, string, Action)[] links = x.Own
                    ? new (string, string, Action)[] { ("改", "改这一条", () => _editor.Edit(item, "改这一条")), ("删", "删除这一条", () => _face.Change(b => b.Remove(TimetablePlace.On(Day), item, _face.Now))) }
                    : new (string, string, Action)[] { ("只改这天", $"「{used?.Name}」不变，这天换成其他的", () => _editor.Edit(item, "只改这天的这一条")), ("这天不做", $"「{used?.Name}」不变，这天不做", () => _face.Change(b => b.Skip(Day, item, true, _face.Now))) };
                _rows.Children.Add(TimetableParts.Row(_face, item, (x.Own && used != null ? "只在这天" + (state == null ? "" : "　") : "") + state, x.State == RowState.Done, ahead ? _face.Worry(item, items, Day) : null, false, links));
            }
            if (slots.Count == 0) _rows.Children.Add(SettingsTheme.Small(s.Plans.Count == 0 ? "这天还没有安排。" : "这天没有安排，可以在右上角选择一套日程。"));
            foreach (var i in Timetable.Skipped(s, Day))
                _rows.Children.Add(TimetableParts.Row(_face, i, "这天不做", false, null, true, ("恢复", "恢复这天的安排", () => _face.Change(b => b.Skip(Day, i, false, _face.Now)))));
            if (_face.Passes(slots.Where(x => x.State == RowState.Ahead).Select(x => x.Item), Day) is string passes) _rows.Children.Add(TimetableParts.Warn(passes));
            if (_editor.Editing is { } old && !items.Any(i => i.Row == old.Row)) _editor.Stop();   // 正在改的那条没了
        }

        /// <summary>重新读一遍能选的活。</summary>
        public void FillActs() => _editor.FillActs();
    }
}
