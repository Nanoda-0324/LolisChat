#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.World;

namespace LolisChat.Features.Expression
{
    /// <summary>
    /// 桌面上的表情（纯逻辑）：她自己隔一阵在头边冒一张。什么时候能冒、挑哪张、多大、摆哪一边。不问模型，不花钱。
    /// 图和聊天里的是同一套（<see cref="ChatPics"/>），跟着话发的那种走聊天那条路，这里只管自己冒的。
    /// </summary>
    public static class DeskPics
    {
        /// <summary>没头没尾自己冒出来的，这几种心情才合适：惊讶、疑惑、嫌弃得有个由头。</summary>
        private static readonly string[] Fine = { "happy", "love", "shy", "proud", "tease", "tired", ChatPics.Plain }, Low = { "sad", "sulk", "tired" }, Hurt = { "sad", "sulk" }, Sleepy = { ChatPics.Sleep };

        /// <summary>刚跟她说过话的这么久里先不冒，别打岔。</summary>
        private static readonly TimeSpan AfterTalk = TimeSpan.FromMinutes(1);

        /// <summary>下一张什么时候：平均隔 minutes 分钟，前后错开一些，别像闹钟。</summary>
        public static DateTime Next(DateTime now, double minutes, Random rng) => now.AddMinutes(Math.Max(0.5, minutes) * (0.6 + 0.8 * rng.NextDouble()));

        /// <summary>最久会隔几分钟。比这还远，是电脑的钟往回拨过。</summary>
        public static double Longest(double minutes) => Math.Max(0.5, minutes) * 1.4;

        /// <summary>这会儿不冒的原因；能冒是 null。</summary>
        public static string? Hold(WorldSnapshot w) =>
            w.OnlyAsked ? "对话模式是「被动应答」"
            : !w.InCharge ? "桌面上是别的聊天 mod"
            : !w.MayStart ? "安静着"
            : !w.CanSee ? "他看不见"
            : w.Activity == PetActivity.Sleeping ? "她睡着"
            : w.Speaking || w.UserEngaged ? "正说着话"
            : w.LastUserMessage is { } said && Later.Within(said, w.Now, AfterTalk) ? "刚说过话"
            : null;

        /// <summary>挑一张：合她现在的心情、最近没冒过；自己加的、收藏了的更容易轮到，她高兴时欢快的也是。没有合适的是 null。</summary>
        public static ChatPic? Pick(IReadOnlyList<ChatPic> usable, PicMood mood, DateTime now, IReadOnlyList<string> recent, Func<ChatPic, bool> fave, Random rng)
        {
            string[] moods = mood switch { PicMood.Fine or PicMood.Bright => Fine, PicMood.Unwell or PicMood.Low => Low, PicMood.Hurt => Hurt, _ => Sleepy };
            var fit = usable.Where(p => moods.Contains(p.Mood) && ChatPics.InTime(p, now)).ToList();
            if (fit.Count == 0) return null;
            var skip = recent.Take(Math.Min(ChatPics.Avoid, fit.Count / 2)).ToHashSet();
            fit.RemoveAll(p => skip.Contains(p.Name));
            var weights = fit.Select(p => (p.Mine || fave(p) ? Liked : 1) * (mood == PicMood.Bright && ChatPics.Cheers(p.Mood) ? 2 : 1)).ToList();
            int at = rng.Next(weights.Sum());
            for (int i = 0; i < fit.Count; i++) if ((at -= weights[i]) < 0) return fit[i];
            return fit[^1];
        }

        /// <summary>他亲手点的「预览一张」：合心情的一张都没有，就随便来一张，总得看见是什么样。一张图都没有才是 null。</summary>
        public static ChatPic? Any(IReadOnlyList<ChatPic> usable, PicMood mood, DateTime now, IReadOnlyList<string> recent, Func<ChatPic, bool> fave, Random rng) =>
            Pick(usable, mood, now, recent, fave, rng) ?? (usable.Count == 0 ? null : usable[rng.Next(usable.Count)]);

        private const int Liked = 3;

        /// <summary>图的长边多大：跟着她的头走，她放大缩小时图也跟着。</summary>
        /// <param name="size">设置里的 small / medium / large。</param>
        public static double Side(string? size, double headWide)
        {
            double times = size switch { "small" => 0.95, "large" => 1.6, _ => 1.25 };
            return Math.Clamp(headWide * times, 72, 230);
        }

        /// <summary>
        /// 摆在头的哪一边（屏幕坐标，w、h 是连尾巴的整张）：平常在左边（飘字在右边），左边出屏了去右边，两边都不行才到头顶。都不压着脸。
        /// 尾巴在卡片靠下的地方，指着她的头。ceiling：不能高过这条线（自己的气泡开在头顶时，让出来）。
        /// </summary>
        public static (double x, double y, BubblePlace.Side side) Place(BubblePlace.Box head, double w, double h, BubblePlace.Box work, double? ceiling = null)
        {
            const double Gap = 2, Edge = 4;
            double In(double v, double lo, double hi) => hi < lo ? lo : Math.Clamp(v, lo, hi);
            double y = In(Math.Max(head.CenterY - h * TailAt, ceiling ?? double.MinValue), work.Y + Edge, work.Bottom - Edge - h);
            double left = head.X - Gap - w, right = head.Right + Gap, above = head.Y - Gap - h;
            if (left >= work.X + Edge) return (left, y, BubblePlace.Side.Left);
            if (right + w <= work.Right - Edge) return (right, y, BubblePlace.Side.Right);
            if (above >= work.Y + Edge) return (In(head.CenterX - w / 2, work.X + Edge, work.Right - Edge - w), above, BubblePlace.Side.Above);
            return (In(left, work.X + Edge, work.Right - Edge - w), y, BubblePlace.Side.Left);
        }

        /// <summary>尾巴在卡片从上往下的哪儿。</summary>
        public const double TailAt = 0.72;
    }
}
