using System;
using System.Linq;

namespace LolisChat.Features.Companion
{
    /// <summary>
    /// 心气低时的样子（设置「心气低时的样子」）：平常以下那四档换一套说法、嘀咕的情绪和开口欲倍率。
    /// 照人设（默认）只说心气低到哪、为什么，怎么表现交给人设（换了人设，低落的样子跟着换）；
    /// 失落是 2.0 早先写死的样子；撒娇、生气、毒舌参考了创意工坊「情绪对话」的几种脾气，给喜欢被她黏、被她凶的人。
    /// </summary>
    public static class MoraleStyle
    {
        public const string Persona = "persona", Sad = "sad", Clingy = "clingy", Angry = "angry", Sharp = "sharp";

        /// <summary>认不出的写法、没写，一律当「照人设」。</summary>
        public static string Normalize(string style) => style is Sad or Clingy or Angry or Sharp ? style : Persona;

        /// <summary>心气掉进低档时配的动作（她自己没挑时用；照人设不配，交给她）：失落蹲下、撒娇喵、生气鼓脸、毒舌撇头。</summary>
        public static string Action(string style) => Normalize(style) switch
        {
            Sad => "蹲下",
            Clingy => "喵",
            Angry => "鼓脸",
            Sharp => "撇头",
            _ => null,
        };
    }

    /// <summary>
    /// 心气的八档：名字、实况里的说法、嘀咕的情绪、开口欲倍率，都在这一张表里。
    /// 日常大多在 43~74 之间动，所以平常档收窄、两边各细分几档，小变化也看得出来。
    /// 平常以下那四档按「心气低时的样子」（<see cref="MoraleStyle"/>）各有一套。
    /// </summary>
    public sealed class MoraleBand
    {
        /// <summary>平常档：NormalFrom ≤ 心气 &lt; NormalTo。</summary>
        public const double NormalFrom = 50, NormalTo = 65;
        /// <summary>不看心气时，就当她是平常的样子。</summary>
        public const double Usual = 60;

        public double From { get; private set; }
        public string Name { get; private set; }
        public string Text { get; private set; }
        public string Mutter { get; private set; }
        public double Rate { get; private set; }
        /// <summary>实况里跟在原因后面的一句叮嘱（凶她的那几档：别真伤人）；没有是 null。</summary>
        public string Note { get; private set; }

        private static MoraleBand B(double from, string name, double rate, string mutter, string text = null, string note = null)
            => new MoraleBand { From = from, Name = name, Text = text ?? name, Rate = rate, Mutter = mutter, Note = note };

        private const string Mild = "这是他自己选的脾气，可以带刺；不带脏字，不真的伤人";

        private static readonly MoraleBand[] High =
        {
            B(85, "美滋滋", 1.25, "心情很好，哼着歌，有点得意"),
            B(75, "挺高兴", 1.15, "挺高兴，语气轻快"),
            B(NormalTo, "有点开心", 1.08, "心情不错，悠哉"),
            B(NormalFrom, "平常", 1, "平平常常"),
        };

        private const string OwnWay = "怎么表现照你自己的性格来";

        private static readonly MoraleBand[] Persona =
        {
            B(40, "有点低落", 0.9, "心里有点不得劲", "有点低落", OwnWay),
            B(30, "低落", 0.75, "提不起劲", "低落", OwnWay),
            B(20, "很低落", 0.6, "情绪低低的", "很低落", OwnWay),
            B(double.MinValue, "低到谷底", 0.4, "闷闷的", "低到谷底，不太想主动说话", OwnWay),
        };

        private static readonly MoraleBand[] Sad =
        {
            B(40, "有点闷", 0.9, "有点闷，懒洋洋的"),
            B(30, "有点灰心", 0.75, "有点蔫，提不起劲"),
            B(20, "挺失落", 0.6, "挺失落，声音小小的"),
            B(double.MinValue, "很灰心", 0.4, "闷闷的，小声嘀咕", "很灰心，不太想主动说话"),
        };

        private static readonly MoraleBand[] Clingy =
        {
            B(40, "有点委屈", 1, "有点委屈，小声撒娇", "有点委屈，想他多理理你"),
            B(30, "委屈巴巴", 1, "委屈巴巴，嘟囔着要人哄", "委屈巴巴，撒娇讨他哄"),
            B(20, "要哄哄", 1.05, "眼泪汪汪地撒娇", "很委屈，黏着他撒娇，要他哄才肯好"),
            B(double.MinValue, "哭唧唧", 1.05, "带着哭腔撒娇", "委屈得快哭了，一个劲撒娇求他理你"),
        };

        private static readonly MoraleBand[] Angry =
        {
            B(40, "有点不爽", 0.9, "有点不爽，嘟嘟囔囔", "有点不爽，说话带点小刺"),
            B(30, "生气了", 0.85, "气鼓鼓地小声数落", "生气了，会数落他两句", Mild),
            B(20, "很生气", 0.8, "气呼呼地小声抱怨", "很生气，忍不住数落他", Mild),
            B(double.MinValue, "气炸了", 0.75, "气炸了，不停地碎碎念", "气炸了，一开口就发脾气", Mild),
        };

        private static readonly MoraleBand[] Sharp =
        {
            B(40, "嘴有点毒", 0.95, "阴阳怪气地嘀咕", "嘴有点毒，爱挤兑他"),
            B(30, "阴阳怪气", 0.9, "阴阳怪气地嘟囔", "阴阳怪气，爱说反话", Mild),
            B(20, "毒舌全开", 0.9, "毒舌地小声吐槽", "毒舌全开，逮着什么都要吐槽他", Mild),
            B(double.MinValue, "句句扎心", 0.85, "冷笑着小声吐槽", "毒舌暴走，每句都要回嘴", Mild),
        };

        /// <summary>「失落」的八档，从高到低（单参数的 <see cref="Of(double)"/> 用它，和 2.0 早先写死的一样）。</summary>
        public static readonly MoraleBand[] All = High.Concat(Sad).ToArray();

        /// <summary>某个样子的八档，从高到低。</summary>
        public static MoraleBand[] For(string style) => High.Concat(Low(style)).ToArray();

        private static MoraleBand[] Low(string style) => MoraleStyle.Normalize(style) switch
        {
            MoraleStyle.Sad => Sad,
            MoraleStyle.Clingy => Clingy,
            MoraleStyle.Angry => Angry,
            MoraleStyle.Sharp => Sharp,
            _ => Persona,
        };

        public static MoraleBand Of(double v) => All.First(b => v >= b.From);

        public static MoraleBand Of(double v, string style)
        {
            if (v >= NormalFrom) return High.First(b => v >= b.From);
            return Low(style).First(b => v >= b.From);
        }

        public static bool IsNormal(double v) => v >= NormalFrom && v < NormalTo;
    }
}
