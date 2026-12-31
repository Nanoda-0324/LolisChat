using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

/// <summary>
/// 拍宣传片用的素材：照剧本（和 days 一样的写法）跑真插件、真动画，把她和气泡一帧帧存成透明底的图。屏幕上不出窗口，也拍不到别的东西。
///   FILM=文件夹  FILMFPS=25  FILMSIZE=1000（宽，原图就这么大）  其余和 days 一样，FAST 用 1。
///   FILMWIDE=伴随层（窗口名里有这几个字的，逗号隔开）：四周各多拍 160（FILMPAD 可以改），把她身边冒的爱心、烟花、卡片一起拍进来；FILMPET=250：她在桌面上多大。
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
        string[] around = Env("FILMWIDE", " ").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (Env("FILMPET", " ") is var big && !string.IsNullOrWhiteSpace(big)) _main.Dispatcher.Invoke(() => { var w = Application.Current.MainWindow; w.Width = w.Height = int.Parse(big); var room = SystemParameters.WorkArea; w.Left = room.Left + (room.Width - w.Width) / 2; w.Top = room.Top + (room.Height - w.Height) / 2; });   // 放到屏幕中间：卡片、气泡挑位置要看屏幕
        var frames = new BlockingCollection<(int ms, BitmapSource bmp)>(200);
        var saving = Task.WhenAll(Task.Run(Save), Task.Run(Save), Task.Run(Save));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var timer = new DispatcherTimer(DispatcherPriority.Render, _main.Dispatcher) { Interval = TimeSpan.FromSeconds(1.0 / fps) };
        timer.Tick += (_, __) =>
        {
            var (what, wide, high) = around.Length == 0 ? (_main, _main.ActualWidth, _main.ActualHeight) : Around(around);
            double times = size / wide;
            var bmp = new RenderTargetBitmap(size, (int)(high * times), 96 * times, 96 * times, PixelFormats.Pbgra32);
            bmp.Render(what);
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

    /// <summary>她和贴着她的那几个小窗口，照在桌面上的位置摆在一起。</summary>
    private static (Visual, double, double) Around(string[] titles)
    {
        double Pad = double.Parse(Env("FILMPAD", "160"));
        var pet = Application.Current.MainWindow;
        double wide = pet.ActualWidth + Pad * 2, high = pet.ActualHeight + Pad * 2;
        var all = new DrawingVisual();
        using var dc = all.RenderOpen();
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, wide, high)));
        void Draw(Window w)
        {
            if (w.Content is not FrameworkElement { ActualWidth: > 0, ActualHeight: > 0 } e) return;
            var at = VisualTreeHelper.GetParent(e) is UIElement up ? up.TranslatePoint((Point)VisualTreeHelper.GetOffset(e), w) : new Point();   // 它自己的缩放、旋转画刷里已经有了，这里只算摆在哪
            dc.DrawRectangle(new VisualBrush(e) { Stretch = Stretch.None, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, e.ActualWidth, e.ActualHeight) }, null,
                new Rect(w.Left - pet.Left + Pad + at.X, w.Top - pet.Top + Pad + at.Y, e.ActualWidth, e.ActualHeight));
        }
        Draw(pet);
        foreach (Window w in Application.Current.Windows) if (w != pet && w.IsVisible && titles.Any(w.Title.Contains)) Draw(w);
        return (all, wide, high);
    }

    private sealed class Cut : IDisposable
    {
        private readonly Action _stop;
        public Cut(Action stop) => _stop = stop;
        public void Dispose() => _stop();
    }
}
