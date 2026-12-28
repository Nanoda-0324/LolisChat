#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LolisChat.Core;
using LolisChat.Features.Life;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 主面板的「相册」一栏：VPet 照片图库里解锁了的照片，按哪天解锁的一堆一堆摆（能折叠，只展开最近一堆），点一张去原版图库里找它；
    /// 另一页是她的画（<c>PhotosView.Paintings.cs</c>）。只读：不解锁、不改收藏、不把照片拷出来。
    /// </summary>
    internal sealed partial class PhotosView : Grid, IPanelTab
    {
        private const double Tile = 122;

        private readonly LolisChatPlugin _host;
        private readonly PanelSample? _sample;
        private readonly StackPanel _content = new StackPanel { Margin = new Thickness(26, 20, 28, 40), MaxWidth = 900 };
        private readonly Dictionary<DateTime, bool> _opened = new Dictionary<DateTime, bool>();   // 他点开、收起过的那几堆（没记日子的用 MinValue）
        private readonly HashSet<DateTime> _whole = new HashSet<DateTime>();                      // 点过「再看」的
        private readonly CancellationTokenSource _closed = new CancellationTokenSource();
        private CancellationTokenSource? _loading;
        private List<ShelfPhoto> _photos = new List<ShelfPhoto>();
        private int _total;
        private DateTime? _month;
        private bool _showPaintings;

        /// <param name="sample">截图用的样例；平时是 null。</param>
        public PhotosView(LolisChatPlugin host, PanelSample? sample = null)
        {
            _host = host;
            _sample = sample;
            Background = System.Windows.Media.Brushes.Transparent;   // 底由主面板刷（皮肤）
            System.Windows.Documents.TextElement.SetFontFamily(this, SettingsTheme.Font);
            Children.Add(new ScrollViewer { Content = _content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        }

        /// <summary>整页内容（渲染预览用）。</summary>
        public FrameworkElement PageContent => _content;

        public int ItemCount => _photos.Count;

        public void Shown()
        {
            try { (_photos, _total) = _sample != null ? (_sample.Photos, _sample.Photos.Count + 12) : new PhotoAlbum(_host.MW).Shelf(); }
            catch (Exception ex) { Log.Write("相册：VPet 的照片没读出来 " + ex.Message); }
            _paintings = Album.Paintings(_sample != null ? OutputFolders.Just(_sample.PaintingsDir) : LolisChatPlugin.Paintings(_host.Settings.Paint.Value));
            Render();
        }

        public void Hidden() => _loading?.Cancel();

        public void Detach()
        {
            _closed.Cancel();
            _loading?.Dispose();
            _content.Children.Clear();
        }

        private DateTime Today => (_sample?.Day ?? _host.Now).Date;

        private void Render()
        {
            // 上一页还没解完的小图不要了
            _loading?.Cancel();
            _loading?.Dispose();
            _loading = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
            _content.Children.Clear();

            var head = new DockPanel();
            var gallery = SettingsTheme.Button("去原版图库");
            gallery.VerticalAlignment = VerticalAlignment.Top;
            gallery.ToolTip = "打开 VPet 的照片图库";
            gallery.Click += (_, __) => Gallery(null);
            DockPanel.SetDock(gallery, Dock.Right);
            head.Children.Add(gallery);
            head.Children.Add(SettingsTheme.Title("相册"));
            _content.Children.Add(head);

            var tabs = SettingsTheme.Segments(new[] { $"照片 {_photos.Count}", $"她的画 {_paintings.Count}" }, _showPaintings ? 2 : 1, i =>
            {
                _showPaintings = i == 2;
                _month = null;
                Render();
            });
            tabs.HorizontalAlignment = HorizontalAlignment.Left;
            tabs.Margin = new Thickness(2, 0, 0, 14);
            _content.Children.Add(tabs);

            var months = _showPaintings ? Album.ByMonth(_paintings).Select(m => m.month).ToList() : PhotoShelf.Months(_photos);
            if (_month != null && !months.Contains(_month.Value)) _month = null;
            if (months.Count > 1) _content.Children.Add(PanelParts.MonthChips(months, _month, Today, m => { _month = m; Render(); }));

            if (_showPaintings) AddPaintings();
            else AddPhotos();
        }

        private void AddPhotos()
        {
            if (_photos.Count == 0)
            {
                _content.Children.Add(PanelParts.Card(null, null, SettingsTheme.Body("还没有解锁的照片。去 VPet 的图库里看看怎么解锁。", SettingsTheme.SubText)));
                return;
            }
            var note = SettingsTheme.Small($"解锁了 {_photos.Count} / {_total} 张，新的在前。");
            note.Margin = new Thickness(2, 0, 0, 10);
            _content.Children.Add(note);
            bool first = true;
            foreach (var (day, photos) in PhotoShelf.ByDay(_photos, _month))
            {
                _content.Children.Add(Stack(day, photos, first));
                first = false;
            }
        }

        /// <summary>一堆：一行标题（点一下收起 / 展开），展开时下面是小图。收起就把小图放掉。</summary>
        private FrameworkElement Stack(DateTime? day, List<ShelfPhoto> photos, bool newest)
        {
            var key = day ?? DateTime.MinValue;
            var body = new StackPanel();
            var arrow = new TextBlock { FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10, Foreground = SettingsTheme.SubText, Width = 18, VerticalAlignment = VerticalAlignment.Center };
            var title = SettingsTheme.Body(PhotoShelf.Head(day, Today));
            title.FontWeight = FontWeights.SemiBold;
            var count = SettingsTheme.Small($"{photos.Count} 张", SettingsTheme.SubText);
            count.VerticalAlignment = VerticalAlignment.Center;
            var line = new DockPanel { Background = Brushes.Transparent, Cursor = Cursors.Hand };
            DockPanel.SetDock(arrow, Dock.Left);
            DockPanel.SetDock(count, Dock.Right);
            line.Children.Add(arrow);
            line.Children.Add(count);
            line.Children.Add(title);

            var page = _loading!.Token;
            CancellationTokenSource? mine = null;   // 这一堆自己的：收起、「再看」时只停它
            void Fill(bool open)
            {
                mine?.Cancel();
                mine = null;
                arrow.Text = open ? "\uE70D" : "\uE76C";
                while (body.Children.Count > 1) body.Children.RemoveAt(1);
                if (!open) return;
                int shown = _whole.Contains(key) ? photos.Count : Math.Min(PhotoShelf.First, photos.Count);
                var wall = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
                var tiles = new List<(Border, ShelfPhoto)>();
                foreach (var p in photos.Take(shown))
                {
                    var tile = PhotoTile(p);
                    tiles.Add((tile, p));
                    wall.Children.Add(tile);
                }
                body.Children.Add(wall);
                mine = new CancellationTokenSource();
                PhotoThumbs.Load(tiles, (int)(Tile * 2), page, mine.Token);
                if (photos.Count <= shown) return;
                var more = SettingsTheme.LinkButton($"再看 {photos.Count - shown} 张 ▸");
                more.HorizontalAlignment = HorizontalAlignment.Left;
                more.Click += (_, __) => { _whole.Add(key); Fill(true); };
                body.Children.Add(more);
            }
            line.MouseLeftButtonUp += (_, __) =>
            {
                bool open = body.Children.Count == 1;
                _opened[key] = open;
                Fill(open);
            };
            body.Children.Add(line);
            Fill(_opened.TryGetValue(key, out bool kept) ? kept : newest);
            var card = SettingsTheme.Card(body);
            card.Padding = new Thickness(16, 11, 16, 11);
            return card;
        }

        private Border PhotoTile(ShelfPhoto p)
        {
            var tile = new Border
            {
                Width = Tile, Height = Tile, Margin = new Thickness(0, 0, 9, 9), CornerRadius = new CornerRadius(6), Background = SettingsTheme.Divider, Cursor = Cursors.Hand,
                ToolTip = p.Name + (p.Desc.Length > 0 ? "\n" + p.Desc : ""),
            };
            tile.MouseLeftButtonUp += (_, __) => Gallery(p.Name);
            return tile;
        }

        private void Gallery(string? name)
        {
            if (_sample != null) return;
            try { _host.MW.ShowGallery(name); }
            catch (Exception ex) { Log.Write("相册：原版图库没打开 " + ex.Message); }
        }
    }
}
