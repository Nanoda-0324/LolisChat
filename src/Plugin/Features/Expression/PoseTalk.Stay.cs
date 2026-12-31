#nullable enable
using System;
using LolisChat.Core;
using LolisChat.Features.Expression;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 一直待着的动作（低落时蹲下）：怎么走在 <see cref="StayRun"/>，这里管怎么进去、怎么起来。
    /// 从蹲着直接跳到站着的动作会断一下，所以她要做别的事时先叫 <see cref="Rise"/>；VPet 自己来的（摸头、拎起来、睡觉）照旧马上让开。
    /// </summary>
    internal sealed partial class PoseTalk
    {
        /// <summary>起来以后要做的事；参数：站好了没有（起来的路上被别的动画顶掉是 false）。</summary>
        private Action<bool>? _up;

        /// <summary>她正这么待着；没有是 null。任意线程。</summary>
        public Stay? Staying => (_run as StayRun)?.Stay;

        /// <summary>开始待着，已经这么待着就待久一点。没有待着的那几段、她没在伤心：返回 false，照平常蹲一下就起来。</summary>
        private bool Settle(string act, bool alone)
        {
            if (Stays.Of(act) is not Stay stay || !LowArt.Low(_host.MW) || !MoodLookModule.Sad || !Have(stay.Pose)) return false;
            double minutes = Stays.Minutes(alone, Rnd.NextDouble());
            if (_run is StayRun { Rising: false } run && run.Stay == stay) { run.Extend(_host.Now, minutes); return true; }
            _text = null;
            Begin(stay.Pose, minutes);
            Log.Write($"待着：她{stay.Doing}，大约 {minutes:0.#} 分钟");
            return true;
        }

        /// <summary>待着时开口：抬头说。这句要做别的动作、要举牌子的不归这里（先 <see cref="Rise"/>）。</summary>
        private bool SpeakUp(string text)
        {
            if (_run is not StayRun run) return false;
            _text = text;
            _spokeAt = _host.Now;
            run.Speak();
            if (run.Step == PoseStep.Stay) Advance();
            return true;
        }

        /// <summary>待着时他发了话：抬头等回复。正在起来的不算。</summary>
        private bool LookUp(StayRun run, bool talked)
        {
            if (run.Rising) return false;
            if (talked) run.Talked(); else run.Waiting = true;
            _listening = !talked;
            if (run.Step == PoseStep.Stay) Advance();
            return true;
        }

        /// <summary>
        /// 先从待着的样子起来，再做 then（只来一次，在界面线程上）。没在待着返回 false，then 不会来。
        /// 前一件还没轮到又来一件：前一件当没站好，先做掉。
        /// </summary>
        public bool Rise(Action<bool>? then)
        {
            if (_run is not StayRun run) return false;
            TellUp(false);
            _up = then;
            run.Leave();
            if (run.Settled) Advance();
            return true;
        }

        /// <summary>起来了（或者起不来了）：把等着的那件事做掉。返回有没有事等着。</summary>
        private bool TellUp(bool up)
        {
            if (_up is not { } then) return false;
            _up = null;
            void Go()
            {
                try { then(up); }
                catch (Exception ex) { Log.Write("姿势：起来以后没接上 " + ex.Message); if (up) Main.DisplayToNomal(); }
            }
            if (up) Go();
            else _host.MW.Dispatcher.BeginInvoke(Go);   // 正换着动画，别在里面再换
            return true;
        }
    }
}
