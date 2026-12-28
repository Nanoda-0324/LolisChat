#nullable enable
using System;
using LolisChat.Kernel.Time;

namespace LolisChat.Features.Expression
{
    /// <summary>她这会儿是什么样子（VPet 正在播什么，插件归成这几种）。</summary>
    public enum Posture
    {
        /// <summary>干活、被摸、被拎、走路、旅行、打盹：不插手。</summary>
        Other,
        /// <summary>站着：闲站、闲时小动作、正站着说话。</summary>
        Standing,
        /// <summary>坐着发呆（VPet 的 StateONE）。</summary>
        Sitting,
        /// <summary>侧躺着发呆（StateTWO）。</summary>
        Lying,
        /// <summary>睡着了，睡觉的循环播到一半。</summary>
        Sleeping,
    }

    /// <summary>
    /// 姿势：她说话、听他打字时保持的样子，由插件一段一段接着播（<see cref="PoseRun"/>）。名字就是动作包里的文件夹名，
    /// 每个有起手、循环、收尾三段（A / B / C）；会张嘴的另有一段闭嘴停着的，放在「名字 + hold」。包里没有，就和没有这回事一样。
    /// 加一个姿势：这里加名字，<see cref="PoseChoice"/> 里写什么时候用。伸着手等他来接的另在 <see cref="Hands"/>，一直待着的在 <see cref="Stays"/>。
    /// </summary>
    public static class Poses
    {
        /// <summary>坐着聊天。</summary>
        public const string Sit = "sittalk";
        /// <summary>站着听他打字。</summary>
        public const string Listen = "listen";
        /// <summary>悄悄话（她用标签选，见 MoodActions）。</summary>
        public const string Whisper = "talkwhisper";
        /// <summary>准备睡觉时说话：她躺在被子里跟他说话，露出脸、睁开眼，说完接着睡。</summary>
        public const string Asleep = "sleeptalk";
        /// <summary>说梦话：头不抬，埋着脸嘟囔。</summary>
        public const string Dream = "dreamtalk";
        /// <summary>举着牌子给他看画、看笔记。</summary>
        public const string Board = "showcard";

        /// <summary>全部姿势。</summary>
        public static readonly string[] All = { Sit, Listen, Whisper, Asleep, Dream, Board };

        /// <summary>闭着嘴停住的那一段。</summary>
        public static string Hold(string pose) => pose + "hold";
    }

    /// <summary>选姿势时要知道的。</summary>
    public readonly record struct PoseScene(Posture At, Func<string, bool> Have)
    {
        /// <summary>能打断她去做动作（闲着，或者刚收起思考）。</summary>
        public bool Free { get; init; }
        /// <summary>这句话要做的动作的动画名；没有是 null。</summary>
        public string? Act { get; init; }
        /// <summary>带着东西给他看。</summary>
        public bool Card { get; init; }
        /// <summary>这句是梦话。</summary>
        public bool Murmur { get; init; }
        /// <summary>设置里的五个开关。</summary>
        public bool SitOn { get; init; }
        public bool ListenOn { get; init; }
        public bool DreamOn { get; init; }
        public bool BoardOn { get; init; }
        public bool ReachOn { get; init; }
    }

    /// <summary>该用哪个姿势；null = 照平常（说话动画、普通动作、只冒气泡）。</summary>
    public static class PoseChoice
    {
        /// <summary>开口时。她自己选了动作的照做动作，不强留在坐姿；说话表情在坐着、睡着时让给姿势。</summary>
        public static string? ToSpeak(PoseScene s)
        {
            if (s.Act != null) return !s.Free ? null : s.Act == Poses.Whisper ? Has(s, Poses.Whisper) : s.ReachOn && Hands.Of(s.Act) is Hand hand ? Has(s, hand.Reach) : null;
            return s.At switch
            {
                Posture.Sleeping => !s.DreamOn ? null : (s.Murmur ? Has(s, Poses.Dream) : null) ?? Has(s, Poses.Asleep),   // 包里没有梦话那套，就照准备睡觉时说话的来
                Posture.Sitting or Posture.Lying => s.SitOn ? Has(s, Poses.Sit) : null,
                _ => s.Card && s.BoardOn && s.Free ? Has(s, Poses.Board) : null,
            };
        }

        /// <summary>他发了话、在等回复：坐着就坐着等（站着的照旧播「思考」）。</summary>
        public static string? ToWait(PoseScene s) => s.At is Posture.Sitting or Posture.Lying && s.SitOn ? Has(s, Poses.Sit) : null;

        /// <summary>他在打字。</summary>
        public static string? ToListen(PoseScene s) =>
            !s.ListenOn ? null : s.At == Posture.Standing && s.Free ? Has(s, Poses.Listen) : ToWait(s);

        private static string? Has(PoseScene s, string pose) => s.Have(pose) ? pose : null;
    }

    /// <summary>一个姿势走到哪一段了。</summary>
    public enum PoseStep
    {
        /// <summary>侧躺着的先坐起来。</summary>
        Rise,
        Start,
        /// <summary>说话的循环。</summary>
        Talk,
        /// <summary>闭着嘴停住。</summary>
        Hold,
        /// <summary>一直待着（只有 <see cref="StayRun"/> 有）。</summary>
        Stay,
        /// <summary>他接了她伸出来的手（只有 <see cref="HandRun"/> 有）。</summary>
        Got,
        End,
        Done,
    }

    /// <summary>
    /// 一个姿势从起手到收尾怎么走。一段播完问一次 <see cref="Next"/>，不中途硬切：
    /// 起手 → 说话循环（字还在打就一直转，至少一轮）→ 闭嘴停住 → 气泡收了或停够 <see cref="HoldSeconds"/> 秒 → 收尾。
    /// 等回复、听他打字时（<see cref="Waiting"/>）一直停着；停着时来了话，直接张嘴，不重新起手。
    /// </summary>
    public class PoseRun
    {
        public const double HoldSeconds = 4;

        private bool _line;
        private DateTime _quietFrom;

        public PoseRun(string pose, bool rise = false)
        {
            Pose = pose;
            Step = rise ? PoseStep.Rise : PoseStep.Start;
        }

        public string Pose { get; }
        public PoseStep Step { get; protected set; }
        /// <summary>在等回复、他在打字：停着不收。</summary>
        public bool Waiting { get; set; }

        /// <summary>来了一句话。收尾播到一半的，播完再起手一次。</summary>
        public virtual void Speak() => _line = true;

        /// <summary>这一段播完了，接下来播什么。</summary>
        /// <param name="typing">这句的字还在一个个往外打。</param>
        /// <param name="bubble">气泡还在。</param>
        public virtual PoseStep Next(DateTime now, bool typing, bool bubble)
        {
            switch (Step)
            {
                case PoseStep.Rise:
                    return Step = PoseStep.Start;
                case PoseStep.Start:
                    return Step = _line ? PoseStep.Talk : Quiet(now);
                case PoseStep.Talk:
                    if (typing) return Step;
                    _line = false;
                    return Step = Quiet(now);
                case PoseStep.Hold:
                    if (_line) return Step = PoseStep.Talk;
                    if (Waiting) { _quietFrom = now; return Step; }
                    return bubble && (now - _quietFrom).TotalSeconds is >= 0 and < HoldSeconds ? Step : Step = PoseStep.End;
                case PoseStep.End:
                    return Step = _line || Waiting ? PoseStep.Start : PoseStep.Done;
                default:
                    return Step;
            }
        }

        private PoseStep Quiet(DateTime now) { _quietFrom = now; return PoseStep.Hold; }
    }

    /// <summary>
    /// 他是不是在打字。只看「框里有没有字、什么时候变过」，不看写了什么。
    /// 连着改了 <see cref="StartSeconds"/> 秒才算；停手 <see cref="StopSeconds"/> 秒、框空了就不算。
    /// 一次输入只算一回：不算了以后，要等框清空过才会再来。
    /// </summary>
    public sealed class TypingWatch
    {
        public const double StartSeconds = 0.4, StopSeconds = 6;
        /// <summary>隔了这么久才又改一下：重新数。</summary>
        private const double PauseSeconds = 2;
        /// <summary>框空了等一下再收：按发送也是先清空，那时候要接「思考」，不是不写了。</summary>
        private const double ClearSeconds = 0.4;

        private DateTime _from, _last, _cleared;
        private bool _text, _done;

        /// <summary>在听（<see cref="Tick"/> 算出来的）。</summary>
        public bool On { get; private set; }

        /// <summary>框里的字变了。</summary>
        public void Changed(DateTime now, bool hasText)
        {
            if (!hasText)
            {
                if (_text) _cleared = now;
                _text = _done = false;
                return;
            }
            if (!_text || (now - _last).TotalSeconds > PauseSeconds) _from = now;
            _text = true;
            _last = now;
        }

        /// <summary>过了一会儿：现在算不算在打字。</summary>
        public bool Tick(DateTime now)
        {
            if (!_text) return On = On && Later.Within(_cleared, now, TimeSpan.FromSeconds(ClearSeconds));
            if ((now - _last).TotalSeconds >= StopSeconds) { _done |= On; return On = false; }
            return On = On || !_done && (_last - _from).TotalSeconds >= StartSeconds;
        }

        /// <summary>他发出去了：不用收，等回复那边接着。</summary>
        public void Sent() { On = false; _text = _done = false; }

        /// <summary>听到一半被别的事打断了（摸头、说话）：这次输入不再听，等框清空过再说。</summary>
        public void Interrupted() { _done |= _text; On = false; }

        /// <summary>用不着再看了（框空着、也没在听）。</summary>
        public bool Idle => !_text && !On;
    }
}
