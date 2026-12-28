#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;

namespace LolisChat.Features.Expression
{
    /// <summary>
    /// 飘字的由来：同一件事引起的心气、好感、数值飘在同一块里。只看是哪件事，不看先来后到。
    /// 没归进来的心气变化（被夸、聊天、别的 mod 加的）各是各的。
    /// </summary>
    public static class FloatFrom
    {
        /// <summary>摸头、摸身体、拎起来，接了她伸出来的手。</summary>
        public const string Touch = "touch";
        /// <summary>吃、喝、收礼物。</summary>
        public const string Eat = "eat";
        /// <summary>干完活、学习完。</summary>
        public const string Work = "work";
        /// <summary>委托完成。</summary>
        public const string Quest = "quest";
        /// <summary>贴贴成功。</summary>
        public const string Cuddle = "cuddle";
        /// <summary>点她时 VPet 自带的那几句、选项聊天、旅行时的话：有的带好感和数值。</summary>
        public const string Line = "line";

        /// <summary>心气变化的那句说法（<see cref="MoraleWhy"/>）归到哪件事。</summary>
        public static string Of(string why) => why switch
        {
            MoraleWhy.Pat or MoraleWhy.Body or MoraleWhy.Raised or MoraleWhy.HighFive or MoraleWhy.Hug or MoraleWhy.Pinky => Touch,
            MoraleWhy.Fed or MoraleWhy.Gift or MoraleWhy.Wish => Eat,
            MoraleWhy.QuestDone => Quest,
            MoraleWhy.Cuddle => Cuddle,
            _ => "心气·" + why,
        };
    }

    /// <summary>飘着的一块：从上到下固定三格——心气、好感、数值，没有的那格是 null（空的）。</summary>
    public sealed class FloatBlock
    {
        internal FloatBlock(string from) { From = from; }

        public string From { get; }
        internal DateTime LastAt;
        /// <summary>开始散了：之后同一件事再来，另起一块。</summary>
        public bool Leaving { get; internal set; }

        /// <summary>心气那格写哪一句、第几下、一共动了多少。</summary>
        internal string? Why;
        internal int Times;
        internal double Morale;
        /// <summary>直接写好的一行（陪聊进度、心气换档），占心气那格。</summary>
        internal string? Line;
        internal bool LineUp;
        internal readonly Dictionary<PetValue, double> Sums = new Dictionary<PetValue, double>();

        /// <summary>心气那格。</summary>
        public string? MoraleText => Line ?? (Why == null ? null : ChatNotes.MoraleText(Morale, Why + (Times >= 2 ? " ×" + Times : "")));
        /// <summary>心气那格是不是好事（带小心、粉色）。</summary>
        public bool MoraleUp => Line != null ? LineUp : PetValues.Whole(Morale) >= 0;
        /// <summary>好感那格。</summary>
        public string? LikeText => Sums.TryGetValue(PetValue.Likability, out double n) ? PetValues.Text(PetValue.Likability, n) : null;
        /// <summary>数值那格，按 <see cref="PetValues.All"/> 的次序；取整以后是 0 的不列。</summary>
        public IReadOnlyList<(PetValueInfo Info, string Text)> Values =>
            PetValues.All.Where(x => x.Kind != PetValue.Likability && Sums.ContainsKey(x.Kind))
                .Select(x => (x, PetValues.Text(x.Kind, Sums[x.Kind]))).Where(x => x.Item2 != null).Select(x => (x.x, x.Item2!)).ToList();

        /// <summary>现在一个字都没有（加到现在还不到 0.5）。</summary>
        public bool Empty => MoraleText == null && LikeText == null && Values.Count == 0;
        /// <summary>摸的那块：停在原地淡掉，别的飘走。</summary>
        public bool Still => From == FloatFrom.Touch;
        /// <summary>写出来的全是减的：往下沉。</summary>
        public bool Down
        {
            get
            {
                var shown = Sums.Values.Select(PetValues.Whole).Where(n => n != 0).ToList();
                if (MoraleText != null) { if (MoraleUp) return false; }
                else if (shown.Count == 0) return false;
                return shown.All(n => n < 0);
            }
        }
    }

    /// <summary>
    /// 来一样，放进哪一块：同一件事、离上一下不到 <see cref="Gap"/> 的加进原来那块，超过了就另起一块。
    /// 只在界面线程上用；时间从外面传。
    /// </summary>
    public sealed class FloatRuns
    {
        public static readonly TimeSpan Gap = TimeSpan.FromSeconds(1.5);
        private readonly List<FloatBlock> _live = new List<FloatBlock>();

        /// <summary>还没散的，按来的先后。</summary>
        public IReadOnlyList<FloatBlock> Live => _live;

        /// <summary>心气被一件事挪动了。</summary>
        public FloatBlock Morale(string why, double delta, DateTime now)
        {
            var b = Take(FloatFrom.Of(why), now);
            // 同一块里换了一句：心愿成真盖过喂了她；摸头换成摸身体，次数和心气从头数（数值接着加，都是这一阵摸的）
            if (b.Why == null || b.Why == why) b.Times++;
            else if (b.Still) { b.Times = 1; b.Morale = 0; }
            else if (b.Why == MoraleWhy.Wish) why = b.Why;
            else b.Times = 1;
            b.Why = why;
            b.Morale += delta;
            return b;
        }

        /// <summary>刚才那几下摸的心气到了（冒心比它早半拍）：加进摸的那块，不算又摸一下；那块已经散了返回 null。</summary>
        public FloatBlock? PatGain(double delta)
        {
            var b = _live.LastOrDefault(x => x.Still && x.Why != null);
            if (b != null) b.Morale += delta;
            return b;
        }

        /// <summary>数值、好感变了。</summary>
        public FloatBlock Values(string from, IEnumerable<ValueDelta> items, DateTime now)
        {
            var b = Take(from, now);
            foreach (var x in items) b.Sums[x.Kind] = (b.Sums.TryGetValue(x.Kind, out double had) ? had : 0) + x.Amount;
            return b;
        }

        /// <summary>写好的一行，自己一块，不累加。</summary>
        public FloatBlock Line(string text, bool up, DateTime now)
        {
            var b = New("line·" + text, now);
            b.Line = text;
            b.LineUp = up;
            return b;
        }

        /// <summary>停够了，开始散。</summary>
        public void Leave(FloatBlock b) => b.Leaving = true;

        /// <summary>散完了。</summary>
        public void Drop(FloatBlock b) => _live.Remove(b);

        private FloatBlock Take(string from, DateTime now)
        {
            var b = _live.LastOrDefault(x => x.From == from && x.Line == null && !x.Leaving && now - x.LastAt < Gap);
            if (b == null) return New(from, now);
            b.LastAt = now;
            return b;
        }

        private FloatBlock New(string from, DateTime now)
        {
            var b = new FloatBlock(from) { LastAt = now };
            _live.Add(b);
            return b;
        }
    }
}
