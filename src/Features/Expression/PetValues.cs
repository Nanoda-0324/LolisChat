#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace LolisChat.Features.Expression
{
    /// <summary>会飘出来的数值（按飘的时候从左到右的次序）。好感单独占一行，和心气同一种粉色。</summary>
    public enum PetValue { Strength, Food, Drink, Feeling, Exp, Money, Likability }

    /// <summary>一种数值怎么画、归哪个开关管。</summary>
    /// <param name="Icon">16×16 的矢量小图标（WPF 的路径写法）；好感用「♥」，不用图标。</param>
    public sealed record PetValueInfo(PetValue Kind, string Name, string Color, string Icon, Func<BubbleConfig, bool> On);

    /// <summary>某一种数值变了多少（没取整）。</summary>
    public readonly record struct ValueDelta(PetValue Kind, double Amount);

    /// <summary>
    /// 数值飘字的表：名字、颜色、图标、开关都在 <see cref="All"/> 里，一种一行。
    /// 加一种：枚举、这张表、<see cref="BubbleConfig"/> 里的开关各加一行，再在 ValueFloatModule 里说清它什么时候变。
    /// </summary>
    public static class PetValues
    {
        public static IReadOnlyList<PetValueInfo> All { get; } = new[]
        {
            new PetValueInfo(PetValue.Strength, "体力", "#C98A00", "M9 1 3 9h4l-1 6 7-9H8.5z", c => c.FloatStrength),
            new PetValueInfo(PetValue.Food, "饱食", "#C96F2E", "M3.5 6.8a4.5 4.3 0 0 1 9 0zM1.2 8h13.6c0 3-1.6 5-3.8 5.9V15H5v-1.1C2.8 13 1.2 11 1.2 8z", c => c.FloatFood),
            new PetValueInfo(PetValue.Drink, "口渴", "#2F86C8", "M8 1C6 4.5 3 7.5 3 10.3A5 5 0 0 0 13 10.3C13 7.5 10 4.5 8 1z", c => c.FloatDrink),
            new PetValueInfo(PetValue.Feeling, "心情", "#E0587F", "M8 1a7 7 0 1 0 0 14A7 7 0 0 0 8 1zM5.5 5.2a1 1 0 1 1 0 2 1 1 0 0 1 0-2zm5 0a1 1 0 1 1 0 2 1 1 0 0 1 0-2zM4.5 9.3h7a3.5 3.3 0 0 1-7 0z", c => c.FloatFeeling),
            new PetValueInfo(PetValue.Exp, "经验", "#7D67CF", "m8 1 2.1 4.5 4.9.6-3.6 3.4.9 4.9L8 12l-4.3 2.4.9-4.9L1 6.1l4.9-.6z", c => c.FloatExp),
            new PetValueInfo(PetValue.Money, "金钱", "#A8801A", "M8 1a7 7 0 1 0 0 14A7 7 0 0 0 8 1zM4.8 4h1.7L8 6.7 9.5 4h1.7L9.2 7.4h1.6v1.1H8.7v.9h2.1v1.1H8.7V12H7.3v-1.5H5.2V9.4h2.1v-.9H5.2V7.4h1.6z", c => c.FloatMoney),
            new PetValueInfo(PetValue.Likability, "好感", "#FF4F86", "", c => c.FloatLikability),
        };

        public static PetValueInfo Of(PetValue kind) => All.First(x => x.Kind == kind);

        /// <summary>开着的那几种（总开关关了就一种都没有）。</summary>
        public static List<ValueDelta> Wanted(BubbleConfig c, IEnumerable<ValueDelta> items) =>
            c.FloatValues ? items.Where(x => Of(x.Kind).On(c)).ToList() : new List<ValueDelta>();

        /// <summary>写成「体力 −6」；取整以后是 0 的不写（返回 null）。</summary>
        public static string? Text(PetValue kind, double amount)
        {
            int n = Whole(amount);
            return n == 0 ? null : $"{Of(kind).Name} {(n > 0 ? "+" : "−")}{Math.Abs((long)n)}";
        }

        /// <summary>显示时才取整：先按原样累加，每下 0.4 的加够了照样看得见。</summary>
        public static int Whole(double amount) =>
            double.IsNaN(amount) ? 0 : (int)Math.Clamp(Math.Round(amount, MidpointRounding.AwayFromZero), -999_999_999, 999_999_999);
    }

    /// <summary>一根条：现在多少、存着慢慢消化的多少、上限多少。</summary>
    public readonly record struct Gauge(double Now, double Stored, double Max)
    {
        public double Total => Now + Stored;
    }

    /// <summary>
    /// 某一刻她身上的数：一口东西吃下去前后各拍一次，相减就是这一口加了多少（<see cref="Diff"/>）。
    /// 数由插件层从 VPet 读好传进来。Exp 是从开局到现在一共拿过多少经验（升级时经验条会归零，不能直接减）；读不到是 null，经验那项就不飘。
    /// </summary>
    public sealed record ValueShot(Gauge Strength, Gauge Food, Gauge Drink, double Feeling, double Likability, double? Exp)
    {
        /// <summary>前后两次之间真加上去多少。没变的不列；好感只列加的。</summary>
        public static List<ValueDelta> Diff(ValueShot before, ValueShot after)
        {
            var list = new List<ValueDelta>();
            void Add(PetValue kind, double amount) { if (Math.Abs(amount) > 1e-6) list.Add(new ValueDelta(kind, amount)); }
            Add(PetValue.Strength, Got(before.Strength, after.Strength));
            Add(PetValue.Food, Got(before.Food, after.Food));
            Add(PetValue.Drink, Got(before.Drink, after.Drink));
            Add(PetValue.Feeling, after.Feeling - before.Feeling);
            if (before.Exp is double was && after.Exp is double now) Add(PetValue.Exp, now - was);
            Add(PetValue.Likability, Math.Max(0, after.Likability - before.Likability));
            return list;
        }

        /// <summary>
        /// 先看实际加了多少，再看她装得下多少（按吃完以后的上限）。所以这一口让她升了级、上限跟着涨时，
        /// 早先存着的不会算成这一口的；快满了再吃，超出的不算；扣也不会扣到零以下。
        /// </summary>
        private static double Got(Gauge before, Gauge after)
        {
            double had = Math.Clamp(before.Total, 0, Math.Max(0, after.Max));
            return Math.Clamp(after.Total - before.Total, -had, Math.Max(0, after.Max) - had);
        }
    }
}
