using System;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LolisChat.Features.Bond;
using LolisChat.Features.Expression;
using LolisChat.Features.Life;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 主面板的「回忆册」一栏（心愿簿升级成的）：研究笔记、写给你的小纸条、一起完成的委托贴纸、攒贴纸解锁的小约定、里程碑放在一处，
    /// 可以按月翻；顶上「那天」翻出一个有记录的旧日子，缩成一张卡（<see cref="ThatDayCard"/>）。笔记从文件夹里认（<see cref="Album"/>），别的来自心愿簿；她的画在「相册」里翻（<see cref="PhotosView"/>）。
    /// 每次切过来重读一遍。
    /// </summary>
    internal sealed class AlbumView : Grid, IPanelTab
    {
        private readonly LolisChatPlugin _host;
        private readonly QuestBook _demoBook;
        private readonly PanelSample _sample;
        private readonly StackPanel _content = new StackPanel { Margin = new Thickness(26, 20, 28, 40), MaxWidth = 860 };
        private readonly ScrollViewer _scroll;
        private readonly ThatDayCard _thatDay;
        private List<AlbumItem> _items = new List<AlbumItem>();
        private QuestBook _book;
        private DateTime? _month;
        private bool _allNotes;
        private bool _allTravel;

        /// <param name="demoBook">渲染预览用的样例心愿簿（只在内存里）；平时是 null，用她真的那本。</param>
        /// <param name="sample">截图用的整套样例（画、笔记、歌、熟练度、心愿簿都用它的）；平时是 null。</param>
        public AlbumView(LolisChatPlugin host, QuestBook demoBook = null, PanelSample sample = null)
        {
            _host = host;
            _demoBook = demoBook;
            _sample = sample;
            Background = System.Windows.Media.Brushes.Transparent;   // 底由主面板刷（皮肤）
            System.Windows.Documents.TextElement.SetFontFamily(this, SettingsTheme.Font);
            _scroll = new ScrollViewer { Content = _content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            Children.Add(_scroll);
            _thatDay = new ThatDayCard(host, sample);
        }

        /// <summary>整页内容（渲染预览用）。</summary>
        public FrameworkElement PageContent => _content;

        public int ItemCount => _items.Count;

        public void Shown()
        {
            Outfit.Changed -= Repaper;
            Outfit.Changed += Repaper;
            Reload();
        }

        public void Detach() => Outfit.Changed -= Repaper;

        /// <summary>换了贴纸样式、皮肤：贴纸和纸条当场换纸；没开着这一栏就等下次翻过来。</summary>
        private void Repaper() { if (IsVisible) Render(); }

        private void Reload()
        {
            _book = _sample?.Book ?? _demoBook ?? _host.Quests;
            var items = AlbumSources.Gather(_host, _sample, _book);
            _items = items;
            if (_month != null && !Monthly.Any(i => i.At.Year == _month.Value.Year && i.At.Month == _month.Value.Month)) _month = null;
            _thatDay.Update(_items);
            Render();
        }

        private bool InMonth(DateTime t) => _month == null || (t.Year == _month.Value.Year && t.Month == _month.Value.Month);

        private void Render()
        {
            _content.Children.Clear();
            _content.Children.Add(SettingsTheme.Title("回忆册"));
            int Count(AlbumKind k) => _items.Count(i => i.Kind == k);
            var stats = SettingsTheme.Small($"画 {Count(AlbumKind.Painting)} 张 · 笔记 {Count(AlbumKind.Research)} 篇 · 小纸条 {Count(AlbumKind.Note)} 张 · 贴纸 {Count(AlbumKind.Sticker)} 枚 · 小约定 {Count(AlbumKind.Unlock)} 个");
            if (Count(AlbumKind.Travel) > 0) stats.Text += $" · 游记 {Count(AlbumKind.Travel)} 篇";
            if (Count(AlbumKind.Recap) > 0) stats.Text += $" · 回顾 {Count(AlbumKind.Recap)} 篇";
            stats.Margin = new Thickness(2, -6, 0, 14);
            _content.Children.Add(stats);

            var growth = _sample != null ? _sample.Growth : _host.Growth?.Invoke();   // 设置里关着是 null：照旧只有「熟练度」那张小卡
            if (_month == null) { AddMilestones(); AddLooks(); AddGrowth(growth); }   // 一件作品都没有的时候也看得到「认识 7 天」、攒贴纸能换什么
            if (_items.Count == 0)
            {
                _content.Children.Add(PanelParts.Card(null, null, SettingsTheme.Body("还是空的。她的画、笔记和小纸条都会收在这里。", SettingsTheme.SubText)));
                return;
            }
            _content.Children.Add(_thatDay.Root);   // 翻到的那天记在卡上：切月份、点 ♥ 重画整页时不变
            _content.Children.Add(MonthChips());
            AddRecaps();
            if (growth == null) AddSkills();
            AddPaintings();
            AddResearch();
            AddTravel();
            AddNotes();
            AddStickers();
            AddUnlocks();
            AddSongs();
        }

        /// <summary>我们听过的歌：一起听得最多的几首（他在、歌真的在放时记的）。</summary>
        private void AddSongs()
        {
            var songs = (_sample?.Songs ?? _host.TopSongs?.Invoke(12) ?? new List<SongEntry>()).Where(s => InMonth(s.LastAt)).ToList();
            if (songs.Count == 0) return;
            var rows = new StackPanel();
            foreach (var s in songs)
            {
                var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                var meta = SettingsTheme.Small($"{SongBook.Duration(s.Minutes)} · {s.Times} 回 · 最近 {s.LastAt:MM-dd}", SettingsTheme.Faint);
                meta.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(meta, Dock.Right);
                row.Children.Add(meta);
                row.Children.Add(SettingsTheme.Body("《" + s.Title + "》"));
                rows.Children.Add(row);
            }
            _content.Children.Add(PanelParts.Card("我们听过的歌", "你在电脑前、歌真的在放的时候记的；同一首听过好几回，她偶尔会聊两句。", rows));
        }

        // ---------------- 按月 ----------------

        /// <summary>能按月翻的东西（她的画在相册里翻，只有画的月份不列）。</summary>
        private IEnumerable<AlbumItem> Monthly => _items.Where(i => i.Kind != AlbumKind.Painting);

        private FrameworkElement MonthChips() =>
            PanelParts.MonthChips(Album.ByMonth(Monthly).Select(m => m.month).ToList(), _month, _host.Now, m => { _month = m; Render(); });

        // ---------------- 各块 ----------------

        /// <summary>里程碑：你们之间的（认识多久、一起听了多少歌……）一行，小委托的一行。按月翻时不放：它们不属于哪个月。</summary>
        private void AddMilestones()
        {
            var rows = new StackPanel();
            void Row(string name, string note, IEnumerable<Milestone> list)
            {
                var badges = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
                foreach (var m in list) badges.Children.Add(QuestBookParts.Badge(m));
                if (badges.Children.Count == 0) return;
                var head = SettingsTheme.Small(note == null ? name : name + "　" + note, SettingsTheme.SubText);
                head.Margin = new Thickness(0, rows.Children.Count == 0 ? 0 : 8, 0, 0);
                rows.Children.Add(head);
                rows.Children.Add(badges);
            }
            Row("我们", null, _sample?.Milestones ?? _host.Milestones?.Invoke() ?? Array.Empty<Milestone>());
            if (_book != null && _items.Count > 0)
            {
                var (sub, next) = QuestBookParts.Lines(_book, _host.Now, _sample == null && _demoBook == null ? _host.Looks?.Next() : _sample?.NextLook);
                Row("小委托", sub + "。" + next + "。", _book.Milestones());
            }
            if (rows.Children.Count > 0) _content.Children.Add(PanelParts.Card("里程碑", null, rows));
        }

        /// <summary>装扮：小铺关着时放这里（开着在小铺里，换样子的地方只留一处）。不属于哪个月，按月翻时不放。</summary>
        private void AddLooks()
        {
            if (_sample != null || _host.Stars?.On == true) return;
            var rows = _host.Looks?.Rows();
            if (rows == null) return;
            _content.Children.Add(LooksCard.Build(rows,
                (kind, id) => { if (_host.Looks.Wear(kind, id)) Render(); }));
        }

        /// <summary>成长：两张画并排、做熟了的事、一路上。和里程碑一样只在「全部」里放。</summary>
        private void AddGrowth(GrowthView view)
        {
            if (view == null) return;
            var skills = _sample?.Skills ?? _host.Skills?.Invoke() ?? default;
            var first = _sample?.FirstDay ?? _host.FirstDay?.Invoke();
            int days = first is DateTime d ? ((_sample?.Day ?? DayTimeline.DayOf(_host.Now)) - d).Days + 1 : 0;
            var card = new GrowthCard(view, skills, _items, days, _sample != null ? null : (key, hide) => { _host.HidePractice?.Invoke(key, hide); Reload(); },
                _sample != null ? null : say => { _host.Rapport?.Forget(say); Reload(); }).Build();
            if (card != null) _content.Children.Add(card);
        }

        /// <summary>熟练度：画画、研究现在在哪一档，离下一档还差多少。</summary>
        private void AddSkills()
        {
            if (_sample == null && _host.Skills == null) return;
            var (paint, research) = _sample?.Skills ?? _host.Skills();
            if (paint.Works == 0 && research.Works == 0) return;
            var rows = new StackPanel();
            foreach (var s in new[] { paint, research }.Where(s => s.Works > 0)) rows.Children.Add(GrowthCard.Line(s));
            _content.Children.Add(PanelParts.Card("熟练度", "做一件算 1 分，涂鸦和小记两件算 1 分，你点的 ♥ 一个算 2 分；画画的档位会改她画画时的提示词（从「还在学」慢慢变成「画得挺好」）。", rows));
        }

        /// <summary>她的画搬去「相册」了：这里留一行去那边的路。</summary>
        private void AddPaintings()
        {
            int n = _items.Count(i => i.Kind == AlbumKind.Painting);
            if (n == 0 || _month != null) return;
            var go = SettingsTheme.GoLink("去相册看 ›");
            if (_sample == null) go.Click += (_, __) => MainPanel.Open(_host, MainPanel.Photos);
            var row = new DockPanel();
            DockPanel.SetDock(go, Dock.Right);
            row.Children.Add(go);
            row.Children.Add(SettingsTheme.Body($"她的画 {n} 张，收在相册里"));
            _content.Children.Add(SettingsTheme.Card(row));
        }

        private void AddResearch()
        {
            var list = _items.Where(i => i.Kind == AlbumKind.Research && InMonth(i.At)).ToList();
            if (list.Count == 0) return;
            var rows = new StackPanel();
            foreach (var n in list)
            {
                var row = new DockPanel { Margin = new Thickness(-6, 0, -6, 0), Background = System.Windows.Media.Brushes.Transparent, Cursor = Cursors.Hand };
                var date = SettingsTheme.Small((n.Light ? Hobbies.Jot + " · " : "") + n.At.ToString("MM-dd", CultureInfo.InvariantCulture), SettingsTheme.Faint);
                date.Margin = new Thickness(6, 7, 6, 7);
                date.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(date, Dock.Right);
                row.Children.Add(date);
                var heart = PanelParts.Heart(_host, _sample, n.File, Reload);
                DockPanel.SetDock(heart, Dock.Right);
                row.Children.Add(heart);
                var title = SettingsTheme.Body(n.Title);
                title.Margin = new Thickness(6, 6, 6, 6);
                row.Children.Add(title);
                var wrap = new Border { Child = row, CornerRadius = new CornerRadius(5) };
                wrap.MouseEnter += (_, __) => wrap.Background = SettingsTheme.Hover;
                wrap.MouseLeave += (_, __) => wrap.Background = System.Windows.Media.Brushes.Transparent;
                string file = n.File;
                wrap.MouseLeftButtonUp += (_, __) => PanelParts.Open(file);
                rows.Children.Add(wrap);
            }
            _content.Children.Add(PanelParts.Card("研究笔记", $"{list.Count} 篇，点开看全文。" + (list.Any(n => n.Light) ? "标着「小记」的是翻资料时随手记的。" : ""), rows));
        }

        /// <summary>
        /// 回顾：不跟着月份筛（十一月的回顾是十二月初写的，按月筛就找不到了）。最新一篇整篇放出来（数字小字、她写的话正文），更早的只列标题，点开看文件。
        /// </summary>
        private void AddRecaps()
        {
            var list = _items.Where(i => i.Kind == AlbumKind.Recap).OrderByDescending(i => i.At).ToList();
            if (list.Count == 0) return;
            var body = new StackPanel();
            var latest = list[0];
            var title = SettingsTheme.Body(latest.Title);
            title.FontWeight = FontWeights.SemiBold;
            body.Children.Add(title);
            if (latest.Meta != null)
            {
                var meta = SettingsTheme.Small(latest.Meta, SettingsTheme.Faint);
                meta.Margin = new Thickness(0, 2, 0, 6);
                body.Children.Add(meta);
            }
            var lines = (latest.Text ?? "").Split('\n');
            foreach (var l in lines.Where(l => l.StartsWith("- ", StringComparison.Ordinal)))
                body.Children.Add(SettingsTheme.Small("· " + l.Substring(2), SettingsTheme.SubText));
            string letter = string.Join("\n", lines.Where(l => !l.StartsWith("- ", StringComparison.Ordinal)));
            if (letter.Trim().Length > 0)
            {
                var text = SettingsTheme.Body(letter);
                text.Margin = new Thickness(0, 8, 0, 0);
                body.Children.Add(text);
            }
            foreach (var r in list.Skip(1))
            {
                var link = SettingsTheme.LinkButton($"{r.Title}（{r.Meta ?? r.At.ToString("yyyy-MM", CultureInfo.InvariantCulture)}） ▸");
                link.HorizontalAlignment = HorizontalAlignment.Left;
                link.Margin = new Thickness(0, 6, 0, 0);
                string file = r.File;
                link.Click += (_, __) => PanelParts.Open(file);
                body.Children.Add(link);
            }
            _content.Children.Add(PanelParts.Card("回顾", "每月初她回头看看上个月，年底回顾一整年。", body));
        }

        /// <summary>游记：她旅行回来写的（VPet 的旅行玩法），标题、几点回来去了哪、正文；先放三篇，更早的点开。没有就不放这一栏。</summary>
        private void AddTravel()
        {
            var list = _items.Where(i => i.Kind == AlbumKind.Travel && InMonth(i.At)).ToList();
            if (list.Count == 0) return;
            var body = new StackPanel();
            int shown = _allTravel ? list.Count : Math.Min(3, list.Count);
            foreach (var n in list.Take(shown))
            {
                var box = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
                var title = SettingsTheme.Body(n.Title);
                title.FontWeight = FontWeights.SemiBold;
                box.Children.Add(title);
                var meta = SettingsTheme.Small(n.Meta ?? n.At.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture), SettingsTheme.Faint);
                meta.Margin = new Thickness(0, 2, 0, 4);
                box.Children.Add(meta);
                if (!string.IsNullOrWhiteSpace(n.Text)) box.Children.Add(SettingsTheme.Body(n.Text));
                body.Children.Add(box);
            }
            if (list.Count > shown)
            {
                var more = SettingsTheme.LinkButton($"更早的 {list.Count - shown} 篇 ▸");
                more.HorizontalAlignment = HorizontalAlignment.Left;
                more.Click += (_, __) => { _allTravel = true; Render(); };
                body.Children.Add(more);
            }
            _content.Children.Add(PanelParts.Card("旅行", $"{list.Count} 篇游记，她出门旅行回来写的（VPet 的旅行玩法）。", body));
        }

        private void AddNotes()
        {
            if (_book == null) return;
            var (_, notes, _) = _book.Snapshot(_host.Now);
            var list = notes.Where(n => InMonth(n.At)).ToList();
            var body = new StackPanel();
            if (list.Count == 0) body.Children.Add(SettingsTheme.Small(_month == null ? "还没有小纸条。多做几个委托，她会写给你。" : "这个月没有小纸条。"));
            int shown = _allNotes ? list.Count : Math.Min(3, list.Count);
            foreach (var n in list.Take(shown)) body.Children.Add(NoteWithReply(n));
            if (list.Count > shown)
            {
                var more = SettingsTheme.LinkButton($"更早的 {list.Count - shown} 张 ▸");
                more.HorizontalAlignment = HorizontalAlignment.Left;
                more.Click += (_, __) => { _allNotes = true; Render(); };
                body.Children.Add(more);
            }
            _content.Children.Add(PanelParts.Card("小纸条", "可以在纸条下面回一句，她第二天读到（交换日记）。", body));
        }

        /// <summary>一张纸条 + 下面他的回信（回过的写着她读到没有；没回的有个「回一句」）。</summary>
        private FrameworkElement NoteWithReply(QuestNote n)
        {
            var box = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            // 靠左，最宽 640：直接给纸条设 MaxWidth 的话，窗口一宽它就跑到中间去
            box.Children.Add(new Grid { ColumnDefinitions = { new ColumnDefinition { MaxWidth = 640 } }, Children = { QuestBookParts.NotePaper(n, Paper) } });
            if (n.Reply != null)
            {
                var line = SettingsTheme.Small($"你回了：{n.Reply}" + (n.ReplyRead ? "　· 她读到了" : "　· 她明天会读到"), SettingsTheme.Darken(SettingsTheme.BlueGray, 0.75));
                line.Margin = new Thickness(14, 5, 0, 0);
                box.Children.Add(line);
                return box;
            }
            var link = SettingsTheme.LinkButton("回一句");
            link.Margin = new Thickness(14, 5, 0, 0);
            link.HorizontalAlignment = HorizontalAlignment.Left;
            var input = SettingsTheme.Input("");
            var send = SettingsTheme.Button("回给她", primary: true);
            send.Margin = new Thickness(8, 0, 0, 0);
            var editor = new DockPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(14, 6, 0, 0) };
            DockPanel.SetDock(send, Dock.Right);
            editor.Children.Add(send);
            editor.Children.Add(input);
            link.Click += (_, __) => { link.Visibility = Visibility.Collapsed; editor.Visibility = Visibility.Visible; input.Focus(); };
            void Send()
            {
                if (_book == null || string.IsNullOrWhiteSpace(input.Text)) return;
                if (!_book.ReplyToNote(n.At, input.Text, _host.Now)) { send.Content = "没存上，再点一次"; return; }   // 写的话留在框里
                LolisChat.Core.Log.Write($"回忆册：在 {n.At:MM-dd} 那张纸条下面回了一句");
                Reload();
            }
            send.Click += (_, __) => Send();
            input.KeyDown += (_, e) => { if (e.Key == Key.Enter) Send(); };
            box.Children.Add(link);
            box.Children.Add(editor);
            return box;
        }

        /// <summary>他选的那种纸；样例里总是原来的。</summary>
        private PaperDress Paper => _sample == null ? Outfit.Paper : Wardrobe.PlainPaper(PanelDress.Plain);

        private void AddStickers()
        {
            if (_book == null) return;
            var (stickers, _, _) = _book.Snapshot(_host.Now);
            var list = stickers.Where(s => InMonth(s.At)).ToList();
            UIElement body;
            if (list.Count == 0) body = SettingsTheme.Small(_month == null ? "还没有贴纸。做完一个小委托就有一枚。" : "这个月没有贴纸。");
            else
            {
                var wall = new WrapPanel();
                foreach (var s in list) wall.Children.Add(QuestBookParts.StickerTile(s, Paper));
                body = wall;
            }
            _content.Children.Add(PanelParts.Card("贴纸", list.Count == 0 ? null : $"{list.Count} 枚：一起完成的小委托，每个一枚，带她的一句评语。", body));
        }

        private void AddUnlocks()
        {
            if (_book == null) return;
            var list = _book.UnlockList().Where(u => InMonth(u.When)).ToList();
            if (list.Count == 0) return;
            var body = new StackPanel();
            foreach (var u in list) body.Children.Add(QuestBookParts.UnlockRow(_book, u, Reload));
            _content.Children.Add(PanelParts.Card("小约定", "贴纸攒够时她自己想的，平时会自然地用出来。不喜欢可以停用。", body));
        }
    }
}
