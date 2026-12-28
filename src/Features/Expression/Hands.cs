#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;
using LolisChat.Kernel.Time;

namespace LolisChat.Features.Expression
{
    /// <summary>
    /// 她伸出手、等他点一下来接的动作。动作包里要有三样：<see cref="Graph"/> 一口气演完的整段（这个设置关着、或者下面两样不全时用），
    /// <see cref="Reach"/> 伸手、举着等、放下（A / B / C），<see cref="Got"/> 接到以后演完的一段。
    /// </summary>
    /// <param name="Graph">整段的动画名，和 <see cref="MoodActions"/> 里的一样。</param>
    /// <param name="Why">写进心气、身体记事的说法（<see cref="MoraleWhy"/>）。</param>
    /// <param name="Invite">鼠标停在她身上时的提示。</param>
    public sealed record Hand(string Graph, string Why, string Invite)
    {
        public string Reach => Graph + "reach";
        public string Got => Graph + "got";
    }

    /// <summary>能接的手。加一个：这里登记一行，说法另在 <see cref="MoraleWhy"/>、身体记事里各写一句。</summary>
    public static class Hands
    {
        public static readonly Hand[] All =
        {
            new Hand("highfive", MoraleWhy.HighFive, "点一下，和她击掌"),
            new Hand("hug", MoraleWhy.Hug, "点一下，抱抱她"),
            new Hand("pinky", MoraleWhy.Pinky, "点一下，和她拉钩"),
        };

        /// <summary>整段的动画名 → 哪只手；不是伸手的动作是 null。</summary>
        public static Hand? Of(string? graph) => All.FirstOrDefault(h => h.Graph == graph);
        /// <summary>伸手那一段的动画名 → 哪只手。</summary>
        public static Hand? Reaching(string? pose) => All.FirstOrDefault(h => h.Reach == pose);
    }

    /// <summary>
    /// 伸手怎么走：起手 → 举着等 → 他点了就演接到以后的一段，没点就放下，什么都不扣。
    /// 话说完 <see cref="WaitSeconds"/> 秒没人接就放下；话再长，举手也不超过 <see cref="MaxSeconds"/> 秒。
    /// 不等回复、不张嘴：气泡自己出，和手互不影响。
    /// </summary>
    public sealed class HandRun : PoseRun
    {
        public const double WaitSeconds = 8, MaxSeconds = 30;

        private DateTime? _out;
        private DateTime _quiet;
        private bool _taken, _lower;

        public HandRun(Hand hand, bool rise = false) : base(hand.Reach, rise) => Hand = hand;

        public Hand Hand { get; }

        /// <summary>伸着手，还没人接：这时候点她算数。</summary>
        public bool Open => !_taken && !_lower && Step is PoseStep.Rise or PoseStep.Start or PoseStep.Hold;

        /// <summary>从伸手到接完演完：这期间点她都算在这件事里，不算摸她。</summary>
        public bool Busy => Open || _taken && Step != PoseStep.Done;

        /// <summary>他接了。真的接上返回 true；已经接过、手已经放下的是 false。</summary>
        public bool Take()
        {
            if (!Open) return false;
            return _taken = true;
        }

        /// <summary>不用等了（那句话最后没说出来）：这一段播完就放下。已经接上的照样演完。</summary>
        public void Lower() => _lower = true;

        public override void Speak() { }

        public override PoseStep Next(DateTime now, bool typing, bool bubble) => Step = Step switch
        {
            PoseStep.Rise => _lower && !_taken ? PoseStep.Done : PoseStep.Start,
            PoseStep.Start or PoseStep.Hold => _taken ? PoseStep.Got : Stay(now, typing) ? PoseStep.Hold : PoseStep.End,
            _ => PoseStep.Done,
        };

        private bool Stay(DateTime now, bool typing)
        {
            if (_out == null) _out = _quiet = now;
            if (typing) _quiet = now;
            return !_lower && (now - _quiet).TotalSeconds is >= 0 and < WaitSeconds && Later.Within(_out.Value, now, TimeSpan.FromSeconds(MaxSeconds));
        }
    }

    /// <summary>
    /// 他点她、我们当场收下的那几下。VPet 从按下那一刻起等满长按的时间，才认出那是「点一下」、去播摸头：那时候抵掉，不让它把击掌顶了。
    /// 每一下都记着 VPet 该什么时候来问：早来的是更早的那一下（她伸手以前点的），不归这里管；过了时候还没来的作废，免得把后来真的摸头吞掉。
    /// 界面线程记，VPet 的后台线程抵。时间用毫秒计数，不看钟。
    /// </summary>
    public sealed class OwedClicks
    {
        /// <summary>VPet 可能早来这么一点（系统计时一格十几毫秒），也可能晚来这么久（它忙的时候）。</summary>
        public const long EarlyMs = 30, LateMs = 1500;

        private readonly object _sync = new object();
        private readonly List<long> _due = new List<long>();

        /// <summary>收下一下。due：VPet 该什么时候来问（按下的时刻 + 长按的时间）。</summary>
        public void Owe(long due) { lock (_sync) _due.Add(due); }

        /// <summary>VPet 认出了一下：是我们收下过的就抵掉一下，返回 true。</summary>
        public bool Settle(long now)
        {
            lock (_sync)
            {
                _due.RemoveAll(d => now > d + LateMs);
                int i = _due.FindIndex(d => now >= d - EarlyMs);
                if (i < 0) return false;
                _due.RemoveAt(i);
                return true;
            }
        }
    }
}
