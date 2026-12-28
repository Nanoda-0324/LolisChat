using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using LolisChat.Core;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 主面板：一个窗口，左边一条栏目（<see cref="Tabs"/>，能收起来只剩图标），打开时回到上次那一栏（窗口大小也记着）。
    /// 每一栏第一次切过去才搭，之后一直留着（聊天滚到哪、设置翻到哪页都不丢），关窗口时一起收尾。工作台里正在干的活不跟着停。
    /// 入口：菜单栏「自定 → LolisChat → 主面板 / 设置」、/1（聊天）、/4（工作台）、VPet 设置里 MOD 的「设置」、小纸条卡片（回忆册）。
    /// </summary>
    internal sealed partial class MainPanel : Window
    {
        public const string Chat = "聊天";
        public const string Album = "回忆册";
        public const string Photos = "相册";
        public const string Day = "她的一天";
        public const string Calendar = "日历";
        public const string Shop = "小铺";
        public const string Workbench = "工作台";
        public const string Settings = "设置";

        /// <summary>各栏和图标（Segoe Fluent Icons / MDL2 的字形），从上到下；名字要和 <see cref="LolisChat.Features.Abilities.SlashActions.PanelTabs"/> 一样。</summary>
        private static readonly (string tab, string glyph)[] Tabs = { (Chat, ""), (Album, "\uE82D"), (Photos, "\uE8B9"), (Day, "\uE823"), (Calendar, "\uE787"), (Shop, "\uE719"), (Workbench, "\uE756"), (Settings, "") };

        private static MainPanel _open;
        private readonly LolisChatPlugin _host;
        private readonly bool _preview;
        private readonly Dictionary<string, FrameworkElement> _views = new Dictionary<string, FrameworkElement>();
        private readonly ContentControl _stage = new ContentControl { Focusable = false };
        private string _tab;
        private bool _numbers;
        private bool _projectsFolded;
        private bool _letGo;   // 没存的改动问过了：这次真的关

        /// <summary>VPet 正在退出：关窗口不再问没存的改动（那时没人能答，会卡住退出）。</summary>
        internal static bool Quitting { get; set; }

        private static volatile bool _chatInView;

        /// <summary>聊天页正摆在他眼前：主面板开着、没最小化、停在聊天那一栏。任意线程。</summary>
        public static bool ChatInView => _chatInView;

        private void Look(bool closed = false) { if (!_preview) _chatInView = !closed && _tab == Chat && WindowState != WindowState.Minimized; }

        /// <summary>打开主面板；tab 不给就回到上次那一栏。</summary>
        public static void Open(LolisChatPlugin host, string tab = null)
        {
            if (_open == null)
            {
                _open = new MainPanel(host, preview: false);
                _open.Show();
            }
            if (_open.WindowState == WindowState.Minimized) _open.WindowState = WindowState.Normal;
            _open.Select(tab ?? _open._tab ?? LoadState().Tab);
            _open.Activate();
        }

        /// <summary>这一栏现在有没有：小铺跟着「星糖和小铺」的开关，别的总在。</summary>
        public static bool Has(LolisChatPlugin host, string tab) => tab != Shop || host.Stars?.On == true;

        /// <summary>打开换样子的地方：小铺开着是小铺的「已拥有」，关着在回忆册。卡片上的「去看看」用。</summary>
        public static void OpenLooks(LolisChatPlugin host)
        {
            Open(host, Has(host, Shop) ? Shop : Album);
            if (_open._stage.Content is ShopView shop) shop.Turn(ShopView.Mine);
        }

        public static string LooksLink(LolisChatPlugin host) => Has(host, Shop) ? "去小铺看看" : "去回忆册看看";

        /// <summary>现在开着的主面板里某一栏的界面（没开过那一栏就搭一个，不切过去）；主面板没开是 null。</summary>
        public static FrameworkElement Opened(string tab) => _open?.ViewOf(tab);

        /// <summary>打开主面板的「她的一天」，翻到某一天（晨间小报的「打开她的一天」看昨天）。</summary>
        public static void OpenDay(LolisChatPlugin host, DateTime day)
        {
            Open(host, Day);
            (_open.ViewOf(Day) as DayView)?.ShowDay(day);
        }

        /// <summary>打开相册里「她的画」那一页，翻到这一张（聊天里点了画）。</summary>
        public static void OpenPainting(LolisChatPlugin host, string file)
        {
            Open(host, Photos);
            (_open.ViewOf(Photos) as PhotosView)?.ShowPainting(file);
        }

        /// <summary>打开主面板的「设置」，可以直接跳到某页某张卡（<c>OpenSettings(host, SettingsPages.Connection, "用量")</c>）。</summary>
        public static void OpenSettings(LolisChatPlugin host, string page = null, string card = null)
        {
            Open(host, Settings);
            if (page != null) (_open.ViewOf(Settings) as SettingsView)?.Open(page, card);
        }

        private MainPanel(LolisChatPlugin host, bool preview)
        {
            _host = host;
            _preview = preview;
            var state = LoadState();
            var wa = SystemParameters.WorkArea;
            Width = Math.Clamp(state.Width, 720, Math.Max(720, wa.Width));
            Height = Math.Clamp(state.Height, 480, Math.Max(480, wa.Height));
            MinWidth = 640; MinHeight = 440;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = SettingsTheme.Font;
            UseLayoutRounding = true;
            Title = "LolisChat";

            _folded = state.Folded;
            _numbers = state.Numbers;
            _projectsFolded = state.ProjectsFolded;
            BuildFrame();
            if (!preview) WatchFestive();
            if (!preview && host.Stars != null) host.Stars.Changed += Restock;
            SizeChanged += (_, __) => RoomCheck();
            StateChanged += (_, __) => Look();
            Closing += (_, e) =>
            {
                SaveState();
                if (AskUnsaved()) e.Cancel = true;
            };
            Closed += (_, __) =>
            {
                Look(closed: true);
                LeaveFestive();
                if (_host.Stars != null) _host.Stars.Changed -= Restock;
                foreach (var v in _views.Values.OfType<IPanelTab>())
                {
                    try { v.Detach(); } catch (Exception ex) { Log.Write("主面板：收尾出错 " + ex.Message); }
                }
                if (_open == this) _open = null;
            };
            if (preview) { Left = -6000; Top = -6000; ShowActivated = false; ShowInTaskbar = false; WindowStartupLocation = WindowStartupLocation.Manual; }
        }

        /// <summary>
        /// 要关窗口时，设置页上还有没存的：切到「设置」让他看见那一条，先不关。他选了「保存」或「不要了」再关。
        /// 从「设置」切到别的栏不问：界面还留着，字没丢。
        /// </summary>
        private bool AskUnsaved()
        {
            if (_letGo || _preview || Quitting || Dispatcher.HasShutdownStarted) return false;
            if (!_views.TryGetValue(Settings, out var v) || v is not SettingsView s) return false;
            if (s.MayClose(() => { _letGo = true; Close(); })) return false;
            if (_tab != Settings) Select(Settings);
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            return true;
        }

        /// <summary>切到某一栏（名字不认识就去聊天）。</summary>
        public void Select(string tab)
        {
            if (!Tabs.Any(t => t.tab == tab)) tab = Chat;
            if (!Has(_host, tab)) tab = Album;   // 小铺关着：换样子在回忆册
            var view = ViewOf(tab);
            bool changed = _tab != tab;
            if (changed && _stage.Content is IPanelTab left) try { left.Hidden(); } catch (Exception ex) { Log.Write("主面板：上一栏没停下 " + ex.Message); }
            _tab = tab;
            Look();
            _stage.Content = view;
            Title = "LolisChat · " + tab;
            DrawRail();
            if (!_preview) DrawFestive();
            UnderTrim();
            if (view is IPanelTab t)
            {
                try { t.Shown(); } catch (Exception ex) { Log.Write($"主面板：「{tab}」刷新出错 " + ex); }
            }
            if (changed && !_preview) Log.Write("主面板：" + tab);
        }

        /// <summary>小铺开了、关了：左边那条跟着多一栏、少一栏。</summary>
        private void Restock() => Dispatcher.BeginInvoke(new Action(DrawRail));

        /// <summary>某一栏的界面（第一次要时才搭）。</summary>
        private FrameworkElement ViewOf(string tab)
        {
            if (_views.TryGetValue(tab, out var v)) return v;
            try
            {
                v = tab switch
                {
                    Chat => new ChatView(_host, _numbers, open => _numbers = open),
                    Album => new AlbumView(_host),
                    Photos => new PhotosView(_host),
                    Day => new DayView(_host),
                    Calendar => new CalendarView(_host),
                    Shop => new ShopView(_host),
                    Workbench => new WorkbenchView(_host, _preview, _projectsFolded, folded => _projectsFolded = folded),
                    _ => new SettingsView(_host),
                };
            }
            catch (Exception ex)
            {
                Log.Write($"主面板：「{tab}」搭不出来 " + ex);
                v = new TextBlock { Text = $"「{tab}」出错了：{ex.Message}", Margin = new Thickness(24), Foreground = SettingsTheme.Bad, TextWrapping = TextWrapping.Wrap };
            }
            _views[tab] = v;
            return v;
        }

        // ---------------- 记住上次 ----------------

        private sealed class PanelState
        {
            public string Tab { get; set; } = Chat;
            public double Width { get; set; } = 980;
            public double Height { get; set; } = 720;
            /// <summary>左边栏目收着，只剩图标。</summary>
            public bool Folded { get; set; }
            /// <summary>聊天栏里「开口欲」那一行摆着没有。</summary>
            public bool Numbers { get; set; }
            /// <summary>工作台的项目栏收着没有。</summary>
            public bool ProjectsFolded { get; set; }
        }

        private static string StatePath => Path.Combine(LolisChatPlugin.DataDir, "state", "panel.json");

        /// <summary>上次停在哪页、多大。读不到就用默认的（每次关面板整份重写，不怕盖掉）。</summary>
        private static PanelState LoadState()
        {
            var r = AtomicFile.ReadJson<PanelState>(StatePath, JsonOptions.Data);
            if (r.Error != null) Log.Write($"主面板：上次的状态读不出来（{r.State}），用默认的 " + r.Error);
            return r.Value ?? new PanelState();
        }

        private void SaveState()
        {
            if (_preview) return;
            try
            {
                var size = WindowState == WindowState.Normal ? new Size(ActualWidth, ActualHeight) : RestoreBounds.Size;
                var s = new PanelState { Tab = _tab ?? Chat, Width = Math.Round(size.Width), Height = Math.Round(size.Height), Folded = _folded, Numbers = _numbers, ProjectsFolded = _projectsFolded };
                AtomicFile.Write(StatePath, JsonSerializer.Serialize(s, JsonOptions.Data));
            }
            catch (Exception ex) { Log.Write("主面板：状态没存上 " + ex.Message); }
        }
    }
}
