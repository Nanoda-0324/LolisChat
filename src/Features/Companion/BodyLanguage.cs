#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;
using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Companion
{
    /// <summary>
    /// 她什么时候做什么动作（settings.json 的「body」节）。设置里是单独一页「LolisActions」，从概览「搭配的模组」、VPet 的 mod 设置进：
    /// 一张卡管一类时候，卡里再一条条列出来，每条开不开、做哪几样都能改（<see cref="ActBook"/>、<see cref="Rules"/>）。
    /// </summary>
    [SettingsSection("body", SettingsPages.Acts, "说话时", Order = 8, Summary = "她会按这句话的心情选择动作。")]
    [SettingCard("说话时", Fold = true)]
    [SettingCard("碰她时", Order = 3, Fold = true, Summary = "摸她、送她礼物时，做本模组的专属动作。")]
    [SettingCard("闲着时", Order = 4, Fold = true, Summary = "你在电脑前、没有聊天时，她自己做的动作。")]
    [SettingCard("听你说话时", Order = 5, Fold = true, Summary = "听懂你的话后，她先做出反应，再想怎么回答。")]
    [SettingCard("有事时", Order = 6, Fold = true, Summary = "你回来、她做完工作、帮你查资料时做的动作。")]
    public sealed class BodyConfig
    {
        /// <summary>隔一阵按心气做个动作（高兴吹泡泡、低落蹲下、生气鼓脸……）；心气平常时看场合：喝口茶、探头看你在干嘛，或者做 VPet 自己的闲时小动作。干活时歇口气也归它管。</summary>
        [Setting("自己做小动作", Card = "闲着时", Switch = true, Hint = "开心吹泡泡，困了打哈欠，闲着喝口茶")]
        public bool IdleActions { get; set; } = true;
        [Setting("闲着时大约多久做一次动作", Card = "闲着时", Unit = "分钟", Hint = "每次的实际间隔会上下浮动一半", Min = 3, Max = 120, Keywords = "闲着时大约多久做一次")]
        public double IdleMinutes { get; set; } = 6;
        /// <summary>工作、学习时大约多久停下来歇一下（伸个懒腰、打个哈欠），做完接着干，计时不断；0 = 不歇。玩耍时不歇。</summary>
        [Setting("工作时大约多久休息一下", Card = "闲着时", Unit = "分钟", Hint = "不影响工作，0 表示不休息", Min = 0, Max = 240, Keywords = "干活时大约多久歇一下")]
        public double WorkBreakMinutes { get; set; } = 20;
        /// <summary>摸她、送她礼物时，不总是 VPet 那一套，从总表里挑着做（<see cref="ActBook.Touch"/>）。关着就照 VPet 原版。</summary>
        [Setting("碰她时做本模组的专属动作", Card = "碰她时", Switch = true, Hint = "关闭后，全部使用 VPet 原版动作", Keywords = "碰她时做我们的动作")]
        public bool Reactions { get; set; } = true;
        /// <summary>他一说话先当场有个反应，再去想怎么回：哪种话做什么见 <see cref="HeardCues"/>。</summary>
        [Setting("你一说话她先有反应", Card = "听你说话时", Switch = true, Hint = "比如打招呼她先挥挥手")]
        public bool Answer { get; set; } = true;
        /// <summary>有事发生时做个动作，哪件事做什么见 <see cref="BodyCues"/>。</summary>
        [Setting("有事时做个动作", Card = "有事时", Switch = true, Hint = "你回来时招手，帮你查东西时翻书")]
        public bool Cues { get; set; } = true;
        /// <summary>她说话时可以带一个动作标签（[打哈欠] [撇头]……）；关掉就只有说话表情，别的时候的动作不受影响。</summary>
        [Setting("说话时带动作", Card = "说话时", Switch = true, Hint = "打哈欠、撇头、转圈，她自己挑")]
        public bool Talk { get; set; } = true;

        // ---- 下面两样在「LolisActions」页上一条条改，不是一行一项的设置 ----
        /// <summary>单独关掉的动作（动作库里的名字，低落的那一份带前缀）：什么时候都不做，也不告诉她有。</summary>
        public List<string> Off { get; set; } = new List<string>();
        /// <summary>改过的规矩，键是「组/名字」（<see cref="ActOccasion.Key"/>）；没改过的不在里面。</summary>
        public Dictionary<string, ActRule> Rules { get; set; } = new Dictionary<string, ActRule>();

        /// <summary>读进来以后的修正。</summary>
        public static void Normalize(BodyConfig c)
        {
            // 这个姿势单独改过名字，仍有自己的开关。并进原版的标签只迁移规矩，不能顺带禁用整个原版动作。
            static string PoseName(string name) => name == "一直画圈" ? "一直蹲着" : name;
            c.Off = (c.Off ?? new List<string>()).Where(name => !string.IsNullOrWhiteSpace(name)).Select(PoseName).Where(ActCatalog.IsOurs).Distinct().ToList();   // VPet 自带的没有开关：以前关过的也不算了
            // 不认识的动作名留着：多半是别的 mod 带来的，那个 mod 这会儿没装
            c.Rules = (c.Rules ?? new Dictionary<string, ActRule>()).Where(kv => kv.Value != null && ActBook.All.Any(o => o.Key == kv.Key)).ToDictionary(kv => kv.Key, kv => new ActRule
            {
                On = kv.Value.On,
                Acts = kv.Value.Acts?.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => MoodActions.Now(PoseName(t))).Distinct().ToList(),   // 并掉的旧名字换成新的
                Gap = ActRule.LimitGap(kv.Value.Gap),
            });
        }
    }

    /// <summary>她身上发生的事（给反应用）。</summary>
    public enum Poke { Head, Body, Feed, Gift, Asleep }

    /// <summary>
    /// 碰她时轮着来：做得出的里面随便挑，最近做过的先不挑，免得一连几下都是同一个。VPet 原版的也算一样，也轮。
    /// 一直摸她时挑得很勤，所以不看「五分钟内做没做过」，只看这一条里前几回挑了什么。只在界面线程上用。
    /// </summary>
    public sealed class ActTurns
    {
        private readonly Dictionary<string, List<string>> _last = new Dictionary<string, List<string>>();

        /// <summary>这回做哪个；关着、一样没选、都做不出来是 null。</summary>
        public string? Next(ActOccasion o, ActRules rules, Func<string, bool> able, Func<double> rand)
        {
            var can = rules.Acts(o.Group, o.Name).Where(t => t == ActBook.Native || able(t)).ToList();
            if (can.Count == 0) return null;
            if (!_last.TryGetValue(o.Key, out var last)) _last[o.Key] = last = new List<string>();
            var fresh = can.Except(last.TakeLast(Math.Min(3, can.Count - 1))).ToList();
            if (fresh.Count == 0) fresh = can;
            string tag = fresh[Math.Min(fresh.Count - 1, (int)(rand() * fresh.Count))];
            last.Add(tag);
            if (last.Count > 8) last.RemoveAt(0);
            return tag;
        }
    }

    /// <summary>
    /// 情绪落到身体上：闲着时按心气挑一个动作；碰她时看是总表里的哪一条，挑哪个轮着来（<see cref="ActTurns"/>）。只挑动作标签（<see cref="LolisChat.Core.MoodActions"/>），
    /// 形象里有没有、她这会儿能不能做，插件层管。纯逻辑，随机数从外面给（测试里固定）。
    /// </summary>
    public static class BodyLanguage
    {
        /// <summary>不指定哪个动作：让 VPet 从它自己的闲时动作里挑一个（它会按她现在的样子挑，装了动作包也会挑到包里的）。</summary>
        public const string Native = ActBook.Native;

        /// <summary>
        /// 闲着时做哪个动作：深夜一半几率犯困；饿了、渴了先说饿渴；心气低时按「心气低时的样子」挑，
        /// 不低就看心情和场合（<see cref="Calm"/>）。心气低那几档里有的动作只在她样子低落时才有画，has 会挡住。
        /// 每种时候做哪几样看 rules（<see cref="ActBook"/>，他改过的算他的）；他关掉的那种时候交给 VPet 自己挑。
        /// needBelow：低于它算饿了、渴了（到四分之一以前一半几率才演，免得半天都在捂肚子）。has：这个形象做不做得出来（不给 = 都行），一个都做不出来也用 <see cref="Native"/>。
        /// </summary>
        public static string IdleAction(double morale, string? style, int hour, double food, double drink, Func<double> rand, Func<string, bool>? has = null, double needBelow = 0.25,
            string? scene = null, ActRules? rules = null)
        {
            rules ??= ActRules.Usual;
            string? From(string name) => Pick(rand, has, rules.Acts(ActBook.Idle, name));
            bool Short(double v) => v >= 0 && (v < 0.25 || v < needBelow && rand() < 0.5);
            if ((hour >= 23 || hour < 6) && rules.Acts(ActBook.Idle, "深夜").Count > 0 && rand() < 0.5) return From("深夜") ?? Native;
            if (Short(food) && From("饿了") is string hungry) return hungry;
            if (Short(drink) && From("渴了") is string thirsty) return thirsty;
            if (morale >= MoraleBand.NormalFrom) return Calm(morale >= 85 ? "很开心" : morale >= MoraleBand.NormalTo ? "开心" : "平常", hour, scene, rand, has, rules);
            return From(LowName(morale, style)) ?? Native;
        }

        private static string LowName(double morale, string? style) => MoraleStyle.Normalize(style) switch
        {
            MoraleStyle.Clingy => "心气低，撒娇",
            MoraleStyle.Angry => "心气低，生气",
            MoraleStyle.Sharp => "心气低，毒舌",
            _ => morale < 30 ? "心气很低，失落" : "心气低，失落",
        };

        /// <summary>「心气低时的样子」选着 style 时，这一条用不用得上；和心气低没关系的都用得上。</summary>
        public static bool InStyle(ActOccasion o, string? style) => o.Part != ActBook.Low
            || (o.Group == ActBook.Touch ? o == Touched(Poke.Head, 0, style) : o.Name == LowName(0, style) || o.Name == LowName(40, style));

        /// <summary>
        /// 心气不低时闲着做什么（她一天里大半是这样）：偶尔是 VPet 自己的闲时动作；别的一半看心情，一半看场合——
        /// 他忙着就探头看看、鼓个劲，早上打哈欠，下午喝茶吃零食。他放着歌时的舞归 VPet 自己。
        /// </summary>
        /// <param name="mood">看哪条心情：「很开心」「开心」「平常」。</param>
        /// <param name="scene">他在干嘛（<see cref="LolisChat.Features.Senses"/> 里的场景名）；不知道是 null。</param>
        private static string Calm(string mood, int hour, string? scene, Func<double> rand, Func<string, bool>? has, ActRules rules)
        {
            if (rand() < NativeShare) return Native;
            var fit = new List<string>();
            if (!string.IsNullOrEmpty(scene)) fit.AddRange(rules.Acts(ActBook.Idle, "你在忙"));
            fit.AddRange(rules.Acts(ActBook.Idle, hour switch { >= 5 and < 10 => "早上", >= 10 and < 14 => "中午", >= 14 and < 18 => "下午", _ => "晚上" }));
            var feel = rules.Acts(ActBook.Idle, mood);
            var (first, second) = rand() < 0.5 ? (feel, (IReadOnlyList<string>)fit) : (fit, feel);
            return Pick(rand, has, first) ?? Pick(rand, has, second) ?? Native;   // 这一半里都做不了、都刚做过，就看另一半
        }

        /// <summary>心气不低时，有多少交给 VPet 自己挑。它自己也会时不时来一个，这里少留一点。</summary>
        private const double NativeShare = 0.08;

        /// <summary>
        /// 自己起意做过的，先隔九十分钟再来。能做的都刚做过，就放宽到四十五、二十分钟再挑，不急着退回 <see cref="Native"/>：
        /// 坐一整天的人看得最清楚，翻来覆去那几个最没意思（12-25 加速跑四天数出来的）。
        /// </summary>
        /// <param name="choose">怎么挑：给它「这个动作行不行」，还一个动作。</param>
        /// <param name="since">这个动作几分钟前自己做过；没做过是 null。</param>
        public static string Fresh(Func<Func<string, bool>, string> choose, Func<string, bool> able, Func<string, double?> since)
        {
            foreach (double gap in Again)
            {
                bool asked = false;
                string tag = choose(t => { asked = true; return able(t) && !(since(t) < gap); });
                if (tag != Native || !asked) return tag;   // 一样都没问就说原生：这回本来就轮到 VPet 自己挑
            }
            return Native;
        }

        private static readonly double[] Again = { 90, 45, 20 };

        /// <summary>工作、学习到一半歇一下做哪个：打哈欠、喝茶这类；晚上多半是犯困。</summary>
        public static string WorkBreak(int hour, Func<double> rand, Func<string, bool>? has = null, ActRules? rules = null) =>
            Pick(rand, has, (rules ?? ActRules.Usual).Acts(ActBook.Idle, hour >= 21 || hour < 6 ? "晚上干活歇一下" : "干活歇一下")) ?? Native;

        /// <summary>下一次闲时动作的时间：基准分钟数上下浮动一半。</summary>
        public static DateTime NextIdle(DateTime now, double minutes, Func<double> rand) => now.AddMinutes(Math.Max(1, minutes) * (0.5 + rand()));

        /// <summary>碰了她，照总表里的哪一条反应：心气低时摸她看「心气低时的样子」，别的各是各的。</summary>
        public static ActOccasion Touched(Poke kind, double morale, string? style) => ActBook.Get(ActBook.Touch, kind switch
        {
            Poke.Gift => "收到礼物",
            Poke.Feed => "喂她",
            Poke.Asleep => "睡着时摸她",
            _ when morale < MoraleBand.NormalFrom => MoraleStyle.Normalize(style) switch
            {
                MoraleStyle.Clingy => "心气低时摸她，撒娇",
                MoraleStyle.Angry or MoraleStyle.Sharp => "心气低时摸她，生气",
                _ => "心气低时摸她，失落",
            },
            Poke.Head => "摸头",
            _ => "摸身体",
        });

        /// <summary>从做得出来的里面随机挑一个；一个都没有返回 null。</summary>
        private static string? Pick(Func<double> rand, Func<string, bool>? has, IReadOnlyList<string> options)
        {
            var able = has == null ? options : options.Where(o => o == Native || has(o)).ToList();
            return able.Count == 0 ? null : able[Math.Min(able.Count - 1, (int)(rand() * able.Count))];
        }
    }
}
