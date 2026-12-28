#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace LolisChat.Features.Expression
{
    /// <summary>一块字在她头边那一列里占的地方。</summary>
    public sealed class SideSlot
    {
        /// <summary>只有它自己时该在的高度。</summary>
        public double Natural;
        public double Height;
        /// <summary>现在的高度；还没排过是 NaN。</summary>
        public double Top = double.NaN;
        /// <summary>正在往下沉、往上飘：连走到的地方一起占着。</summary>
        public bool Sinking, Rising;

        internal double From => Rising ? Top - SideColumn.Rise : Top;
        internal double To => Top + Height + (Sinking ? SideColumn.Sink : 0);
    }

    /// <summary>散的时候往哪走。</summary>
    public enum LeaveWay { Stay, Up, Down }

    /// <summary>
    /// 她头边那一列字怎么排：每次有变化（来了新的、多了一格、换了行、她变大变小）把还在的都重排一遍，谁也不压着谁。
    /// 只算位置，不碰界面。
    /// </summary>
    public static class SideColumn
    {
        /// <summary>两块之间空多少；往上飘、往下沉多少；数值那格最宽多少，至少要多少才放得下（两项）。</summary>
        public const double Gap = 6, Rise = 64, Sink = 30, MaxRow = 230, MinRow = 130;

        /// <summary>
        /// 排一遍（slots 按来的先后）。已经在的不往上跳，上面那块长高了就往下让；新来的放在它该在的高度，有人占着就往下找第一个空得下的地方——
        /// 上面空出来了就用上面的，一直有字来也不会越排越低。
        /// </summary>
        public static void Stack(IEnumerable<SideSlot> slots)
        {
            var all = slots.ToList();
            var placed = all.Where(s => !double.IsNaN(s.Top)).OrderBy(s => s.Top).ToList();
            double floor = double.NegativeInfinity;
            foreach (var s in placed)
            {
                s.Top = Math.Max(s.Top, floor);
                floor = s.To + Gap;
            }
            foreach (var s in all.Where(s => double.IsNaN(s.Top)))
            {
                double top = s.Natural;
                foreach (var p in placed)
                    if (p.From < top + s.Height + Gap && top < p.To + Gap) top = p.To + Gap;
                s.Top = top;
                placed.Insert(placed.Count(p => p.Top <= top), s);
            }
        }

        /// <summary>散的时候往哪走（index：从上往下数第几块）：加的往上飘，全是减的往下沉；要穿过别的字才走得了的，原地淡掉。</summary>
        public static LeaveWay Way(int index, int count, bool still, bool down) =>
            still ? LeaveWay.Stay : down ? (index == count - 1 ? LeaveWay.Down : LeaveWay.Stay) : index == 0 ? LeaveWay.Up : LeaveWay.Stay;

        /// <summary>
        /// 这一列放在头的哪边、有多宽：平常在右边；右边连两项都放不下、左边又宽些时，整列换到左边。
        /// min、max 是这一列能用的左右两头（伴随层窗口和屏幕里更近的）。
        /// </summary>
        public static (bool Left, double Room) Side(double headLeft, double headRight, double min, double max)
        {
            double right = max - headRight, left = headLeft - min;
            bool flip = right < MinRow && left > right;
            return (flip, Math.Clamp(flip ? left : right, MinRow, MaxRow));
        }

        /// <summary>一块的左边在哪：右边那列左对齐，放不下就往左挪一点（和原来的心气飘字一样）；左边那列右对齐。</summary>
        public static double X(bool left, double headLeft, double headRight, double min, double max, double width) =>
            left ? Math.Max(min, headLeft - width) : Math.Min(headRight, max - width);
    }
}
