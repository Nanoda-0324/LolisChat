#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using LolisChat.Core;
using LolisChat.Kernel;

namespace LolisChat.Features.Companion
{
    /// <summary>她会自己做动作的一种时候。</summary>
    /// <param name="Group">哪一组（<see cref="ActBook"/> 里的五个）。</param>
    /// <param name="Name">叫什么；一组里不重名，设置里按「组/名字」存，改名等于丢掉他改过的。</param>
    /// <param name="When">什么时候算，给他看的一句。</param>
    /// <param name="Every">平时做哪几样（<see cref="LolisChat.Core.MoodActions"/> 里的标签），我们的和 VPet 自带的都写上；真用哪些见 <see cref="Acts"/>。</param>
    public sealed record ActOccasion(string Group, string Name, string When, params string[] Every)
    {
        /// <summary>默认做哪几样：装着动作 mod 就只有我们的和挑出来的（<see cref="ActBook.Shows"/>，加上「VPet 原版」），没装的才用 VPet 自带的那几个。</summary>
        public IReadOnlyList<string> Acts => Fit(Every);
        /// <summary>这一条的「VPet 原版」是它自带的哪一个动作；null 就是它自己那时候本来放什么就放什么。</summary>
        public string? Own { get; init; }
        /// <summary>就是这几样，不能换（睡着时别的动作做不来）；开关照样有。</summary>
        public bool Fixed { get; init; }

        /// <summary>把一张单子换成这一条能列的：装着动作 mod 时，VPet 自带的一个个动作不单列。</summary>
        internal IReadOnlyList<string> Fit(IEnumerable<string> acts)
        {
            var all = acts.Select(t => t == Own ? ActBook.Native : t);
            return all.Where(ActBook.Shows).Distinct().ToArray();
        }

        public string Key => Group + "/" + Name;
        /// <summary>同一件事至少隔几分钟；不是 null 的才能调。</summary>
        public double? GapMinutes { get; init; }
        /// <summary>设置里排在哪个小标题下面；不分的是空的。</summary>
        public string Part { get; init; } = "";
        /// <summary>设置里那一行的名字：小标题说过的不再说（「心气低，撒娇」→「撒娇」）。</summary>
        public string Short => Part == ActBook.Low ? Name[(Name.IndexOf('，') + 1)..] + (Name.StartsWith("心气很低") ? "（30 以下）" : "") : Name;
        /// <summary>现成的几套配法，头一套是默认的（<see cref="ActPresets"/>）。</summary>
        public IReadOnlyList<ActPreset> Presets => ActPresets.Of(this);
    }

    /// <summary>他给一种时候改过的规矩（settings.json 的「body.rules」）；没改的那几样是 null，跟着默认走。</summary>
    public sealed class ActRule
    {
        public bool On { get; set; } = true;
        /// <summary>改成做哪几样。</summary>
        public List<string>? Acts { get; set; }
        /// <summary>改成至少隔几分钟。</summary>
        public double? Gap { get; set; }

        /// <summary>和默认一样，不用存。</summary>
        internal static double? LimitGap(double? minutes) =>
            minutes is double g && double.IsFinite(g) ? Math.Clamp(g, 0, 7 * 24 * 60) : null;

        internal bool Plain => On && Acts == null && Gap == null;
    }

    /// <summary>
    /// 她自己做动作的各种时候，一张总表：设置里「LolisActions」那一页照它列，挑动作时也照它挑（<see cref="ActRules"/>）。
    /// 「你说话时」「有事时」两组写在 <see cref="HeardCues"/>、<see cref="BodyCues"/>（那边还管怎么认出来），这里并进来；「闲着」「碰她」怎么挑见 <see cref="BodyLanguage"/>。放着歌时跳舞归 VPet，这里不管。
    /// </summary>
    public static class ActBook
    {
        public const string Idle = "闲着", Touch = "碰她", Heard = "说话", Cue = "有事";
        /// <summary>小标题：心气低的时候。看「心气低时的样子」选了哪种，只用得上其中一两条（<see cref="BodyLanguage.InStyle"/>）。</summary>
        public const string Low = "心气低时";
        /// <summary>躺下之前的那一条（不是隔一阵做一次，见插件层的 BedtimeModule）。</summary>
        public const string Bed = "睡觉前";

        /// <summary>照 VPet 原版的来：闲着时是它从自己的闲时动作里挑，摸她、送礼、喂她时是它本来那一段。</summary>
        public const string Native = "原生";

        /// <summary>装着动作 mod（插件认过形象以后设）。</summary>
        public static bool WithPack { get; set; } = true;

        /// <summary>规矩里单列不单列：装着动作 mod 时，VPet 自带的合成一个「VPet 原版」，只有我们挑出来的那几个（<see cref="MoodAction.Kept"/>）另列。</summary>
        public static bool Shows(string act) => !WithPack || act == Native || !ActCatalog.IsStock(act) || MoodActions.Find(act) is { Kept: true };

        public static readonly IReadOnlyList<ActOccasion> All = new[]
        {
            new ActOccasion(Touch, "摸头", "点她的头，或者在头上来回摸", "偷笑", "捂脸", "喵", "贴贴", "双手比心", "感兴趣", "眼巴巴"),
            new ActOccasion(Touch, "摸身体", "点她身上，或者来回摸", Native, "惊讶", "摇头", "捂脸", "撇头", "偷笑"),
            new ActOccasion(Touch, "收到礼物", "先接过来看看，再做动作", Native, "欢呼", "双手比心", "转圈", "惊讶", "抱抱"),
            new ActOccasion(Touch, "喂她", "先吃完，再做动作", Native),
            new ActOccasion(Touch, "睡着时摸她", "睁一下眼，接着睡", "睡着睁眼") { Fixed = true },
            new ActOccasion(Touch, "心气低时摸她，撒娇", "「心气低时的样子」选了撒娇", "喵", "贴贴", "揪衣角", "委屈", "抱抱") { Part = Low },
            new ActOccasion(Touch, "心气低时摸她，生气", "「心气低时的样子」选了生气、毒舌", "撇头", "鼓脸", "背过身去", "摆手赶人", "捂耳朵", "摇头", "无语") { Part = Low },
            new ActOccasion(Touch, "心气低时摸她，失落", "「心气低时的样子」选了失落或照人设", "委屈", "抱抱", "喵", "揪衣角", "小声嘟囔", "抱着抱枕") { Part = Low },

            // 闲着时先看深夜、饿渴，再看心气；心气不低时，心情那几条和场合那几条各占一半
            new ActOccasion(Idle, "很开心", "心气 85 以上", "转圈", "吹泡泡", "玩球", "偷笑", "双手比心", "抱抱", "骄傲", "喵", "眼巴巴", "欢呼", "调侃") { Part = "心情" },
            new ActOccasion(Idle, "开心", "心气 65 以上", "吹泡泡", "乐", "盯着看", "玩球", "偷笑", "探头", "双手比心", "感兴趣", "眼巴巴", "调侃") { Part = "心情" },
            new ActOccasion(Idle, "平常", "心气 50 以上", "吹泡泡", "玩球", "记笔记", "查资料", "灵机一动", "喵", "偷笑", "眼巴巴", "探头") { Part = "心情" },
            new ActOccasion(Idle, "你在忙", "看得出你在做什么时", "探头", "盯着看", "感兴趣", "加油", "祈祷") { Part = "场合" },
            new ActOccasion(Idle, "早上", "5 点到 10 点", "打哈欠", "加油") { Part = "场合" },
            new ActOccasion(Idle, "中午", "10 点到 14 点", "吃零食", "喝茶", "无聊", "打哈欠") { Part = "场合" },
            new ActOccasion(Idle, "下午", "14 点到 18 点", "喝茶", "吃零食", "打哈欠") { Part = "场合" },
            new ActOccasion(Idle, "晚上", "18 点以后", "喝茶", "吃零食", "无聊", "记笔记") { Part = "场合" },
            new ActOccasion(Idle, "深夜", "23 点到 6 点，每次有一半的可能", "打哈欠") { Part = "场合", Own = "打哈欠" },
            new ActOccasion(Idle, "饿了", "饱腹度偏低", "饿了", "眼巴巴") { Part = "场合", Own = "饿了" },
            new ActOccasion(Idle, "渴了", "口渴度偏低", "渴了", "眼巴巴") { Part = "场合", Own = "渴了" },
            new ActOccasion(Idle, "干活歇一下", "白天工作、学习时", "打哈欠", "喝茶", "吃零食", "灵机一动", "加油") { Part = "工作和睡觉" },
            new ActOccasion(Idle, "晚上干活歇一下", "21 点以后工作、学习时", "打哈欠", "喝茶") { Part = "工作和睡觉" },
            new ActOccasion(Idle, Bed, "每次躺下之前", "打哈欠") { Part = "工作和睡觉", Own = "打哈欠" },
            new ActOccasion(Idle, "心气低，撒娇", "「心气低时的样子」选了撒娇", "喵", "盯着看", "揪衣角", "委屈", "抱抱", "眼巴巴") { Part = Low },
            new ActOccasion(Idle, "心气低，生气", "「心气低时的样子」选了生气", "鼓脸", "背过身去", "撇头", "无语", "摇头") { Part = Low },
            new ActOccasion(Idle, "心气低，毒舌", "「心气低时的样子」选了毒舌", "撇头", "鼓脸", "泄气", "背过身去", "无语", "摊手") { Part = Low },
            new ActOccasion(Idle, "心气低，失落", "「心气低时的样子」选了失落或照人设", "无聊", "委屈", "泄气", "揪衣角", "抱着抱枕", "蹲下", Native) { Part = Low },
            new ActOccasion(Idle, "心气很低，失落", "同上，心气不到 30", Native, "抹眼泪", "泄气", "抱着抱枕", "蹲下", "委屈") { Part = Low },
        }.Concat(HeardCues.Kinds.Select(k => new ActOccasion(Heard, k.Name, "「" + k.Like + "」", k.Acts)))
         .Concat(BodyCues.All.Select(c => new ActOccasion(Cue, c.Name, c.When, c.Acts) { GapMinutes = c.GapMinutes > 0 ? c.GapMinutes : null })).ToArray();

        public static IEnumerable<ActOccasion> Of(string group) => All.Where(o => o.Group == group);

        /// <summary>表里没有的名字直接报错：是代码写错了，测试里就该看见。</summary>
        public static ActOccasion Get(string group, string name) =>
            All.FirstOrDefault(o => o.Group == group && o.Name == name) ?? throw new ArgumentException($"「{group}」里没有「{name}」");
    }

    /// <summary>现在用的规矩：总表，加上他改过的。只读，设置变了就换一份新的。</summary>
    public sealed class ActRules
    {
        /// <summary>一条都没改过。</summary>
        public static readonly ActRules Usual = new ActRules(null);

        private readonly IReadOnlyDictionary<string, ActRule>? _changed;

        public ActRules(IReadOnlyDictionary<string, ActRule>? changed) { _changed = changed; }

        private ActRule? Changed(ActOccasion o) => _changed != null && _changed.TryGetValue(o.Key, out var r) ? r : null;

        public bool On(ActOccasion o) => Changed(o)?.On != false;
        /// <summary>选了哪几样（关着的也照说，设置页要看）。</summary>
        public IReadOnlyList<string> Chosen(ActOccasion o) => Changed(o)?.Acts is not { } mine ? o.Acts
            : o.Fit(mine) is var fit && (fit.Count > 0 || mine.Count == 0) ? fit : o.Acts;   // 以前选的全是 VPet 自带的：回到默认
        // 加减时留下暂时被动作包遮住的原版项。整张被遮住时，编辑器显示的是默认单子。
        internal IEnumerable<string> ForEdit(ActOccasion o)
        {
            if (Changed(o)?.Acts is not { Count: > 0 } mine) return Chosen(o);
            var all = mine.Select(t => t == o.Own ? ActBook.Native : t).Distinct();
            return o.Fit(mine).Count == 0 ? all.Concat(o.Acts).Distinct() : all;
        }

        public double Gap(ActOccasion o) => Changed(o)?.Gap ?? o.GapMinutes ?? 0;
        /// <summary>他改过这一条没有。</summary>
        public bool Touched(ActOccasion o) => Changed(o) is { Plain: false };

        /// <summary>这时候做哪几样；关着、一样没选是空的。</summary>
        public IReadOnlyList<string> Acts(string group, string name)
        {
            var o = ActBook.Get(group, name);
            return !On(o) ? Array.Empty<string>() : o.Own == null ? Chosen(o) : Chosen(o).Select(t => t == ActBook.Native ? o.Own : t).ToArray();
        }

        /// <summary>有事时的那件，换成他改过的动作和间隔；他关掉了、一样没选是 null。</summary>
        public BodyCue? Tune(BodyCue? cue)
        {
            if (cue == null) return null;
            var o = ActBook.Get(ActBook.Cue, cue.Name);
            if (!On(o) || Chosen(o).Count == 0) return null;
            return Touched(o) || !Chosen(o).SequenceEqual(cue.Acts) ? cue with { Acts = Chosen(o).ToArray(), GapMinutes = Gap(o) } : cue;
        }

        /// <summary>这一组都回到默认，返回要存的整张表。</summary>
        // 设置按路径合并。整表少一个键不会删除原值，必须单独写 null，撤销也才只还原这一项。
        internal static Dictionary<string, JsonNode?> Patch(IEnumerable<ActOccasion> items, Dictionary<string, ActRule>? next = null) =>
            items.ToDictionary(o => "rules." + o.Key, o => next != null && next.TryGetValue(o.Key, out var rule)
                ? JsonSerializer.SerializeToNode(rule, KernelJson.Settings) : null);

        public Dictionary<string, ActRule> Without(string group) =>
            _changed?.Where(kv => !kv.Key.StartsWith(group + "/", StringComparison.Ordinal)).ToDictionary(kv => kv.Key, kv => kv.Value) ?? new Dictionary<string, ActRule>();

        /// <summary>改一条，返回要存的整张表（和默认一样的不留）。</summary>
        public Dictionary<string, ActRule> With(ActOccasion o, bool? on = null, IReadOnlyList<string>? acts = null, double? gap = null)
        {
            var next = _changed?.Where(kv => kv.Key != o.Key).ToDictionary(kv => kv.Key, kv => kv.Value) ?? new Dictionary<string, ActRule>();
            var was = Changed(o);
            var chosen = acts ?? was?.Acts;
            double? every = ActRule.LimitGap(gap ?? was?.Gap);
            var rule = new ActRule
            {
                On = on ?? was?.On ?? true,
                Acts = chosen == null || acts != null && chosen.SequenceEqual(o.Acts) ? null : chosen.ToList(),
                Gap = every == null || o.GapMinutes == null || every == o.GapMinutes ? null : every,
            };
            if (!rule.Plain) next[o.Key] = rule;
            return next;
        }
    }
}
