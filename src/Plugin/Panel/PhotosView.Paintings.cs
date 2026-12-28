#nullable enable
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using LolisChat.Features.Life;

namespace LolisChat.Plugin
{
    /// <summary>「相册」的另一页：她的画，按月分堆，点开看大图，♥ 点了熟练度跟着涨。</summary>
    internal sealed partial class PhotosView
    {
        private List<AlbumItem> _paintings = new List<AlbumItem>();

        /// <summary>要让他看的那一张（聊天里点过来的）：圈起来、滚到眼前；换页、换月份就不圈了。</summary>
        private string? _marked;

        public void ShowPainting(string file)
        {
            (_showPaintings, _month, _marked) = (true, null, file);
            Render();
            _marked = null;
        }

        private void AddPaintings()
        {
            if (_paintings.Count == 0)
            {
                _content.Children.Add(PanelParts.Card(null, null, SettingsTheme.Body("她还没画过画。画好的都会收在这里。", SettingsTheme.SubText)));
                return;
            }
            int doodles = _paintings.Count(p => p.Light);
            var note = SettingsTheme.Small("点开看大图。" + (doodles > 0 ? $"画作 {_paintings.Count - doodles} 张，涂鸦 {doodles} 张。" : ""));
            note.Margin = new Thickness(2, 0, 0, 10);
            _content.Children.Add(note);
            foreach (var (month, list) in Album.ByMonth(_paintings).Where(m => _month == null || m.month == _month))
            {
                var wall = new WrapPanel();
                foreach (var p in list) wall.Children.Add(PaintingTile(p));
                _content.Children.Add(PanelParts.Card(month.Year == Today.Year ? $"{month.Month} 月" : $"{month.Year} 年 {month.Month} 月", $"{list.Count} 张", wall));
            }
        }

        private FrameworkElement PaintingTile(AlbumItem p)
        {
            var tile = new StackPanel { Width = 168, Margin = new Thickness(0, 0, 12, 12) };
            var picture = PanelParts.Thumb(p.File!, 168, 168, p.Title);
            tile.Children.Add(picture);
            if (_marked != null && string.Equals(p.File, _marked, System.StringComparison.OrdinalIgnoreCase))
            {
                picture.BorderThickness = new Thickness(3);
                picture.Follow(Border.BorderBrushProperty, nameof(PanelDress.Accent));
                tile.Loaded += (_, _) => tile.BringIntoView();
            }
            var name = new TextBlock { Text = p.Title, FontSize = SettingsTheme.SmallSize + 0.5, Foreground = SettingsTheme.Text, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = p.Title, VerticalAlignment = VerticalAlignment.Center };
            var nameRow = new DockPanel { Margin = new Thickness(2, 6, 2, 0) };
            var heart = PanelParts.Heart(_host, _sample, p.File, Render);
            DockPanel.SetDock(heart, Dock.Right);
            nameRow.Children.Add(heart);
            nameRow.Children.Add(name);
            tile.Children.Add(nameRow);
            var date = SettingsTheme.Small(p.At.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture) + (p.Light ? " · " + Hobbies.Doodle : ""), SettingsTheme.Faint);
            date.Margin = new Thickness(2, 1, 0, 0);
            tile.Children.Add(date);
            return tile;
        }
    }
}
