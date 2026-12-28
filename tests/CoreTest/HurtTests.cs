#nullable enable
using System;
using System.Linq;
using System.Text.Json;
using LolisChat.Core;
using LolisChat.Features.Companion;

/// <summary>低落：好多天没人理、或者一直被凶才进得去；不会自己好，要他来哄；这时压着 VPet 的心情。</summary>
internal static partial class Program
{
    private static readonly DateTime HurtNoon = new DateTime(2026, 12, 7, 12, 0, 0);

    /// <summary>过一天：八点到二十三点她醒着，其余时间睡觉；他在电脑前 minutes 分钟（从十点起）。每 5 分钟一步。</summary>
    private static void HurtDay(Morale m, MoraleConfig c, DateTime date, int minutes, double feeling = 0.9)
    {
        for (int i = 0; i < 24 * 12; i++)
        {
            var now = date.Date.AddMinutes(i * 5);
            bool night = now.Hour >= 23 || now.Hour < 8;
            bool here = (now - date.Date.AddHours(10)).TotalMinutes is var at && at >= 0 && at <= minutes;
            m.Step(now, c, night, away: !here, feeling: feeling, nightSleep: night);
        }
    }

    private static void HurtTests()
    {
        Console.WriteLine("[低落] 进去要好多天没人理或一直被凶；出来要人哄；压着心情");
        var c = new MoraleConfig();
        var t = HurtNoon;
        DateTime Day(int n) => t.Date.AddDays(n);

        // ---- 晾着 ----
        int turns = 0;
        var m = new Morale(60, null, t);
        m.HurtChanged += on => turns += on ? 1 : 100;
        m.Accompanied(t);
        string? why = null; double drop = 0;
        m.Moved += (d, w) => { why = w; drop = d; };
        HurtDay(m, c, Day(1), 600); m.Ignored(c); m.Ignored(c); m.Letdown(c, 5, MoraleWhy.QuestGone);
        Check(!m.IsHurt && m.Value == 40 && m.Word(c)!.Contains("有点低落"), $"晾一天：心气停在 40，有点低落，还不算低落（{m.Value:0}）");
        for (int d = 2; d <= 4; d++) HurtDay(m, c, Day(d), 600);
        Check(!m.IsHurt && m.Value >= 40 && m.HurtState.Days == 4, "晾四天：还没有");
        HurtDay(m, c, Day(5), 45); HurtDay(m, c, Day(6), 0);
        Check(!m.IsHurt && m.HurtState.Days == 4, "他只来了 45 分钟、或者没开电脑：不算一天，也不清零");
        var busy = new CompanionInputs[] { new() { Fullscreen = true }, new() { InCharge = false }, new() { PetState = "Travel" }, new() { PetState = "Sleep" }, new() { Quiet = true } };
        foreach (var how in busy)
        {
            var pc = new ProactiveConfig(); var x = new Morale(60, null, t);
            var loop = new CompanionLoop(new ProactiveScheduler(new ProactiveState(), t, () => 1), new SpeakDrive(() => 1), x, () => pc, () => 1);
            for (int d = 1; d < 9; d++) for (int i = 0; i < 120; i++) loop.Tick(new CompanionInputs { Now = Day(d).AddHours(12).AddMinutes(i), Fullscreen = how.Fullscreen, InCharge = how.InCharge, PetState = how.PetState, Quiet = how.Quiet });
            Check(!x.IsHurt && x.HurtState.Days == 0, $"看不见她、没法理她的时候不算晾着（全屏 {how.Fullscreen}，归她说话 {how.InCharge}，{how.PetState}，安静 {how.Quiet}）");
        }
        m.Petted(Day(6).AddHours(23), c, MoraleWhy.Raised);
        Check(m.HurtState.Days == 4, "拎起来挪个地方：不算理过她");
        HurtDay(m, c, Day(7), 600);
        Check(m.IsHurt && turns == 1 && m.Value == 25 && why == MoraleWhy.Lonely && drop < 0, $"第五天还是没理她：低落，落到 25（{m.Value:0}，{why}）");
        Check(m.Word(c)!.Contains("他好几天没理你了") && m.Word(c)!.Contains("在等他来哄") && m.Plain(c).Contains("要哄才会好（还差 3 下）") && !m.Plain(c).Contains("在等他来哄"),
            "低落：她知道为什么、要人哄；给他看的不带给模型的叮嘱（" + m.Plain(c) + "）");
        for (int d = 8; d < 22; d++) HurtDay(m, c, Day(d), d % 2 * 300, feeling: 0.2);
        Check(m.IsHurt && m.Value == 25 && turns == 1, "再过两个星期、天天睡觉：不会自己好，也不往 25 下面掉");
        var back = new Morale(m.Value, m.Reason, m.LastUserTalk, JsonSerializer.Deserialize<HurtState>(JsonSerializer.Serialize(m.HurtState, JsonOptions.Data), JsonOptions.Data));
        Check(back.IsHurt && !back.LiftToLine(c) && back.Value == 25 && back.Word(c) == m.Word(c), "重启：还低落着");

        // ---- 哄 ----
        var now = Day(22).AddHours(10);
        for (int i = 0; i < 60; i++) { now = now.AddMinutes(11); m.Step(now, c, false); m.UserSaid("帮我看看这段代码", now, c); m.Answered(c); m.Reward(c, 12, MoraleWhy.QuestDone); m.Petted(now, c, MoraleWhy.Raised); }
        Check(m.IsHurt && m.Value is > 41 and < 42 && m.ComfortsLeft(c) == 3, $"光聊正事、做完委托、把她拎来拎去：快好了，可就是好不了（{m.Value:0.0}）");
        double before = m.Value; m.UserSaid("你好烦", now, c);
        Check(m.IsHurt && m.Value == before - 20, "低落时又凶她：照扣，不停在线上");
        Check(m.UserSaid("对不起，我不该叫你闭嘴", now, c) == "哄" && m.IsHurt && why == MoraleWhy.Soothed && m.ComfortsLeft(c) == 2, "道歉：算哄她，提到凶的词也不算凶");
        m.UserSaid("真乖", now.AddSeconds(20), c); m.UserSaid("好厉害", now.AddSeconds(40), c);
        Check(m.IsHurt && m.ComfortsLeft(c) == 2, "一口气说一串好话：只算一下");
        m.UserSaid("闭嘴", now.AddMinutes(4), c);
        Check(m.ComfortsLeft(c) == 3, "哄到一半又凶她：退一下");
        m.UserSaid("抱歉", now.AddMinutes(5), c); m.Petted(now.AddMinutes(5), c, MoraleWhy.Pat); m.Petted(now.AddMinutes(5), c, MoraleWhy.Body);
        double nearly = m.Value;
        Check(m.IsHurt && m.ComfortsLeft(c) == 1 && nearly > 30, $"道歉再摸摸：还差一下，心气也走上去了（{nearly:0.0}）");
        m.Petted(now.AddMinutes(5), c, MoraleWhy.Hug);
        Check(!m.IsHurt && turns == 101 && m.Value >= 42, $"再抱一下：好了（{m.Value:0.0}）");
        Check(m.HurtState is { On: false, Days: 0, Comforts: 0, Scolds.Count: 0 } && !m.Plain(c).Contains("哄"), "好了：账清掉");
        Check(new Morale(60, null, t).UserSaid("对不起，来晚了", now, c) == null, "心气不低的时候，道歉就是平常说话");
        foreach (var (what, act) in new (string, Action<Morale, DateTime>)[]
        {
            ("喂她", (x, at) => x.Fed(at, c, 3, 30)), ("只摸头", (x, at) => x.Petted(at, c)), ("只夸她", (x, at) => x.UserSaid("真可爱", at, c)), ("一起玩", (x, at) => x.Reward(c, 1, MoraleWhy.Together)), ("高分", (x, at) => x.Scored(9, c)), ("心愿", (x, at) => x.Treat(c, "吃到了心心念念的")),
        })
        {
            var x = new Morale(60, null, t); x.Force(true, c);
            int times = 0;
            while (x.IsHurt && times < 20) { times++; x.Step(now.AddMinutes(times), c, false); act(x, now.AddMinutes(times)); }
            Check(!x.IsHurt && times == 3, $"哄得好，都是三下：{what}（{times} 下，{x.Value:0.0}）");
        }

        // ---- 凶 ----
        var s = new Morale(80, null, t);
        for (int i = 0; i < 40; i++) s.UserSaid("闭嘴", t.AddSeconds(i * 4), c);
        for (int i = 0; i < 9; i++) s.Scored(1, c);
        Check(!s.IsHurt && s.Value == 40 && s.HurtState.Scolds.Count == 1, "一口气骂一串、打一堆低分：算凶了一次，停在 40，还不算低落");
        for (int i = 1; i < 4; i++) s.UserSaid("滚开", t.AddMinutes(i * 5), c);
        Check(!s.IsHurt, "凶了四次：还没有");
        s.UserSaid("你好烦", t.AddMinutes(25), c);
        Check(s.IsHurt && s.Value == 25 && s.Word(c)!.Contains("他一直凶你"), "第五次：低落");
        var s2 = new Morale(60, null, t);
        for (int i = 0; i < 12; i++) { s2.UserSaid("闭嘴", t.AddMinutes(i * 8), c); s2.UserSaid(i % 2 == 0 ? "抱歉抱歉" : "谢谢你", t.AddMinutes(i * 8 + 4), c); }
        Check(!s2.IsHurt, "凶一句哄一句：抵掉了，不会低落");
        var s3 = new Morale(60, null, t);
        for (int i = 0; i < 12; i++) s3.UserSaid("闭嘴", t.AddHours(i * 7), c);
        Check(!s3.IsHurt, "隔得开的重话：一天里没凑够五次，不会低落");
        Check(new Morale(45, null, t).UserSaid("谁要陪你，滚开", t, c) == "凶", "「谁要陪你，滚开」：是凶，不是哄");
        Check(new[] { "你真没用", "要你何用", "没用的东西！" }.All(x => Morale.IsAngryAtHer(x, c)) && !new[] { "这函数是没用的东西，删了吧", "这工具真没用" }.Any(x => Morale.IsAngryAtHer(x, c)), "打压的话算凶她；说代码没用不算");

        // ---- 开关和线 ----
        var off = new MoraleConfig { Neglect = false };
        var never = new Morale(60, null, t); for (int d = 1; d < 12; d++) HurtDay(never, off, Day(d), 600);
        var zero = new Morale(60, null, t); for (int d = 1; d < 12; d++) HurtDay(zero, new MoraleConfig { NeglectDays = 0 }, Day(d), 600);
        Check(!never.IsHurt && never.Value == 60 && !zero.IsHurt && zero.Value >= 40, "「不理她会失落」关着、或者天数设成 0：晾多久都不会低落");
        var freed = new Morale(60, null, t); for (int d = 1; d < 7; d++) HurtDay(freed, c, Day(d), 600);
        bool was = freed.IsHurt; freed.Step(Day(8), off, false);
        Check(was && !freed.IsHurt && freed.Value == 42, "低落着时把「不理她会失落」关掉：不再为这个低落");
        var mild = new Morale(60, null, t); for (int i = 0; i < 30; i++) mild.UserSaid("闭嘴", t.AddMinutes(i * 4), new MoraleConfig { ScoldTimes = 0 });
        Check(!mild.IsHurt && mild.Value == 40, "被凶次数设成 0：怎么凶都不低落");
        foreach (var odd in new[] { new MoraleConfig { SoftFloor = 40 }, new MoraleConfig { SoftFloor = 60 }, new MoraleConfig { LookLowBelow = 50 }, new MoraleConfig { LookLowBelow = 10, SoftFloor = 0 }, new MoraleConfig { Start = 30 }, new MoraleConfig { LowGainBoost = 1 }, new MoraleConfig { HealTimes = 1 }, new MoraleConfig { HealTimes = 9 } })
        {
            var x = new Morale(60, null, t); x.Force(true, odd);
            bool low = x.Value < odd.LookLowBelow; int acts = 0;
            while (x.IsHurt && acts < 99) { acts++; x.UserSaid("对不起", now.AddMinutes(acts), odd); }
            Check(low && !x.IsHurt && acts == odd.HealTimes && x.Value >= Morale.HealAt(odd), Num.Format($"设置调成别的（最多扣到 {odd.SoftFloor}、线 {odd.LookLowBelow}、平常 {odd.Start}、翻倍 {odd.LowGainBoost}、哄 {odd.HealTimes} 下）：进得去也哄得好，哄了 {acts} 下"));
        }
        var old = new Morale(12, "刚被他凶了", t);
        Check(old.LiftToLine(c) && old.Value == 40 && !old.IsHurt, "旧存档低着、没伤心的账：抬回 40");

        // ---- 样子 ----
        Check(MoodLook.Of(41.9, true, c, Look.Low) == Look.Low && MoodLook.Of(90, true, c, Look.Happy) == Look.Low && MoodLook.Of(30, false, c, Look.Low) == Look.Normal && MoodLook.Of(42, false, c, null) == Look.Normal, "样子：只有伤了心才低落，不看心气的数");

        // ---- 压着 VPet 的心情 ----
        var (pressed, taken) = FeelingHold.Press(130, 137, 0.3, 0);
        Check(pressed == 137 * 0.3 && Math.Abs(pressed + taken - 130) < 1e-9 && FeelingHold.Press(38, 137, 0.3, taken) == (38, taken), "心情：最多三成，压掉的记账；下面随它掉");
        Check(FeelingHold.Press(25, 137, 0.3, 20) == (30, 15) && FeelingHold.Press(0, 137, 0.3, 60) == (30, 30), "心情：从账里拿一点，托在 VPet 掉好感的线（25）上面");
        Check(FeelingHold.Press(25, 137, 0.3, 2) == (27, 0) && FeelingHold.Press(20, 137, 0.3, 0) == (20, 0), "…账用完了就不托：随 VPet 自己的规矩掉");
        Check(FeelingHold.Press(50, 100, 0.1, 0) == (10, 40) && FeelingHold.Press(3, 100, 0.1, 40) == (10, 33) && FeelingHold.Press(50, 100, 1, 0) == (50, 0) && FeelingHold.Press(3, 100, 1, 9) == (3, 9), "心情：压得比那条线还低，就照设置来；1 = 不压也不托");
        Check(FeelingHold.AfterHeal(41, 137, 89) == 68.5 && FeelingHold.AfterHeal(100, 137, 30) == 100 && FeelingHold.Healed > c.LowFeelingBelow, "哄好了：还到一半，不会因为「心情低」又往下掉");
        Check(FeelingHold.AfterHeal(30, 137, 8) == 38 && FeelingHold.AfterHeal(20, 137, 0) == 20, "…本来就没压掉多少的，有多少还多少，不多给");
        {
            // 随便喂、随便掉十天：不管什么时候，她的心情加上账都不超过没装时的，哄好了也不超过
            var rnd = new Random(7); double plain = 120, ours = 120, owed = 0; bool under = true;
            for (int i = 0; i < 4000; i++)
            {
                double d = rnd.NextDouble() < 0.05 ? rnd.NextDouble() * 60 : -rnd.NextDouble() * 1.5;
                plain = Math.Clamp(plain + d, 0, 137); ours = Math.Clamp(ours + d, 0, 137);
                (ours, owed) = FeelingHold.Press(ours, 137, 0.3, owed);
                under &= ours <= plain + 1e-6 && FeelingHold.AfterHeal(ours, 137, owed) <= plain + 1e-6 && owed >= 0;
            }
            Check(under, "怎么喂、怎么掉，都不会比没装 LolisChat 时心情更高");
        }
        foreach (double like in new[] { 0.0, 50, 90 })   // VPet 自己判低落的线：上限的 45% / 40% / 35%
        {
            double line = (0.9 - (like >= 80 ? 0.2 : like >= 40 ? 0.1 : 0)) / 2;
            Check(c.LowFeelingCap <= line && FeelingHold.Healed > line, $"心情压到三成时 VPet 自己也当她低落，哄好了就不当了（好感 {like:0}）");
        }
    }
}
