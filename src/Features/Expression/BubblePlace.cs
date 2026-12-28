using System;
using LolisChat.Core;

namespace LolisChat.Features.Expression
{
    /// <summary>
    /// 她自己的气泡放哪：优先头顶正上方（尾巴朝下指着头）；上面放不下就放头的右边、再不行左边（尾巴朝她）；都不行放头下面。
    /// 坐标是屏幕上的设备无关单位；只用简单的矩形，不依赖 WPF（好测）。
    /// </summary>
    public static class BubblePlace
    {
        public enum Side { Above, Right, Left, Below }

        public readonly struct Box
        {
            public readonly double X, Y, W, H;
            public Box(double x, double y, double w, double h) { X = x; Y = y; W = w; H = h; }
            public double Right => X + W;
            public double Bottom => Y + H;
            public double CenterX => X + W / 2;
            public double CenterY => Y + H / 2;
        }

        /// <summary>head = 她头部那块（屏幕坐标），w/h = 气泡（含尾巴）大小，work = 屏幕工作区，gap = 离头多远。返回左上角和朝向。</summary>
        public static (double x, double y, Side side) Choose(Box head, double w, double h, Box work, double gap = 6)
        {
            // 头顶：水平居中对着头，左右夹在屏幕里
            double ax = Clamp(head.CenterX - w / 2, work.X + 4, work.Right - 4 - w);
            double ay = head.Y - gap - h;
            if (ay >= work.Y + 2) return (ax, ay, Side.Above);

            // 右边 / 左边：竖直方向对着头的上半截，夹在屏幕里
            double sy = Clamp(head.Y - h * 0.25, work.Y + 4, work.Bottom - 4 - h);
            double rx = head.Right + gap;
            if (rx + w <= work.Right - 2) return (rx, sy, Side.Right);
            double lx = head.X - gap - w;
            if (lx >= work.X + 2) return (lx, sy, Side.Left);

            // 实在没地方：放在头下面
            return (ax, Clamp(head.Bottom + gap, work.Y + 4, work.Bottom - 4 - h), Side.Below);
        }

        private static double Clamp(double v, double lo, double hi) => hi < lo ? lo : Math.Min(Math.Max(v, lo), hi);

        /// <summary>
        /// 气泡要停多久（秒）：VPet 本来的停留（timeleft 格数 × 0.2 秒）和设置的 holdSeconds 取大；
        /// 过程提示（「想一想…」）不加长。打字时间另算。
        /// </summary>
        public static double HoldSeconds(int vpetTicks, double holdSeconds, bool hold) =>
            (hold ? BubbleHold.Ticks(vpetTicks, holdSeconds) : vpetTicks) * 0.2;
    }
}
