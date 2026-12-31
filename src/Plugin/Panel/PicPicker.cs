#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using LolisChat.Core;
using LolisChat.Features.Expression;
using LolisChat.Features.Life;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 输入栏的表情：一格一张，点了就发，右键收藏。和她发的是同一套（VPet 照片图库里解锁了、说明表里能用的），收藏的摆在最前，再是最近发过的。
    /// 小图第一次打开时在后台解，之后留着；面板关了一起放掉。
    /// </summary>
    internal sealed class PicPicker
    {
        /// <summary>按钮上的线条笑脸：圆脸、两只竖着的眼睛、一弯笑（21 见方）。</summary>
        public const string Icon = "M10,1 A9,9 0 1 1 9.99,1 Z M6.9,6.6 V8.9 M13.1,6.6 V8.9 M5.6,12 C7.2,14.9 12.8,14.9 14.4,12";

        private const double Tile = 76, Gap = 8;
        private const int Columns = 5, Recent = 5;

        private readonly LolisChatPlugin _host;
        private readonly Action<ChatPic> _pick;
        private readonly Popup _popup;
        private readonly StackPanel _page = new StackPanel { Width = Columns * (Tile + Gap), Margin = new Thickness(14, 12, 6, 6) };
        private readonly Dictionary<string, Border> _tiles = new Dictionary<string, Border>();
        private CancellationTokenSource? _loading;
        private long _shut;
        private Window? _over;   // 主面板那个窗口：它最小化时跟着收起来
        private bool _unsaved;
        private HashSet<string> _faves = new HashSet<string>();

        /// <param name="at">按哪个键打开；就从它上面弹出来。</param>
        public PicPicker(LolisChatPlugin host, Button at, Action<ChatPic> pick)
        {
            (_host, _pick) = (host, pick);
            var card = new Border
            {
                Background = Brushes.White, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Margin = new Thickness(12, 12, 12, 10),
                Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = 0.14 },
                Child = new ScrollViewer { Content = _page, MaxHeight = 330, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
            }.Follow(Border.BorderBrushProperty, nameof(PanelDress.Edge));
            card.Resources[typeof(ScrollBar)] = SlimScroll.Style;
            _popup = new Popup { PlacementTarget = at, Placement = PlacementMode.Top, StaysOpen = false, AllowsTransparency = true, Child = card };
            _popup.Closed += (_, _) => _shut = Environment.TickCount64;
            at.Click += (_, _) => { if (Environment.TickCount64 - _shut > 250) Open(); };   // 开着时点它，按下那一下就已经收起来了
        }

        /// <summary>右键弹出来的那张菜单（检查用）。</summary>
        public ContextMenu? Asking { get; private set; }

        /// <summary>弹出来的那张（检查、出图用）。</summary>
        public FrameworkElement Card => (FrameworkElement)_popup.Child;

        public void Open()
        {
            if (_over == null && (_over = Window.GetWindow(_popup.PlacementTarget)) != null) _over.StateChanged += (_, _) => { if (_over.WindowState == WindowState.Minimized) Hide(); };
            Skin.Put(Card, Outfit.Panel);   // 弹出来的不在主面板那棵树里，皮肤要自己给
            Fill();
            _popup.IsOpen = true;
        }

        /// <summary>先收起来，小图留着：换到别的栏了、主面板最小化了。</summary>
        public void Hide()
        {
            if (Asking is { } menu) menu.IsOpen = false;
            _popup.IsOpen = false;
        }

        /// <summary>收起来，小图也放掉。</summary>
        public void Close()
        {
            Hide();
            _loading?.Cancel();
            _loading = null;
            _tiles.Clear();
            _page.Children.Clear();
        }

        private void Fill()
        {
            var shelf = new List<(ChatPic pic, ShelfPhoto photo)>();
            try { shelf = _host.Pics?.Shelf() ?? shelf; }
            catch (Exception ex) { Log.Write("表情：没读出来 " + ex.Message); }
            _page.Children.Clear();
            if (shelf.Count == 0)
            {
                var none = SettingsTheme.Small(_host.Pics?.Ready == false ? "表情读取失败，请稍后重新打开。" : "暂无图片。可在 VPet 图库中解锁，或自行添加。");
                none.TextWrapping = TextWrapping.Wrap;
                none.Margin = new Thickness(0, 0, 8, 8);
                _page.Children.Add(none);
                _page.Children.Add(AddMine());
                return;
            }
            var fresh = new List<(Border, ShelfPhoto)>();
            foreach (var (pic, photo) in shelf)
            {
                if (_tiles.ContainsKey(pic.Name)) continue;
                var tile = Square(pic);
                _tiles[pic.Name] = tile;
                fresh.Add((tile, photo));
            }
            var used = ChatLog.Visible(_host.History.Messages).Where(l => l.IsUser && l.Pic != null).Select(l => l.Pic).Reverse().Distinct().Take(Recent)
                .Select(n => shelf.FirstOrDefault(s => s.pic.Name == n).pic).Where(p => p != null).ToList();
            var faves = _host.Pics!.Faves(shelf.Select(s => s.pic));
            _faves = faves.Select(p => p.Name).ToHashSet();
            if (faves.Count > 0) Section("收藏", faves.Select(Again));
            if (used.Count > 0) Section("最近发过", used.Select(p => Again(p!)));
            Section(_unsaved ? "全部（刚才没有收藏成功，请再试一次）" : faves.Count > 0 ? "全部" : "全部（右键可以收藏）", shelf.Select(s => _tiles[s.pic.Name]));
            _page.Children.Add(AddMine());
            if (fresh.Count == 0) return;
            _loading ??= new CancellationTokenSource();
            PhotoThumbs.Load(fresh, (int)(Tile * 2), _loading.Token);
        }

        /// <summary>打开他自己加图的文件夹；放好了再打开这里就有。</summary>
        private Button AddMine()
        {
            var add = SettingsTheme.LinkButton("＋ 添加图片");
            add.HorizontalAlignment = HorizontalAlignment.Left;
            add.Margin = new Thickness(0, 0, 0, 8);
            add.Click += (_, _) =>
            {
                Hide();
                try { ChatPicModule.OpenMine(); }
                catch (Exception ex) { Log.Write("表情：文件夹没打开 " + ex.Message); }
            };
            return add;
        }

        /// <summary>同一张再摆一格：图解出来了一起贴上。</summary>
        private Border Again(ChatPic pic)
        {
            var again = Square(pic);
            BindingOperations.SetBinding(again, Border.BackgroundProperty, new Binding(nameof(Border.Background)) { Source = _tiles[pic.Name] });
            return again;
        }

        /// <summary>右键：没收藏的收藏，收藏了的挪到最前、取消。</summary>
        private void Ask(Border tile, ChatPic pic)
        {
            MenuItem Do(string what, bool on)
            {
                var item = new MenuItem { Header = what };
                item.Click += (_, _) =>
                {
                    _unsaved = _host.Pics?.Fave(pic, on) == false;
                    Open();   // 菜单收起来时这张可能跟着收了
                    _unsaved = false;
                };
                return item;
            }
            var menu = new ContextMenu { PlacementTarget = tile };
            if (_faves.Contains(pic.Name)) { menu.Items.Add(Do("移到最前", true)); menu.Items.Add(Do("取消收藏", false)); }
            else menu.Items.Add(Do("收藏", true));
            (Asking = menu).IsOpen = true;
        }

        private void Section(string title, IEnumerable<Border> tiles)
        {
            var name = SettingsTheme.Small(title);
            name.Margin = new Thickness(0, 0, 0, 6);
            _page.Children.Add(name);
            var wall = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            foreach (var t in tiles)
            {
                (t.Parent as Panel)?.Children.Remove(t);   // 上次打开时摆在旧的那面墙上
                wall.Children.Add(t);
            }
            _page.Children.Add(wall);
        }

        private Border Square(ChatPic pic)
        {
            var tile = new Border { Width = Tile, Height = Tile, Margin = new Thickness(0, 0, Gap, Gap), CornerRadius = new CornerRadius(8), Background = SettingsTheme.Divider, Cursor = Cursors.Hand, ToolTip = pic.Name };
            tile.MouseEnter += (_, _) => tile.Opacity = 0.8;
            tile.MouseLeave += (_, _) => tile.Opacity = 1;
            tile.MouseLeftButtonUp += (_, _) => { _popup.IsOpen = false; _pick(pic); };
            tile.MouseRightButtonUp += (_, e) => { e.Handled = true; Ask(tile, pic); };
            return tile;
        }
    }
}
