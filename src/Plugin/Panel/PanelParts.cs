using System;
using System.Globalization;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LolisChat.Core;

namespace LolisChat.Plugin
{
    /// <summary>回忆册、相册、她的一天共用的小零件：卡片标题、月份签、♥、缩略图、打开文件。配色和字号都用 <see cref="SettingsTheme"/>。</summary>
    internal static class PanelParts
    {
        /// <summary>一张卡：标题（可带一句小字说明）+ 内容。</summary>
        public static Border Card(string title, string note, UIElement content)
        {
            var body = new StackPanel();
            if (!string.IsNullOrEmpty(title))
            {
                var head = new TextBlock { Text = title, FontSize = SettingsTheme.BodySize + 1.5, FontWeight = FontWeights.SemiBold, Foreground = SettingsTheme.Text };
                body.Children.Add(head);
            }
            if (!string.IsNullOrEmpty(note))
            {
                var n = SettingsTheme.Small(note);
                n.Margin = new Thickness(0, 3, 0, 0);
                body.Children.Add(n);
            }
            if (content is FrameworkElement fe && fe.Margin == default) fe.Margin = new Thickness(0, string.IsNullOrEmpty(title) ? 0 : 10, 0, 0);
            if (content != null) body.Children.Add(content);
            return SettingsTheme.Card(body);
        }

        /// <summary>
        /// 一块圆角缩略图：先占位（淡灰），图在后台按缩小的尺寸解码好再贴上，几 MB 的画也不卡界面、不锁文件。
        /// 点一下用系统默认的看图软件打开原图。
        /// </summary>
        public static Border Thumb(string path, double width, double height, string tip = null)
        {
            var tile = new Border
            {
                Width = width, Height = height, CornerRadius = new CornerRadius(6), Background = SettingsTheme.Divider,
                Cursor = System.Windows.Input.Cursors.Hand, ToolTip = tip,
            };
            tile.MouseLeftButtonUp += (_, __) => Open(path);
            _ = Load(tile, path, (int)Math.Ceiling(Math.Max(width, height) * 2));
            return tile;
        }

        /// <summary>
        /// 整张摆的一张（聊天里的画）：长边 size，按原图的比例先占好位置，免得解出来以后把下面的顶开。
        /// 聊天页来一句就整页重画，所以解好的留几张，再画时直接贴上，不闪。点它做什么由放的人定。
        /// </summary>
        public static Border Picture(string path, double size)
        {
            double wide = 1;   // 宽比高
            try
            {
                using var file = File.OpenRead(path);
                var head = BitmapDecoder.Create(file, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
                wide = Math.Clamp((double)head.PixelWidth / Math.Max(1, head.PixelHeight), 0.4, 2.5);
            }
            catch (Exception ex) when (PhotoThumbs.BadPicture(ex)) { }
            var tile = new Border { Width = wide >= 1 ? size : size * wide, Height = wide >= 1 ? size / wide : size, CornerRadius = new CornerRadius(10), Background = SettingsTheme.Divider };
            if (_kept.Find(k => k.path == path).image is { } had) tile.Background = new ImageBrush(had) { Stretch = Stretch.UniformToFill };
            else _ = Load(tile, path, (int)Math.Ceiling(tile.Width * 2), keep: true);
            return tile;
        }

        /// <summary>解好的那几张，新的在后。UI 线程。</summary>
        private static readonly List<(string path, BitmapSource image)> _kept = new List<(string, BitmapSource)>();
        private const int Keep = 6;

        private static async Task Load(Border tile, string path, int decode, bool keep = false)
        {
            try
            {
                var bmp = await Task.Run(() =>
                {
                    var b = new BitmapImage();
                    b.BeginInit();
                    b.CacheOption = BitmapCacheOption.OnLoad;
                    b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;   // 有的图带着坏的色彩配置
                    b.DecodePixelWidth = decode;
                    b.UriSource = new Uri(path);
                    b.EndInit();
                    b.Freeze();
                    return b;
                }).ConfigureAwait(true);
                tile.Background = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill };
                if (!keep) return;
                _kept.RemoveAll(k => k.path == path);
                _kept.Add((path, bmp));
                if (_kept.Count > Keep) _kept.RemoveAt(0);
            }
            catch (Exception ex) when (PhotoThumbs.BadPicture(ex))
            {
                tile.Child = new TextBlock { Text = "（图片无法打开）", FontSize = SettingsTheme.SmallSize, Foreground = SettingsTheme.Faint, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            }
        }

        /// <summary>用系统默认程序打开文件（图、笔记）；文件不在了就打开它所在的文件夹。</summary>
        public static void Open(string path)
        {
            try
            {
                if (File.Exists(path)) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
                else if (Directory.Exists(Path.GetDirectoryName(path))) Process.Start(new ProcessStartInfo("explorer.exe", "\"" + Path.GetDirectoryName(path) + "\"") { UseShellExecute = true })?.Dispose();
            }
            catch (Exception ex) { Log.Write("打开文件失败：" + path + "，" + ex.Message); }
        }

        /// <summary>一排月份签：「全部」和有东西的各个月（新的在前）。今年的不写年份。</summary>
        public static FrameworkElement MonthChips(IReadOnlyList<DateTime> months, DateTime? picked, DateTime now, Action<DateTime?> pick)
        {
            var row = new WrapPanel { Margin = new Thickness(2, 0, 0, SettingsTheme.Gap) };
            void Chip(string label, DateTime? month)
            {
                bool on = Nullable.Equals(month, picked);
                var chip = new Border
                {
                    CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 6, 6), Cursor = System.Windows.Input.Cursors.Hand,
                    Background = SettingsTheme.CardBg, BorderThickness = new Thickness(on ? 0 : 1), Padding = new Thickness(on ? 1 : 0),
                    Child = new TextBlock { Text = label, FontSize = SettingsTheme.SmallSize + 0.5, Foreground = on ? Brushes.White : SettingsTheme.Text, Margin = new Thickness(11, 3, 11, 4) },
                };
                if (on) chip.Follow(Border.BackgroundProperty, nameof(PanelDress.Accent));
                else chip.Follow(Border.BorderBrushProperty, nameof(PanelDress.Edge));
                chip.MouseLeftButtonUp += (_, __) => pick(month);
                row.Children.Add(chip);
            }
            Chip("全部", null);
            foreach (var m in months) Chip(m.Year == now.Year ? $"{m.Month} 月" : $"{m.Year} 年 {m.Month} 月", m);
            return row;
        }

        /// <summary>一个 ♥：点一下点上 / 取消（熟练度跟着变）。file 是画或笔记；样例只显示、不能点。</summary>
        public static FrameworkElement Heart(LolisChatPlugin host, PanelSample sample, string file, Action changed)
        {
            bool on = file != null && (sample != null ? sample.Hearts.Contains(file) : host.HasHeart?.Invoke(file) == true);
            var t = new TextBlock
            {
                Text = on ? "♥" : "♡", FontSize = 15, Cursor = System.Windows.Input.Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0),
                Foreground = on ? SettingsTheme.GrayPink : SettingsTheme.Faint, ToolTip = on ? "取消 ♥" : "点个 ♥（熟练度 +2）",
            };
            if (file == null || host.SetHeart == null || sample != null) return t;
            t.MouseLeftButtonUp += (_, e) => { e.Handled = true; host.SetHeart(file, !on); changed(); };
            return t;
        }

        /// <summary>一个小圆点（时间线、图例用）。</summary>
        public static FrameworkElement Dot(Brush color, double size = 8) => new System.Windows.Shapes.Ellipse
        {
            Width = size, Height = size, Fill = color, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 0, 0),
        };

        /// <summary>「12-15 周二」。</summary>
        public static string DayLabel(DateTime day) => day.ToString("MM-dd", CultureInfo.InvariantCulture) + " " + Txt.WeekDay(day);
    }
}
