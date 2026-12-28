#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace LolisChat.Features.Bond
{
    /// <summary>飘下来的落在输入卡片上沿以后：不堆、一片一片堆着、积成一层雪。</summary>
    public enum PileKind { None, Heap, Snow }

    /// <summary>在输入卡片上沿走来走去的小动物，一个动作几张图。Sit、Nap 的第一张是平常，后面的偶尔换一下（甩尾巴、眨眼）；Stretch 是睡醒了从头到尾做一遍；Pet 是被摸时，没有就用坐着的。</summary>
    public sealed record LookWalker(string[] Walk, string[] Sit, string[] Lick, string[] Nap, string[] Stretch, string[] Pet)
    {
        public IEnumerable<string> Files => Walk.Concat(Sit).Concat(Lick).Concat(Nap).Concat(Stretch).Concat(Pet).Distinct();
    }

    /// <summary>烟从景的哪儿冒出来（景 160 × 40，从左上角数）、什么颜色。</summary>
    public sealed record LookSmoke(double X, double Y, LookColor Color);

    /// <summary>
    /// 主面板皮肤会动的部分，每样都可以没有：都是「哪张图、怎么动」，写在内容包的 <c>live</c> 里。怎么动在这个文件夹里算（不碰界面），画在 Plugin 的 Panel/Live。
    /// </summary>
    public sealed record LookLive
    {
        /// <summary>动起来时，输入卡片里那幅景换成这张（去掉单独会动的东西）；null = 还是原来那张。</summary>
        public string? Scene { get; init; }
        /// <summary>叠在景上慢慢一明一暗的一层（亮着的窗）。</summary>
        public string? Glow { get; init; }
        /// <summary>烟囱冒的烟。</summary>
        public LookSmoke? Smoke { get; init; }
        /// <summary>横着铺满卡片下沿、一直在动的浪，从后往前；漂在最前面那层后头的船。</summary>
        public string[] Waves { get; init; } = Array.Empty<string>();
        public string? Boat { get; init; }
        /// <summary>页面上随处亮一下又暗下去的星星。</summary>
        public string[] Stars { get; init; } = Array.Empty<string>();
        public LookWalker? Walker { get; init; }
        /// <summary>隔一会儿飞过页面几架，机头朝右。</summary>
        public string? Flyer { get; init; }
        /// <summary>斜着照进来的一两束光是什么颜色。</summary>
        public LookColor? Light { get; init; }
        /// <summary>叠在上沿花边上、轮流亮的几层（彩灯）。</summary>
        public string[] Trim { get; init; } = Array.Empty<string>();

        /// <summary>飘下来的怎么堆、最厚多少像素（堆着的一处最多两片，这是再加的上限）、一片躺多少秒；比平常多飘几倍。</summary>
        public PileKind Pile { get; init; } = PileKind.Heap;
        public double PileHigh { get; init; } = 12;
        public double PileSeconds { get; init; } = 45;
        public double Many { get; init; } = 1;

        public IEnumerable<string> Files => new[] { Scene, Glow, Boat, Flyer }.OfType<string>().Concat(Waves).Concat(Stars).Concat(Trim).Concat(Walker?.Files ?? Array.Empty<string>());

        /// <summary>输入卡片上沿要空出多高，走着的、堆着的才不压到最后一句话。</summary>
        public double Room(bool falls) => Math.Max(Walker != null ? 32 : 0, falls && Pile != PileKind.None ? PileHigh + 6 : 0);
    }

    /// <summary>输入卡片的上沿：两头是圆角，上面的东西跟着往下弯。</summary>
    public static class Ledge
    {
        public const double Corner = 18;

        /// <summary>离左边 x 的地方，上沿比中间低多少。</summary>
        public static double Dip(double x, double wide)
        {
            double off = Math.Min(x, wide - x);
            if (off >= Corner) return 0;
            double d = Corner - Math.Max(0, off);
            return Corner - Math.Sqrt(Corner * Corner - d * d);
        }
    }
}
