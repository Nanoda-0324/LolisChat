using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using LolisChat.Core;
using LolisChat.Features.Bond;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 主面板的「聊天」一栏（/1 打开）：看最近的对话（只读、可选中复制），底下能直接打字发给她。
    /// 每轮结束自动刷新并滚到底。顶上那一行是 <see cref="ChatHead"/>，一句句话是 <see cref="ChatRows"/>，打字的卡片是 <see cref="Composer"/>。
    /// </summary>
    internal sealed class ChatView : DockPanel, IPanelTab
    {
        private readonly LolisChatPlugin _host;
        private readonly PanelSample _sample;
        private readonly StackPanel _list = new StackPanel { Margin = new Thickness(22, 6, 22, 4) };
        private readonly ScrollViewer _scroll;
        private readonly ChatHead _head;
        private readonly Composer _composer;
        private readonly TextBox _input;
        private readonly PicPicker _faces;
        private readonly Action<TurnInfo> _onTurn;
        private System.Windows.Threading.DispatcherTimer _statusTimer;   // 顶上那一行 5 秒刷一次
        // 列表最底下一行「她在想…」：她在跑一轮（他发起的或主动搭话）时显示，工具换成「她在翻记忆…」这类
        private readonly TextBlock _typing = new TextBlock { FontSize = 12, Foreground = SettingsTheme.SubText, Margin = new Thickness(24, 0, 22, 10), Visibility = Visibility.Collapsed };
        private string _typingWhat;
        private int _dots;
        private readonly Action<int> _onStep;
        private readonly Action<ToolCall> _onTool;
        private readonly Action<LolisChat.Kernel.Journal.JournalEntry> _onNote;

        /// <summary>窗口拉宽了，对话照样在中间一栏，不会一行铺满整个屏幕；一句话最宽占这一栏的几成、最多多宽。</summary>
        private const double ColumnWidth = 900, BubbleShare = 0.7, BubbleWidth = 480;

        /// <param name="numbers">「开口欲」那一行上次摆着没有；keep：他摆出来、收起来时记下。</param>
        /// <param name="sample">截图用的样例（聊天、顶上的心气和委托都用它的，不订事件、不起定时器）；平时是 null。</param>
        public ChatView(LolisChatPlugin host, bool numbers = false, Action<bool> keep = null, PanelSample sample = null)
        {
            _host = host;
            _sample = sample;
            Background = Brushes.Transparent;   // 底由主面板刷（皮肤）
            TextElement.SetFontSize(this, 14);

            var talk = new StackPanel { MaxWidth = ColumnWidth, Children = { _list, _typing } };
            _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = talk, Background = Brushes.Transparent };
            _composer = new Composer("想和她说点什么…", host.WorkDir, Send) { MaxWidth = ColumnWidth };
            _input = _composer.Box;
            _faces = new PicPicker(host, _composer.AddKey(PicPicker.Icon, 21, "表情"), SendPic);
            _input.TextChanged += (_, __) => host.Pose?.Typed(_input.Text.Length > 0);   // 她在听他打字（只看有没有字）
            _head = new ChatHead(numbers, keep ?? (_ => { })) { MaxWidth = ColumnWidth };
            SetDock(_head, Dock.Top);
            Children.Add(_head);
            SetDock(_composer, Dock.Bottom);
            Children.Add(_composer);
            Children.Add(SoftEdge.Around(_scroll));

            _onTurn = _ => Dispatcher.InvokeAsync(() => { Typing(null); Refresh(); });
            _onStep = _ => Dispatcher.InvokeAsync(() => Typing("思考中"));
            _onTool = c => Dispatcher.InvokeAsync(() => Typing(ToolWord(c?.Name)));
            _onNote = e => { if (LolisChat.Features.Expression.ChatNotes.IsNote(e)) Dispatcher.InvokeAsync(Refresh); };
            if (sample == null)
            {
                host.Events.TurnCompleted += _onTurn;
                host.Agent.StepStarted += _onStep;
                host.Agent.ToolCallStarted += _onTool;
                if (host.Kernel != null) host.Kernel.Journal.Added += _onNote;
                _statusTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                _statusTimer.Tick += (_, __) => { RefreshStatus(); if (!_host.Agent.Busy) Typing(null); };
                _statusTimer.Start();
                _typingTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                _typingTimer.Tick += (_, __) => { _dots = (_dots + 1) % 4; _typing.Text = _typingWhat + new string('.', _dots == 0 ? 1 : _dots) ; };
            }
            RefreshStatus();
            Refresh();
        }

        /// <summary>切到这一栏：重读一遍、滚到底、光标放进输入框。</summary>
        public void Shown()
        {
            Refresh();
            RefreshStatus();
            Dispatcher.BeginInvoke(new Action(() => _input.Focus()), System.Windows.Threading.DispatcherPriority.Input);
        }

        public void Hidden()
        {
            _faces.Hide();
            _head.Today.Hide();
        }

        /// <summary>主面板关了：退订、停定时器。</summary>
        public void Detach()
        {
            _faces.Close();
            _head.Today.Hide();
            _host.Events.TurnCompleted -= _onTurn;
            _host.Agent.StepStarted -= _onStep;
            _host.Agent.ToolCallStarted -= _onTool;
            if (_host.Kernel != null) _host.Kernel.Journal.Added -= _onNote;
            _statusTimer?.Stop();
            _typingTimer?.Stop();
            _typingTimer = null;   // 关闭前排进界面线程的步骤通知，不能再启动旧窗口的计时器
        }

        private System.Windows.Threading.DispatcherTimer _typingTimer;

        /// <summary>「她在想…」：what = null 收起。自理那种后台轮不显示（不是在跟他说话）。</summary>
        private void Typing(string what)
        {
            string tag = _host.Agent.CurrentTag;
            bool background = tag != null && !tag.StartsWith("proactive");
            if (what == null || background || !_host.Settings.Bubble.Value.ChatChips)
            {
                _typingWhat = null;
                _typing.Visibility = Visibility.Collapsed;
                _typingTimer?.Stop();
                return;
            }
            bool wasHidden = _typing.Visibility != Visibility.Visible;
            _typingWhat = what;
            _typing.Text = what + "…";
            _typing.Visibility = Visibility.Visible;
            _typingTimer?.Start();
            if (wasHidden) _scroll.ScrollToEnd();
        }

        private static string ToolWord(string tool) => tool switch
        {
            "recall" => "查阅记忆",
            "remember" or "note_takeaway" or "quest_done" => "记录中",
            "read_file" or "list_directory" => "读取文件",
            "see_image" => "查看图片",
            "search_web" or "read_webpage" => "网络搜索",
            "draw_picture" => "准备作画",
            "open_workbench" => "转交工作台",
            "get_work_log" or "get_token_usage" => "查看记录",
            "control_pet" or "start_activity" or "stop_activity" => "执行操作",
            null => "思考中",
            _ => "处理中",
        };

        private void RefreshStatus()
        {
            if (_sample is { } x) { _head.Show(new ChatFace(x.Morale, x.MoraleLevel, null, x.Quests, x.Wish, x.Status), line: true); return; }
            var cfg = _host.Settings.Bubble.Value;
            string numbers = null;
            if (cfg.ChatNumbers)
            {
                try { numbers = _host.CompanionStatus?.Invoke() ?? "（主动搭话模块没在跑）"; } catch (Exception ex) { numbers = "（状态读取失败：" + ex.Message + "）"; }
            }
            var m = _host.Morale;
            bool mood = m != null && _host.ProactiveConfig.Morale.Enabled;
            string tip = !mood ? null : $"心气 {m.Value:0}" + (string.IsNullOrEmpty(m.Reason) ? "" : " · " + m.Reason)
                + (m.IsHurt ? "\n她低落着，不会自己好：夸她、道歉、摸摸抱抱、喂她、陪她玩，还差 " + m.ComfortsLeft(_host.ProactiveConfig.Morale) + " 下" : "") + (m.ContentNote() is string calm ? "\n" + calm : "");
            IReadOnlyList<TodayRow> quests = null;
            TodayRow wish = null;
            try { quests = _host.QuestsToday?.Invoke(); wish = _host.WishToday?.Invoke(); } catch (Exception ex) { Log.Write("今日委托、心愿没读到：" + ex.Message); }
            _head.Show(new ChatFace(mood ? m.Value : 0, mood ? m.Level : "", tip, quests, wish, numbers), cfg.ChatTopBar);
        }

        private void Send()
        {
            string t = _input.Text.Trim();
            if (t.Length == 0) return;
            _input.Clear();
            _shown.Add(new ChatLine { IsUser = true, Text = t, At = _host.Now });
            Draw();
            _host.TalkBox.Responded(t);
        }

        /// <summary>从表情里点了一张：单独发出去，输入框里打了一半的字留着。</summary>
        private void SendPic(Features.Expression.ChatPic pic)
        {
            _shown.Add(new ChatLine { IsUser = true, Text = "", Pic = pic.Name, At = _host.Now });
            Draw();
            _host.TalkBox.Chat(HisPic.Mark(pic.Name, pic.Use), source: LineSource.Pic);
            _input.Focus();
        }

        private List<ChatLine> _shown = new List<ChatLine>();   // 现在画着的，从上到下

        private void Refresh()
        {
            ChatLine[] lines;
            try
            {
                if (_sample != null) lines = _sample.Chat.ToArray();
                else
                {
                    var visible = ChatLog.Visible(_host.History.Messages);
                    bool chips = _host.Settings.Bubble.Value.ChatChips;   // 关了小事，选项对话里说的话照样在
                    lines = ChatLog.Merge(visible, Notes().Where(n => chips || n.IsTalk)).ToArray();
                }
            }
            catch (Exception ex) { Log.Write("聊天记录读取失败：" + ex.Message); return; }
            // 她还在说上一句时他又发的：还没进历史，接在后面显示
            var waiting = (_sample != null ? null : _host.TalkBox?.Waiting) ?? new List<string>();
            var last = lines.Where(l => l.IsUser).TakeLast(waiting.Count > 0 ? HisPic.Split(waiting[0]).Count() : 0).Select(l => (l.Text, l.Pic));
            if (waiting.Count > 0 && _host.TalkBox.SendingKept && HisPic.Split(waiting[0]).SequenceEqual(last)) waiting.RemoveAt(0);   // 正在回的那句已经进历史了
            _shown = lines.Concat(waiting.SelectMany(HisPic.Split).Select(t => new ChatLine { IsUser = true, Text = t.text, Pic = t.pic, At = _host.Now })).ToList();
            Draw();
        }

        /// <summary>整个重画，滚到底。话框上的装点看它在一组话（同一个人连着说的）里的哪个位置，所以来一句也重画。</summary>
        private void Draw()
        {
            _list.Children.Clear();
            var day = DateTime.MinValue;
            if (_shown.Count == 0) _list.Children.Add(ChatRows.Note("还没有聊天记录"));
            var dress = Wardrobe.Chat(_sample == null ? _host.Looks?.Worn(Features.Bond.LookKind.Chat) : _sample.ChatLook);
            var newest = _shown.LastOrDefault(l => !l.IsUser && l.IsSpoken);   // 她角上那枚只挂在最后一句上
            for (int i = 0; i < _shown.Count; i++)
            {
                var l = _shown[i];
                if (NewDay(l, day))   // 跨天时先写日期
                {
                    day = l.At.Date;
                    _list.Children.Add(ChatRows.Day(l.At));
                }
                bool Beside(int other) => other >= 0 && other < _shown.Count && _shown[other].IsSpoken && _shown[other].IsUser == l.IsUser;
                bool first = !Beside(i - 1) || NewDay(l, _shown[i - 1].At.Date), final = !Beside(i + 1) || NewDay(_shown[i + 1], l.At.Date);
                _list.Children.Add(Row(l, dress, TalkParts.Lines | (first ? TalkParts.Cap : 0) | (final ? TalkParts.Hang : 0) | ((l.IsUser ? first : l == newest) ? TalkParts.Mark : 0)));
            }
            _scroll.ScrollToEnd();
        }

        private static bool NewDay(ChatLine l, DateTime day) => l.At > DateTime.MinValue && l.At.Date != day.Date;

        /// <summary>事件簿里最近的小事（聊天记录要插的那些）。</summary>
        private List<ChatNote> Notes()
        {
            var journal = _host.Kernel?.Journal;
            if (journal == null) return new List<ChatNote>();
            return journal.Recent(LolisChat.Kernel.Journal.JournalBook.MemoryKeep, LolisChat.Features.Expression.ChatNotes.IsNote)
                .Select(LolisChat.Features.Expression.ChatNotes.ToChatNote).Where(n => n != null).ToList();
        }

        private FrameworkElement Row(ChatLine l, ChatDress dress, TalkParts parts)
        {
            string tip = l.At > DateTime.MinValue ? l.At.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture) : null;
            if (l.IsNote && _host.FindOutput(l.Image) is { } picture) return ChatRows.Painting(l.Text, picture, tip, () => MainPanel.OpenPainting(_host, picture));
            if (l.IsNote) return ChatRows.Note(l.Text, tip);
            if (l.IsLetter) return ChatRows.Letter(l.Text, Outfit.Paper, tip, () => MainPanel.Open(_host, MainPanel.Album));
            if (l.IsUser && l.Pic != null && _host.Pics != null) return ChatRows.Sent(l, _host.Pics.Frame(l.Pic, right: true));
            var bubble = ChatRows.Dress(ChatLook.Bubble(l.DisplayText, l.IsUser), l.IsUser, dress, parts);
            bubble.SetBinding(MaxWidthProperty, new System.Windows.Data.Binding(nameof(ActualWidth)) { Source = _list, Converter = Skin.Turned(w => Math.Clamp((double)w * BubbleShare, 160, BubbleWidth)) });
            return ChatRows.Said(l, bubble,
                above: dress?.Cap != null && !l.IsUser && (parts & TalkParts.Cap) != 0 ? 6 : 0, below: dress?.Hang != null && (parts & TalkParts.Hang) != 0 ? 6 : 0,
                pic: l.Pic != null ? _host.Pics?.Frame(l.Pic) : null, link: l.ToLooks ? LooksLink() : null);
        }

        /// <summary>她说新装扮到手的那句下面：「去小铺看看 ›」，点了到小铺的「已拥有」（小铺关着是回忆册）。</summary>
        private Button LooksLink()
        {
            var link = SettingsTheme.GoLink(MainPanel.LooksLink(_host) + " ›", 12);
            link.Click += (_, _) => { if (_sample == null) MainPanel.OpenLooks(_host); };
            return link;
        }
    }
}
