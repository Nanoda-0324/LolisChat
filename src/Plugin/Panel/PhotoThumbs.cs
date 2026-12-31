#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LolisChat.Core;
using LolisChat.Features.Life;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 相册包里的照片解成小图贴到格子上：后台一张一张解（一个包只开一次），解好一张贴一张；
    /// 换页、关面板就停。会动的图只看得到第一格。
    /// </summary>
    internal static class PhotoThumbs
    {
        private static readonly SemaphoreSlim Turn = new SemaphoreSlim(1, 1);

        /// <param name="page">整页的：换页、关面板。</param>
        /// <param name="stack">这一堆的：收起。</param>
        public static void Load(IReadOnlyList<(Border tile, ShelfPhoto photo)> tiles, int pixels, CancellationToken page, CancellationToken stack = default) => _ = Task.Run(async () =>
        {
            try
            {
                using var either = CancellationTokenSource.CreateLinkedTokenSource(page, stack);
                var ct = either.Token;
                await Turn.WaitAsync(ct).ConfigureAwait(false);
                try { foreach (var pack in tiles.GroupBy(t => t.photo.Pack)) LoadPack(pack.Key, pack.ToList(), pixels, ct); }
                finally { Turn.Release(); }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Log.Write("相册：小图没解出来 " + ex.Message); }
        }, CancellationToken.None);

        private static void LoadPack(string pack, List<(Border tile, ShelfPhoto photo)> tiles, int pixels, CancellationToken ct)
        {
            if (tiles[0].photo.Entry.Length == 0)   // 不在包里，就是一个图片文件
            {
                foreach (var (tile, p) in tiles) { ct.ThrowIfCancellationRequested(); Put(tile, Decode(Bytes(pack, ""), pixels), p.Small, ct); }
                return;
            }
            ZipArchive zip;
            try { zip = ZipFile.OpenRead(pack); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Log.Write("相册：相册包打不开 " + ex.Message);
                foreach (var (tile, _) in tiles) Put(tile, null, false, ct);
                return;
            }
            using (zip)
                foreach (var (tile, p) in tiles)
                {
                    ct.ThrowIfCancellationRequested();
                    Put(tile, Decode(zip, p.Entry, pixels), p.Small, ct);
                }
        }

        /// <summary>这张图的原样数据。name 空着：pack 就是图片文件自己。读不到、包打不开、里头没有是 null。</summary>
        public static byte[]? Bytes(string pack, string name)
        {
            try
            {
                if (name.Length == 0) return File.ReadAllBytes(pack);
                using var zip = ZipFile.OpenRead(pack);
                if (zip.GetEntry(name) is not { } entry) return null;
                using var raw = new MemoryStream();
                using (var s = entry.Open()) s.CopyTo(raw);
                return raw.ToArray();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { return null; }
        }

        private static BitmapSource? Decode(byte[]? raw, int pixels)
        {
            if (raw == null) return null;
            try { return Small(new MemoryStream(raw), pixels); }
            catch (Exception ex) when (BadPicture(ex)) { return null; }
        }

        private static BitmapSource? Decode(ZipArchive zip, string name, int pixels)
        {
            try
            {
                if (zip.GetEntry(name) is not { } entry) return null;   // 包的目录坏了，也是到这一步才知道
                using var raw = new MemoryStream();
                using (var s = entry.Open()) s.CopyTo(raw);
                raw.Position = 0;
                return Small(raw, pixels);
            }
            // 坏图、这台电脑认不得的格式：这一张写「打不开」，别的照样摆
            catch (Exception ex) when (BadPicture(ex)) { return null; }
        }

        /// <summary>解成这么宽的一张（会动的只有第一格）；特别窄长的改按高来解，最高是宽的四倍，不然一张能占上百兆。图坏了会抛异常，见 <see cref="BadPicture"/>。</summary>
        public static BitmapSource Small(MemoryStream raw, int pixels)
        {
            var size = BitmapFrame.Create(raw, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);   // 只看多宽多高，不解
            bool tall = size.PixelHeight > size.PixelWidth * 4L;
            raw.Position = 0;
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (tall) b.DecodePixelHeight = pixels * 4; else b.DecodePixelWidth = pixels;
            b.StreamSource = raw;
            b.EndInit();
            var small = new WriteableBitmap(b);   // 只留小图：BitmapImage 会一直抓着整张原图的数据
            small.Freeze();
            return small;
        }

        /// <summary>解图时这些都是图的毛病（坏了、读不到、格式不认得），不是程序的。</summary>
        public static bool BadPicture(Exception ex) => ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidDataException or ArgumentException
            or OverflowException or FormatException or System.Runtime.InteropServices.COMException;

        private static void Put(Border tile, BitmapSource? image, bool whole, CancellationToken ct) => tile.Dispatcher.InvokeAsync(() =>
        {
            if (ct.IsCancellationRequested) return;
            if (image != null) tile.Background = new ImageBrush(image) { Stretch = whole ? Stretch.Uniform : Stretch.UniformToFill, AlignmentY = whole ? AlignmentY.Center : AlignmentY.Top };   // 竖图留上半截：脸在上面
            else tile.Child = new TextBlock { Text = "（图片无法打开）", FontSize = SettingsTheme.SmallSize, Foreground = SettingsTheme.Faint, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        });
    }
}
