#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace LolisChat.Features.Bond
{
    /// <summary>一架飞过页面的纸飞机：从一边进来，微微起伏，有时打个圈，从另一边出去，身后留一段慢慢淡掉的线。只算在哪、机头朝哪，不碰界面。</summary>
    public sealed class Glider
    {
        /// <summary>打一个圈几秒；进出时在页面外多远；身后的线留几秒、隔多远记一点。圈顶离页面上沿至少这么远。</summary>
        public const double LoopSeconds = 1.9, Outside = 60, TrailSeconds = 1.15, TrailStep = 8, Clear = 22;

        /// <summary>身后的线上的一点：Age 从 0（刚经过）到 1（该没了）。</summary>
        public readonly record struct Dot(double X, double Y, double Age);

        private readonly List<(double x, double y, double at)> _trail = new List<(double, double, double)>();
        private readonly double _pace, _aim, _wave, _loopAt;
        private double _wait, _clock, _loop;
        private bool _looped, _away;

        /// <param name="wait">过几秒再进来。</param>
        /// <param name="from">从多高的地方进来、大概往多高飞，0~1。</param>
        /// <param name="pace">一秒飞多少像素。</param>
        public Glider(bool right, double wait, double from, double aim, double pace, double wide, double high, Random roll)
        {
            (Right, _wait, _aim, _pace) = (right, wait, aim, pace);
            X = right ? -Outside : wide + Outside;
            Y = high * from;
            _wave = roll.NextDouble() * 6;
            Size = 0.88 + roll.NextDouble() * 0.3;
            _looped = roll.NextDouble() < 0.6;   // 多半就这么飞过去，不打圈
            _loopAt = (wide * (0.3 + roll.NextDouble() * 0.35) + Outside) / _pace;
        }

        public double X { get; private set; }
        public double Y { get; private set; }
        /// <summary>画多大（远一点的小一点）。</summary>
        public double Size { get; }
        /// <summary>往右飞；往左飞的画的时候左右翻过来。</summary>
        public bool Right { get; }
        /// <summary>机头抬起多少度（往上为正，按往右飞算）。</summary>
        public double Pitch { get; private set; }
        /// <summary>飞出去了，线也淡完了。</summary>
        public bool Gone => _away && _trail.Count == 0;
        /// <summary>从旧到新。</summary>
        public IEnumerable<Dot> Trail => _trail.Select(t => new Dot(t.x, t.y, Math.Clamp((_clock - t.at) / TrailSeconds, 0, 1)));

        public void Step(double seconds, double wide, double high)
        {
            if ((_wait -= seconds) > 0) return;
            _clock += seconds;
            _trail.RemoveAll(t => _clock - t.at >= TrailSeconds);
            if (_away) return;
            if (_loop > 0) _loop -= seconds;
            else if (!_looped && _clock >= _loopAt) { _looped = true; if (Y > _pace * LoopSeconds / Math.PI + Clear) _loop = LoopSeconds; }   // 头顶不够高就不打，免得圈顶出了页面
            double turn = _loop > 0 ? 360 * (1 - _loop / LoopSeconds) : 0;
            // 平时慢慢往目标高度靠，带一点起伏；打圈时机头一路抬过一整圈
            double level = Math.Clamp((Y - _aim * high) * 0.12, -14, 14) + 9 * Math.Sin(_clock * 1.6 + _wave);
            Pitch = level + turn;
            double rad = Pitch * Math.PI / 180;
            X += (Right ? 1 : -1) * Math.Cos(rad) * _pace * seconds;
            Y -= Math.Sin(rad) * _pace * seconds;
            if (_trail.Count == 0 || Math.Abs(X - _trail[^1].x) + Math.Abs(Y - _trail[^1].y) >= TrailStep) _trail.Add((X, Y, _clock));
            _away = Right ? X > wide + Outside : X < -Outside;
        }
    }

    /// <summary>隔一会儿来一拨纸飞机：两三架，一前一后、有高有低，偶尔一架单飞。</summary>
    public sealed class Flight
    {
        private readonly Random _roll;
        private readonly List<Glider> _planes = new List<Glider>();
        private double _wait = 1.2;   // 头一拨很快就来，之后隔久一点

        public Flight(int seed) => _roll = new Random(seed);

        public IReadOnlyList<Glider> Planes => _planes;

        public void Step(double seconds, double wide, double high)
        {
            if (wide <= 0 || high <= 0) return;
            if (_planes.Count == 0)
            {
                if ((_wait -= seconds) > 0) return;
                Launch(wide, high);
            }
            foreach (var p in _planes) p.Step(seconds, wide, high);
            if (_planes.RemoveAll(p => p.Gone) > 0 && _planes.Count == 0) _wait = 5 + _roll.NextDouble() * 8;
        }

        private void Launch(double wide, double high)
        {
            int count = _roll.NextDouble() is var dice && dice < 0.15 ? 1 : dice < 0.6 ? 2 : 3;
            bool right = _roll.NextDouble() < 0.6;
            double wait = 0;
            // 从上到下分成几条道，一架一条，不会撞在一起
            var lanes = Enumerable.Range(0, count).OrderBy(_ => _roll.Next()).ToList();
            var paces = new Queue<double>(lanes.Select(_ => 155 + _roll.NextDouble() * 55).OrderByDescending(p => p));   // 先来的飞得快，后来的追不上
            foreach (int lane in lanes)
            {
                double Lane() => 0.14 + 0.62 * (lane + 0.2 + _roll.NextDouble() * 0.6) / count;
                _planes.Add(new Glider(right, wait, Lane(), Lane(), paces.Dequeue(), wide, high, _roll));
                wait += 0.45 + _roll.NextDouble() * 0.8;
            }
        }
    }
}
