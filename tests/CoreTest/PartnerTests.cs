using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using LolisChat.Features.Companion;
using LolisChat.Features.Life;
using LolisChat.Features.Senses;
using LolisChat.Kernel.World;

/// <summary>搭配 mod（认出来才有对应的行为）、心气的两个开关（不理她会失落、心气低时的样子）、应援、天气。</summary>
internal static partial class Program
{
    private static Task PartnerTests()
    {
        Console.WriteLine("[搭配 mod] 认得出、认不出就当没有；心气两个开关；放歌去应援；天气那句");

        // ---- 认 ----
        var none = PartnerSet.Detect(Array.Empty<ModSeen>(), Array.Empty<string>());
        Check(Partners.All.All(p => !none.Has(p.Key)) && none.Summary() == "一个也没认出来", "什么都没装：一个都不在");
        var byId = PartnerSet.Detect(new[] { new ModSeen("LolisChat", 0), new ModSeen("改过名字的", 3023632682) }, null);
        var byName = PartnerSet.Detect(new[] { new ModSeen("  \\歌舞应援/! ", 0) }, null);
        Check(byId.Has(PartnerKeys.Cheer) && byName.Has(PartnerKeys.Cheer), "不带代码的 mod：编号或名字对上就算（本地拷的、没编号的也认；名字前后空格不影响）");
        Check(PartnerSet.Detect(new[] { new ModSeen("LolisActions", 0) }, null).Has(PartnerKeys.Actions) && Partners.Find(PartnerKeys.Actions)!.Ours && !Partners.Find(PartnerKeys.Cheer)!.Ours && Partners.All[0].Ours,
            "我们自己的动作 mod 也认，排在前面；它的画不用代码权限，没给权限也算在");
        // 带代码的 mod（以后适配时用）：插件真的跑起来才算
        var codeMod = new PartnerMod { Key = "demo", Name = "示例", ItemIds = new ulong[] { 1 }, Assemblies = new[] { "Demo.Plugin" }, Adds = "多了什么", Without = "没装时怎样" };
        Check(PartnerSet.Detect(new[] { new ModSeen("示例", 1) }, new[] { "demo.plugin" }, new[] { codeMod }).Has("demo")
            && !PartnerSet.Detect(new[] { new ModSeen("示例", 1) }, Array.Empty<string>(), new[] { codeMod }).Has("demo"), "带代码的 mod：程序集加载了才算，只开着、没给代码权限不算");
        Check(!byId.Has("没登记的"), "没登记的键：不在");
        Check(byId.Summary() == "认出 1 个：\\歌舞应援/!" && byId.Lines().Single(l => l.Contains("歌舞应援")).StartsWith("✓") && none.Lines().All(l => l.Contains("（没装）")), "总结一句；清单一行一个，装了打勾");
        Check(Partners.All.Select(p => p.Key).Distinct().Count() == Partners.All.Count && Partners.All.All(p => p.Name.Length > 0 && p.Adds.Length > 0 && p.Without.Length > 0
            && (p.ItemIds.Length > 0 || p.ModNames.Length > 0 || p.Assemblies.Length > 0)), "清单每项：键不重复、有名字、写了装了 / 没装各怎样、至少一种认法");

        // ---- 心气：不理她会失落 ----
        var t0 = new DateTime(2026, 12, 16, 14, 0, 0);
        var on = new MoraleConfig();
        var off = new MoraleConfig { Neglect = false };
        Check(on.Neglect && on.LowStyle == MoraleStyle.Persona, "默认：不理她会失落、心气低时照人设");
        Morale Lonely(MoraleConfig c)
        {
            var m = new Morale(60, null, t0.AddHours(-5));
            m.Step(t0, c, false); m.Step(t0.AddMinutes(10), c, false); m.Step(t0.AddMinutes(20), c, false);
            return m;
        }
        Check(Lonely(on).Value < 60 && Lonely(off).Value == 60, "好久没说话：开着慢慢掉，关着不掉");
        var mi = new Morale(60, null, t0); mi.Ignored(off); mi.Letdown(off, 5, "委托过期");
        Check(mi.Value == 60 && mi.Reason == null, "关着：晾着她、委托过期都不扣");
        var mo = new Morale(60, null, t0); mo.Ignored(on);
        Check(mo.Value == 60 - on.IgnoredLoss, "开着：晾着照扣");
        var ma = new Morale(90, null, t0); ma.UserSaid("你好烦", t0, off); ma.Scored(2, off);
        Check(ma.Value == 90 - off.AngerLoss - off.LowScoreLoss, "关着：凶她、打低分照样扣（他真的表了态）");
        double nudged = 0;
        var mf = new Morale(60, null, t0); mf.FeelingDropped += r => nudged += r; mf.Ignored(off);
        Check(nudged == 0, "关着：被晾也不拖 VPet 心情");

        var cfgOff = new ProactiveConfig(); cfgOff.Morale.Neglect = false;
        var drive = new SpeakDrive(() => 0);
        var loop = new CompanionLoop(new ProactiveScheduler(new ProactiveState(), t0, () => 0), drive, new Morale(60, null, t0), () => cfgOff, () => 0);
        bool notCounted = false; loop.Ignored += x => notCounted = x;
        Check(drive.Unseen() == true, "关着：开口欲那边也当没被晾（不赌气、不冷）");
        var cfgOn = new ProactiveConfig();
        var drive2 = new SpeakDrive(() => 0);
        new CompanionLoop(new ProactiveScheduler(new ProactiveState(), t0, () => 0), drive2, new Morale(60, null, t0), () => cfgOn, () => 0);
        Check(drive2.Unseen() == false, "开着：照旧（他看见了还不回才算被晾）");


        // ---- 心气：低时的样子 ----
        Check(MoraleBand.Of(30, null).Name == "低落" && MoraleBand.Of(30, "乱写的").Name == "低落" && MoraleBand.Of(30).Name == "有点灰心", "不写、乱写都当照人设；单参数的还是失落那套");
        Check(MoraleBand.For(MoraleStyle.Persona).Where(b => b.From < 50).All(b => b.Note == "怎么表现照你自己的性格来"), "照人设：只说低到哪，怎么表现交给人设");
        Check(MoraleBand.Of(70, MoraleStyle.Angry).Name == MoraleBand.Of(70).Name && MoraleBand.Of(55, MoraleStyle.Sharp).Name == "平常", "平常和高兴的档位不跟着变");
        Check(MoraleBand.Of(45, MoraleStyle.Clingy).Name == "有点委屈" && MoraleBand.Of(25, MoraleStyle.Angry).Name == "很生气"
            && MoraleBand.Of(5, MoraleStyle.Sharp).Name == "句句扎心", "撒娇、生气、毒舌各一套四档");
        Check(new[] { MoraleStyle.Persona, MoraleStyle.Sad, MoraleStyle.Clingy, MoraleStyle.Angry, MoraleStyle.Sharp }.All(s => MoraleBand.For(s).Length == 8
            && MoraleBand.For(s).Zip(MoraleBand.For(s).Skip(1)).All(p => p.First.From > p.Second.From)), "每种样子八档、从高到低排");
        Check(MoraleBand.For(MoraleStyle.Angry).Concat(MoraleBand.For(MoraleStyle.Sharp)).Where(b => b.From < 40).All(b => b.Note != null && b.Note.Contains("脏字"))
            && MoraleBand.For(MoraleStyle.Sad).All(b => b.Note == null) && MoraleBand.For(MoraleStyle.Clingy).All(b => b.Note == null), "凶人的那几档带一句「别带脏字、别真伤他」，别的不带");
        var angry = new MoraleConfig { LowStyle = MoraleStyle.Angry };
        var mw = new Morale(25, "他好久没跟你说话了", t0);
        string word = mw.Word(angry);
        Check(word == "心气：很生气，忍不住数落他（他好久没跟你说话了）；这是他自己选的脾气，可以带刺；不带脏字，不真的伤人", "实况那句：说法 + 原因 + 叮嘱：" + word);
        Check(mw.Word(new MoraleConfig { LowStyle = MoraleStyle.Sad }) == "心气：挺失落（他好久没跟你说话了）", "失落样子的那句和原来一字不差");
        Check(mw.Word(on) == "心气：很低落（他好久没跟你说话了）；怎么表现照你自己的性格来", "照人设那句：" + mw.Word(on));
        Check(Monologue.Mood(25, MoraleStyle.Clingy).Contains("撒娇") && Monologue.Mood(25) == MoraleBand.Of(25).Mutter && Monologue.Mood(90, MoraleStyle.Sharp).Contains("哼着歌"), "嘀咕的情绪跟着样子走");
        Check(mw.Rate(angry) == MoraleBand.Of(25, MoraleStyle.Angry).Rate && mw.Rate(new MoraleConfig { LowStyle = MoraleStyle.Clingy }) > mw.Rate(new MoraleConfig { LowStyle = MoraleStyle.Sad })
            && mw.Rate(on) == mw.Rate(new MoraleConfig { LowStyle = MoraleStyle.Sad }), "开口欲倍率按样子：撒娇比失落更想找你；照人设和失落一样");
        mw.Style = MoraleStyle.Sharp;
        Check(mw.Level == "毒舌全开", "状态栏的档位名跟着样子");

        // ---- 放歌时去应援 ----
        var sc = new SelfCareConfig();
        var opts = new List<ActOption>
        {
            new ActOption { Kind = ActKind.Study, Name = "研究", LevelLimit = 0 },
            new ActOption { Kind = ActKind.Work, Name = "\\应援/", LevelLimit = 0 },
        };
        Check(SelfCareLogic.MusicPick(opts, 10, true, sc)?.Name == "\\应援/", "在放歌、有「\\应援/」：先去应援");
        Check(SelfCareLogic.MusicPick(opts, 10, false, sc) == null, "没放歌：照常挑");
        Check(SelfCareLogic.MusicPick(opts.Take(1).ToList(), 10, true, sc) == null, "没装歌舞应援（没这件活）：照常挑");
        Check(SelfCareLogic.MusicPick(opts, 10, true, new SelfCareConfig { CheerWithMusic = false }) == null, "设置关了：照常挑");
        Check(SelfCareLogic.MusicPick(new List<ActOption> { new ActOption { Kind = ActKind.Work, Name = "\\应援/", LevelLimit = 50 } }, 10, true, sc) == null, "等级不够：照常挑");

        // ---- 天气 ----
        var wi = new WeatherInfo
        {
            City = "杭州", Now = "小雪", Temp = -12.4, FeelsLike = -18.2, TodayMin = -15, TodayMax = -8.4, PopToday = 70,
            Tomorrow = "中雪", TomorrowMin = -16, TomorrowMax = -9, FetchedAt = t0.AddMinutes(-20),
        };
        Check(wi.Fragment(t0) == "天气（他那儿）：小雪 -12°C（体感 -18°C），今天 -15~-8°C，降水概率 70%", "白天：现在、体感差得多才写、今天、降水概率；不带城市名（实况会发给模型接口）：" + wi.Fragment(t0));
        Check((wi with { FetchedAt = t0.Date.AddHours(18.5) }).Fragment(t0.Date.AddHours(19))?.EndsWith("；明天 中雪 -16~-9°C") == true, "晚上带上明天");
        Check((wi with { RainInMinutes = 30 }).Fragment(t0)?.Contains("大约 30 分钟后下雨") == true && (wi with { RainInMinutes = 3 }).Fragment(t0)?.Contains("马上要下雨") == true
            && (wi with { RainInMinutes = 30 }).Fragment(t0)?.Contains("降水概率") == false, "快下雨了说几分钟后（就不再说概率）");
        Check((wi with { FeelsLike = -13 }).Fragment(t0)?.Contains("体感") == false, "体感和实际差不多：不写");
        Check(wi.Fragment(t0.AddHours(4)) == null && (wi with { Now = "" }).Fragment(t0) == null && new WeatherInfo().Fragment(t0) == null, "太旧（3 小时没刷新）、没数据：不说错的天气");
        var evening = (wi with { FetchedAt = t0.Date.AddHours(18.5) }).Fragment(t0.Date.AddHours(19));
        Check(evening != null && !evening.Contains("杭州") && !wi.Fragment(t0)!.Contains("杭州"), "什么时候都不带地名");
        return Task.CompletedTask;
    }
}
