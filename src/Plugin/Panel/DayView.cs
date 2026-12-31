using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Features.Expression;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 主面板的「她的一天」一栏：某一天她做了什么——顶上一排数（聊了几句、主动找你几次、画了几张……），那天的日记，
    /// 再往下是一条时间线（事件簿里的记录，<see cref="DayTimeline"/> 排的）。左右箭头翻前一天、后一天。
    /// 一天从早上 4 点算起（凌晨还在聊的算前一天）。每次切过来回到今天。
    /// </summary>
    internal sealed class DayView : Grid, IPanelTab
    {
        private readonly LolisChatPlugin _host;
        private readonly StackPanel _content = new StackPanel { Margin = new Thickness(26, 20, 28, 40), MaxWidth = 860 };
        private readonly ScrollViewer _scroll;
        private DateTime _day;
        private readonly PanelSample _sample;

        /// <param name="sample">截图用的样例（那一天、事件、日记都用它的）；平时是 null。</param>
        public DayView(LolisChatPlugin host, PanelSample sample = null)
        {
            _host = host;
            _sample = sample;
            _day = sample?.Day ?? DayTimeline.DayOf(host.Now);
            Background = System.Windows.Media.Brushes.Transparent;   // 底由主面板刷（皮肤）
            System.Windows.Documents.TextElement.SetFontFamily(this, SettingsTheme.Font);
            _scroll = new ScrollViewer { Content = _content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            Children.Add(_scroll);
        }

        /// <summary>整页内容（渲染预览用）。</summary>
        public FrameworkElement PageContent => _content;

        /// <summary>当前这一天时间线上有几件事（自检用）。</summary>
        public int ItemCount { get; private set; }

        public void Shown()
        {
            _day = _sample?.Day ?? DayTimeline.DayOf(_host.Now);   // 切到这一栏回到今天（样例停在样例那天）
            Render();
        }

        public void Detach() { }

        /// <summary>翻到某一天（不能翻到今天以后）。</summary>
        public void ShowDay(DateTime day)
        {
            var today = DayTimeline.DayOf(_host.Now);
            _day = day.Date > today ? today : day.Date;
            Render();
        }

        private void Go(int days)
        {
            var next = _day.AddDays(days);
            if (next > DayTimeline.DayOf(_host.Now)) return;
            _day = next;
            Render();
        }

        private void Render()
        {
            _content.Children.Clear();
            var today = DayTimeline.DayOf(_host.Now);
            var (from, to) = DayTimeline.Bounds(_day);
            IReadOnlyList<LolisChat.Kernel.Journal.JournalEntry> entries;
            try { entries = (IReadOnlyList<LolisChat.Kernel.Journal.JournalEntry>)_sample?.Journal ?? _host.Kernel?.Journal.Read(from, to) ?? Array.Empty<LolisChat.Kernel.Journal.JournalEntry>(); }
            catch (Exception ex) { Log.Write("她的一天：读事件簿失败 " + ex.Message); entries = Array.Empty<LolisChat.Kernel.Journal.JournalEntry>(); }
            var items = DayTimeline.Build(entries);
            ItemCount = items.Count;
            var sum = DayTimeline.Summarize(items);

            // 标题行：她的一天　‹ 12-15 周二 ›　回到今天
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, SettingsTheme.Gap) };
            var nav = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var prev = SettingsTheme.LinkButton("‹ 前一天", SettingsTheme.SubText, SettingsTheme.BodySize);
            prev.Click += (_, __) => Go(-1);
            var label = new TextBlock { Text = PanelParts.DayLabel(_day) + (_day == today ? "（今天）" : _day == today.AddDays(-1) ? "（昨天）" : ""), FontSize = SettingsTheme.BodySize + 0.5, Foreground = SettingsTheme.Text, Margin = new Thickness(14, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
            nav.Children.Add(prev);
            nav.Children.Add(label);
            if (_day < today)
            {
                var next = SettingsTheme.LinkButton("后一天 ›", SettingsTheme.SubText, SettingsTheme.BodySize);
                next.Click += (_, __) => Go(1);
                nav.Children.Add(next);
                var back = SettingsTheme.GoLink("回到今天", SettingsTheme.BodySize);
                back.Margin = new Thickness(16, 0, 0, 0);
                back.Click += (_, __) => { _day = today; Render(); };
                nav.Children.Add(back);
            }
            DockPanel.SetDock(nav, Dock.Right);
            head.Children.Add(nav);
            var title = SettingsTheme.Title("她的一天");
            title.Margin = new Thickness(2, 0, 0, 0);
            head.Children.Add(title);
            _content.Children.Add(head);

            int chats = ChatCount(from, to);
            var range = RangeOf(_day);
            if (sum.Empty && chats == 0 && range == null)
            {
                _content.Children.Add(PanelParts.Card(null, null, SettingsTheme.Body(_day == today ? "今天还没有记录。" : "这一天没有记录。", SettingsTheme.SubText)));
                _content.Children.Add(Morale30(today));
                AddDiary();
                return;
            }
            _content.Children.Add(Summary(sum, chats, range, DayTimeline.Quests(entries)));
            _content.Children.Add(Morale30(today));
            AddDiary();
            if (items.Count > 0) _content.Children.Add(PanelParts.Card("时间线", "一天从凌晨 4 点算起，聊天内容请在「聊天」里查看。", Timeline(items)));
        }

        /// <summary>近 30 天的心气：不管在看哪天，都从今天往前数。</summary>
        private FrameworkElement Morale30(DateTime today) => MoraleChart.Card(RangeOf, _sample?.Day ?? today, _day, _host.Morale?.Style ?? MoraleStyle.Persona, ShowDay);

        /// <summary>他这一天跟她说了几句（聊天记录里他说的那些）。</summary>
        private int ChatCount(DateTime from, DateTime to) => _sample?.Chats ?? _host.Said(from, to);

        /// <summary>这一天的心气区间（样例：按样例的心气编一段）。</summary>
        private MoraleRange RangeOf(DateTime day)
        {
            if (_sample != null) return _sample.RangeOf(day);
            try { return _host.MoraleRangeOf?.Invoke(day); }
            catch (Exception ex) { Log.Write("她的一天：读心气区间失败 " + ex.Message); return null; }
        }

        /// <summary>顶上一排数：每个数下面一行小字；再下面心气区间、委托（带「详情」）。</summary>
        private FrameworkElement Summary(DaySummary s, int chats, LolisChat.Features.Companion.MoraleRange range, IReadOnlyList<DayQuest> quests)
        {
            var row = new WrapPanel();
            void Tile(int n, string what, Brush accent)
            {
                var box = new StackPanel { Margin = new Thickness(0, 0, 30, 6), MinWidth = 64 };
                box.Children.Add(new TextBlock { Text = n.ToString(), FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = n == 0 ? SettingsTheme.Faint : SettingsTheme.Darken(accent, 0.8) });
                box.Children.Add(SettingsTheme.Small(what));
                row.Children.Add(box);
            }
            Tile(chats, "你说了几句", SettingsTheme.BlueGray);
            Tile(s.Talks, "她主动搭话", SettingsTheme.BlueGray);
            Tile(s.Mutters, "自言自语", SettingsTheme.GrayPurple);
            Tile(s.Paintings, "画", SettingsTheme.GrayPink);
            Tile(s.Research, "笔记", SettingsTheme.GrayGreen);
            Tile(s.QuestsDone, "委托完成", SettingsTheme.PaleGold);
            if (s.Activities > 0) Tile(s.Activities, "完成的活动", SettingsTheme.GrayGreen);
            if (s.Pages > 0) Tile(s.Pages, "翻书", SettingsTheme.GrayGreen);
            var panel = new StackPanel();
            panel.Children.Add(row);
            var mood = DayParts.MoraleLine(range, _host.Morale?.Style ?? LolisChat.Features.Companion.MoraleStyle.Persona, s);
            if (mood != null)
            {
                mood.Margin = new Thickness(0, 4, 0, 0);
                panel.Children.Add(mood);
            }
            if (quests.Count > 0 || s.QuestsMissed > 0) panel.Children.Add(QuestLine(s, quests));
            return PanelParts.Card(null, null, panel);
        }

        /// <summary>「委托完成 2 个 · 过期 1 个　详情」：点「详情」在下面展开完成了什么、错过了什么。</summary>
        private static FrameworkElement QuestLine(DaySummary s, IReadOnlyList<DayQuest> quests)
        {
            int done = quests.Count(q => q.Done), missed = quests.Count(q => !q.Done);
            if (quests.Count == 0) missed = s.QuestsMissed;   // 事件簿里没有委托那两种记录的老日子：只有聊天小标签数出来的
            var box = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            var text = SettingsTheme.Small(missed > 0 ? (done > 0 ? $"委托完成 {done} 个 · 过期的委托 {missed} 个" : $"过期的委托 {missed} 个") : $"委托完成 {done} 个");
            text.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(text);
            box.Children.Add(head);
            if (quests.Count == 0) return box;
            var more = SettingsTheme.GoLink("详情 ▾");
            more.Margin = new Thickness(12, 0, 0, 0);
            head.Children.Add(more);
            FrameworkElement details = null;
            more.Click += (_, __) =>
            {
                if (details == null) { details = DayParts.QuestDetails(quests); box.Children.Add(details); more.Content = "收起 ▴"; return; }
                bool open = details.Visibility == Visibility.Visible;
                details.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
                more.Content = open ? "详情 ▾" : "收起 ▴";
            };
            return box;
        }

        /// <summary>那天的日记（她第二天补写的；还没写就不显示）。</summary>
        private void AddDiary()
        {
            try
            {
                string text = _sample?.Diary;
                if (_sample == null)
                {
                    var diary = _host.Memory.Live.Where(e => e.Type == "diary" && e.Timestamp.Date == _day.Date).OrderByDescending(e => e.Timestamp).FirstOrDefault();
                    if (diary == null) return;
                    text = diary.Content ?? "";
                }
                int colon = text.IndexOf("日记：", StringComparison.Ordinal);
                if (colon >= 0 && colon < 12) text = text.Substring(colon + 3);
                _content.Children.Add(PanelParts.Card("她的日记", null, SettingsTheme.Body(text.Trim())));
            }
            catch (Exception ex) { Log.Write("日记失败：她的一天读取失败 " + ex.Message); }
        }

        private FrameworkElement Timeline(IReadOnlyList<DayItem> items)
        {
            var list = new StackPanel();
            foreach (var it in items)
            {
                var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var time = SettingsTheme.Small(it.At.ToString("HH:mm", CultureInfo.InvariantCulture), SettingsTheme.Faint);
                time.Margin = new Thickness(0, 2, 0, 0);
                g.Children.Add(time);
                var dot = PanelParts.Dot(Color(it.Kind));
                Grid.SetColumn(dot, 1);
                g.Children.Add(dot);
                var body = new StackPanel();
                body.Children.Add(Line(it));
                if (_host.FindOutput(it.Image) is { } picture)
                {
                    var thumb = PanelParts.Thumb(picture, 120, 120, it.Text);
                    thumb.HorizontalAlignment = HorizontalAlignment.Left;
                    thumb.Margin = new Thickness(0, 6, 0, 4);
                    body.Children.Add(thumb);
                }
                Grid.SetColumn(body, 2);
                g.Children.Add(body);
                list.Children.Add(g);
            }
            return list;
        }

        private static FrameworkElement Line(DayItem it)
        {
            switch (it.Kind)
            {
                case DayKind.Talk:
                case DayKind.Mutter:
                {
                    var t = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = SettingsTheme.BodySize, Foreground = SettingsTheme.Text };
                    t.Inlines.Add(new System.Windows.Documents.Run(it.Kind == DayKind.Talk ? "主动搭话　" : "自言自语　") { FontSize = SettingsTheme.SmallSize, Foreground = SettingsTheme.SubText });
                    t.Inlines.Add(new System.Windows.Documents.Run("「" + it.Text + "」"));
                    return t;
                }
                case DayKind.VPet:
                    return SettingsTheme.Small("VPet · " + it.Text, SettingsTheme.Faint);
                case DayKind.Mood:
                    return SettingsTheme.Body(it.Text, SettingsTheme.Darken(SettingsTheme.GrayPurple, 0.75));
                default:
                    return SettingsTheme.Body(it.Text);
            }
        }

        private static Brush Color(DayKind k) => k switch
        {
            DayKind.Talk => SettingsTheme.BlueGray,
            DayKind.Mutter => SettingsTheme.GrayPurple,
            DayKind.Mood => SettingsTheme.GrayPurple,
            DayKind.Life => SettingsTheme.GrayGreen,
            DayKind.Research => SettingsTheme.GrayGreen,
            DayKind.Paint => SettingsTheme.GrayPink,
            DayKind.Up => SettingsTheme.PaleGold,
            DayKind.Milestone => SettingsTheme.PaleGold,
            _ => SettingsTheme.Faint,
        };
    }
}
