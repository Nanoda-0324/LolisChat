#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;
using System.Xml.Linq;

namespace LolisChat.Plugin
{
    /// <summary>读好的一张小图：画，和它的画幅（svg 的 viewBox；没写就是图形占的地方）。铺花纹、接花边时按画幅接。</summary>
    internal sealed record Art(Drawing Shape, Rect Box)
    {
        /// <summary>画着东西的那一块（画幅四周常留着空）。</summary>
        public Rect Drawn { get; init; } = Box;
    }

    /// <summary>
    /// 把内容包里的一张小图读成 WPF 的 <see cref="Drawing"/>：PNG 整张用；SVG 只认平涂的线和面
    /// （svg g path rect circle ellipse line polyline polygon，颜色、粗细、透明度、transform）。渐变认最简单的两种（圆的、直的，照图形大小铺）；滤镜、文字、嵌图不认，直接说哪一样不认。
    /// 出来的都冻住，哪个线程都能用。读不成抛 <see cref="FormatException"/>，话是说给做包的人看的。
    /// </summary>
    internal static class SvgArt
    {
        /// <summary>PNG 的长边最多多少像素；SVG 里最多多少个图形。</summary>
        public const int MaxPixels = 1024, MaxShapes = 400;
        private const double MaxView = 10000;

        public static Art Read(string file, byte[] bytes) => file.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? Png(bytes) : Svg(bytes);

        private static Art Png(byte[] bytes)
        {
            try
            {
                // 先只看尺寸，太大的不解码：几百 KB 的 PNG 能撑开成几个 GB
                var frame = new PngBitmapDecoder(new MemoryStream(bytes), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
                if (Math.Max(frame.PixelWidth, frame.PixelHeight) > MaxPixels) throw new FormatException($"图片太大（{frame.PixelWidth}×{frame.PixelHeight}），长边不能超过 {MaxPixels}");
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = new MemoryStream(bytes);
                if (frame.PixelWidth > 256) image.DecodePixelWidth = 256;   // 画出来只有几十个像素大
                image.EndInit();
                image.Freeze();
                double long_ = Math.Max(image.PixelWidth, image.PixelHeight);
                var box = new Rect(0, 0, 100 * image.PixelWidth / long_, 100 * image.PixelHeight / long_);
                return Framed(new ImageDrawing(image, box), box);
            }
            catch (FormatException) { throw; }
            catch (Exception ex) { throw new FormatException("不是有效的 PNG：" + ex.Message); }
        }

        private static Art Svg(byte[] bytes)
        {
            XElement root;
            try
            {
                using var reader = XmlReader.Create(new MemoryStream(bytes), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1_000_000 });
                root = XDocument.Load(reader).Root!;
            }
            catch (XmlException ex) { throw new FormatException("SVG 格式有误：" + ex.Message); }
            if (root.Name.LocalName != "svg") throw new FormatException("不是 SVG");
            int count = 0;
            var all = new DrawingGroup();
            Walk(root, new Style { Shades = Shades(root) }, all, 0, ref count);
            if (count == 0) throw new FormatException("SVG 里没有图形");
            var drawn = all.Bounds;
            if (drawn.IsEmpty || !(drawn.Width > 0) || !(drawn.Height > 0)) throw new FormatException("SVG 画出来是空的");
            if (new[] { drawn.X, drawn.Y, drawn.Width, drawn.Height }.Any(n => !double.IsFinite(n) || Math.Abs(n) > MaxView)) throw new FormatException("SVG 里的图形太大");
            var view = Numbers((string?)root.Attribute("viewBox") ?? "");
            if (view.Any(n => !double.IsFinite(n) || Math.Abs(n) > MaxView)) throw new FormatException("SVG 的 viewBox 数值太大");
            var box = view.Count == 4 && view[2] > 0 && view[3] > 0 ? new Rect(view[0], view[1], view[2], view[3]) : drawn;
            if (!box.IntersectsWith(drawn)) throw new FormatException("SVG 的图形都画在 viewBox 外面");
            return Framed(all, box);
        }

        /// <summary>超过 wide × high 的整个缩小；没超过的原样。</summary>
        public static Art Within(Art art, double wide, double high)
        {
            double to = Math.Min(wide / art.Box.Width, high / art.Box.Height);
            if (!(to < 1)) return art;
            var small = new DrawingGroup { Transform = new ScaleTransform(to, to), Children = { art.Shape } };
            return new Art(Frozen(small), Times(art.Box, to)) { Drawn = Times(art.Drawn, to) };
        }

        private static Rect Times(Rect r, double to) => new Rect(r.X * to, r.Y * to, r.Width * to, r.Height * to);

        /// <summary>正好是整个画幅：四周留的空也占着，出了边的裁掉（和浏览器里看到的一样）。</summary>
        private static Art Framed(Drawing shape, Rect box)
        {
            var all = new DrawingGroup { ClipGeometry = new RectangleGeometry(box) };
            all.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(box)));
            all.Children.Add(shape);
            return new Art(Frozen(all), box) { Drawn = Rect.Intersect(shape.Bounds, box) is { IsEmpty: false } drawn && drawn.Width * drawn.Height > box.Width * box.Height * 0.01 ? drawn : box };   // 几乎没画东西的按画幅算
        }

        // ---------------- 一层一层走 ----------------

        /// <summary>从外层带下来的画法。</summary>
        private sealed record Style
        {
            public string Fill { get; init; } = "black";
            public string Stroke { get; init; } = "none";
            public double Width { get; init; } = 1;
            public double FillOpacity { get; init; } = 1;
            public double StrokeOpacity { get; init; } = 1;
            public string Cap { get; init; } = "butt";
            public string Join { get; init; } = "miter";
            public string Rule { get; init; } = "nonzero";
            /// <summary>写在 defs 里的渐变。</summary>
            public IReadOnlyDictionary<string, GradientBrush> Shades { get; init; } = new Dictionary<string, GradientBrush>();
        }

        private static readonly HashSet<string> Skipped = new HashSet<string> { "title", "desc", "metadata", "defs", "namedview" };

        private static void Walk(XElement e, Style outer, DrawingGroup into, int depth, ref int count)
        {
            string tag = e.Name.LocalName;
            if (Skipped.Contains(tag)) return;
            if (depth > 20) throw new FormatException("SVG 嵌套层数太多");
            var look = Look(e);
            string? Of(string key) => look.TryGetValue(key, out var v) ? v : null;
            if (Of("display") == "none" || Of("visibility") == "hidden") return;
            var style = outer with
            {
                Fill = Of("fill") ?? outer.Fill, Stroke = Of("stroke") ?? outer.Stroke, Width = Size(Of("stroke-width"), outer.Width),
                FillOpacity = Size(Of("fill-opacity"), outer.FillOpacity), StrokeOpacity = Size(Of("stroke-opacity"), outer.StrokeOpacity),
                Cap = Of("stroke-linecap") ?? outer.Cap, Join = Of("stroke-linejoin") ?? outer.Join, Rule = Of("fill-rule") ?? outer.Rule,
            };
            var here = into;
            double opacity = Size(Of("opacity"), 1);
            if (Of("transform") is string move || opacity < 1)
            {
                here = new DrawingGroup { Opacity = Math.Clamp(opacity, 0, 1) };
                if (Of("transform") is string t) here.Transform = Transforms(t);
                into.Children.Add(here);
            }
            if (tag is "svg" or "g")
            {
                foreach (var child in e.Elements()) Walk(child, style, here, depth + 1, ref count);
                return;
            }
            if (++count > MaxShapes) throw new FormatException($"SVG 里的图形超过 {MaxShapes} 个，请简化，或者改用 PNG");
            var shape = Shape(e, tag, style.Rule == "evenodd" ? FillRule.EvenOdd : FillRule.Nonzero);
            var fill = Paint(style.Fill, style.FillOpacity, style);
            var stroke = Paint(style.Stroke, style.StrokeOpacity, style);
            Pen? pen = stroke == null || style.Width <= 0 ? null : new Pen(stroke, style.Width)
            {
                StartLineCap = Cap(style.Cap), EndLineCap = Cap(style.Cap), LineJoin = style.Join switch { "round" => PenLineJoin.Round, "bevel" => PenLineJoin.Bevel, _ => PenLineJoin.Miter },
            };
            here.Children.Add(new GeometryDrawing(tag == "line" ? null : fill, pen, shape));
        }

        /// <summary>写成属性的和写在 style 里的合到一起（style 里的优先）。</summary>
        private static Dictionary<string, string> Look(XElement e)
        {
            var d = e.Attributes().Where(a => a.Name.NamespaceName.Length == 0).ToDictionary(a => a.Name.LocalName, a => a.Value.Trim());
            foreach (string part in (d.TryGetValue("style", out var s) ? s : "").Split(';'))
                if (part.IndexOf(':') is > 0 and int at) d[part[..at].Trim()] = part[(at + 1)..].Trim();
            return d;
        }

        private static Geometry Shape(XElement e, string tag, FillRule rule)
        {
            double N(string key, double or = 0) => Size((string?)e.Attribute(key), or);
            switch (tag)
            {
                case "path":
                    // SVG 的数据和 WPF 的写法基本一样；WPF 默认按奇偶填，前面写 F1 是按非零（SVG 的默认）
                    string d = (string?)e.Attribute("d") ?? "";
                    try { return Geometry.Parse((rule == FillRule.Nonzero ? "F1 " : "") + Spaced(d)); }
                    catch (FormatException) { throw new FormatException("SVG 里有一条路径无法识别：" + (d.Length > 40 ? d[..40] + "…" : d)); }
                case "circle": return new EllipseGeometry(new Point(N("cx"), N("cy")), N("r"), N("r"));
                case "ellipse": return new EllipseGeometry(new Point(N("cx"), N("cy")), N("rx"), N("ry"));
                case "rect": return new RectangleGeometry(new Rect(N("x"), N("y"), Math.Max(0, N("width")), Math.Max(0, N("height"))), N("rx", N("ry")), N("ry", N("rx")));
                case "line": return new LineGeometry(new Point(N("x1"), N("y1")), new Point(N("x2"), N("y2")));
                case "polyline" or "polygon":
                    var n = Numbers((string?)e.Attribute("points") ?? "");
                    if (n.Count < 4) throw new FormatException($"SVG 里的 {tag} 缺少坐标点");
                    var points = Enumerable.Range(0, n.Count / 2).Select(i => new Point(n[2 * i], n[2 * i + 1])).ToList();
                    return new PathGeometry(new[] { new PathFigure(points[0], new[] { new PolyLineSegment(points.Skip(1), true) }, tag == "polygon") }, rule, null);
                default: throw new FormatException($"不支持 SVG 里的 <{tag}>（只支持平涂的图形），请改用 PNG");
            }
        }

        /// <summary>弧线的两个 0/1 标记常被挤着写（「a5 5 0 01.5 2」），WPF 读不了：拆开。</summary>
        private static string Spaced(string d) => Regex.Replace(d, @"([aA])([^a-zA-Z]*)", m =>
        {
            string num = @"\s*,?\s*([-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?)", flag = @"\s*,?\s*([01])";
            var parts = Regex.Matches(m.Groups[2].Value, num + num + num + flag + flag + num + num);
            return parts.Count == 0 ? m.Value : string.Concat(parts.Select(p => m.Groups[1].Value + string.Join(" ", p.Groups.Values.Skip(1).Select(g => g.Value)) + " "));
        });

        private static PenLineCap Cap(string cap) => cap switch { "round" => PenLineCap.Round, "square" => PenLineCap.Square, _ => PenLineCap.Flat };

        private static Brush? Paint(string color, double opacity, Style style)
        {
            if (color is "none" or "transparent" or "") return null;
            if (color.StartsWith("url", StringComparison.OrdinalIgnoreCase))
            {
                if (!style.Shades.TryGetValue(color[3..].Trim('(', ')', ' ', '"', '\'', '#'), out var shade)) throw new FormatException($"不支持 SVG 里的 {color}：花纹、滤镜、带变形的渐变都不能用（只支持平涂和简单的渐变），请改用 PNG。如果是渐变，请检查 id 和颜色是否写错");
                var brush = shade.Clone();
                brush.Opacity = Math.Clamp(opacity, 0, 1);
                return brush;
            }
            if (color == "currentColor") color = "black";
            try
            {
                if (Regex.Match(color, @"^rgb\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*\)$") is { Success: true } m) color = $"#{int.Parse(m.Groups[1].Value):X2}{int.Parse(m.Groups[2].Value):X2}{int.Parse(m.Groups[3].Value):X2}";
                return new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)) { Opacity = Math.Clamp(opacity, 0, 1) };
            }
            catch (Exception) { throw new FormatException($"无法识别 SVG 里的颜色「{color}」"); }
        }

        /// <summary>圆的、直的渐变，照图形自己的大小铺（SVG 的默认）。别的写法不认，用到了才报。</summary>
        private static Dictionary<string, GradientBrush> Shades(XElement root)
        {
            var all = new Dictionary<string, GradientBrush>();
            foreach (var e in root.Descendants().Where(e => e.Name.LocalName is "radialGradient" or "linearGradient"))
            {
                if ((string?)e.Attribute("id") is not { Length: > 0 } id || e.Attributes().Any(a => a.Name.LocalName is "gradientTransform" or "gradientUnits" or "href" or "spreadMethod" or "fx" or "fy")) continue;
                double Part(string key, double or) => (string?)e.Attribute(key) is string t ? Math.Clamp(Size(t, or) / (t.Contains('%') ? 100 : 1), -10, 10) : or;
                GradientBrush one = e.Name.LocalName == "radialGradient"
                    ? new RadialGradientBrush { Center = new Point(Part("cx", 0.5), Part("cy", 0.5)), GradientOrigin = new Point(Part("cx", 0.5), Part("cy", 0.5)), RadiusX = Part("r", 0.5), RadiusY = Part("r", 0.5) }
                    : new LinearGradientBrush { StartPoint = new Point(Part("x1", 0), Part("y1", 0)), EndPoint = new Point(Part("x2", 1), Part("y2", 0)) };
                foreach (var stop in e.Elements().Where(x => x.Name.LocalName == "stop").Take(12))
                {
                    var look = Look(stop);
                    string at = look.GetValueOrDefault("offset", "0");
                    Color c;
                    try { c = ((SolidColorBrush?)Paint(look.GetValueOrDefault("stop-color", "black"), 1, new Style()))?.Color ?? Colors.Transparent; }
                    catch (FormatException) { one.GradientStops.Clear(); break; }
                    one.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(255 * Math.Clamp(Size(look.GetValueOrDefault("stop-opacity"), 1), 0, 1)), c.R, c.G, c.B), Size(at, 0) / (at.Contains('%') ? 100 : 1)));
                }
                if (one.GradientStops.Count > 0) all[id] = one;
            }
            return all;
        }

        private static Transform Transforms(string text)
        {
            var all = Matrix.Identity;
            foreach (Match m in Regex.Matches(text, @"(\w+)\s*\(([^)]*)\)"))
            {
                var n = Numbers(m.Groups[2].Value);
                double At(int i, double or = 0) => i < n.Count ? n[i] : or;
                var one = Matrix.Identity;
                switch (m.Groups[1].Value)
                {
                    case "translate": one.Translate(At(0), At(1)); break;
                    case "scale": one.Scale(At(0, 1), At(1, At(0, 1))); break;
                    case "rotate": one.RotateAt(At(0), At(1), At(2)); break;
                    case "matrix" when n.Count == 6: one = new Matrix(n[0], n[1], n[2], n[3], n[4], n[5]); break;
                    default: throw new FormatException($"无法识别 SVG 里的 transform「{m.Value}」");
                }
                all.Prepend(one);   // 写在后面的先作用
            }
            return new MatrixTransform(all);
        }

        private static List<double> Numbers(string text) => Regex.Matches(text, @"[-+]?(\d+\.?\d*|\.\d+)([eE][-+]?\d+)?").Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).ToList();

        private static double Size(string? text, double or) => text != null && Numbers(text) is { Count: > 0 } n ? n[0] : or;

        private static Drawing Frozen(Drawing d) { d.Freeze(); return d; }
    }
}
