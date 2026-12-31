#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Kernel.Settings;

/// <summary>动作的规矩：总表齐不齐、改过的算不算数、存的时候只留改过的。</summary>
internal static partial class Program
{
    private static void ActRulesTests()
    {
        ActOccasion O(string group, string name) => ActBook.Get(group, name);
        Check(ActBook.All.Select(o => o.Key).Distinct().Count() == ActBook.All.Count && ActBook.All.All(o => o.When.Length > 0 && o.Acts.Count > 0 && o.Every.All(t => t == ActBook.Native || MoodActions.IsAction(t) || ActCatalog.IsOurs(t))),
            $"总表 {ActBook.All.Count} 条：不重名，都写了什么时候、做哪几样，动作都真的有");
        Check(new[] { ActBook.Idle, ActBook.Touch, ActBook.Heard, ActBook.Cue }.All(g => ActBook.Of(g).Any()) && ActBook.Of(ActBook.Cue).Count(o => o.GapMinutes != null) == 6, "四组都有；会排队的那六件事能调间隔");
        Check(ActBook.All.All(o => !o.When.Contains('他') && !o.When.Contains('；')), "什么时候算，写给他看：叫「你」");

        // 预设：每条都有，头一套是默认的；写的动作都真的有，两套不会一个样
        Check(ActPresets.Keys.All(k => ActBook.All.Any(o => o.Key == k)) && ActBook.All.All(o => o.Presets.Count >= (o.Fixed ? 1 : 2) && o.Presets[0].Name == ActPresets.Usual && o.Presets[0].Acts.SequenceEqual(o.Acts)),
            "每一条都有预设：" + string.Join("、", ActBook.All.Where(o => o.Presets.Count < 2).Select(o => o.Key)));
        var odd = ActBook.All.Where(o => o.Presets.Any(x => !x.Acts.All(t => t == ActBook.Native || MoodActions.IsAction(t) || ActCatalog.IsOurs(t)))
            || o.Presets.Select(x => string.Join(" ", x.Acts.OrderBy(t => t, StringComparer.Ordinal))).Distinct().Count() < o.Presets.Count || o.Presets.Select(x => x.Name).Distinct().Count() < o.Presets.Count).Select(o => o.Key).ToList();
        Check(odd.Count == 0, "预设里的动作都真的有，两套不重样" + string.Join("、", odd));
        Check(ActBook.All.Where(o => o.Group is ActBook.Heard or ActBook.Cue).All(o => o.Presets.All(x => !x.Acts.Contains(ActBook.Native))), "VPet 本来就没有那一段的，不拿「VPet 原版」当预设");
        Check(ActBook.All.Where(o => o.Part == ActBook.Low).Select(o => o.Group + o.Short).Distinct().Count() == ActBook.All.Count(o => o.Part == ActBook.Low) && ActBook.Get(ActBook.Idle, "心气低，撒娇").Short == "撒娇" && ActBook.Get(ActBook.Touch, "摸头").Short == "摸头", "设置里的短名字：小标题说过的不再说，也不撞名");
        Check(!ActBook.Of(ActBook.Touch).Any(o => o.Name.Contains('拎')) && ActBook.Get(ActBook.Touch, "喂她").Acts.SequenceEqual(new[] { ActBook.Native }) && !ActBook.Get(ActBook.Touch, "摸头").Acts.Contains(ActBook.Native)
            && ActRules.Usual.Acts(ActBook.Idle, ActBook.Bed).SequenceEqual(new[] { "打哈欠" }) && !ActBook.All.Any(o => o.Every.Contains("跳舞")), "他定的：拎起来不管、喂她看原版、摸头不头疼、睡前打哈欠、跳舞归 VPet，这里一条都没有");

        // 装着动作 mod：VPet 自带的一个个动作不进这些单子，要照它的来只有「VPet 原版」一项
        var mixed = ActBook.All.Where(o => o.Presets.Any(x => x.Acts.Any(t => ActCatalog.IsStock(t) && MoodActions.Find(t) is not { Kept: true }))).Select(o => o.Key).ToList();
        Check(mixed.Count == 0 && ActBook.All.All(o => o.Acts.Count > 0), "单子、预设里不列 VPet 自带的动作，挑出来的那几个除外" + string.Join("、", mixed));
        Check(O(ActBook.Idle, "饿了").Acts.SequenceEqual(new[] { ActBook.Native, "眼巴巴" }) && ActRules.Usual.Acts(ActBook.Idle, "饿了").SequenceEqual(new[] { "饿了", "眼巴巴" }), "…饿了、渴了、睡觉前：「VPet 原版」就是它自带的那一个");
        var old = new ActRules(new Dictionary<string, ActRule> { ["碰她/摸头"] = new ActRule { Acts = new List<string> { "喵", "点头" } }, ["碰她/摸身体"] = new ActRule { Acts = new List<string> { "喵" } }, ["闲着/睡觉前"] = new ActRule { Acts = new List<string> { "打哈欠" } } });
        Check(old.Chosen(O(ActBook.Touch, "摸头")).SequenceEqual(new[] { "点头" }) && old.Chosen(O(ActBook.Touch, "摸身体")).SequenceEqual(O(ActBook.Touch, "摸身体").Acts) && old.Acts(ActBook.Idle, ActBook.Bed).SequenceEqual(new[] { "打哈欠" }), "…以前选过的自带动作拿掉，全是自带的回到默认");
        Check(WithoutPack(() => ActBook.Get(ActBook.Touch, "摸头").Acts.Contains("喵") && ActRules.Usual.Acts(ActBook.Heard, "要抱").Contains("贴贴")), "…没装动作 mod：照旧用 VPet 自带的那几个");

        Func<double> low = () => 0;
        var rules = new ActRules(ActRules.Usual.With(O(ActBook.Idle, "很开心"), acts: new[] { "鼓掌" }));
        HashSet<string> Picks(double morale, int hour, double food = 0.8)
        {
            var dice = new Random(5);
            return Enumerable.Range(0, 800).Select(_ => BodyLanguage.IdleAction(morale, null, hour, food, 0.8, dice.NextDouble, rules: rules)).ToHashSet();
        }
        Check(Picks(90, 15).SetEquals(new[] { "原生", "鼓掌", "喝茶", "吃零食", "打哈欠" }) && Picks(70, 15).Contains("探头"), "改了「很开心」做哪几样：只有那一条变 " + string.Join("、", Picks(90, 15)));
        rules = new ActRules(ActRules.Usual.With(O(ActBook.Idle, "深夜"), on: false));
        Check(Picks(90, 23).Contains("欢呼") && !Picks(90, 23).Contains("打哈欠"), "关掉「深夜」：深夜也照心气挑");
        rules = new ActRules(ActRules.Usual.With(O(ActBook.Idle, "饿了"), on: false));
        Check(!Picks(70, 15, 0.1).Contains("饿了") && Picks(70, 15, 0.1).Contains("探头"), "关掉「饿了」：饿着也做别的");
        rules = new ActRules(ActRules.Usual.With(O(ActBook.Idle, "开心"), on: false));
        Check(Picks(70, 15).SetEquals(new[] { "原生", "喝茶", "吃零食", "打哈欠" }), "关掉「开心」：只看场合");
        rules = new ActRules(new ActRules(ActRules.Usual.With(O(ActBook.Idle, "开心"), on: false)).With(O(ActBook.Idle, "下午"), acts: Array.Empty<string>()));
        Check(Picks(70, 15).SetEquals(new[] { "原生" }), "两边都没有可做的：交给 VPet 自己挑");
        rules = new ActRules(ActRules.Usual.With(O(ActBook.Touch, "摸头"), acts: Array.Empty<string>()));
        Check(new ActTurns().Next(O(ActBook.Touch, "摸头"), rules, _ => true, low) == null && new ActTurns().Next(O(ActBook.Touch, "收到礼物"), rules, _ => true, low) == ActBook.Native, "一样都没选：照 VPet 原版");
        rules = new ActRules(ActRules.Usual.With(O(ActBook.Touch, "喂她"), acts: O(ActBook.Touch, "喂她").Presets[1].Acts));
        Check(new ActTurns().Next(O(ActBook.Touch, "喂她"), rules, _ => true, low) == "点头", "喂她换一套预设：吃完做一个");
        Check(new ActTurns().Next(O(ActBook.Idle, ActBook.Bed), ActRules.Usual, _ => true, low) == "打哈欠", "睡觉前：打个哈欠");
        rules = new ActRules(ActRules.Usual.With(O(ActBook.Idle, ActBook.Bed), acts: O(ActBook.Idle, ActBook.Bed).Presets[^1].Acts));
        Check(new ActTurns().Next(O(ActBook.Idle, ActBook.Bed), rules, _ => true, low) == null && rules.Touched(O(ActBook.Idle, ActBook.Bed)), "睡觉前选「直接躺下」：什么都不做");

        Check(HeardCues.Of("早上好", new ActRules(ActRules.Usual.With(O(ActBook.Heard, "打招呼"), acts: new[] { "点头" }))).Acts.SequenceEqual(new[] { "点头" })
            && HeardCues.Of("早上好", new ActRules(ActRules.Usual.With(O(ActBook.Heard, "打招呼"), on: false))).Acts.Count == 0 && HeardCues.Of("晚安").Acts[0] == "告别", "听你说话：改了做改的，关了不动");

        var back = BodyCues.Find("他回来了")!;
        Check(ReferenceEquals(ActRules.Usual.Tune(back), back) && ActRules.Usual.Tune(null) == null, "有事时：没改过就是原来那件");
        var tuned = new ActRules(ActRules.Usual.With(O(ActBook.Cue, "他回来了"), acts: new[] { "鼓掌" }, gap: 5)).Tune(back)!;
        Check(tuned.Acts.SequenceEqual(new[] { "鼓掌" }) && tuned.GapMinutes == 5 && tuned.WaitSeconds == back.WaitSeconds, "…改了动作和间隔，等多久照旧");
        Check(new ActRules(ActRules.Usual.With(O(ActBook.Cue, "他回来了"), on: false)).Tune(back) == null, "…关掉了就当没这件事");
        var t0 = new DateTime(2026, 12, 26, 15, 0, 0);
        var desk = new BodyCueDesk(t0.AddHours(-1));
        desk.Note(tuned, t0); desk.Settle(tuned, true, t0.AddSeconds(2));
        Check(!desk.Note(tuned, t0.AddMinutes(4)) && desk.Note(tuned, t0.AddMinutes(6)), "…隔够了改过的那几分钟才再来");

        // 只存改过的
        var one = ActRules.Usual.With(O(ActBook.Cue, "干完活"), on: false);
        var both = new ActRules(one).With(O(ActBook.Heard, "谢她"), acts: new[] { "点头" });
        Check(one.Count == 1 && both.Count == 2 && both["有事/干完活"].Acts == null && !new ActRules(both).On(O(ActBook.Cue, "干完活")), "改两条存两条，没动的那几样不写");
        Check(new ActRules(both).With(O(ActBook.Cue, "干完活"), on: true).Keys.Single() == "说话/谢她" && new ActRules(both).With(O(ActBook.Heard, "谢她"), acts: O(ActBook.Heard, "谢她").Acts).Keys.Single() == "有事/干完活", "改回默认的样子就不存了");
        Check(new ActRules(both).Without(ActBook.Cue).Keys.Single() == "说话/谢她" && new ActRules(both).Touched(O(ActBook.Heard, "谢她")) && !ActRules.Usual.Touched(O(ActBook.Heard, "谢她")), "一组都恢复默认，别的组不动");

        var c = new BodyConfig { Off = new List<string> { "点头", "点头", "没有这个", "打哈欠", "低落·鼓掌" }, Rules = new Dictionary<string, ActRule> { ["有事/没有这件"] = new ActRule(), ["有事/干完活"] = new ActRule { Acts = new List<string> { "骄傲", "瞎写的" }, Gap = -3 } } };
        BodyConfig.Normalize(c);
        Check(c.Off.SequenceEqual(new[] { "点头", "低落·鼓掌" }) && c.Rules.Count == 1 && c.Rules["有事/干完活"].Acts!.SequenceEqual(new[] { "骄傲", "瞎写的" }) && c.Rules["有事/干完活"].Gap == 0, "手写错的：不认识的事情丢掉，动作留着（别的 mod 的，这会儿没装），间隔不小于 0");

        var before = new BodyConfig { Off = new List<string> { "一直画圈", "点头" } };
        before.Rules["碰她/摸头"] = new ActRule { Acts = new List<string> { "一直画圈", "叹气", "揉眼睛", "伸懒腰", "外部动作" } };
        BodyConfig.Normalize(before);
        BodyConfig.Normalize(before);
        var catalog = ActCatalog.List(new[] { new ActArt("squatstay", "Common", LowOnly: true, Low: true) });
        Check(new ActSwitches(catalog, before.Off).Off("squatstay", low: true) && before.Off.SequenceEqual(new[] { "一直蹲着", "点头" }),
            "原来关了一直画圈，换画以后一直蹲着也关着");
        Check(before.Rules["碰她/摸头"].Acts!.SequenceEqual(new[] { "一直蹲着", "泄气", "打哈欠", "外部动作" }),
            "规矩里的旧动作名换成现在的，合并的去重，别的包原样保留，再读一遍不变");

        // 写进 settings.json 再读回来
        string dir = Path.Combine(Path.GetTempPath(), "lolis_acts_" + Guid.NewGuid().ToString("N"));
        var store = new SettingsStore(Path.Combine(dir, "settings.json"), new LolisChat.Kernel.Time.SystemClock());
        var section = store.Section<BodyConfig>();
        ((ISettingsSource)section).Write(new Dictionary<string, System.Text.Json.Nodes.JsonNode?> { ["rules"] = System.Text.Json.JsonSerializer.SerializeToNode(both, LolisChat.Kernel.KernelJson.Settings), ["off"] = new System.Text.Json.Nodes.JsonArray("喝茶") });
        var read = new SettingsStore(Path.Combine(dir, "settings.json"), new LolisChat.Kernel.Time.SystemClock()).Section<BodyConfig>().Value;
        Check(read.Off.Single() == "喝茶" && new ActRules(read.Rules).Chosen(O(ActBook.Heard, "谢她")).Single() == "点头" && !new ActRules(read.Rules).On(O(ActBook.Cue, "干完活")) && read.IdleMinutes == 6, "存进 settings.json 再读回来，一样");
        try { Directory.Delete(dir, true); } catch { }

        // 说话时带动作关着：不跟她提动作标签
        var (actions, talk) = (MoodTag.Actions, MoodTag.WhileTalking);
        try
        {
            (MoodTag.Actions, MoodTag.WhileTalking) = (new[] { "点头" }, true);
            string with = MoodTag.Rule;
            MoodTag.WhileTalking = false;
            Check(with.Contains("[点头]") && !MoodTag.Rule.Contains("[点头]") && MoodTag.Rule.Contains("[自若]") && MoodTag.Can("点头"), "说话时不带动作：规矩里不提，她自己做的照做");
        }
        finally { (MoodTag.Actions, MoodTag.WhileTalking) = (actions, talk); }
    }
}
