using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Companion;

/// <summary>身体语言：闲着时按心气挑动作、被摸、收礼物时轮着做、别连着重复。</summary>
internal static partial class Program
{
    /// <summary>当没装动作 mod 时算一遍。</summary>
    private static T WithoutPack<T>(Func<T> what)
    {
        ActBook.WithPack = false;
        try { return what(); }
        finally { ActBook.WithPack = true; }
    }

    private static void BodyTests()
    {
        Console.WriteLine("[身体语言] 闲时动作、反应、防重复");
        Func<double> low = () => 0.0, high = () => 0.99;

        // 闲着时：一点点交给 VPet 自己挑，别的一半看心情、一半看场合
        string native = BodyLanguage.Native;
        Check(BodyLanguage.IdleAction(60, null, 15, 0.8, 0.8, low) == native && BodyLanguage.IdleAction(90, MoraleStyle.Angry, 15, 0.8, 0.8, low) == native,
            "心气不低：偶尔交给 VPet 自己的闲时动作");
        HashSet<string> Calm(double morale, int hour, string scene, Func<string, bool> has = null)
        {
            var dice = new Random(7);
            return Enumerable.Range(0, 1200).Select(_ => BodyLanguage.IdleAction(morale, null, hour, 0.8, 0.8, dice.NextDouble, has, scene: scene)).ToHashSet();
        }
        Check(Calm(55, 15, null).SetEquals(new[] { native, "打哈欠", "记笔记", "查资料", "灵机一动", "偷笑", "眼巴巴", "探头", "喝茶", "吃零食" }) && Calm(55, 8, null).Contains("打哈欠") && !Calm(55, 8, null).Contains("喝茶"), "心气平常：下午喝茶吃零食，早上打哈欠 " + string.Join("、", Calm(55, 15, null)));
        Check(Calm(90, 15, null).IsSupersetOf(new[] { "欢呼", "骄傲", "喝茶" }) && Calm(70, 8, null).IsSupersetOf(new[] { "调侃", "探头", "打哈欠" }) && !Calm(70, 8, null).Contains("骄傲"), "高兴时也看场合：很开心欢呼、骄傲，也喝茶；早上照样打哈欠");
        Check(!Calm(55, 15, "写代码").Contains("跳舞") && Calm(90, 15, "写代码").IsSupersetOf(new[] { "探头", "祈祷", "感兴趣", "加油", "欢呼" }) && Calm(55, 15, "写代码").All(t => t == native || MoodTag.IsAction(t)), "他忙着就探头看看、鼓个劲；跳舞归 VPet，自己不跳");
        Check(Calm(55, 15, "写代码", _ => false).SetEquals(new[] { native }), "形象里没有的不挑");
        Check(Calm(90, 15, null, t => t == "骄傲").SetEquals(new[] { native, "骄傲" }) && Calm(90, 15, null, t => t == "喝茶").SetEquals(new[] { native, "喝茶" }), "挑中的那一半里都做不了：看另一半，不急着退回原版");
        Check(BodyLanguage.IdleAction(40, MoraleStyle.Angry, 15, 0.8, 0.8, low) == "鼓脸" && BodyLanguage.IdleAction(40, MoraleStyle.Sharp, 15, 0.8, 0.8, low) == "鼓脸"
            && BodyLanguage.IdleAction(40, MoraleStyle.Clingy, 15, 0.8, 0.8, low) == "揪衣角" && BodyLanguage.IdleAction(25, MoraleStyle.Sad, 15, 0.8, 0.8, high) == "委屈"
            && BodyLanguage.IdleAction(45, null, 15, 0.8, 0.8, low) == "委屈", "心气低：按样子挑（生气、毒舌鼓脸，撒娇揪衣角、失落委屈）");
        Check(BodyLanguage.IdleAction(60, null, 23, 0.8, 0.8, low) == "打哈欠" && BodyLanguage.IdleAction(60, null, 2, 0.8, 0.8, high) != "打哈欠" && Calm(60, 23, null).Contains("打哈欠") && !Calm(60, 22, null).Contains("打哈欠"), "深夜一半几率犯困打哈欠；晚上还不困");
        Check(BodyLanguage.IdleAction(60, null, 15, 0.1, 0.8, low) == "饿了" && BodyLanguage.IdleAction(60, null, 15, 0.8, 0.1, low) == "渴了" && BodyLanguage.IdleAction(60, null, 15, -1, -1, low) == native,
            "饿了、渴了先说饿渴（读不到不算）");
        Check(new[] { 90.0, 70, 40, 25 }.SelectMany(v => new[] { null, MoraleStyle.Angry, MoraleStyle.Clingy, MoraleStyle.Sharp }.Select(s => BodyLanguage.IdleAction(v, s, 15, 0.8, 0.8, high)))
            .Where(t => t != native).All(MoodTag.IsAction), "挑出来的都在动作表里");
        // 形象里没有的不挑
        var rolls = Enumerable.Range(0, 100).Select(i => i / 100.0).ToList();
        var stock = new HashSet<string> { "打哈欠", "无聊", "蹲下", "撇头", "喵", "盯着看", "吹泡泡", "乐", "鼓脸", "转圈", "跳舞", "玩球" };
        var moods = new[] { 95.0, 70, 60, 45, 35, 25 };
        var styles = new[] { null, MoraleStyle.Angry, MoraleStyle.Clingy, MoraleStyle.Sharp, MoraleStyle.Sad };
        var picked = WithoutPack(() => (from v in moods from s in styles from h in new[] { 1, 10, 15, 22 } from r in rolls select BodyLanguage.IdleAction(v, s, h, 0.8, 0.8, () => r, stock.Contains)).Distinct().ToList());
        Check(picked.All(t => t == native || stock.Contains(t)) && picked.Contains(native) && picked.Contains("转圈"), "没装动作包：只挑本体有的 " + string.Join("、", picked));
        Check((from v in moods from s in styles from h in new[] { 1, 15 } from r in rolls select BodyLanguage.IdleAction(v, s, h, 0.8, 0.8, () => r, _ => false)).All(t => t == native), "一个动作都没有（设置里关了动作）：都交给 VPet 自己挑");
        // 低落专用的动作：样子低落、有画才挑得到，按「心气低时的样子」分
        System.Collections.Generic.HashSet<string> LowPicks(string s, double v) => (from r in rolls select BodyLanguage.IdleAction(v, s, 15, 0.8, 0.8, () => r, t => MoodActions.Find(t).LowOnly || t == "蹲下")).Where(t => t != native && t != "蹲下").ToHashSet();
        Check(LowPicks(MoraleStyle.Angry, 35).SetEquals(new[] { "背过身去" }) && LowPicks(MoraleStyle.Sharp, 35).SetEquals(new[] { "背过身去" }) && LowPicks(MoraleStyle.Clingy, 35).SetEquals(new[] { "揪衣角" }),
            "低落：生气的、毒舌的背过身，撒娇的揪衣角");
        Check(LowPicks(null, 35).SetEquals(new[] { "揪衣角", "抱着抱枕" }) && LowPicks(MoraleStyle.Sad, 25).SetEquals(new[] { "抹眼泪", "抱着抱枕" }), "低落：照人设的揪衣角、抱抱枕；30 以下会掉眼泪");
        // 坐一整天：同一个动作隔开来，挑得出就不退回原生
        var dice = new Random(12);
        var last = new Dictionary<string, DateTime>();
        var day = new List<(DateTime at, string tag)>();
        for (var t = new DateTime(2026, 12, 28, 9, 0, 0); t.Hour < 19; t = BodyLanguage.NextIdle(t, 6, dice.NextDouble))
        {
            string tag = BodyLanguage.Fresh(fits => BodyLanguage.IdleAction(55, null, t.Hour, 0.8, 0.8, dice.NextDouble, fits), MoodTag.IsAction, x => last.TryGetValue(x, out var at) ? (t - at).TotalMinutes : null);
            day.Add((t, tag)); last[tag] = t;
        }
        var again = day.Where(x => x.tag != native).GroupBy(x => x.tag).SelectMany(g => g.Zip(g.Skip(1), (a, b) => (b.at - a.at).TotalMinutes)).ToList();
        Check(day.Count > 70 && again.Min() >= 20 && again.Count(m => m < 45) <= again.Count / 20 && day.Count(x => x.tag == native) < day.Count * 0.25,
            $"坐一整天 {day.Count} 次：同一个动作最近隔 {again.Min():0} 分钟，原生 {day.Count(x => x.tag == native)} 次");
        Check(BodyLanguage.Fresh(_ => native, _ => true, _ => 1) == native && BodyLanguage.Fresh(fits => fits("打哈欠") ? "打哈欠" : native, _ => true, _ => 30) == "打哈欠" && BodyLanguage.Fresh(fits => fits("打哈欠") ? "打哈欠" : native, _ => true, _ => 5) == native,
            "都刚做过：半小时前的可以再来，五分钟前的不行；本来就轮到 VPet 自己挑的照旧");
        // 干活歇一下
        Check(BodyLanguage.WorkBreak(15, low) == "打哈欠" && BodyLanguage.WorkBreak(15, high) == "加油" && BodyLanguage.WorkBreak(23, low) == "打哈欠" && WithoutPack(() => BodyLanguage.WorkBreak(15, low, stock.Contains)) == "打哈欠" && BodyLanguage.WorkBreak(15, low, _ => false) == native,
            "干活歇一下：打哈欠、喝茶这类，晚上犯困；没装动作包就打哈欠或 VPet 自己的");
        Check((from h in new[] { 2, 10, 22 } from r in rolls select BodyLanguage.WorkBreak(h, () => r)).Where(t => t != native).All(MoodTag.IsAction), "歇一下挑的也都在动作表里");
        var t0 = new DateTime(2026, 12, 16, 15, 0, 0);
        Check(BodyLanguage.NextIdle(t0, 12, low) == t0.AddMinutes(6) && BodyLanguage.NextIdle(t0, 12, () => 1.0) == t0.AddMinutes(18), "下一次：12 分钟上下浮动一半");

        // 碰她：照总表里的哪一条
        string For(Poke p, double v, string style = null) => BodyLanguage.Touched(p, v, style).Name;
        Check(For(Poke.Head, 60) == "摸头" && For(Poke.Body, 90) == "摸身体" && For(Poke.Head, 40, MoraleStyle.Clingy) == "心气低时摸她，撒娇" && For(Poke.Body, 40, MoraleStyle.Angry) == "心气低时摸她，生气"
            && For(Poke.Body, 40, MoraleStyle.Sharp) == "心气低时摸她，生气" && For(Poke.Head, 20) == "心气低时摸她，失落" && For(Poke.Gift, 20, MoraleStyle.Angry) == "收到礼物" && For(Poke.Feed, 20) == "喂她",
            "摸哪儿是哪一条；心气低了看样子；礼物、喂食不看心气");
        Check(new[] { null, MoraleStyle.Angry, MoraleStyle.Clingy, MoraleStyle.Sharp, MoraleStyle.Sad }.All(st => ActBook.All.Where(o => BodyLanguage.InStyle(o, st)).Count(o => o.Group == ActBook.Touch && o.Part == ActBook.Low) == 1)
            && ActBook.All.Count(o => o.Group == ActBook.Idle && o.Part == ActBook.Low && BodyLanguage.InStyle(o, null)) == 2 && ActBook.All.Where(o => o.Part != ActBook.Low).All(o => BodyLanguage.InStyle(o, null)),
            "设置里只列用得上的那种样子：碰她一条，闲着时失落分两条");
        // 轮着来：一直摸也不重样
        var turns = new ActTurns();
        var seed = new Random(3);
        var head = ActBook.Get(ActBook.Touch, "摸头");
        var pats = Enumerable.Range(0, 60).Select(_ => turns.Next(head, ActRules.Usual, _ => true, seed.NextDouble)).ToList();
        Check(pats.ToHashSet().SetEquals(head.Acts) && Enumerable.Range(3, 57).All(i => !pats.Skip(i - 3).Take(3).Contains(pats[i])) && !pats.Contains(native), "连着摸头六十下：每样都做到，最近三下做过的不重来，也不头疼");
        var bodyPats = Enumerable.Range(0, 200).Select(_ => turns.Next(ActBook.Get(ActBook.Touch, "摸身体"), ActRules.Usual, _ => true, seed.NextDouble)).ToList();
        Check(bodyPats.Count(t => t == native) is > 15 and < 60, $"摸身体：VPet 原版那段也轮得到，两百下里 {bodyPats.Count(t => t == native)} 下");
        Check(turns.Next(head, ActRules.Usual, t => t == "捂脸", low) == "捂脸" && turns.Next(head, ActRules.Usual, t => t == "捂脸", low) == "捂脸" && turns.Next(head, ActRules.Usual, _ => false, low) == null, "只做得出一样就总是它；一样都做不出来就照 VPet 的来");
        var feed = ActBook.Get(ActBook.Touch, "喂她");
        Check(turns.Next(feed, ActRules.Usual, _ => true, low) == native, "喂她：只看她吃，不加动作");

        // 防重复
        Check(MoodActions.Repeats("鼓脸", "鼓脸", t0, t0.AddMinutes(2)) && !MoodActions.Repeats("鼓脸", "鼓脸", t0, t0.AddMinutes(6)) && !MoodActions.Repeats("撇头", "鼓脸", t0, t0.AddMinutes(1))
            && !MoodActions.Repeats(null, null, t0, t0), "同一个动作 5 分钟内算连着重复；换一个、隔得久都不算");
        Check(MoodTag.ActionRule(new[] { "鼓脸" }).Contains("换着来"), "给她的规矩里也说了换着用");
    }
}
