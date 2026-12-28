#nullable enable
using System;
using System.Windows;
using System.Windows.Media;

namespace LolisChat.Plugin
{
    /// <summary>话框上画哪几样。花边和虚线每一句都有；坐在上沿的、吊在下沿的、角上的只挂在一组话的头尾，不然满屏都是。Page：连底带花纹（框自己不铺底的时候）。</summary>
    [Flags]
    internal enum TalkParts { None = 0, Lines = 1, Cap = 2, Hang = 4, Mark = 8, All = Lines | Cap | Hang | Mark, Page = 16 }

    /// <summary>挂在哪儿：都从框的外沿量，向外为正。聊天里的话框和她头顶那条矮的输入框各一套。</summary>
    /// <param name="Scale">画的时候放大几倍：VPet 的输入框是按两倍大小搭的，再整个缩回去。</param>
    /// <param name="Rim">框的边有多粗。</param>
    /// <param name="TuckTop">上沿的花边往外收进去多少：框矮，全露出来会压着字。TuckBottom：下沿的。</param>
    /// <param name="CapLeft">坐在上沿的那枚离左边多远；CapUp：露出来多高（0 = 整枚，留 1 压住边）。</param>
    /// <param name="HangRight">吊在下沿的那枚离右边多远；HangIn：压进框里多少。</param>
    /// <param name="MarkOut">角上那枚往旁边探出去多少；MarkUp：往上探出去多少。HerMark、HisMark：两边的多大。</param>
    internal sealed record TalkFit(double Scale, double Rim, double TuckTop, double TuckBottom, double CapLeft, double CapUp, double HangRight, double HangIn, double MarkOut, double MarkUp, double HerMark, double HisMark)
    {
        public static readonly TalkFit Bubble = new TalkFit(1, 1, 0, 0, 10, 0, 13, 2, 7, 9, 18, 16);
        public static readonly TalkFit Input = new TalkFit(2, 2.5, 3, 2, 9, 7, 8, 5, 7, 8, 18, 16);
    }

    /// <summary>
    /// 话框身上的装点：整个画在一层里，垫在字底下，铺满框的里面（不算边）；探出边外的也在这儿画。不占地方，不吃鼠标。
    /// 花边按框的圆角裁好。照着「对话框重做」的样稿画的，一个单位就是一像素。
    /// </summary>
    internal sealed class TalkTrim : FrameworkElement
    {
        private readonly ChatDress _dress;
        private readonly TalkDress _side;
        private readonly bool _his;
        private readonly TalkFit _fit;
        private readonly CornerRadius _round;

        public TalkParts Parts { get; }

        /// <param name="round">框的圆角（外沿，没放大的）。</param>
        public TalkTrim(ChatDress dress, bool his, TalkParts parts, CornerRadius round, TalkFit fit)
        {
            _dress = dress;
            _side = his ? dress.His : dress.Hers;
            _his = his;
            Parts = parts;
            _round = round;
            _fit = fit;
            IsHitTestVisible = false;
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth / _fit.Scale, h = ActualHeight / _fit.Scale, rim = _fit.Rim;
            if (w < 8 || h < 8) return;
            dc.PushTransform(new ScaleTransform(_fit.Scale, _fit.Scale));
            if (Has(TalkParts.Lines))
            {
                dc.PushClip(Rounded(new Rect(0, 0, w, h), rim));
                if (Has(TalkParts.Page)) dc.DrawRectangle(_side.Page, null, new Rect(0, 0, w, h));
                if (_side.Top is { Box.Y: >= 0 } top) Run(dc, top, 0, -_fit.TuckTop, w, 0, Seam);
                if (_side.Bottom is { } bottom) Run(dc, bottom, 0, h - bottom.Box.Height + _fit.TuckBottom, w, Seam, 0);
                dc.Pop();
                if (_side.Stitch is { } thread) dc.DrawGeometry(null, new Pen(thread, 1) { DashStyle = new DashStyle(new[] { 3.0, 3 }, 0) }, Rounded(new Rect(2.5, 2.5, w - 5, h - 5), rim + 2));
                if (_side.Top is { Box.Y: < 0 } eave)
                {
                    double span = Math.Min(w + rim * 2, Math.Max(1, Math.Floor((w + rim * 2 - 8) / eave.Box.Width)) * eave.Box.Width);   // 整块整块的，摆在正中；一块比框还宽的只铺到框边
                    Run(dc, eave, Math.Round((w - span) / 2), eave.Box.Y - rim, span, Seam, Seam);
                }
            }
            if (Has(TalkParts.Cap) && !_his && _dress.Cap is { } cap)
            {
                var size = Fit(cap);
                Put(dc, cap, new Rect(new Point(Math.Min(_fit.CapLeft - rim, Math.Max(0, (w - size.Width) / 2)), _fit.CapUp > 0 ? -rim - _fit.CapUp : 1 - rim - size.Height), size));
            }
            if (Has(TalkParts.Hang) && _dress.Hang is { } hang)
            {
                var size = Fit(hang);
                Put(dc, hang, new Rect(new Point(w < 60 ? (w - size.Width) / 2 : w + rim - _fit.HangRight - size.Width, h + rim - _fit.HangIn), size));
            }
            if (Has(TalkParts.Mark) && _side.Mark is { } mark)
            {
                double size = _his ? _fit.HisMark : _fit.HerMark;
                Put(dc, mark, new Rect(_his ? -rim - _fit.MarkOut : w + rim + _fit.MarkOut - size, -rim - _fit.MarkUp, size, size));
            }
            dc.Pop();
        }

        private bool Has(TalkParts one) => (Parts & one) != 0;

        /// <summary>坐着的、吊着的照画幅画；画得太大（别人的包、PNG）就整个缩小，不然盖住上下的话。</summary>
        private static Size Fit(Art art)
        {
            double less = Math.Min(1, Math.Min(56 / art.Box.Width, 18 / art.Box.Height));
            return new Size(art.Box.Width * less, art.Box.Height * less);
        }

        /// <summary>平铺的图，边上半个像素会和对面那头混在一起，露出一条淡线：朝里的那头少画一点。</summary>
        private const double Seam = 0.6;

        /// <summary>一条花边从 x 铺到 x + wide，上边在 y；上面、下面各少画多少。</summary>
        private static void Run(DrawingContext dc, Strip strip, double x, double y, double wide, double above, double below)
        {
            dc.PushTransform(new TranslateTransform(x, y));
            dc.DrawRectangle(strip.Paint, null, new Rect(0, above, wide, Math.Max(0, strip.Box.Height - above - below)));
            dc.Pop();
        }

        /// <summary>一枚小图，照它的画幅放进这一格。</summary>
        private static void Put(DrawingContext dc, Art art, Rect at)
        {
            double scale = Math.Min(at.Width / art.Box.Width, at.Height / art.Box.Height);
            dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, at.X - art.Box.X * scale, at.Y - art.Box.Y * scale));
            dc.DrawDrawing(art.Shape);
            dc.Pop();
        }

        /// <summary>和框一样的圆角，往里收 less。</summary>
        private Geometry Rounded(Rect r, double less)
        {
            double Of(double corner) => Math.Clamp(corner - less, 0, Math.Min(r.Width, r.Height) / 2);
            double tl = Of(_round.TopLeft), tr = Of(_round.TopRight), br = Of(_round.BottomRight), bl = Of(_round.BottomLeft);
            var shape = new StreamGeometry();
            using (var g = shape.Open())
            {
                void Arc(double x, double y, double size) => g.ArcTo(new Point(x, y), new Size(size, size), 0, false, SweepDirection.Clockwise, true, false);
                g.BeginFigure(new Point(r.Left + tl, r.Top), true, true);
                g.LineTo(new Point(r.Right - tr, r.Top), true, false); Arc(r.Right, r.Top + tr, tr);
                g.LineTo(new Point(r.Right, r.Bottom - br), true, false); Arc(r.Right - br, r.Bottom, br);
                g.LineTo(new Point(r.Left + bl, r.Bottom), true, false); Arc(r.Left, r.Bottom - bl, bl);
                g.LineTo(new Point(r.Left, r.Top + tl), true, false); Arc(r.Left + tl, r.Top, tl);
            }
            shape.Freeze();
            return shape;
        }
    }
}
