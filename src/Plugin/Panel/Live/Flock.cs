#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 一群各自会挪的小图。每个认一个主人（一片花瓣、一颗星），图不变就只改它的位置、浓淡，不重画。
    /// 每一轮：该在的都 <see cref="Put"/> 一遍，最后 <see cref="Sweep"/> 收走没再出现的。先放的在下面。
    /// </summary>
    internal sealed class Flock : FrameworkElement
    {
        private sealed class One : DrawingVisual
        {
            public readonly MatrixTransform Place = new MatrixTransform();
            public Drawing? Shape;
            public int Seen;
        }

        private readonly VisualCollection _all;
        private readonly Dictionary<object, One> _by = new Dictionary<object, One>();
        private int _round;

        public Flock()
        {
            _all = new VisualCollection(this);
            IsHitTestVisible = false;
        }

        /// <summary>画着几个。测试看。</summary>
        internal int Count => _all.Count;

        protected override int VisualChildrenCount => _all.Count;
        protected override Visual GetVisualChild(int index) => _all[index];

        public void Put(object owner, Drawing shape, Matrix at, double opacity)
        {
            if (!_by.TryGetValue(owner, out var one))
            {
                _by[owner] = one = new One();
                one.Transform = one.Place;
                _all.Add(one);
            }
            if (!ReferenceEquals(one.Shape, shape))
            {
                one.Shape = shape;
                using var dc = one.RenderOpen();
                dc.DrawDrawing(shape);
            }
            if (one.Place.Matrix != at) one.Place.Matrix = at;
            if (System.Math.Abs(one.Opacity - opacity) > 0.004) one.Opacity = opacity;
            one.Seen = _round;
        }

        public void Sweep()
        {
            if (_by.Values.Any(o => o.Seen != _round))
                foreach (var (owner, one) in _by.Where(p => p.Value.Seen != _round).ToList())
                {
                    _by.Remove(owner);
                    _all.Remove(one);
                }
            _round++;
        }

        /// <summary>一张图正中摆在 (x, y)：先缩放（flip 压扁）、转 turn 度，再整个压低到 lie 成高。</summary>
        public static Matrix At(Art art, double x, double y, double scale, double turn = 0, double flip = 1, double lie = 1)
        {
            var at = Matrix.Identity;
            at.Translate(-art.Box.X - art.Box.Width / 2, -art.Box.Y - art.Box.Height / 2);
            at.Scale(scale, scale * flip);
            if (turn != 0) at.Rotate(turn);
            if (lie != 1) at.Scale(1, lie);
            at.Translate(x, y);
            return at;
        }
    }
}
