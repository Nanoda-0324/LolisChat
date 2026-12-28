using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

/// <summary>
/// 拍宣传片用的素材：照剧本（和 days 一样的写法）跑真插件、真动画，把她和气泡一帧帧存成透明底的图。屏幕上不出窗口，也拍不到别的东西。
///   FILM=文件夹  FILMFPS=25  FILMSIZE=1000（宽，原图就这么大）  其余和 days 一样，FAST 用 1。
/// </summary>
internal static partial class Program
{
    private static readonly string FilmTo = Environment.GetEnvironmentVariable("FILM");
    private static bool Filming => !string.IsNullOrEmpty(FilmTo);

    /// <summary>开拍。放手时停机，等存完。</summary>
    private static IDisposable Roll()
    {
        Directory.CreateDirectory(FilmTo);
        int fps = int.Parse(Env("FILMFPS", "25")), size = int.Parse(Env("FILMSIZE", "1000"));
        var frames = new BlockingCollection<(int ms, BitmapSource bmp)>(200);
        var saving = Task.WhenAll(Task.Run(Save), Task.Run(Save), Task.Run(Save));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var timer = new DispatcherTimer(DispatcherPriority.Render, _main.Dispatcher) { Interval = TimeSpan.FromSeconds(1.0 / fps) };
        timer.Tick += (_, __) =>
        {
            double times = size / _main.ActualWidth;
            var bmp = new RenderTargetBitmap(size, (int)(_main.ActualHeight * times), 96 * times, 96 * times, PixelFormats.Pbgra32);
            bmp.Render(_main);
            bmp.Freeze();
            frames.TryAdd(((int)clock.ElapsedMilliseconds, bmp));   // 存不过来就丢这一帧，名字里有时刻，剪的时候按时刻摆
        };
        _main.Dispatcher.BeginInvoke(new Action(timer.Start));
        return new Cut(() =>
        {
            _main.Dispatcher.Invoke(timer.Stop);
            frames.CompleteAdding();
            saving.Wait();
        });

        void Save()
        {
            foreach (var (ms, bmp) in frames.GetConsumingEnumerable())
            {
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bmp));
                using var f = File.Create(Path.Combine(FilmTo, $"{ms:0000000}.png"));
                png.Save(f);
            }
        }
    }

    private sealed class Cut : IDisposable
    {
        private readonly Action _stop;
        public Cut(Action stop) => _stop = stop;
        public void Dispose() => _stop();
    }
}
