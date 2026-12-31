#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using LolisChat.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 解好的一张表情：不动的只有一格，GIF 是一格格拼好的，带着每格停多久。都冻住了，哪个线程都能用。
    /// WPF 读 GIF 只给每一格变了的那一小块，要自己照着「画在哪、画完擦不擦」叠起来，不然会缺块、花掉。
    /// </summary>
    internal sealed record PicArt(IReadOnlyList<BitmapSource> Frames, IReadOnlyList<TimeSpan> Stays)
    {
        /// <summary>会动的最多解这么多格、原图最大这么大：再多就只摆第一格，免得占一大块内存。</summary>
        private const int MostFrames = 150, MostPixels = 1500 * 1500;

        public double Wide => Frames[0].PixelWidth;
        public double High => Frames[0].PixelHeight;
        public bool Moves => Frames.Count > 1;

        /// <summary>解一张，长边大约 pixels。图坏了、认不得是 null。放在后台线程上做。</summary>
        public static PicArt? Read(byte[] raw, int pixels)
        {
            try
            {
                if (raw.Length > 6 && raw[0] == 'G' && raw[1] == 'I' && raw[2] == 'F' && Gif(raw, pixels) is { } moving) return moving;
                return new PicArt(Trim(new[] { PhotoThumbs.Small(new MemoryStream(raw), pixels * 2) }, pixels), new[] { TimeSpan.Zero });   // 先解大一些：裁掉空边还是清楚的
            }
            catch (Exception ex) when (PhotoThumbs.BadPicture(ex)) { Log.Write("表情图：这张解不出来 " + ex.Message); return null; }
        }

        /// <summary>给画刷、图片放的动画；不动的是 null。</summary>
        public ObjectAnimationUsingKeyFrames? Play()
        {
            if (!Moves) return null;
            var play = new ObjectAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
            var at = TimeSpan.Zero;
            for (int i = 0; i < Frames.Count; i++)
            {
                play.KeyFrames.Add(new DiscreteObjectKeyFrame(Frames[i], KeyTime.FromTimeSpan(at)));
                at += Stays[i];
            }
            play.Duration = at;
            return play;
        }

        private static PicArt? Gif(byte[] raw, int pixels)
        {
            var gif = new GifBitmapDecoder(new MemoryStream(raw), BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            if (gif.Frames.Count is < 2 or > MostFrames) return null;
            int wide = Number(gif.Metadata, "/logscrdesc/Width") is > 0 and var w ? w : gif.Frames.Max(f => f.PixelWidth);
            int high = Number(gif.Metadata, "/logscrdesc/Height") is > 0 and var h ? h : gif.Frames.Max(f => f.PixelHeight);
            if ((long)wide * high > MostPixels) return null;
            int stride = wide * 4;
            double scale = Math.Min(1, pixels * 1.3 / Math.Max(wide, high));
            var canvas = new byte[stride * high];
            var (frames, stays) = (new List<BitmapSource>(), new List<TimeSpan>());
            foreach (var f in gif.Frames)
            {
                var about = f.Metadata as BitmapMetadata;
                int left = Number(about, "/imgdesc/Left"), top = Number(about, "/imgdesc/Top"), after = Number(about, "/grctlext/Disposal"), delay = Number(about, "/grctlext/Delay");
                var before = after == 3 ? (byte[])canvas.Clone() : null;   // 画完要变回这一格之前的样子
                var part = new FormatConvertedBitmap(f, PixelFormats.Bgra32, null, 0);
                int across = Math.Min(part.PixelWidth, wide - left), down = Math.Min(part.PixelHeight, high - top), row = part.PixelWidth * 4;
                var ink = new byte[row * part.PixelHeight];
                part.CopyPixels(ink, row, 0);
                for (int y = 0; y < down; y++)
                    for (int x = 0; x < across; x++)
                        if (ink[y * row + x * 4 + 3] != 0) Buffer.BlockCopy(ink, y * row + x * 4, canvas, (top + y) * stride + (left + x) * 4, 4);
                BitmapSource whole = BitmapSource.Create(wide, high, 96, 96, PixelFormats.Bgra32, null, canvas, stride);
                frames.Add(Baked(scale < 1 ? new TransformedBitmap(whole, new ScaleTransform(scale, scale)) : whole));
                stays.Add(TimeSpan.FromMilliseconds(delay <= 1 ? 100 : delay * 10));   // 没写、写成 0 的，浏览器都当一百毫秒
                if (before != null) canvas = before;
                else if (after == 2) for (int y = 0; y < down; y++) Array.Clear(canvas, (top + y) * stride + left * 4, Math.Max(0, across) * 4);
            }
            return new PicArt(Trim(frames, pixels), stays);
        }

        /// <summary>抠好的图四周常留一大圈透明的，摆在卡片里人就小了：裁到只剩有画的地方（会动的按所有格合起来算），再缩到长边 pixels。</summary>
        private static IReadOnlyList<BitmapSource> Trim(IReadOnlyList<BitmapSource> frames, int pixels)
        {
            int wide = frames[0].PixelWidth, high = frames[0].PixelHeight, left = wide, top = high, right = -1, bottom = -1;
            var ink = new byte[wide * 4 * high];
            foreach (var f in frames)
            {
                (f.Format == PixelFormats.Bgra32 ? f : new FormatConvertedBitmap(f, PixelFormats.Bgra32, null, 0)).CopyPixels(ink, wide * 4, 0);
                for (int y = 0; y < high; y++)
                    for (int x = 0; x < wide; x++)
                        if (ink[(y * wide + x) * 4 + 3] > 16) (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
            }
            var keep = right < 0 ? new Int32Rect(0, 0, wide, high) : new Int32Rect(left, top, right - left + 1, bottom - top + 1);
            double scale = Math.Min(1, pixels / (double)Math.Max(keep.Width, keep.Height));
            if (scale == 1 && keep.Width == wide && keep.Height == high) return frames;
            return frames.Select(f => Baked(new TransformedBitmap(new CroppedBitmap(f, keep), new ScaleTransform(scale, scale)))).ToList();
        }

        /// <summary>算好、冻住，不再牵着前面那几步的图。</summary>
        private static BitmapSource Baked(BitmapSource from)
        {
            var done = new WriteableBitmap(from);
            done.Freeze();
            return done;
        }

        /// <summary>GIF 里记的一个数；没写是 0。</summary>
        private static int Number(BitmapMetadata? about, string where)
        {
            try { return about?.GetQuery(where) is { } n ? Convert.ToInt32(n, Num.Culture) : 0; }
            catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException) { return 0; }
        }
    }
}
