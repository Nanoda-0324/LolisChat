#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LolisChat.Core;
using LolisChat.Features.Life;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 日历里和日程有关的几块（月历、那天的时刻表、存着的几套）共用的一份：现在排成什么样、此刻、能选的活、怎么改。
    /// 截图时从样例里拿，改不动。都在界面线程上用。
    /// </summary>
    internal sealed class TimetableFace
    {
        private readonly PanelSample? _sample;
        private List<ActOption> _acts = new List<ActOption>();

        public TimetableFace(LolisChatPlugin host, PanelSample? sample)
        {
            Host = host;
            _sample = sample;
            Reload();
        }

        public LolisChatPlugin Host { get; }
        public bool IsSample => _sample != null;
        /// <summary>最近一次 <see cref="Reload"/> 时的样子。</summary>
        public TimetableState State { get; private set; } = new TimetableState();
        public DateTime Now => _sample?.Now ?? Host.Now;
        public DateTime Today => Now.Date;
        /// <summary>她现在等级能干的活。</summary>
        public IReadOnlyList<ActOption> Acts => _acts;

        public void Reload()
        {
            State = _sample?.Timetable ?? Host.Timetable?.Look() ?? new TimetableState();
            var (options, level) = _sample != null ? (_sample.Activities, int.MaxValue) : Host.AllActivities?.Invoke() ?? (new List<ActOption>(), 0);
            _acts = options.Where(o => o.LevelLimit <= level).OrderBy(o => Hobbies.Is(o.Name) ? 0 : 1).ThenByDescending(o => o.Kind).ToList();
        }

        /// <summary>改一下；返回为什么改不了，改成了是 null。改成以后各块自己会刷新（模块报一声）。</summary>
        public string? Change(Func<TimetableBook, string?> op) => IsSample ? null : Host.Timetable is { } t ? t.Change(op) : "日程未启动";

        public string? Undoable => IsSample ? null : Host.Timetable?.Undoable;
        public string? Worry(TimetableItem item, IEnumerable<TimetableItem> with, DateTime day) => IsSample ? null : Host.Timetable?.Worry(item, with, day);
        public string? Passes(IEnumerable<TimetableItem> items, DateTime day) => IsSample ? null : Host.Timetable?.Passes(items, day);

        /// <summary>这件活做多久；认不出是 null。</summary>
        public int? MinutesOf(TimetableItem i) => i.IsSay ? null : _acts.FirstOrDefault(o => o.Name == i.Do)?.Minutes;

        /// <summary>关着、停着的时候顶上那句；都正常是 null。</summary>
        public string? Halted => IsSample ? null
            : !Host.Settings.Timetable.Value.Enabled ? "「按日程行动」已关闭，请在「设置 → 她的生活 → 日程」里开启。"
            : Host.Timetable?.Paused == true ? "VPet 自己的日程表已开启，她的工作暂停，提醒照常。" : null;
    }

    /// <summary>时刻表里的一行、每一套的颜色、「刚才……撤销」。</summary>
    internal static class TimetableParts
    {
        private static readonly Brush[] Colors =
        {
            SettingsTheme.BlueGray, SettingsTheme.GrayGreen, SettingsTheme.GrayPink, SettingsTheme.GrayPurple, SettingsTheme.Solid(0xBC, 0xA0, 0x8C), SettingsTheme.PaleGold,
        };

        public static Brush ColorOf(TimetablePlan p) => Colors[Math.Abs(p.Color) % Colors.Length];

        /// <summary>「15:00 – 16:00」；提醒、认不出做多久的只写开头。</summary>
        public static string Hours(TimetableFace face, TimetableItem i) =>
            face.MinutesOf(i) is { } m && Timetable.Clock(i.At) is { } at ? $"{i.At} – {(at + TimeSpan.FromMinutes(m)).ToString(@"hh\:mm")}" : i.At;

        public static string What(TimetableItem i) => i.IsSay ? $"提醒你「{i.Say}」" : i.Do;

        /// <summary>一行：几点、做什么、走到哪了，右边几个能点的；要告诉他的写在下面。</summary>
        /// <param name="faint">这天不做的，淡一点。</param>
        public static FrameworkElement Row(TimetableFace face, TimetableItem item, string? state, bool done, string? worry, bool faint, params (string text, string tip, Action go)[] links)
        {
            var line = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, 1, 0, 0) };
            foreach (var (text, tip, go) in links) right.Children.Add(Link(text, tip, go));
            DockPanel.SetDock(right, Dock.Right);
            line.Children.Add(right);

            var time = SettingsTheme.Body(Hours(face, item), SettingsTheme.Faint);
            if (!faint) time.Follow(TextBlock.ForegroundProperty, nameof(PanelDress.Ink));
            time.Width = 112;
            time.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(time, Dock.Left);
            line.Children.Add(time);

            var box = new StackPanel();
            var what = SettingsTheme.Body(What(item), faint ? SettingsTheme.Faint : null);
            if (item.IsSay && item.Hers) what.Inlines.Add(new System.Windows.Documents.Run("　她自己的话") { FontSize = SettingsTheme.SmallSize, Foreground = SettingsTheme.SubText });
            if (state != null) what.Inlines.Add(new System.Windows.Documents.Run("　" + state) { FontSize = SettingsTheme.SmallSize, Foreground = done ? SettingsTheme.Ok : SettingsTheme.SubText });
            box.Children.Add(what);
            if (worry != null) box.Children.Add(Warn(worry));
            line.Children.Add(box);
            return line;
        }

        public static Button Link(string text, string? tip, Action go)
        {
            var b = SettingsTheme.LinkButton(text, SettingsTheme.SubText);
            b.Margin = new Thickness(12, 0, 0, 0);
            b.ToolTip = tip;
            b.Click += (_, _) => go();
            return b;
        }

        public static TextBlock Warn(string text)
        {
            var w = SettingsTheme.Small(text, SettingsTheme.Darken(SettingsTheme.PaleGold, 0.8));
            w.Margin = new Thickness(0, 2, 0, 2);
            return w;
        }

        /// <summary>「刚才：「休息」套到了 3 天　撤销」；没有能撤销的是 null。</summary>
        public static FrameworkElement? Undo(TimetableFace face)
        {
            if (face.Undoable is not string what) return null;
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            var b = SettingsTheme.GoLink("撤销");
            b.Margin = new Thickness(10, 0, 0, 0);
            b.Click += (_, _) => face.Host.Timetable?.Undo();
            DockPanel.SetDock(b, Dock.Right);
            row.Children.Add(b);
            row.Children.Add(SettingsTheme.Small("刚才：" + what));
            return row;
        }
    }

    /// <summary>加一条、改一条的那一行：几点，让她做什么或者提醒他什么。上面的列表怎么刷新，这行正在填的都不动。</summary>
    internal sealed class TimetableEditor : StackPanel
    {
        private readonly TimetableFace _face;
        private readonly Func<TimetablePlace> _place;
        private readonly string _title;
        private readonly TextBlock _head = SettingsTheme.Small("");
        private readonly TextBox _at = SettingsTheme.Input("09:00", 64), _say = SettingsTheme.Input("", 270);
        private readonly ContentControl _kind = new ContentControl { VerticalAlignment = VerticalAlignment.Center, Focusable = false };
        private readonly ComboBox _act = SettingsTheme.Choice();
        private readonly CheckBox _hers = new CheckBox { Content = "换成她自己的话", FontSize = SettingsTheme.SmallSize, Foreground = SettingsTheme.SubText, VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        private readonly Button _ok = SettingsTheme.Button("添加"), _cancel = SettingsTheme.LinkButton("取消");
        private readonly TextBlock _said = SettingsTheme.Small("");
        private TimetableItem? _old;
        private bool _isSay;

        /// <param name="place">加到哪儿：某一套里，还是只在某一天。</param>
        public TimetableEditor(TimetableFace face, string title, Func<TimetablePlace> place)
        {
            _face = face;
            _title = title;
            _place = place;
            Margin = new Thickness(0, 10, 0, 0);
            _at.ToolTip = "几点，例如 15:00";
            _say.MaxLength = TimetableBook.SayChars;
            _say.ToolTip = "到时间按原文提醒";
            _act.MinWidth = 210;
            _hers.ToolTip = "让她用自己的话说，每次消耗一次小请求";
            _ok.Click += (_, _) => Submit();
            _cancel.Click += (_, _) => Stop();
            foreach (var box in new[] { _at, _say }) box.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Submit(); };
            var row = new WrapPanel();
            foreach (var x in new FrameworkElement[] { _at, _kind, _act, _say, _hers, _ok, _cancel }) { x.Margin = new Thickness(0, 4, 8, 0); row.Children.Add(x); }
            Children.Add(_head);
            Children.Add(row);
            Children.Add(_said);
            FillActs();
            Stop();
        }

        /// <summary>正在改哪一条；在加新的是 null。</summary>
        public TimetableItem? Editing => _old;

        public void FillActs()
        {
            string? was = (_act.SelectedItem as ComboBoxItem)?.Tag as string;
            _act.Items.Clear();
            foreach (var o in _face.Acts) _act.Items.Add(new ComboBoxItem { Content = $"{o.Name}（{SelfCareLogic.KindName(o.Kind)}，{o.Minutes} 分钟）", Tag = o.Name });
            Pick(was);
        }

        private void Pick(string? act)
        {
            int at = _act.Items.OfType<ComboBoxItem>().ToList().FindIndex(x => (string)x.Tag == act);
            _act.SelectedIndex = at >= 0 ? at : _act.Items.Count > 0 ? 0 : -1;
        }

        /// <summary>还没填什么的时候，把钟点挪到合适的地方（选到今天：下一个整半点）。</summary>
        public void StartAt(DateTime at)
        {
            if (_old == null && _say.Text.Length == 0) _at.Text = Num.Format($"{at:HH:mm}");
        }

        /// <summary>改这一条。</summary>
        public void Edit(TimetableItem item, string title)
        {
            _old = item;
            _head.Text = title;
            _at.Text = item.At;
            _say.Text = item.Say;
            _hers.IsChecked = item.Hers;
            if (!item.IsSay) Pick(item.Do);
            Kind(item.IsSay);
            _ok.Content = "保存";
            _cancel.Visibility = Visibility.Visible;
            Tell("");
            _at.Focus();
            BringIntoView();
        }

        /// <summary>不改了，回到加新的。</summary>
        public void Stop()
        {
            bool was = _old != null;
            _old = null;
            _head.Text = _title;
            if (was) (_say.Text, _hers.IsChecked) = ("", false);
            Kind(_isSay);
            _ok.Content = "添加";
            _cancel.Visibility = Visibility.Collapsed;
            Tell("");
        }

        private void Kind(bool say)
        {
            _isSay = say;
            _kind.Content = SettingsTheme.Segments(new[] { "让她做", "提醒我" }, say ? 2 : 1, n => Kind(n == 2));
            _act.Visibility = say ? Visibility.Collapsed : Visibility.Visible;
            _say.Visibility = _hers.Visibility = say ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Tell(string text, bool bad = true)
        {
            _said.Text = text;
            _said.Foreground = bad ? SettingsTheme.Bad : SettingsTheme.SubText;
            _said.Margin = new Thickness(0, 4, 0, 0);
            _said.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Submit()
        {
            string act = (_act.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
            if (!_isSay && act.Length == 0) { Tell("现在没有可以选的活动"); return; }
            var item = _isSay ? new TimetableItem { At = _at.Text, Say = _say.Text, Hers = _hers.IsChecked == true } : new TimetableItem { At = _at.Text, Do = act };
            if (_face.Change(b => b.Put(_place(), item, _face.Now, _old)) is string no) { Tell(no); return; }
            if (_old != null) { Stop(); return; }
            Tell("");
            if (_isSay) { _say.Text = ""; return; }
            // 接着排下一件：钟点跳到这件做完的时候。过了零点就不跳，跳过去会排到当天凌晨
            if (_face.MinutesOf(item) is not { } m || Timetable.Clock(item.At) is not { } at) return;
            var end = at + TimeSpan.FromMinutes(m);
            if (end < TimeSpan.FromDays(1)) _at.Text = end.ToString(@"hh\:mm");
            else Tell("这天的日程已经排满。", bad: false);
        }
    }
}
