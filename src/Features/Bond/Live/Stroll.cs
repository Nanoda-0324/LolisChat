#nullable enable
using System;

namespace LolisChat.Features.Bond
{
    /// <summary>
    /// 在输入卡片上沿来回溜达的小猫：走一段、坐一会儿，坐着时舔舔爪子，偶尔盘起来睡一觉，睡醒伸个懒腰。摸它（<see cref="Touch"/>）会高兴，摸醒了伸懒腰，摸多了溜走。只算在哪、在做什么、该画第几张，不碰界面。
    /// </summary>
    public sealed class Stroll
    {
        public enum Doing { Walk, Sit, Lick, Nap, Stretch, Pet }

        /// <summary>摸了一下，它怎么答应：高兴、接着睡（哼一声）、醒了、溜了。</summary>
        public enum Answer { Happy, Purr, Wake, Away }

        /// <summary>一秒走多少像素；走路、舔、睡、伸懒腰一张停多久；坐着时隔多久换一下（甩尾巴、眨眼）、换多久。</summary>
        public const double Pace = 24, WalkFrame = 0.15, LickFrame = 0.26, NapFrame = 1.3, StretchFrame = 0.32, StirFrame = 0.35, PetFrame = 0.32;
        /// <summary>摸一下高兴多久；隔这么久没摸就从头数；醒着摸到第几下溜走、睡着摸到第几下醒；溜走时快几倍；高兴时蹦多高、多久。</summary>
        private const double PetSeconds = 1.7, Calm = 5, HurryTimes = 3.2, HopHigh = 6, HopSeconds = 0.34;
        private const int Enough = 7, Woken = 3;

        private readonly (int walk, int sit, int lick, int nap, int stretch, int pet) _frames;
        private readonly Random _roll;
        private double _left, _clock, _goal, _stir, _clockOdd = double.NegativeInfinity, _alone, _flee;
        private int _odd, _touched;
        private bool _hurry;

        /// <param name="frames">每个动作几张图；没有的动作不做。</param>
        public Stroll((int walk, int sit, int lick, int nap, int stretch, int pet) frames, int seed)
        {
            (_frames, _roll) = (frames, new Random(seed));
            X = double.NaN;
        }

        /// <summary>脚下正中在卡片上从左边数多远；还没站上去是 NaN。</summary>
        public double X { get; private set; }
        public bool Right { get; private set; } = true;
        public Doing Does { get; private set; } = Doing.Sit;
        /// <summary>这个动作的第几张。</summary>
        public int Frame { get; private set; }
        /// <summary>高兴得蹦起来多高。</summary>
        public double Lift => Does == Doing.Pet && _clock < HopSeconds ? HopHigh * Math.Sin(_clock / HopSeconds * Math.PI) : 0;

        /// <summary>他摸了一下。</summary>
        public Answer Touch()
        {
            if (_hurry) return Answer.Away;   // 正溜着呢，叫不住
            if (_alone > Calm) _touched = 0;
            _alone = 0;
            _touched++;
            if (Does == Doing.Nap)
            {
                if (_touched < Woken) return Answer.Purr;
                Begin(_frames.stretch > 0 ? Doing.Stretch : Doing.Sit);
                return Answer.Wake;
            }
            if (_touched >= Enough && _frames.walk > 0)
            {
                _touched = 0;
                _goal = _flee;
                Begin(Doing.Walk);
                _hurry = true;
                return Answer.Away;
            }
            Begin(Doing.Pet);
            return Answer.Happy;
        }

        /// <param name="wide">卡片多宽。</param>
        /// <param name="edge">两头各空出多少不走。</param>
        public void Step(double seconds, double wide, double edge = 34)
        {
            double from = edge, to = Math.Max(edge, wide - edge);
            if (double.IsNaN(X)) { X = from + _roll.NextDouble() * (to - from) * 0.6; Begin(Doing.Sit); }
            X = Math.Clamp(X, from, to);
            _left -= seconds;
            _clock += seconds;
            _alone += seconds;
            _flee = X > (from + to) / 2 ? from + (to - from) * 0.15 : to - (to - from) * 0.15;   // 溜到另一头去
            switch (Does)
            {
                case Doing.Walk:
                    double goal = Math.Clamp(_goal, from, to), step = Pace * (_hurry ? HurryTimes : 1) * seconds;
                    Right = goal >= X;
                    X = Math.Abs(goal - X) <= step ? goal : X + (Right ? step : -step);
                    Frame = Turn(_hurry ? WalkFrame / 2 : WalkFrame, _frames.walk);
                    if (X == goal) Begin(Doing.Sit);
                    break;
                case Doing.Lick:
                    Frame = Turn(LickFrame, _frames.lick);
                    if (_left <= 0) Begin(Doing.Sit);
                    break;
                case Doing.Nap:
                    Frame = Turn(NapFrame, _frames.nap);
                    if (_left <= 0) Begin(_frames.stretch > 0 ? Doing.Stretch : Doing.Sit);
                    break;
                case Doing.Pet:
                    Frame = Turn(PetFrame, _frames.pet);
                    if (_left <= 0) Begin(Doing.Sit);
                    break;
                case Doing.Stretch:   // 从头到尾做一遍
                    Frame = Math.Min((int)(_clock / StretchFrame), _frames.stretch - 1);
                    if (_left <= 0) Begin(Doing.Sit);
                    break;
                default:
                    if (_clock >= _stir) { _odd = _frames.sit > 1 ? 1 + _roll.Next(_frames.sit - 1) : 0; _stir = _clock + 1.6 + _roll.NextDouble() * 2.6; _clockOdd = _clock; }
                    Frame = _odd > 0 && _clock - _clockOdd < StirFrame ? _odd : 0;
                    if (_left <= 0) Next(from, to);
                    break;
            }
        }

        private int Turn(double each, int count) => count < 2 ? 0 : (int)(_clock / each) % count;

        /// <summary>坐够了：多半走一段，有时舔舔爪子，偶尔睡一觉。</summary>
        private void Next(double from, double to)
        {
            double dice = _roll.NextDouble();
            if (dice < 0.38 && _frames.lick > 0) Begin(Doing.Lick);
            else if (dice < 0.48 && _frames.nap > 0) Begin(Doing.Nap);
            else if (_frames.walk > 0 && to - from > 60)
            {
                for (int i = 0; i < 6; i++) { _goal = from + _roll.NextDouble() * (to - from); if (Math.Abs(_goal - X) > 60) break; }
                Begin(Doing.Walk);
            }
            else Begin(Doing.Sit);
        }

        private void Begin(Doing what)
        {
            if (what == Doing.Nap || Does == Doing.Nap) _touched = 0;   // 睡着时和醒着时各数各的
            Does = what;
            Frame = 0;
            _hurry = false;
            (_clock, _odd, _clockOdd, _stir) = (0, 0, double.NegativeInfinity, 1 + _roll.NextDouble() * 1.5);
            _left = what switch
            {
                Doing.Lick => LickFrame * Math.Max(1, _frames.lick) * (4 + _roll.Next(4)),
                Doing.Nap => 18 + _roll.NextDouble() * 20,
                Doing.Stretch => StretchFrame * _frames.stretch,
                Doing.Pet => PetSeconds,
                Doing.Sit => 3 + _roll.NextDouble() * 6,
                _ => double.MaxValue,
            };
        }
    }
}
