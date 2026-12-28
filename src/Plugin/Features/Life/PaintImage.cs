#nullable enable
using System;
using System.IO;
using System.Windows.Media.Imaging;

namespace LolisChat.Plugin
{
    /// <summary>出图接口的回包在交给展台之前先用界面同一套解码器读完。</summary>
    internal static class PaintImage
    {
        internal static void Decode(byte[] data)
        {
            using var stream = new MemoryStream(data, writable: false);
            var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
            int w = frame.PixelWidth, h = frame.PixelHeight;
            if (w <= 0 || h <= 0 || w > 16384 || h > 16384 || (long)w * h > 64000000)
                throw new InvalidDataException("图片尺寸超出范围");
            // 只读宽高不会发现中途断掉的像素数据。分批解码，避免再分配一整张大图。
            int stride = checked((w * frame.Format.BitsPerPixel + 7) / 8);
            var block = new byte[checked(stride * 32)];
            for (int row = 0; row < h; row += 32)
                frame.CopyPixels(new System.Windows.Int32Rect(0, row, w, Math.Min(32, h - row)), block, stride, 0);
        }
    }
}
