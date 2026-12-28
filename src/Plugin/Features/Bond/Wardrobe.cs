#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LolisChat.Features.Bond;

namespace LolisChat.Plugin
{
    /// <summary>气泡的一种样子：底色、边色、名字的颜色，右上角一枚小图案（可以没有）。</summary>
    internal sealed record BubbleDress(Brush Fill, Brush Edge, Brush Name, Drawing? Mark);

    /// <summary>
    /// 一张纸：右下角的卡片、回忆册里的贴纸和纸条都写在上面。底（带花纹）、同色不带花纹的、细边、外面一圈两色斜条（可以没有）、角上一枚；
    /// Rim：摆在桌面上时外面那条深一点的边。Inside：写在纸上的按钮、入口跟着什么颜色。
    /// </summary>
    internal sealed record PaperDress(Brush Page, SolidColorBrush Fill, SolidColorBrush Edge, SolidColorBrush Rim, Brush Tape, Brush? Band, Drawing? Mark, PanelDress Inside);

    /// <summary>聊天的话框，两边各一身；头顶的输入框也穿这一身（<see cref="LolisTalkBox.Wear"/>）。Cap：坐在她那边上沿的一枚；Hang：吊在下沿的一枚；Button：输入框里按钮停上去的颜色。</summary>
    internal sealed record ChatDress(TalkDress Hers, TalkDress His, Art? Cap, Art? Hang, Brush Button);

    /// <summary>话框的一边：底（带花纹）、同色不带花纹的、边、里面一圈虚线、上沿和下沿接起来的花边、角上一枚。没有的是 null。画法见 <see cref="TalkTrim"/>。</summary>
    internal sealed record TalkDress(Brush Page, SolidColorBrush Fill, SolidColorBrush Edge, SolidColorBrush? Stitch, Strip? Top, Strip? Bottom, Art? Mark);

    /// <summary>横着接起来的一条花边：刷子（从原点铺起）和它的画幅。画幅从零上面开始的（比如压在屋檐上的雪）探出边外。</summary>
    internal sealed record Strip(Brush Paint, Rect Box);

    /// <summary>摸头特效：几种图案、各占几份；往上飘还是喷出来；放大几成；「摸摸头 ×N」那行字前头的一枚和字的颜色（null = 照旧粉色）。</summary>
    internal sealed record PatDress((Art art, double share)[] Set, bool Bursts, double Size, Drawing Sign, Color? Word)
    {
        /// <summary>冒一颗用哪个图案。roll：0~1 的随机数。</summary>
        public Art Pick(double roll)
        {
            roll *= Set.Sum(s => s.share);
            foreach (var (art, share) in Set) if ((roll -= share) < 0) return art;
            return Set[^1].art;
        }
    }

    /// <summary>
    /// 衣柜：目录（<see cref="Looks"/>）里每一件画出来是什么样。颜色、图案都从内容包来（<see cref="PackModule"/> 读好了放进来），这里只管配成画刷。
    /// 都是冻住的，哪个线程都能用；认不出的 Id（那个包停用了）是 null，用的地方就照原来的画。
    /// </summary>
    internal static class Wardrobe
    {
        private static volatile IReadOnlyDictionary<string, object> _all = new Dictionary<string, object>();

        /// <summary>整份换上。art：哪一件的哪个文件画成什么样。</summary>
        public static void Load(IEnumerable<LookItem> looks, Func<LookItem, string, Art> art) =>
            _all = looks.ToDictionary(l => l.Id, l => Make(l, file => art(l, file)));

        public static BubbleDress? Bubble(string? id) => Of<BubbleDress>(id);

        public static PaperDress? Paper(string? id) => Of<PaperDress>(id);

        public static ChatDress? Chat(string? id) => Of<ChatDress>(id);

        public static PanelDress? Panel(string? id) => Of<PanelDress>(id);

        /// <summary>没选、认不出这个 Id 是 null：照旧冒爱心字。</summary>
        public static PatDress? Pat(string? id) => Of<PatDress>(id);

        /// <summary>画成多大的一枚。不吃鼠标。</summary>
        public static Image Icon(Drawing shape, double size) => new Image { Source = Picture(shape), Width = size, Height = size, Stretch = Stretch.Uniform, IsHitTestVisible = false };

        private static ImageSource Picture(Drawing shape)
        {
            var source = new DrawingImage(shape);
            source.Freeze();
            return source;
        }

        private static T? Of<T>(string? id) where T : class => id != null && _all.TryGetValue(id, out var x) ? x as T : null;

        // ---------------- 配色 ----------------

        private static object Make(LookItem look, Func<string, Art> art)
        {
            if (look.Kind == LookKind.Pat) return new PatDress(look.Art.Select(a => (art(a.File), a.Share)).ToArray(), look.Bursts, look.Size, art(look.Sign ?? look.Art[0].File).Shape, look.Word is { } word ? Of(word) : null);
            var d = look.Dress!;
            Drawing? Shape(string? file) => file == null ? null : art(file).Shape;
            var mark = Shape(d.Mark);
            return look.Kind switch
            {
                LookKind.Bubble => new BubbleDress(Solid(d.Fill), Solid(d.Edge), Solid(d.Title ?? LookColor.Black), mark),
                LookKind.Chat => new ChatDress(Talk(d.Hers!, art), Talk(d.His!, art), d.Cap == null ? null : art(d.Cap), d.Hang == null ? null : art(d.Hang), Solid(d.Edge.Toward(LookColor.Black, 0.25))),
                LookKind.Panel => Panel(d, art, mark, Shape(d.Bead), Shape(d.Scene)),
                _ => Paper(d, mark),
            };
        }

        private static TalkDress Talk(LookTalk t, Func<string, Art> art)
        {
            Strip? Edging(string? file) => file == null ? null : new Strip(Tiled(art(file)), art(file).Box);
            return new TalkDress(t.Tile == null ? Solid(t.Fill) : Tiled(art(t.Tile), t.Fill), Solid(t.Fill), Solid(t.Edge), t.Stitch is { } s ? Solid(s) : null, Edging(t.Top), Edging(t.Bottom), t.Mark == null ? null : art(t.Mark));
        }

        /// <summary>写在纸上、页面上的字是这个颜色；边要显眼一点时往它那边挪。</summary>
        private static readonly LookColor Night = new LookColor(0x2E, 0x32, 0x38);
        /// <summary>灰的小字（和 <see cref="SettingsTheme.SubText"/> 一个颜色）：底深一点的纸上再压深一点。</summary>
        private static readonly LookColor Quiet = new LookColor(0x86, 0x8C, 0x96);

        /// <summary>没穿皮肤的那一身。</summary>
        public static readonly PanelDress PlainPanel = Colored(new LookColor(0xF8, 0xF9, 0xFA), new LookColor(0xEE, 0xF0, 0xF4), new LookColor(0xE2, 0xE5, 0xEB), new LookColor(0x5B, 0x6B, 0x85));

        private static PanelDress Panel(LookDress d, Func<string, Art> art, Drawing? mark, Drawing? bead, Drawing? scene)
        {
            var plain = Colored(d.Fill, d.Side ?? d.Fill, d.Edge, d.Accent ?? d.Edge);
            return plain with
            {
                Page = d.Tile == null ? Paper(d) : Tiled(art(d.Tile), d.Fill),
                Knob = bead == null ? plain.Knob : Picture(bead), Bead = bead == null ? null : Picture(bead), Scene = scene == null ? null : Picture(scene), Mark = mark,
                Live = Live(d, art),
                Trim = d.Trim == null ? null : Tiled(art(d.Trim)), TrimHigh = d.Trim == null ? 0 : Math.Min(MaxTrim, art(d.Trim).Box.Height),
            };
        }

        /// <summary>会动的那几样。只写了 fall 的，照平常的样子飘、堆。</summary>
        private static LiveDress? Live(LookDress d, Func<string, Art> art)
        {
            if (d.Live == null && d.Fall.Length == 0) return null;
            var plan = d.Live ?? new LookLive();
            Art[] All(string[] files, double most) => files.Select(f => SvgArt.Within(art(f), most, most)).ToArray();
            Art? Lone(string? file, double most) => file == null ? null : SvgArt.Within(art(file), most, most);
            ImageSource? One(string? file) => file == null ? null : Picture(art(file).Shape);
            return new LiveDress(plan)
            {
                Fall = All(d.Fall, FallPlan.MaxSize), Stars = All(plan.Stars, FallPlan.MaxSize), Flyer = Lone(plan.Flyer, MaxMover), Light = plan.Light is { } light ? Of(light) : null,
                Walker = plan.Walker is { } w ? new LiveWalker(All(w.Walk, MaxMover), All(w.Sit, MaxMover), All(w.Lick, MaxMover), All(w.Nap, MaxMover), All(w.Stretch, MaxMover), All(w.Pet, MaxMover)) : null,
                Scene = One(plan.Scene), Glow = One(plan.Glow), Boat = Lone(plan.Boat, MaxMover), Smoke = plan.Smoke is { } smoke ? Of(smoke.Color) : null,
                Waves = plan.Waves.Select(f => SvgArt.Within(art(f), 400, MaxTrim)).Select(a => new Strip(Tiled(a), a.Box)).ToArray(), Trim = plan.Trim.Select(f => Tiled(art(f))).ToArray(),
                Rim = Solid(d.Edge.Toward(Night, 0.05)), Ink = Of((d.Accent ?? d.Edge).Toward(LookColor.White, 0.35)),
            };
        }

        /// <summary>铺开的花纹缩小几成（小样、她身边的小卡片用）。</summary>
        public static Brush? Shrunk(Brush? brush, double to)
        {
            if (brush is not DrawingBrush pattern) return brush;
            var small = pattern.Clone();
            small.Viewport = new Rect(0, 0, pattern.Viewport.Width * to, pattern.Viewport.Height * to);
            small.Freeze();
            return small;
        }

        /// <summary>四个颜色配出一身：别的深深浅浅都从这四个来。</summary>
        private static PanelDress Colored(LookColor fill, LookColor side, LookColor edge, LookColor accent) => new PanelDress
        {
            Page = Solid(fill), Paper = Solid(fill), Side = Solid(side), SideHover = Solid(side.Toward(LookColor.White, 0.45)), Edge = Solid(edge),
            Accent = Solid(accent), AccentHover = Solid(accent.Toward(LookColor.Black, 0.1)), Ink = Solid(accent.AsInk(fill)),
            Soft = Solid(LookColor.White.Toward(accent, 0.16)), Focus = Solid(LookColor.White.Toward(accent, 0.5)),
            Gray = Solid(Quiet.AsInk(fill, LookColor.Grey)), Line = Solid(fill.Toward(accent, 0.18)), Dot = Solid(fill.Toward(accent, 0.45)),
            Knob = Ring(accent),
        };

        /// <summary>心气条头上没有小珠时的那个圈。</summary>
        private static ImageSource Ring(LookColor c)
        {
            var ring = new GeometryDrawing(Brushes.White, new Pen(Solid(c), 2), new EllipseGeometry(new Point(8, 8), 7, 7));
            ring.Freeze();
            return Picture(ring);
        }

        /// <summary>一种贴纸样式的纸。写在上面的按钮是纸边那个颜色的深色。</summary>
        private static PaperDress Paper(LookDress d, Drawing? mark) =>
            Sheet(Paper(d), d.Fill, d.Edge, d.Edge.Toward(d.Fill, 0.2), d.Edge2 is { } second ? Stripes(d.Edge, second) : null, mark, Colored(d.Fill, d.Fill, d.Edge, d.Edge.Deep()));

        /// <summary>没选贴纸样式：白纸，边和按钮跟着主面板现在这一身。</summary>
        public static PaperDress PlainPaper(PanelDress panel)
        {
            var c = panel.Edge.Color;
            var edge = new LookColor(c.R, c.G, c.B);
            return Sheet(Brushes.White, LookColor.White, edge, edge.Toward(Night, 0.08), null, null, panel);
        }

        private static PaperDress Sheet(Brush page, LookColor fill, LookColor edge, LookColor tape, Brush? band, Drawing? mark, PanelDress inside) =>
            new PaperDress(page, Solid(fill), Solid(edge), Solid(edge.Toward(Night, 0.26)), Solid(tape), band, mark, inside);

        /// <summary>花边最多多高。</summary>
        private const double MaxTrim = 24;
        /// <summary>会走、会飞、会漂的最大多少像素。</summary>
        private const double MaxMover = 48;

        /// <summary>一张小图按画幅一块一块接着铺；paper：先垫一层底色。</summary>
        private static Brush Tiled(Art art, LookColor? paper = null)
        {
            var one = new DrawingGroup();
            if (paper is { } c) one.Children.Add(new GeometryDrawing(new SolidColorBrush(Of(c)), null, new RectangleGeometry(art.Box)));
            one.Children.Add(art.Shape);
            return Frozen(new DrawingBrush(one) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, art.Box.Width, art.Box.Height), ViewportUnits = BrushMappingMode.Absolute, Viewbox = art.Box, ViewboxUnits = BrushMappingMode.Absolute });
        }

        private static Color Of(LookColor c) => Color.FromRgb(c.R, c.G, c.B);

        private static SolidColorBrush Solid(LookColor c)
        {
            var b = new SolidColorBrush(Of(c));
            b.Freeze();
            return b;
        }

        /// <summary>两色斜条，绕着边走一圈。</summary>
        private static Brush Stripes(LookColor a, LookColor b)
        {
            var stops = new GradientStopCollection { new GradientStop(Of(a), 0), new GradientStop(Of(a), 0.5), new GradientStop(Of(b), 0.5), new GradientStop(Of(b), 1) };
            return Frozen(new LinearGradientBrush(stops, new Point(0, 0), new Point(8.5, 8.5)) { MappingMode = BrushMappingMode.Absolute, SpreadMethod = GradientSpreadMethod.Repeat });
        }

        /// <summary>带花纹的纸：一小块平铺开。</summary>
        private static Brush Paper(LookDress d)
        {
            if (d.Ink is not { } ink || d.Pattern.Length == 0) return Solid(d.Fill);
            double cell = d.Pattern == "dots" ? 18 : d.Pattern == "lines" ? 22 : 20;
            var line = new Pen(new SolidColorBrush(Of(ink)), 1);
            var tile = new DrawingGroup();
            tile.Children.Add(new GeometryDrawing(new SolidColorBrush(Of(d.Fill)), null, new RectangleGeometry(new Rect(0, 0, cell, cell))));
            switch (d.Pattern)
            {
                case "dots":
                    foreach (var at in new[] { new Point(cell * 0.25, cell * 0.25), new Point(cell * 0.75, cell * 0.75) })
                        tile.Children.Add(new GeometryDrawing(new SolidColorBrush(Of(ink)), null, new EllipseGeometry(at, 2, 2)));
                    break;
                default:
                    tile.Children.Add(new GeometryDrawing(null, line, new LineGeometry(new Point(0, cell - 0.5), new Point(cell, cell - 0.5))));
                    if (d.Pattern == "grid") tile.Children.Add(new GeometryDrawing(null, line, new LineGeometry(new Point(cell - 0.5, 0), new Point(cell - 0.5, cell))));
                    break;
            }
            return Frozen(new DrawingBrush(tile) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, cell, cell), ViewportUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, cell, cell), ViewboxUnits = BrushMappingMode.Absolute });
        }

        private static Brush Frozen(Brush b) { b.Freeze(); return b; }
    }
}
