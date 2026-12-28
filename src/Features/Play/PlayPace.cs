#nullable enable
using System;

namespace LolisChat.Features.Play
{
    /// <summary>
    /// 她在游戏里多久开一次口，免得刷屏：一阵只在开头说一次开场；一局完了那句一分钟最多一次；平了那句要一分钟没说过话才说。
    /// 只在界面线程上用；时间从外面传。
    /// </summary>
    public sealed class PlayPace
    {
        public const double Seconds = 60;
        private DateTime _played = DateTime.MinValue, _said = DateTime.MinValue, _result = DateTime.MinValue;

        /// <summary>开了一局。返回要不要说开场：隔了一阵没玩才说；她自己来叫的，已经说过了。</summary>
        public bool Opened(DateTime now, bool sheAsked)
        {
            bool fresh = Since(_played, now) >= PlayLog.GapMinutes * 60;
            _played = now;
            return fresh && !sheAsked;
        }

        /// <summary>玩完一局（或者他又出了手）：这一阵还没完。</summary>
        public void Played(DateTime now) => _played = now;

        public bool May(PlayCue cue, DateTime now) => Since(cue == PlayCue.Tied ? _said : _result, now) >= Seconds;

        public void Said(PlayCue cue, DateTime now)
        {
            _said = now;
            if (cue is PlayCue.SheWon or PlayCue.SheLost) _result = now;
        }

        /// <summary>过了多少秒；钟往回拨过就当过了很久。</summary>
        private static double Since(DateTime then, DateTime now) => now < then ? double.PositiveInfinity : (now - then).TotalSeconds;
    }
}
