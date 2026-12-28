#nullable enable
using System;
using System.Linq;

namespace LolisChat.Features.Expression
{
    /// <summary>
    /// 能一直待着的动作：蹲下去以后不马上起来，待上几分钟。动作包里要有两样：<see cref="Graph"/> 一口气演完的整段（下面那样没有时用），
    /// <see cref="Pose"/> 蹲下、待着、起来（A / B / C，待着的那段想有几种就写成 B_1、B_2……）；抬头看他的那段放「<see cref="Pose"/> + hold」，没有就接着待。
    /// </summary>
    /// <param name="Graph">整段的动画名，和 <see cref="LolisChat.Core.MoodActions"/> 里的一样。</param>
    /// <param name="Doing">写进实况的说法，接在「你正」后面。</param>
    public sealed record Stay(string Graph, string Doing)
    {
        public string Pose => Graph + "stay";
    }

    /// <summary>登记能待着的动作。加一个：这里一行。</summary>
    public static class Stays
    {
        public static readonly Stay[] All = { new Stay("drawcircle", "蹲在地上，拿手指一圈一圈地画") };

        /// <summary>整段的动画名 → 哪一个；不是能待着的是 null。</summary>
        public static Stay? Of(string? graph) => All.FirstOrDefault(s => s.Graph == graph);
        /// <summary>待着那一段的动画名 → 哪一个。</summary>
        public static Stay? Posing(string? pose) => All.FirstOrDefault(s => s.Pose == pose);

        /// <summary>待多少分钟。alone：她自己闲着时起意的，待得久；说着话做的，一两分钟就起来。roll 是 0~1 的随机数。</summary>
        public static double Minutes(bool alone, double roll) => alone ? 3 + 5 * roll : 1 + roll;
    }

    /// <summary>
    /// 待着怎么走：起手 → 待着（循环）→ 时候到了收尾。
    /// 他打字、发话、她自己开口时抬头看着他（<see cref="PoseStep.Hold"/>）：只是打字、只是她自言自语的，完了低头接着待；他真的发了话，说完就起来。
    /// </summary>
    public sealed class StayRun : PoseRun
    {
        private readonly DateTime _from;
        private DateTime _until, _quiet;
        private bool _said, _talked, _leave;

        public StayRun(Stay stay, DateTime now, double minutes, bool rise = false) : base(stay.Pose, rise)
        {
            Stay = stay;
            _from = now;
            _until = now.AddMinutes(minutes);
        }

        public Stay Stay { get; }

        /// <summary>待着、抬头看着他：这时候要换样子可以马上换，不用等这一圈转完。</summary>
        public bool Settled => Step is PoseStep.Stay or PoseStep.Hold;
        /// <summary>已经在起来了。</summary>
        public bool Rising => Step is PoseStep.End or PoseStep.Done;

        /// <summary>又想这么待着：从现在起重新算。</summary>
        public void Extend(DateTime now, double minutes)
        {
            var until = now.AddMinutes(minutes);
            if (until > _until) _until = until;
        }

        /// <summary>他发话了：抬头等着，这一轮完了就起来。</summary>
        public void Talked() => _talked = Waiting = true;

        /// <summary>不待了，这一段播完就起来。</summary>
        public void Leave() => _leave = true;

        public override void Speak() => _said = true;

        public override PoseStep Next(DateTime now, bool typing, bool bubble)
        {
            bool over = _leave || now >= _until || now < _from;   // 时钟往回拨了：别一直蹲着
            switch (Step)
            {
                case PoseStep.Rise:
                    return Step = PoseStep.Start;
                case PoseStep.Start:
                case PoseStep.Stay:
                    if (_leave) return Step = PoseStep.End;
                    if (!_said && !Waiting) return Step = over ? PoseStep.End : PoseStep.Stay;
                    _quiet = now;
                    return Step = PoseStep.Hold;
                case PoseStep.Hold:
                    if (_leave) return Step = PoseStep.End;
                    if (_said || Waiting || typing) { _said = false; _quiet = now; return Step; }
                    if (bubble && (now - _quiet).TotalSeconds is >= 0 and < HoldSeconds) return Step;
                    return Step = over || _talked ? PoseStep.End : PoseStep.Stay;
                default:
                    return Step = PoseStep.Done;
            }
        }
    }
}
