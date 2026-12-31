using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Features.Expression;
using LolisChat.Features.Life;
using LolisChat.Kernel.Journal;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 回忆册顶上的「那天」：翻出一个有记录的旧日子（至少三天前），把那天的事缩成一张卡——聊了几句、她干了哪些活、应援、天气、心气区间、
    /// 那天的画（缩略图）和笔记、纸条、贴纸、日记开头。「再翻一天」随机换一天，「选一天」在日历上点（有记录的日子加粗）。
    /// 翻到哪天记在这张卡上：回忆册切月份、点 ♥ 重画整页时不变，只有点这两个才换。
    /// 有记录的日子 = 回忆册里的东西那天 + 事件簿时间线上有东西的那天；事件簿第一次全读一遍，之后每次只补最近两天。
    /// </summary>
    internal sealed class ThatDayCard
    {
        private readonly LolisChatPlugin _host;
        private readonly PanelSample _sample;
        private readonly Random _rng = new Random();
        private readonly ContentControl _holder = new ContentControl { Focusable = false, Margin = new Thickness(0, 10, 0, 0) };
        private readonly HashSet<DateTime> _journalDays = new HashSet<DateTime>();
        private bool _journalScanned;
        private IReadOnlyList<AlbumItem> _items = Array.Empty<AlbumItem>();
        private HashSet<DateTime> _days = new HashSet<DateTime>();
        private readonly Button _pick;

        /// <summary>现在翻到的那天；一天都没有是 null。</summary>
        public DateTime? Day { get; private set; }

        public Border Root { get; }

        public ThatDayCard(LolisChatPlugin host, PanelSample sample)
        {
            _host = host;
            _sample = sample;
            var again = SettingsTheme.LinkButton("再翻一天");
            again.Click += (_, __) => { Day = Album.PickDay(_days, Today, _rng, not: Day); Show(); };
            _pick = SettingsTheme.LinkButton("选一天 ▾");
            _pick.Margin = new Thickness(0, 0, 14, 0);
            _pick.Click += (_, __) => OpenCalendar();
            var right = new StackPanel { Orientation = Orientation.Horizontal, Children = { _pick, again } };
            var head = new DockPanel();
            DockPanel.SetDock(right, Dock.Right);
            head.Children.Add(right);
            head.Children.Add(new TextBlock { Text = "那天", FontSize = SettingsTheme.BodySize + 1.5, FontWeight = FontWeights.SemiBold, Foreground = SettingsTheme.Text });
            Root = SettingsTheme.Card(new StackPanel { Children = { head, _holder } });
        }

        private DateTime Today => DayTimeline.DayOf(_host.Now);

        /// <summary>回忆册重读时调：换上新的东西和有记录的日子；翻到的那天不变（还没翻过、那天没记录了才重新翻）。</summary>
        public void Update(IReadOnlyList<AlbumItem> items)
        {
            _items = items ?? Array.Empty<AlbumItem>();
            ScanJournal();
            _days = new HashSet<DateTime>(Album.Days(_items, DayTimeline.DayOf).Concat(_journalDays));
            if (Day == null || !_days.Contains(Day.Value)) Day = Album.PickDay(_days, Today, _rng);
            Show();
        }

        private void ScanJournal()
        {
            var journal = _host.Kernel?.Journal;
            if (_sample != null)
            {
                foreach (var d in DayTimeline.Days(_sample.Journal)) _journalDays.Add(d);
                return;
            }
            if (journal == null) return;
            try
            {
                DateTime from;
                if (_journalScanned) from = DayTimeline.Bounds(Today.AddDays(-2)).from;
                else
                {
                    // 事件簿按月一个文件（2026-12.jsonl）：从最早那个月读起
                    var months = Directory.Exists(journal.Directory)
                        ? Directory.EnumerateFiles(journal.Directory, "*.jsonl")
                            .Select(f => DateTime.TryParseExact(Path.GetFileNameWithoutExtension(f), "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var m) ? m : (DateTime?)null)
                            .Where(m => m != null).Select(m => m.Value).ToList()
                        : new List<DateTime>();
                    from = months.Count > 0 ? months.Min() : Today;
                }
                foreach (var d in DayTimeline.Days(journal.Read(from, DayTimeline.Bounds(Today).to))) _journalDays.Add(d);
                _journalScanned = true;
            }
            catch (Exception ex) { Log.Write("回忆册：读事件簿里的日子失败 " + ex.Message); }
        }

        // ---------------- 日历 ----------------

        private void OpenCalendar()
        {
            var today = Today;
            var first = _days.Count > 0 ? _days.Min() : today;
            var cal = new System.Windows.Controls.Calendar
            {
                DisplayDateStart = first, DisplayDateEnd = today, SelectedDate = Day, DisplayDate = Day ?? today,
                FirstDayOfWeek = DayOfWeek.Monday, IsTodayHighlighted = false,
            };
            // 有记录的日子加粗、深一点，没记录的淡一点（日历的格子绑的是那天的日期）
            var style = new Style(typeof(CalendarDayButton));
            style.Setters.Add(new Setter(Control.FontWeightProperty, new Binding { Converter = new DayMark(_days, FontWeights.SemiBold, FontWeights.Normal) }));
            style.Setters.Add(new Setter(Control.ForegroundProperty, new Binding { Converter = new DayMark(_days, SettingsTheme.Text, SettingsTheme.Faint) }));
            cal.CalendarDayButtonStyle = style;
            var tip = SettingsTheme.Small("加粗的日子有记录", SettingsTheme.Faint);
            tip.Margin = new Thickness(4, 4, 0, 0);
            var popup = new Popup
            {
                PlacementTarget = _pick, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true,
                Child = new Border
                {
                    Background = SettingsTheme.CardBg, BorderBrush = SettingsTheme.CardBorder, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(8), Child = new StackPanel { Children = { cal, tip } },
                },
            };
            // 日历在弹出框里会一直抓着鼠标，点完日期还得再点一下别处才松开：抬起时放掉
            cal.PreviewMouseUp += (_, __) => { if (Mouse.Captured is CalendarItem) Mouse.Capture(null); };
            cal.SelectedDatesChanged += (_, __) =>
            {
                if (cal.SelectedDate is not DateTime d) return;
                popup.IsOpen = false;
                Day = d.Date;
                Show();
            };
            popup.IsOpen = true;
        }

        /// <summary>日历格子：有记录的日子用一个值，没有的用另一个。</summary>
        private sealed class DayMark : IValueConverter
        {
            private readonly HashSet<DateTime> _days;
            private readonly object _yes, _no;
            public DayMark(HashSet<DateTime> days, object yes, object no) { _days = days; _yes = yes; _no = no; }
            public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is DateTime d && _days.Contains(d.Date) ? _yes : _no;
            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
        }

        // ---------------- 那天的缩略 ----------------

        /// <summary>笔记、纸条、贴纸最多列几行。</summary>
        private const int MostThings = 6;

        private void Show()
        {
            if (Day is not DateTime day) { _holder.Content = SettingsTheme.Small("还没有可以查看的日子。", SettingsTheme.Faint); return; }
            try { _holder.Content = Digest(day); }
            catch (Exception ex)
            {
                Log.Write("回忆册：那天没摆出来 " + ex.Message);
                _holder.Content = SettingsTheme.Small("这一天的内容无法显示，请查看日志。", SettingsTheme.Faint);
            }
        }

        private FrameworkElement Digest(DateTime day)
        {
            var panel = new StackPanel();
            int ago = Math.Max(0, (Today - day).Days);
            var when = new DockPanel();
            var open = SettingsTheme.GoLink("看那天的时间线 ›");
            open.Click += (_, __) => MainPanel.OpenDay(_host, day);
            DockPanel.SetDock(open, Dock.Right);
            if (_sample == null) when.Children.Add(open);
            var date = SettingsTheme.Body(PanelParts.DayLabel(day) + " · " + (ago == 0 ? "今天" : ago == 1 ? "昨天" : $"{ago} 天前"));
            date.FontWeight = FontWeights.SemiBold;
            when.Children.Add(date);
            panel.Children.Add(when);

            var (from, to) = DayTimeline.Bounds(day);
            IReadOnlyList<JournalEntry> entries = _sample != null ? _sample.Journal.Where(e => e.At >= from && e.At < to).ToList()
                : _host.Kernel?.Journal.Read(from, to) ?? (IReadOnlyList<JournalEntry>)Array.Empty<JournalEntry>();
            var items = DayTimeline.Build(entries);
            var sum = DayTimeline.Summarize(items);
            int chats = ChatCount(from, to);

            // 一行数（只写不是 0 的）
            var counts = new List<string>();
            void Count(int n, string what) { if (n > 0) counts.Add(what.Replace("#", n.ToString(CultureInfo.InvariantCulture))); }
            Count(chats, "你说了 # 句");
            Count(sum.Talks, "她主动搭话 # 次");
            Count(sum.Mutters, "自言自语 # 句");
            Count(sum.Paintings, "画了 # 张");
            Count(sum.Research, "笔记 # 篇");
            Count(sum.QuestsDone, "委托完成 # 个");
            Count(sum.QuestsMissed, "过期 # 个");
            Count(sum.Pages, "翻书 # 次");
            var digest = DayTimeline.Digest(entries);
            if (digest.MusicSessions > 0) counts.Add(Num.Format($"跟着音乐应援 {digest.MusicSessions} 场（{digest.MusicMinutes:0} 分钟）"));
            if (counts.Count > 0) Add(panel, SettingsTheme.Small(string.Join(" · ", counts)), 4);
            var done = digest.Activities;
            if (done.Count > 0) Add(panel, SettingsTheme.Small("做了：" + string.Join("、", done.Take(8)) + (done.Count > 8 ? $" 等 {done.Count} 件" : "")), 2);
            if (digest.Weather != null) Add(panel, SettingsTheme.Small("天气：" + digest.Weather, SettingsTheme.SubText), 2);
            var range = _sample != null ? null : SafeRange(day);
            var mood = DayParts.MoraleLine(range, _host.Morale?.Style ?? MoraleStyle.Persona, sum);
            if (mood != null) Add(panel, mood, 4);

            // 那天的东西：画排一排缩略图，别的一样一行
            var things = Album.OnDay(_items, day, DayTimeline.DayOf);
            var paintings = things.Where(i => i.Kind == AlbumKind.Painting && i.File != null).ToList();
            if (paintings.Count > 0)
            {
                var wall = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
                foreach (var p in paintings.Take(6))
                {
                    var t = PanelParts.Thumb(p.File, 96, 96, p.Title);
                    t.Margin = new Thickness(0, 0, 8, 8);
                    wall.Children.Add(t);
                }
                panel.Children.Add(wall);
            }
            var rest = things.Where(i => i.Kind != AlbumKind.Painting).ToList();
            foreach (var it in rest.Take(MostThings)) Add(panel, Thing(it), 4);
            if (rest.Count > MostThings) Add(panel, SettingsTheme.Small($"还有 {rest.Count - MostThings} 件", SettingsTheme.Faint), 4);
            string diary = Diary(day);
            if (diary != null) Add(panel, SettingsTheme.Small("日记：" + Txt.Brief(diary, 90), SettingsTheme.SubText), 8);
            if (panel.Children.Count == 1) Add(panel, SettingsTheme.Small("这一天没有记录。", SettingsTheme.Faint), 4);
            return panel;
        }

        private static void Add(Panel panel, FrameworkElement e, double top)
        {
            e.Margin = new Thickness(0, top, 0, 0);
            panel.Children.Add(e);
        }

        private FrameworkElement Thing(AlbumItem it)
        {
            string text = it.Kind switch
            {
                AlbumKind.Research => (it.Light ? Hobbies.Jot : "研究笔记") + " · " + it.Title,
                AlbumKind.Note => "小纸条 · 「" + Txt.Brief(it.Text ?? it.Title, 40) + "」",
                AlbumKind.Sticker => "贴纸 · " + it.Title + (string.IsNullOrWhiteSpace(it.Text) ? "" : "「" + Txt.Brief(it.Text, 30) + "」"),
                AlbumKind.Travel => "游记 · " + it.Title,
                _ => it.Title,
            };
            if (it.File == null || (it.Kind != AlbumKind.Research && it.Kind != AlbumKind.Travel)) return SettingsTheme.Small(text, SettingsTheme.Text);
            var link = SettingsTheme.LinkButton(text + " ▸", SettingsTheme.Text);
            link.HorizontalAlignment = HorizontalAlignment.Left;
            string file = it.File;
            link.Click += (_, __) => PanelParts.Open(file);
            return link;
        }

        private MoraleRange SafeRange(DateTime day)
        {
            try { return _host.MoraleRangeOf?.Invoke(day); }
            catch { return null; }
        }

        private int ChatCount(DateTime from, DateTime to) => _sample != null ? 0 : _host.Said(from, to);

        /// <summary>那天的日记正文（去掉「日记：」前缀）；没写返回 null。</summary>
        private string Diary(DateTime day)
        {
            try
            {
                string text;
                if (_sample != null) text = day == _sample.Day ? _sample.Diary : null;
                else text = _host.Memory.Live.Where(e => e.Type == "diary" && e.Timestamp.Date == day.Date).OrderByDescending(e => e.Timestamp).FirstOrDefault()?.Content;
                if (string.IsNullOrWhiteSpace(text)) return null;
                int colon = text.IndexOf("日记：", StringComparison.Ordinal);
                if (colon >= 0 && colon < 12) text = text.Substring(colon + 3);
                return text.Trim().Replace("\r", "").Replace('\n', ' ');
            }
            catch { return null; }
        }
    }
}
