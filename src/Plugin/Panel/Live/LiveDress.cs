#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using LolisChat.Features.Bond;

namespace LolisChat.Plugin
{
    /// <summary>一身皮肤会动的那几样，图都读好、画刷都配好了。怎么动照 <see cref="Plan"/>。没有的那样是空的、是 null。</summary>
    internal sealed record LiveDress(LookLive Plan)
    {
        public IReadOnlyList<Art> Fall { get; init; } = Array.Empty<Art>();
        public IReadOnlyList<Art> Stars { get; init; } = Array.Empty<Art>();
        public LiveWalker? Walker { get; init; }
        public Art? Flyer { get; init; }
        public Color? Light { get; init; }
        /// <summary>输入卡片里的：动起来时的景、一明一暗的那层、一层层浪、船。</summary>
        public ImageSource? Scene { get; init; }
        public ImageSource? Glow { get; init; }
        public IReadOnlyList<Strip> Waves { get; init; } = Array.Empty<Strip>();
        public Art? Boat { get; init; }
        /// <summary>烟囱的烟什么颜色；没有就是不冒烟。</summary>
        public Color? Smoke { get; init; }
        /// <summary>叠在上沿花边上、轮流亮的几层。</summary>
        public IReadOnlyList<Brush> Trim { get; init; } = Array.Empty<Brush>();
        /// <summary>纸飞机身后那几道线的颜色。</summary>
        public Color Ink { get; init; }
        /// <summary>积雪描边的颜色。</summary>
        public Brush Rim { get; init; } = Brushes.Transparent;

        /// <summary>输入卡片上沿要空出多高。</summary>
        public double Room => Math.Max(Plan.Room(Fall.Count > 0), (Walker?.Sit[0].Box.Height ?? 0) - 2);   // 别的内容包的小动物可能更高
    }

    /// <summary>走来走去的小动物，一个动作几张图。</summary>
    internal sealed record LiveWalker(IReadOnlyList<Art> Walk, IReadOnlyList<Art> Sit, IReadOnlyList<Art> Lick, IReadOnlyList<Art> Nap, IReadOnlyList<Art> Stretch, IReadOnlyList<Art> Pet)
    {
        public Art Of(Stroll cat) => (cat.Does switch { Stroll.Doing.Walk => Walk, Stroll.Doing.Lick => Lick, Stroll.Doing.Nap => Nap, Stroll.Doing.Stretch => Stretch, Stroll.Doing.Pet when Pet.Count > 0 => Pet, _ => Sit })[cat.Frame];

        public Stroll Start(int seed) => new Stroll((Walk.Count, Sit.Count, Lick.Count, Nap.Count, Stretch.Count, Pet.Count), seed);
    }

    /// <summary>这会儿页面多大，输入卡片在哪（这一栏没有就是 null）。坐标从页面左上角算。</summary>
    internal readonly record struct LiveRoom(double Wide, double High, Rect? Ledge);

    /// <summary>会动的一样东西：垫在内容后头的一层、盖在内容前头的一层，要哪个给哪个。都不吃鼠标，能点的只有 <see cref="Hand"/>。</summary>
    internal abstract class LiveBit
    {
        public UIElement? Back { get; protected init; }
        public UIElement? Front { get; protected init; }
        /// <summary>点得着的那一块（看不见，跟着它走）。</summary>
        public UIElement? Hand { get; protected init; }
        /// <summary>这会儿动得快，要一秒五六十步才顺；平常一秒二十来步。</summary>
        public virtual bool Lively => false;

        /// <summary>过了 seconds 秒。</summary>
        public abstract void Step(double seconds, LiveRoom room);

        /// <summary>这一身要动的几样。</summary>
        public static IReadOnlyList<LiveBit> Of(LiveDress d)
        {
            var all = new List<LiveBit>();
            if (d.Light is { } light) all.Add(new LightBit(light));
            if (d.Stars.Count > 0) all.Add(new StarsBit(d.Stars));
            if (d.Fall.Count > 0) all.Add(new FallBit(d));
            if (d.Flyer is { } plane) all.Add(new FlyerBit(plane, d.Ink));
            if (d.Walker is { } cat) all.Add(new WalkerBit(cat));
            return all;
        }
    }
}
