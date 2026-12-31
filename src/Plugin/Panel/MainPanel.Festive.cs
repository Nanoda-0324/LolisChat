using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LolisChat.Core;
using LolisChat.Features.Life;

namespace LolisChat.Plugin
{
    /// <summary>过节那天主面板最上面的一条（每一栏都看得到）：节日名、她的祝贺、几张已经解锁的节日照片，点 × 今天不再摆。</summary>
    internal sealed partial class MainPanel
    {
        private const int FestivePhotos = 6;
        private const double FestiveTile = 74;

        private readonly ContentControl _festive = new ContentControl { Focusable = false };
        private CancellationTokenSource _festiveThumbs;
        private string _festiveKey;

        private void WatchFestive()
        {
            if (_host.Days != null) _host.Days.Changed += FestiveChanged;
        }

        private void LeaveFestive()
        {
            _festiveThumbs?.Cancel();
            if (_host.Days != null) _host.Days.Changed -= FestiveChanged;
        }

        private void FestiveChanged() => Dispatcher.BeginInvoke(new Action(DrawFestive));

        /// <summary>有变化才重画（换栏目时不闪）。</summary>
        private void DrawFestive()
        {
            try
            {
                var day = _host.Days?.Banner();
                string key = day == null ? null : day.Name + "|" + day.Line + "|" + string.Join("|", day.Photos.Select(p => p.Entry));
                if (key == _festiveKey) return;
                _festiveKey = key;
                _festiveThumbs?.Cancel();
                _festiveThumbs = new CancellationTokenSource();
                _festive.Content = day == null ? null : Festive(_host, day, _host.Days.CloseBanner, _festiveThumbs.Token);
                UnderTrim();
            }
            catch (Exception ex) { Log.Write("主面板：过节那条没画出来 " + ex.Message); }
        }

        /// <summary>画一条。照片多的随一天里的钟点换着摆，不总是那几张。</summary>
        internal static FrameworkElement Festive(LolisChatPlugin host, FestiveDay day, Action close, CancellationToken ct)
        {
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var name = SettingsTheme.Body(day.Name, SettingsTheme.Darken(SettingsTheme.PaleGold, 0.7));
            name.FontWeight = FontWeights.SemiBold;
            words.Children.Add(name);
            if (day.Line != null)
            {
                var line = SettingsTheme.Body(day.Line);
                line.Margin = new Thickness(0, 4, 0, 0);
                line.ToolTip = Who.Name + " 今天跟你说的";
                words.Children.Add(line);
            }
            var row = new DockPanel();
            var x = SettingsTheme.LinkButton("✕", SettingsTheme.Faint, 12);
            x.ToolTip = "今天不再显示";
            x.VerticalAlignment = VerticalAlignment.Top;
            x.Margin = new Thickness(10, 0, 0, 0);
            x.Click += (_, __) => close();
            DockPanel.SetDock(x, Dock.Right);
            row.Children.Add(x);
            if (day.Photos.Count > 0)
            {
                var wall = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 0, 0, 0) };
                var tiles = new List<(Border, ShelfPhoto)>();
                int from = host.Now.Hour / 3 * FestivePhotos % day.Photos.Count;
                for (int i = 0; i < Math.Min(FestivePhotos, day.Photos.Count); i++)
                {
                    var p = day.Photos[(from + i) % day.Photos.Count];
                    var tile = new Border
                    {
                        Width = FestiveTile, Height = FestiveTile, CornerRadius = new CornerRadius(6), Background = SettingsTheme.Divider, Cursor = Cursors.Hand,
                        Margin = new Thickness(i == 0 ? 0 : 7, 0, 0, 0), ToolTip = p.Name + (p.Desc.Length > 0 ? "\n" + p.Desc : ""),
                    };
                    tile.MouseLeftButtonUp += (_, __) => { try { host.MW.ShowGallery(p.Name); } catch (Exception ex) { Log.Write("主面板：原版图库没打开 " + ex.Message); } };
                    tiles.Add((tile, p));
                    wall.Children.Add(tile);
                }
                PhotoThumbs.Load(tiles, (int)(FestiveTile * 2), ct);
                DockPanel.SetDock(wall, Dock.Right);
                row.Children.Add(wall);
            }
            row.Children.Add(words);
            return new Border
            {
                Background = SettingsTheme.Hit, BorderBrush = SettingsTheme.Tint(SettingsTheme.PaleGold, 0.5), BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(26, 12, 20, 12), Child = row,
            };
        }
    }
}
