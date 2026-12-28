using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LolisChat.Core;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.World;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 主面板的「设置」一栏（左边搜索 + 分页，右边一页卡片，右下角「已保存 · 撤销」）。
    ///
    /// · 页和卡按各配置类的设置说明自动排（<see cref="SettingsLayout"/>）；手搭的内容（模型档案、人设、用量……）在 <see cref="SettingsBlocks"/>。
    /// · 改动马上写进文件、马上生效；每次改动都能撤销（<see cref="SettingsHistory"/>）。只有人设这类大段文字要点「保存」，
    ///   没存就要走的会在上面问一声（<see cref="Unsaved"/>，那一条画在 SettingsView.Unsaved.cs）。
    /// · 别处改了设置（你手改 settings.json、菜单栏的快捷开关），这里跟着变。
    /// · 实验室：在「概览」标题上连点五下打开，这次启动 VPet 期间一直开着。
    /// </summary>
    internal sealed partial class SettingsView : Grid, IPanelTab
    {
        private static bool _labOpen;

        private readonly SettingsSources _sources;
        private readonly SettingsHistory _history = new SettingsHistory();
        private readonly StackPanel _nav = new StackPanel { Margin = new Thickness(10, 0, 8, 10) };
        private readonly StackPanel _content = new StackPanel { Margin = new Thickness(26, 20, 28, 40), MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Stretch };
        private readonly ScrollViewer _scroll;
        private readonly TextBox _search;
        private readonly Border _toast;
        private readonly TextBlock _toastText = new TextBlock { FontSize = SettingsTheme.BodySize, VerticalAlignment = VerticalAlignment.Center, Foreground = SettingsTheme.Text };
        private readonly Button _undo;
        private readonly DispatcherTimer _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        private readonly DispatcherTimer _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        private readonly List<(ISettingsSource source, Action handler)> _subscriptions = new List<(ISettingsSource, Action)>();
        private string _page = SettingsPages.Overview;
        private string _shownQuery = "";   // 右边现在画的是哪次搜索的结果；空 = 画的是某一页
        private int _titleClicks;
        private DateTime _firstTitleClick;

        public SettingsView(LolisChatPlugin host)
        {
            Host = host;
            _sources = new SettingsSources(host);
            Background = System.Windows.Media.Brushes.Transparent;   // 底由主面板刷（皮肤）
            TextElement.SetFontFamily(this, SettingsTheme.Font);
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(186) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // 左边：搜索 + 页
            _search = SettingsTheme.Input("");
            _search.Margin = new Thickness(0);
            _search.Padding = new Thickness(8, 5, 8, 5);
            var hint = new TextBlock { Text = "搜索设置", Foreground = SettingsTheme.Faint, FontSize = SettingsTheme.BodySize, Margin = new Thickness(11, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            var searchBox = new Grid { Margin = new Thickness(14, 16, 10, 12) };
            searchBox.Children.Add(_search);
            searchBox.Children.Add(hint);
            _search.TextChanged += (_, __) =>
            {
                hint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                _searchTimer.Stop();
                _searchTimer.Start();
            };
            _search.KeyDown += (_, e) => { if (e.Key == Key.Escape) _search.Clear(); };
            _searchTimer.Tick += (_, __) => { _searchTimer.Stop(); Unsaved.Leave(Show, KeepSearch); };
            var left = new DockPanel();
            DockPanel.SetDock(searchBox, Dock.Top);
            left.Children.Add(searchBox);
            left.Children.Add(new ScrollViewer { Content = _nav, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            Children.Add(left);

            // 右边：一页卡片 + 右下角的提示
            _scroll = new ScrollViewer { Content = _content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            _undo = SettingsTheme.GoLink("撤销", SettingsTheme.BodySize);
            _undo.Margin = new Thickness(14, 0, 0, 0);
            _undo.Click += (_, __) => Undo();
            _toast = new Border
            {
                Background = SettingsTheme.CardBg, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14, 8, 14, 9), Margin = new Thickness(0, 0, 26, 18), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                Visibility = Visibility.Collapsed, MaxWidth = 460,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 12, ShadowDepth = 1, Opacity = 0.12 },
                Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { _toastText, _undo } },
            };
            _toast.Follow(Border.BorderBrushProperty, nameof(PanelDress.Edge));
            _toastText.TextWrapping = TextWrapping.Wrap;
            _toastText.MaxWidth = 380;
            _toastTimer.Tick += (_, __) => { _toastTimer.Stop(); _toast.Visibility = Visibility.Collapsed; };
            var right = new Grid();
            right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var asking = UnsavedBar();
            SetRow(_scroll, 1);
            SetRow(_toast, 1);
            right.Children.Add(asking);
            right.Children.Add(_scroll);
            right.Children.Add(_toast);
            SetColumn(right, 1);
            Children.Add(right);

            // 别处改了设置：这里跟着变（每节合并成一次刷新）
            foreach (var src in _sources.All)
            {
                bool queued = false;
                Action handler = () =>
                {
                    if (queued) return;
                    queued = true;
                    Dispatcher.BeginInvoke(new Action(() => { queued = false; RefreshSource(src); }), DispatcherPriority.Background);
                };
                src.Changed += handler;
                _subscriptions.Add((src, handler));
            }
            BuildNav();
            Show();
        }

        public LolisChatPlugin Host { get; }

        public SettingsLayout Layout => _sources.Layout;

        public string CurrentPage => _page;

        public static bool LabOpen => _labOpen;

        /// <summary>
        /// 手搭的内容在离开这一页（换页、搜索、关窗口）时要收尾的，在这里登记（停掉计时、取消正在抓的）。
        /// 每次搭页时登记，离开时调一次就清掉。没存的改动不在这里，登记到 <see cref="Unsaved"/>。
        /// </summary>
        public void OnLeave(Action done) => _leaving.Add(done);

        private readonly List<Action> _leaving = new List<Action>();

        private void Leave()
        {
            var list = _leaving.ToList();
            _leaving.Clear();
            foreach (var done in list)
            {
                try { done(); }
                catch (Exception ex) { Log.Write("设置页：离开这一页时收尾出错 " + ex.Message); }
            }
        }

        /// <summary>从别的栏切回来：各项按文件里现在的值刷一遍（别处可能改过）。</summary>
        public void Shown()
        {
            foreach (var src in _sources.All) RefreshSource(src);
        }

        /// <summary>窗口关了：手搭的内容收尾，不再听设置的变化。</summary>
        public void Detach()
        {
            Leave();
            Unsaved.Clear();   // 编辑框跟着窗口没了：还在路上的（她正在写的提示词）别再往里放
            foreach (var (source, handler) in _subscriptions) source.Changed -= handler;
            _subscriptions.Clear();
            _toastTimer.Stop();
            _searchTimer.Stop();
        }

        /// <summary>跳到某一页（搜索框清空）；给了卡名就把那张卡滚到最上面（菜单栏「用量」「日记」这样用）。</summary>
        public void Open(string page, string card = null)
        {
            if (Layout.Page(page) == null || (page == SettingsPages.Lab && !_labOpen)) return;
            Unsaved.Leave(() => Go(page, card), KeepSearch);
        }

        private void Go(string page, string card)
        {
            _page = page;
            if (card != null) _unfolded.Add(page + "/" + card);   // 直接来找这张卡的：别折着
            if (_search.Text.Length > 0) _search.Clear();
            _searchTimer.Stop();
            Show();
            if (card != null && _cardViews.TryGetValue(card, out var el))
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try { _scroll.ScrollToVerticalOffset(Math.Max(0, el.TransformToAncestor(_content).Transform(new Point(0, 0)).Y + _content.Margin.Top - 12)); }
                    catch (InvalidOperationException) { el.BringIntoView(); }
                }), DispatcherPriority.Loaded);
        }

        /// <summary>当前页上每张卡的界面（按卡名），跳到某张卡时用。</summary>
        private readonly Dictionary<string, FrameworkElement> _cardViews = new Dictionary<string, FrameworkElement>();

        /// <summary>调试渲染用：打开实验室、把所有「细调」展开或收起后重画当前页。</summary>
        public void ForPreview(bool lab, bool expandAll)
        {
            _labOpen = lab;
            _expandAll = expandAll;
            BuildNav();
            Show();
        }

        private bool _expandAll;

        /// <summary>渲染预览要全摊开：平时收着的也摆出来。</summary>
        public bool ExpandsAll => _expandAll;
        /// <summary>正在搜的字；没在搜是空的。</summary>
        public string Query => _shownQuery;

        public FrameworkElement PageContent => _content;

        /// <summary>右边滚到哪了（自检看「跳到某张卡」用）。</summary>
        public double ScrollOffset => _scroll.VerticalOffset;

        // ---------------- 页 ----------------

        /// <summary>这一页现在从哪一页进；在左边那一列里的是 null。动作 mod 开着，它的设置就自己占一栏。</summary>
        private string Above(string page) =>
            page == SettingsPages.Acts && Host.Kernel?.Partners?.Has(PartnerKeys.Actions) == true ? null : SettingsPages.ParentOf(page);

        private void BuildNav()
        {
            _nav.Children.Clear();
            foreach (var page in Layout.Pages)
            {
                if (page.Name == SettingsPages.Lab && !_labOpen || Above(page.Name) != null) continue;
                if (page.Cards.Count == 0 && page.Name != SettingsPages.Overview) continue;
                bool on = page.Name == (Above(_page) ?? _page) && _search.Text.Trim().Length == 0;
                var text = new TextBlock
                {
                    Text = page.Name, FontSize = SettingsTheme.BodySize + 0.5, Foreground = on ? SettingsTheme.Text : SettingsTheme.SubText,
                    FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(12, 7, 8, 8),
                };
                var bar = new Border { Width = 3, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 8, 0, 8) };
                if (on) bar.Follow(Border.BackgroundProperty, nameof(PanelDress.Accent));
                var item = new Border
                {
                    CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 1, 0, 1), Cursor = Cursors.Hand,
                    Background = on ? SettingsTheme.CardBg : Brushes.Transparent,
                    Child = new DockPanel { Children = { bar, text } },
                };
                DockPanel.SetDock(bar, Dock.Left);
                if (!on)
                {
                    item.MouseEnter += (_, __) => item.Background = SettingsTheme.Hover;
                    item.MouseLeave += (_, __) => item.Background = Brushes.Transparent;
                }
                string name = page.Name;
                item.MouseLeftButtonUp += (_, __) => Open(name);
                _nav.Children.Add(item);
            }
        }

        /// <summary>按搜索框画：空着画当前页，有字画搜索结果。要先问过 <see cref="Unsaved"/> 再调（这一页会整个拆掉）。</summary>
        private void Show()
        {
            Leave();
            Unsaved.Clear();
            _bound.Clear();
            _alsoReset.Clear();
            _cardViews.Clear();
            _content.Children.Clear();
            string q = _shownQuery = _search.Text.Trim();
            if (q.Length > 0) ShowSearch(q);
            else ShowPage(_page);
            BuildNav();
            _scroll.ScrollToTop();
        }

        private void ShowPage(string name)
        {
            var title = SettingsTheme.Title(name);
            if (name == SettingsPages.Overview)
            {
                title.MouseLeftButtonUp += (_, __) => TitleClicked();
                title.ToolTip = null;
            }
            if (Above(name) is { } parent)
            {
                var back = SettingsTheme.GoLink("‹ " + parent);
                back.HorizontalAlignment = HorizontalAlignment.Left;
                back.Margin = new Thickness(2, 0, 0, 4);
                back.Click += (_, __) => Open(parent);
                _content.Children.Add(back);
            }
            _content.Children.Add(title);
            var page = Layout.Page(name);
            if (page == null) return;
            foreach (var card in page.Cards.Where(c => c.VisibleWithoutLab || _labOpen))
            {
                var view = BuildCard(card, null);
                _cardViews[card.Title] = view;
                _content.Children.Add(view);
            }
        }

        private void ShowSearch(string q)
        {
            var hits = Layout.Search(q).Where(h => _labOpen || h.Card.VisibleWithoutLab || h.Settings.Count > 0).ToList();
            _content.Children.Add(SettingsTheme.Title($"搜索「{q}」"));
            if (hits.Count == 0)
            {
                _content.Children.Add(SettingsTheme.Body("没找到。换个说法试试，比如「开口」「花钱」「睡觉」。", SettingsTheme.SubText));
                return;
            }
            foreach (var hit in hits)
            {
                _content.Children.Add(SettingsTheme.Small(hit.Card.Page, SettingsTheme.Faint));
                ((FrameworkElement)_content.Children[_content.Children.Count - 1]).Margin = new Thickness(4, 0, 0, 4);
                _content.Children.Add(BuildCard(hit.Card, hit));
            }
        }

        /// <summary>概览标题连点五下（3 秒内）：打开 / 关上实验室。</summary>
        private void TitleClicked()
        {
            var now = Host.Now;
            if (_titleClicks == 0 || now - _firstTitleClick > TimeSpan.FromSeconds(3)) { _titleClicks = 0; _firstTitleClick = now; }
            if (++_titleClicks < 5) return;
            _titleClicks = 0;
            _labOpen = !_labOpen;
            Log.Write("设置页：实验室" + (_labOpen ? "打开" : "关上"));
            Toast(_labOpen ? "实验室打开了：每张卡的细调里多出实验室的项，左边多一页「实验室」" : "实验室关上了", undo: false);
            Unsaved.Leave(Show);
        }

        // ---------------- 提示和撤销 ----------------

        /// <summary>右下角冒一句（几秒后消失）；undo = 后面带「撤销」。</summary>
        public void Toast(string text, bool undo = true, bool error = false)
        {
            _toastText.Text = text;
            _toastText.Foreground = error ? SettingsTheme.Bad : SettingsTheme.Text;
            _undo.Visibility = undo && _history.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            _toast.Visibility = Visibility.Visible;
            _toastTimer.Stop();
            _toastTimer.Start();
        }

        /// <summary>撤销最近一次改动（和点「撤销」一样）。</summary>
        public void UndoLast() => Undo();

        private void Undo()
        {
            try
            {
                string what = _history.Undo();
                Toast(what == null ? "没有可以撤销的了" : "已撤销：" + what, undo: false);
                if (what != null) Log.Write("设置页：已撤销");
            }
            catch (Exception ex) { Toast("没撤销成：" + ex.Message, undo: false, error: true); }
        }

        /// <summary>改一项（写文件、记撤销、冒提示）。写不进去就提示，界面回到文件里的值。</summary>
        private void Commit(ISettingsSource source, SettingDescriptor setting, object value)
        {
            try
            {
                var current = setting.GetValue(source.Current);
                if (setting.Same(current, setting.Coerce(value))) return;
                _history.Set(source, setting, value);
                Log.Write($"设置页：已保存 {source.Descriptor.Key}.{setting.Path}");
                Toast("已保存 · " + _history.Last);
            }
            catch (Exception ex)
            {
                Log.Write($"设置页：{source.Descriptor.Key}.{setting.Path} 没存上：{ex}");
                Toast("没存上：" + ex.Message, undo: false, error: true);
            }
            RefreshSource(source);
        }

        /// <summary>一次改几项（档位、恢复默认、换一套玩法）。</summary>
        /// <returns>null = 存上了；否则是没存上的原因（提示已经冒过）。</returns>
        public string Apply(string what, params (ISettingsSource source, Dictionary<string, System.Text.Json.Nodes.JsonNode> values)[] parts)
        {
            string why = null;
            try
            {
                _history.Apply(what, parts);
                Log.Write("设置页：" + what);
                Toast("已保存 · " + what);
            }
            catch (Exception ex)
            {
                why = ex.Message;
                Log.Write($"设置页：{what} 没成：{ex}");
                Toast("没存上：" + why, undo: false, error: true);
            }
            foreach (var p in parts) RefreshSource(p.source);
            return why;
        }
    }
}
