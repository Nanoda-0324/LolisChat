#nullable enable
using System;

namespace LolisChat.Features.Companion
{
    /// <summary>她看上去是哪一档：VPet 的站姿、闲时动作、说话动作都按这个挑（开心 / 平常 / 低落各有一套画）。</summary>
    public enum Look { Happy, Normal, Low }

    /// <summary>
    /// 样子跟着心气走：VPet 原来按心情（吃喝玩出来的那个数）决定，常年满格，心气低时她也一脸开心。
    /// 现在心气说了算，心情只管经验、好感这些；健康低（生病、状态差）仍按 VPet 自己的来。
    /// 低落不看数，只看她是不是伤了心（<see cref="Hurt"/>）：偶尔冷落、睡一觉都不会让她进进出出。纯逻辑，补丁在插件层的 MoodLookModule。
    /// </summary>
    public static class MoodLook
    {
        /// <summary>换档要多走这么多，免得心气在边上晃时来回切。</summary>
        public const double Margin = 2;

        /// <param name="hurt">她伤着心。</param>
        /// <param name="last">现在是哪一档；不知道传 null（直接按线分）。</param>
        public static Look Of(double morale, bool hurt, MoraleConfig c, Look? last)
        {
            if (hurt) return Look.Low;
            return morale >= c.LookHappyFrom - (last == Look.Happy ? Margin : 0) ? Look.Happy : Look.Normal;
        }

        /// <summary>健康低到由健康决定样子（VPet 的算法：60，好感 40 以上减 6、80 以上减 12）：这时不插手。</summary>
        public static bool HealthDecides(double health, double likability) =>
            health <= 60 - (likability >= 80 ? 12 : likability >= 40 ? 6 : 0);
    }

    /// <summary>
    /// 被哄好：她从低落缓过来时，要是刚被他哄过，就演动作包里专门画的一段（<see cref="Graph"/>），样子也在那一刻才换。
    /// 她那会儿多半正说着话、正被摸着，VPet 会不声不响地换过去，所以先拦着，等她闲站着（<see cref="WaitSeconds"/> 秒还没等到就只换样子）。
    /// 纯逻辑，插件层的 MoodLookModule 用；VPet 的计时器线程和心跳都会来问，自己带锁。
    /// </summary>
    public sealed class CheerUp
    {
        /// <summary>动作包里的文件夹名。</summary>
        public const string Graph = "cheerup";
        public const double WaitSeconds = 60;
        /// <summary>他多久以内理过她（说话、摸、喂）算哄的。</summary>
        public const double CareMinutes = 10;
        /// <summary>两回至少隔这么久：心气在线边上晃的时候不反复演。</summary>
        public const double GapHours = 2;

        private readonly object _sync = new object();
        private DateTime? _since;
        private DateTime _last = DateTime.MinValue;

        /// <summary>正拦着，等她闲站着。</summary>
        public bool Waiting { get { lock (_sync) return _since != null; } }

        /// <summary>
        /// 样子要从 was 换成 next：先拦着（true）还是照换。不是被哄好的（没低落、又低落下去、不归心气管、没人哄、刚演过）都照换，等着的也作罢。
        /// </summary>
        /// <param name="next">心气该是哪一档；null = 这会儿不归心气管。</param>
        /// <param name="cared">他上一次理她是什么时候。</param>
        public bool Hold(Look? was, Look? next, DateTime cared, DateTime now)
        {
            lock (_sync)
            {
                bool soothed = was == Look.Low && next is (Look.Normal or Look.Happy)
                    && (now - cared).TotalMinutes is >= 0 and <= CareMinutes && (now - _last).TotalHours is (< 0 or >= GapHours);
                if (soothed) _since ??= now;
                if (soothed && (now - _since!.Value).TotalSeconds is >= 0 and < WaitSeconds) return true;
                if (soothed) _last = now;   // 等不到：只换样子，这回算过去了
                _since = null;
                return false;
            }
        }

        /// <summary>演了。</summary>
        public void Played(DateTime now) { lock (_sync) { _last = now; _since = null; } }
    }
}
