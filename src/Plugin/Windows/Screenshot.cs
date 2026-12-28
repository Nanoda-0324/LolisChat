using System;
using System.Diagnostics;
using System.Globalization;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace LolisChat.Plugin
{
    internal static class Screenshot
    {
        /// <summary>截整个虚拟桌面（所有显示器）。</summary>
        public static Bitmap Grab() => Grab(SystemInformation.VirtualScreen);

        /// <summary>截鼠标所在的那块屏幕。</summary>
        public static Bitmap GrabScreen() => Grab(Screen.FromPoint(Cursor.Position).Bounds);

        private static Bitmap Grab(Rectangle b)
        {
            var bmp = new Bitmap(b.Width, b.Height);
            try
            {
                using var g = Graphics.FromImage(bmp);
                g.CopyFromScreen(b.Left, b.Top, 0, 0, bmp.Size);
                return bmp;
            }
            catch { bmp.Dispose(); throw; }   // 锁屏、弹着管理员确认时截不了：整屏一张图几十兆，别留着
        }

        /// <summary>存成 png，返回路径。</summary>
        public static string Save(Bitmap bmp, string dir, string prefix = "")
        {
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, prefix + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".png");
            bmp.Save(path, ImageFormat.Png);
            return path;
        }
    }

    /// <summary>
    /// 拖个框选一块屏幕。先把桌面截下来再蒙上去，框的就是那一刻的画面；Esc、右键、切走都算取消。
    /// 用 WinForms 窗口：它的坐标和截图是同一套像素，系统缩放不是 100% 也不会框歪。
    /// </summary>
    internal sealed class RegionPicker : Form
    {
        private const int MinSide = 8, MaxSide = 1920;   // 太小当手滑；太大缩一下，传得快
        private readonly Bitmap _shot, _dim;
        private Point _from;
        private bool _down;
        private System.Windows.Forms.Timer _patience;
        internal Rectangle Picked { get; private set; }

        /// <summary>框好存成 png 返回路径；取消返回 null。只在界面线程调。prefix 是文件名前缀（给她看的「看_」，截图的「截图_」）。</summary>
        /// <param name="seconds">这么久没动手框就算取消；0 = 一直等。</param>
        public static string Pick(string dir, string prefix = "看_", string tip = null, double seconds = 0, CancellationToken ct = default)
        {
            using var shot = Screenshot.Grab();
            using var f = new RegionPicker(shot) { Tip = tip ?? DefaultTip };
            if (seconds > 0) f.GiveUpAfter(seconds, ct);
            if (f.ShowDialog() != DialogResult.OK) return null;
            using var cut = Crop(shot, f.Picked);
            return Screenshot.Save(cut, dir, prefix);
        }

        private const string DefaultTip = "框内图片会保存到本机并发给看图模型，可能收费　Esc 取消";
        /// <summary>屏幕顶上那行提示。</summary>
        internal string Tip { get; set; } = DefaultTip;

        internal RegionPicker(Bitmap shot)
        {
            _shot = shot;
            var all = new Rectangle(Point.Empty, shot.Size);
            _dim = new Bitmap(shot.Width, shot.Height, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(_dim))
            using (var veil = new SolidBrush(Color.FromArgb(110, 0, 0, 0)))
            {
                g.DrawImage(shot, all, all, GraphicsUnit.Pixel);
                g.FillRectangle(veil, all);
            }
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(SystemInformation.VirtualScreen.Location, shot.Size);
            TopMost = true;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            Cursor = Cursors.Cross;
        }

        /// <summary>到时间还没在框就收起来（正拖着的让他拖完）；ct 取消了也收起来。</summary>
        internal void GiveUpAfter(double seconds, CancellationToken ct)
        {
            var since = Stopwatch.StartNew();
            _patience = new System.Windows.Forms.Timer { Interval = 250 };
            _patience.Tick += (_, __) =>
            {
                if (ct.IsCancellationRequested || (!_down && since.Elapsed.TotalSeconds >= seconds)) DialogResult = DialogResult.Cancel;
            };
            _patience.Start();
        }

        internal static Bitmap Crop(Bitmap shot, Rectangle r)
        {
            r.Intersect(new Rectangle(Point.Empty, shot.Size));
            double k = Math.Min(1, MaxSide / (double)Math.Max(r.Width, r.Height));
            var cut = new Bitmap(Math.Max(1, (int)Math.Round(r.Width * k)), Math.Max(1, (int)Math.Round(r.Height * k)));
            using var g = Graphics.FromImage(cut);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(shot, new Rectangle(Point.Empty, cut.Size), r, GraphicsUnit.Pixel);
            return cut;
        }

        private void Draw(Rectangle r)
        {
            var dirty = Rectangle.Union(Picked, r);
            dirty.Inflate(4, 4);
            Picked = r;
            Invalidate(dirty);
        }

        internal void Begin(Point p) { _down = true; _from = p; Picked = Rectangle.Empty; Invalidate(); }
        internal void Drag(Point p) { if (_down) Draw(Rectangle.FromLTRB(Math.Min(_from.X, p.X), Math.Min(_from.Y, p.Y), Math.Max(_from.X, p.X), Math.Max(_from.Y, p.Y))); }
        internal void End(Point p)
        {
            if (!_down) return;
            Drag(p);
            _down = false;
            if (Picked.Width >= MinSide && Picked.Height >= MinSide) DialogResult = DialogResult.OK;
            else { Picked = Rectangle.Empty; Invalidate(); }
        }

        protected override void OnShown(EventArgs e) { base.OnShown(e); Activate(); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) Begin(e.Location); else DialogResult = DialogResult.Cancel; }
        protected override void OnMouseMove(MouseEventArgs e) => Drag(e.Location);
        protected override void OnMouseUp(MouseEventArgs e) { if (e.Button == MouseButtons.Left) End(e.Location); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel; }
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); if (DialogResult == DialogResult.None) DialogResult = DialogResult.Cancel; }
        protected override void OnDpiChanged(DpiChangedEventArgs e) { e.Cancel = true; }   // 别按显示器缩放改大小，否则和截图对不上
        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.DrawImage(_dim, e.ClipRectangle, e.ClipRectangle, GraphicsUnit.Pixel);
            if (Picked.Width > 0 && Picked.Height > 0)
            {
                g.DrawImage(_shot, Picked, Picked, GraphicsUnit.Pixel);
                using var pen = new Pen(Color.FromArgb(3, 155, 229), 2);
                g.DrawRectangle(pen, Picked);
            }
            if (_down) return;
            var main = Screen.PrimaryScreen.Bounds;
            main.Offset(-Left, -Top);
            using var font = new Font("Microsoft YaHei UI", 22, FontStyle.Bold, GraphicsUnit.Pixel);
            string tip = Tip;
            var size = g.MeasureString(tip, font);
            var at = new RectangleF(main.Left + (main.Width - size.Width) / 2 - 18, main.Top + 60, size.Width + 36, size.Height + 18);
            using var back = new SolidBrush(Color.FromArgb(3, 155, 229));
            g.FillRectangle(back, at);
            g.DrawString(tip, font, Brushes.White, at.Left + 18, at.Top + 9);
        }

        protected override void Dispose(bool disposing) { if (disposing) { _dim.Dispose(); _patience?.Dispose(); } base.Dispose(disposing); }
    }
}
