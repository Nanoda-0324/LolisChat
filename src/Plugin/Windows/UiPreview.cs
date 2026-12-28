using System;
using System.Windows;
using System.Windows.Media;
using LolisChat.Core;

namespace LolisChat.Plugin
{
    /// <summary>调试用：把窗口在屏幕外打开、等动画走完、内容渲染成 PNG，再关掉。</summary>
    internal static class UiPreview
    {
        /// <summary>把窗口现在的内容存成 PNG。</summary>
        public static void Save(Window w, string path) => Save((FrameworkElement)w.Content, path);

        /// <summary>把一块内容（滚动区里看不见的部分也算）垫上白底存成 PNG。</summary>
        public static void Save(FrameworkElement root, string path)
        {
            var size = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, size);
                dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, size);
            }
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(dv);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
            using var fs = System.IO.File.Create(path);
            enc.Save(fs);
        }

        /// <summary>把一块界面（比如角落卡片）放进屏幕外的一个透明窗口，等它画好存成 PNG，再关掉。</summary>
        public static async System.Threading.Tasks.Task SaveElement(FrameworkElement element, string path)
        {
            // 外面再包一层：卡片自己的外边距和阴影也算进图里，不被裁掉
            var wrap = new System.Windows.Controls.Border { Padding = new Thickness(6), Background = new SolidColorBrush(Color.FromRgb(0xE9, 0xEB, 0xEF)), Child = element };
            var w = new Window
            {
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, SizeToContent = SizeToContent.WidthAndHeight,
                Left = -5000, Top = -5000, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Content = wrap,
            };
            try
            {
                w.Show();
                await System.Threading.Tasks.Task.Delay(500);
                Save(wrap, path);
            }
            finally { w.Close(); }
        }

        public static async void RenderWindow(Window w, string path)
        {
            try
            {
                w.Left = -4000; w.Top = -4000; w.ShowActivated = false; w.ShowInTaskbar = false;
                w.Show();
                await System.Threading.Tasks.Task.Delay(1500);
                Save(w, path);
                Log.Write("调试：预览已渲染 " + path);
            }
            catch (Exception ex) { Log.Write("调试：预览失败 " + ex.Message); }
            finally { try { w.Close(); } catch { } }
        }
    }
}
