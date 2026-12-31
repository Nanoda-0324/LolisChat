using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Expression;
using LolisChat.Features.Abilities;
using LolisChat.Features.Dialogue;
using LolisChat.Features.Memory;

/// <summary>心气、自言自语、气泡补看。</summary>
internal static partial class Program
{
    private static void ShowLayer()
    {
        Console.WriteLine("[表现] 表情标签留在历史、心气事件、小事时间线、聊天记录合并");
        // 表情标签：存在 Mood 里，发给模型时拼回开头
        var a = Msg.Assistant("画好啦"); a.Mood = "闪亮";
        Check(DeepSeekClient.ToJson(a)["content"].GetValue<string>() == "[闪亮]画好啦" && a.Content == "画好啦", "表情标签发给模型时拼回开头，正文不带");
        Check(MoodTag.Parse("[比心]最喜欢主人了") == ("比心", "最喜欢主人了") && MoodTag.GraphHint("比心") == "takecover", "比心标签：拆得出来，对应比心心的动作");
        var plain = Msg.Assistant("嗯");
        Check(DeepSeekClient.ToJson(plain)["content"].GetValue<string>() == "嗯", "没标签照原样");
        a.Doing = "学习：学书法";
        var hist = new List<Msg> { Msg.User("［实况｜x］\n［系统·主动搭话｜静默 30 分钟，你自己开了口］"), a, Msg.User("在呢"), Msg.Assistant("[害羞]嘿嘿") };
        var vis = ChatLog.Visible(hist);
        Check(vis.Count == 3 && vis[0].IsProactive && vis[0].Text == "画好啦" && vis[0].Doing == "学习：学书法" && !vis[2].IsProactive && vis[2].Text == "嘿嘿" && vis[2].Doing == null, "聊天记录：带上她当时在做什么；旧数据里的标签也不显示");
        Check(!DeepSeekClient.ToJson(a).ToJsonString().Contains("学书法"), "她在做什么不发给模型");

        // 心气事件：实际挪动量 + 事由
        var mc = new LolisChat.Features.Companion.MoraleConfig();
        var mo = new LolisChat.Features.Companion.Morale(30, null, DateTime.MinValue);
        var moves = new List<(double d, string w)>();
        mo.Moved += (d, w) => moves.Add((d, w));
        var t0 = new DateTime(2026, 12, 13, 14, 0, 0);
        mo.Petted(t0, mc); mo.Petted(t0.AddMinutes(1), mc, "摸摸");
        Check(moves.Count == 2 && moves[0] == (2 * mc.PetGain, "摸摸头") && moves[1] == (0, "摸摸"), "摸头：低落时翻倍；冷却里也发，变化 0");
        mo.UserSaid("在吗", t0, mc); mo.Answered(mc, late: true); mo.Scored(9, mc);
        Check(moves[2] == (6, "聊天") && moves[3].w == "晚回也算回" && Math.Abs(moves[3].d - 16) < 0.01 && moves[4].w == "高分", "聊天、晚回、高分各发一次，量是实际加的");
        var low = new LolisChat.Features.Companion.Morale(25, null, DateTime.MinValue);
        double got = double.NaN; low.Moved += (d, w) => got = d;
        low.Ignored(mc);
        Check(got == 0 && low.Value == 25, "被晾时已经在下限：事件照发，变化 0");
        mo.Step(t0.AddHours(5), mc, false); mo.Step(t0.AddHours(5).AddMinutes(10), mc, false);
        Check(moves.Count == 5, "时间推进（回落、冷落）不发事件");

        Check(ChatNotes.MoraleText(2, "摸摸头") == "摸摸头 · 心气 +2" && ChatNotes.MoraleText(-12.4, "被晾着") == "被晾着 · 心气 −12" && ChatNotes.MoraleText(0.2, "摸摸") == "摸摸", "心气文字：取整、加减号、0 只写事由");

        // 小事记在事件簿里（note.样式），聊天记录从事件簿挑
        string jdir = Path.Combine(Path.GetTempPath(), "lolis_notes_" + Guid.NewGuid().ToString("N").Substring(0, 6));
        var journal = new LolisChat.Kernel.Journal.JournalBook(jdir, new LolisChat.Kernel.Time.ManualClock(t0));
        journal.Add(ChatNotes.KindOf("life"), "开始学习 · 学画画");
        journal.Add(ChatNotes.KindOf("paint"), "画好了", ChatNotes.Data(@"C:\x.png"));
        journal.Add(LolisChat.Kernel.Journal.JournalKinds.HerInitiative, "这条不是小事");
        var notes = journal.Recent(100, ChatNotes.IsNote).Select(ChatNotes.ToChatNote).ToList();
        Check(notes.Count == 2 && notes[0].Kind == "life" && notes[1].Kind == "paint" && notes[1].Image == @"C:\x.png" && ChatNotes.Data(null) == null,
            "小事记在事件簿：样式、带图都在，别的事件不算小事");
        try { Directory.Delete(jdir, true); } catch { }

        // 合并：按时间插进去，第一句之前的不要
        var lines = new List<ChatLine>
        {
            new ChatLine { IsUser = true, Text = "a", At = t0.AddMinutes(10) },
            new ChatLine { Text = "b", At = t0.AddMinutes(20) },
        };
        var evs = new[]
        {
            new ChatNote { At = t0.AddMinutes(5), Kind = "up", Text = "太早" },
            new ChatNote { At = t0.AddMinutes(15), Kind = "up", Text = "中间" },
            new ChatNote { At = t0.AddMinutes(30), Kind = "life", Text = "最后" },
        };
        var merged = ChatLog.Merge(lines, evs);
        Check(merged.Count == 4 && merged[0].Text == "a" && merged[1].Text == "中间" && merged[1].IsNote && merged[1].Kind == "up" && merged[2].Text == "b" && merged[3].Text == "最后", "小事按时间插进聊天记录，第一句之前的不插");
        Check(ChatLog.Merge(new List<ChatLine>(), evs, 2).Count == 2, "聊天记录是空的：只放最近几条");

        // 自己的气泡放哪
        var work = new LolisChat.Features.Expression.BubblePlace.Box(0, 0, 1920, 1040);
        var mid = LolisChat.Features.Expression.BubblePlace.Choose(new LolisChat.Features.Expression.BubblePlace.Box(900, 400, 80, 60), 200, 80, work);
        Check(mid.side == LolisChat.Features.Expression.BubblePlace.Side.Above && Math.Abs(mid.x - 840) < 0.01 && Math.Abs(mid.y - 314) < 0.01, "头顶有地方：放正上方，水平对着头");
        var top = LolisChat.Features.Expression.BubblePlace.Choose(new LolisChat.Features.Expression.BubblePlace.Box(900, 20, 80, 60), 200, 80, work);
        Check(top.side == LolisChat.Features.Expression.BubblePlace.Side.Right && top.x == 986 && top.y >= 4, "她贴着屏幕顶：放头右边");
        var corner = LolisChat.Features.Expression.BubblePlace.Choose(new LolisChat.Features.Expression.BubblePlace.Box(1800, 20, 80, 60), 200, 80, work);
        Check(corner.side == LolisChat.Features.Expression.BubblePlace.Side.Left && corner.x == 1594, "右上角：放头左边");
        var edge = LolisChat.Features.Expression.BubblePlace.Choose(new LolisChat.Features.Expression.BubblePlace.Box(5, 400, 80, 60), 200, 80, work);
        Check(edge.side == LolisChat.Features.Expression.BubblePlace.Side.Above && edge.x == 4, "贴着左边：还是头顶，但不出屏幕");
        Check(LolisChat.Features.Expression.BubblePlace.HoldSeconds(50, 60, true) == 60 && LolisChat.Features.Expression.BubblePlace.HoldSeconds(50, 60, false) == 10
            && LolisChat.Features.Expression.BubblePlace.HoldSeconds(400, 60, true) == 80, "停留：至少 holdSeconds；过程提示照 VPet 原样；VPet 本来更久就照它");
    }

    private static void MoraleDecay()
    {
        Console.WriteLine("[嘀咕去重 / 心气回落] 只记开头；高兴会淡、越高越难涨；旧的坏原因不挂在高兴后面");
        Check(LolisChat.Core.Speech.Opener("啦啦……还挺清醒的嘛") == "啦啦" && LolisChat.Core.Speech.Opener("哼哼~半夜照样能卷") == "哼哼"
            && LolisChat.Core.Speech.Opener("进度条怎么还没走完") == "进度条怎" && LolisChat.Core.Speech.Opener("（好困）") == "好困"
            && LolisChat.Core.Speech.Opener("……") == null, "取开头");
        var rec = new List<string>();
        foreach (var s in new[] { "啦啦……a", "哼哼~b", "啦啦啦~c", "嗯哼，d", "好困。e" }) LolisChat.Features.Companion.Monologue.Remember(rec, s);
        Check(rec.Count == 4 && rec[0] == "哼哼" && rec[3] == "好困", "只留最近 4 个");
        string hint = LolisChat.Features.Companion.Monologue.AvoidHint(rec);
        Check(hint.Contains("「哼哼」") && hint.Contains("换个开头") && !hint.Contains("b"), "提示只给开头不给原句");
        Check(LolisChat.Features.Companion.Monologue.AvoidHint(new List<string>()) == "", "没有就不提示");

        var mcfg = new LolisChat.Features.Companion.MoraleConfig();
        var t1 = new DateTime(2026, 12, 2, 12, 0, 0);
        var mo = new LolisChat.Features.Companion.Morale(100, null, t1);
        var six = new LolisChat.Features.Companion.MoraleConfig { HighDecayPerHour = 6 };
        for (int i = 0; i <= 60 * 3; i++) mo.Step(t1.AddMinutes(i), six, false);
        Check(Math.Abs(mo.Value - 67.3) < 0.5, "每小时回落 6：顶在 100、三小时没事，回落到约 67");
        var held = new LolisChat.Features.Companion.Morale(100, null, t1);
        for (int i = 0; i <= 60 * 3; i++) held.Step(t1.AddMinutes(i), mcfg, false);
        Check(held.Value > 72 && held.Value < 88, Num.Format($"默认：顶在 100、三小时后还看得出高兴（{held.Value:0}）"));
        for (int i = 181; i <= 60 * 10; i++) mo.Step(t1.AddMinutes(i), mcfg, true);
        Check(Math.Abs(mo.Value - 60) < 0.01, "回落到平常为止（深夜也回落）");
        Check(LolisChat.Features.Companion.Morale.GainFactor(60, mcfg) == 1 && Math.Abs(LolisChat.Features.Companion.Morale.GainFactor(80, mcfg) - 0.5) < 1e-9
            && LolisChat.Features.Companion.Morale.GainFactor(99, mcfg) == 0.15, "加分打折");
        // 模拟今天：每小时回她一次主动搭话 + 一直在聊（每 10 分钟 +3），从 60 起跑 12 小时
        var sim = new LolisChat.Features.Companion.Morale(60, null, t1);
        double peak = 0;
        for (int m = 0; m <= 720; m++)
        {
            var now = t1.AddMinutes(m);
            sim.Step(now, mcfg, false);
            if (m % 10 == 0) sim.UserSaid("嗯", now, mcfg);
            if (m % 60 == 30) sim.Answered(mcfg);
            peak = Math.Max(peak, sim.Value);
        }
        Check(peak < 95 && sim.Value > 72, $"聊了一整天：高兴但不顶满（峰值 {peak:0}，最后 {sim.Value:0}）");
        var stale = new LolisChat.Features.Companion.Morale(88, "主动说的话他没理", t1);
        stale.Answered(mcfg);
        Check(stale.Word(mcfg) == "心气：美滋滋", "被理了：旧的「他没理」不再挂着");
        var lonely = new LolisChat.Features.Companion.Morale(60, null, t1);
        for (int i = 0; i <= 60 * 24; i++) lonely.Step(t1.AddMinutes(i), mcfg, false);
        Check(Math.Abs(lonely.Value - 40) < 0.01, "一整天没说话：停在 40，不会低落");
        for (int i = 0; i < 5; i++) lonely.Ignored(mcfg);
        Check(Math.Abs(lonely.Value - 40) < 0.01, "被晾也不往 40 下面扣");
        lonely.Force(true, mcfg);
        lonely.Scored(2, mcfg);
        Check(Math.Abs(lonely.Value - 15) < 0.01, "打低分照扣");
        var old0 = new LolisChat.Features.Companion.Morale(0, "他好久没跟你说话了", t1);
        Check(old0.LiftToLine(mcfg) && old0.Value == 40, "旧存档里没下限扣出来的 0 抬回 40");
        // 睡一夜慢慢缓回来：安静时段里真睡着才算，到 50 为止
        var night = new DateTime(2026, 12, 2, 23, 0, 0);
        LolisChat.Features.Companion.Morale Slept(double from, double hours, LolisChat.Features.Companion.MoraleConfig c, bool asleep = true, double feeling = -1)
        {
            var m = new LolisChat.Features.Companion.Morale(from, "他好久没跟你说话了", night.AddHours(-8));
            for (int i = 0; i <= hours * 60; i++) m.Step(night.AddMinutes(i), c, true, feeling: feeling, nightSleep: asleep);
            return m;
        }
        var five = Slept(25, 5, mcfg);
        Check(Math.Abs(five.Value - 40) < 0.01 && five.Word(mcfg)!.Contains("他好久没跟你说话了"), "夜里睡着：每小时缓 3，还没到平常时原因照留");
        var whole = Slept(25, 9, mcfg);
        Check(whole.Value == 50 && whole.Word(mcfg) == null, "睡一整夜：从 25 缓到 50 为止，不再提昨天的事");
        Check(Slept(55, 9, mcfg).Value == 55, "本来就不低的：睡觉不加");
        Check(Slept(30, 9, mcfg, asleep: false).Value == 30, "夜里没睡：不缓");
        // 白天：他让她安静一会儿，她打了个盹
        var napCfg = new LolisChat.Features.Companion.ProactiveConfig();
        var nap = new LolisChat.Features.Companion.Morale(30, null, t1);
        var napLoop = new LolisChat.Features.Companion.CompanionLoop(new LolisChat.Features.Companion.ProactiveScheduler(new LolisChat.Features.Companion.ProactiveState(), t1, () => 1), new LolisChat.Features.Companion.SpeakDrive(() => 1), nap, () => napCfg, () => 1);
        for (int i = 0; i <= 120; i++) napLoop.Tick(new LolisChat.Features.Companion.CompanionInputs { Now = t1.AddMinutes(i), Quiet = true, HushUntil = t1.AddHours(3), PetState = "Sleep" });
        Check(nap.Value == 30, "白天打盹（哪怕正让她安静一会儿）：不缓");
        Check(Slept(25, 9, mcfg, feeling: 0.2).Value == 50, "饿着睡也缓得回来，不互相抵掉");
        Check(Slept(25, 9, new LolisChat.Features.Companion.MoraleConfig { NightGainPerHour = 0 }).Value == 25, "调成 0：和以前一样，低着睡、低着醒");
        Check(Slept(25, 9, new LolisChat.Features.Companion.MoraleConfig { Start = 45 }).Value == 45, "平常值调得比 50 低：缓到平常为止");
        // 真有过的一晚：傍晚没人理、被晾两次掉到底，睡到第二天早上，到晚上七点才有人理她。按那天的时刻重演
        (bool hurt, double morning) Replay(LolisChat.Features.Companion.MoraleConfig c)
        {
            DateTime At(int day, int h, int min) => new DateTime(2026, 12, day, h, min, 0);
            DateTime gone = At(20, 1, 33), back = At(20, 11, 49);
            var cfg = new LolisChat.Features.Companion.ProactiveConfig { Morale = c };
            var m = new LolisChat.Features.Companion.Morale(57, null, At(19, 12, 37));
            var loop = new LolisChat.Features.Companion.CompanionLoop(new LolisChat.Features.Companion.ProactiveScheduler(new LolisChat.Features.Companion.ProactiveState(), At(19, 16, 17), () => 1),
                new LolisChat.Features.Companion.SpeakDrive(() => 1), m, () => cfg, () => 1);
            double morning = 0;
            for (var now = At(19, 16, 17); now < At(20, 19, 5); now += LolisChat.Features.Companion.CompanionLoop.Every)
            {
                bool night = now.Hour >= 23 || now.Hour < 8;
                loop.Tick(new LolisChat.Features.Companion.CompanionInputs { Now = now, Away = now >= gone && now < back, Quiet = night, QuietRest = night ? "安静时段" : null, PetState = night ? "Sleep" : "Nomal", Feeling = 0.9 });
                if (now == At(19, 19, 47) || now == At(19, 21, 1)) m.Ignored(c);
                if (now == At(20, 8, 0)) morning = m.Value;
            }
            return (m.IsHurt, morning);
        }
        var (hurtOld, morningOld) = Replay(new LolisChat.Features.Companion.MoraleConfig { NightGainPerHour = 0 });
        var (hurtNew, morningNew) = Replay(new LolisChat.Features.Companion.MoraleConfig());
        Check(morningOld == 40 && !hurtOld && Math.Abs(morningNew - 50) < 0.1 && !hurtNew, Num.Format($"重演一晚：停在 {morningOld:0}，睡一觉缓到 {morningNew:0}；一直没低落"));
        var praised = new LolisChat.Features.Companion.Morale(90, null, t1);
        praised.UserSaid("谢谢", t1, mcfg);
        Check(praised.Word(mcfg) == "心气：美滋滋（被他夸了）", "好原因照留");
    }

    private static void AwayAndFeeling()
    {
        Console.WriteLine("[离开 / 心情挂钩] 不在时冷落扣得慢、多嘀咕；心情低时心气往下；受了委屈心情也掉");
        var mc2 = new LolisChat.Features.Companion.MoraleConfig();
        var t2 = new DateTime(2026, 12, 3, 9, 0, 0);
        var here = new LolisChat.Features.Companion.Morale(60, null, t2);
        var gone = new LolisChat.Features.Companion.Morale(60, null, t2);
        for (int i = 0; i <= 60 * 5; i++) { here.Step(t2.AddMinutes(i), mc2, false); gone.Step(t2.AddMinutes(i), mc2, false, away: true); }
        double two = mc2.LonelyLossPerHour * 2;   // 头三小时不算
        Check(Math.Abs((60 - here.Value) - two) < 0.2 && Math.Abs((60 - gone.Value) - two * mc2.AwayLonelyFactor) < 0.2, $"冷落两小时：在的时候照扣，不在时打折（{60 - here.Value:0.0} / {60 - gone.Value:0.0}）");
        var low = new LolisChat.Features.Companion.Morale(60, null, DateTime.MinValue);
        var full = new LolisChat.Features.Companion.Morale(60, null, DateTime.MinValue);
        for (int i = 0; i <= 120; i++) { low.Step(t2.AddMinutes(i), mc2, false, feeling: 0.3); full.Step(t2.AddMinutes(i), mc2, false, feeling: 0.99); }
        Check(Math.Abs(low.Value - 54) < 0.2 && full.Value == 60, "心情 30%：两小时 -6；心情 99%：不加");
        Check(low.Reason == null || low.Value >= LolisChat.Features.Companion.MoraleBand.NormalFrom, "心情扣分在平常范围内不挂原因");
        var nudges = new List<double>();
        var mo2 = new LolisChat.Features.Companion.Morale(60, null, t2);
        mo2.FeelingDropped += r => nudges.Add(r);
        mc2.ContentHours = 0;   // 心满意足时晾着她不扣，另有一套测试
        mo2.UserSaid("在吗", t2, mc2);
        mo2.UserSaid("谢谢你", t2.AddMinutes(1), mc2); mo2.Answered(mc2); mo2.Scored(9, mc2); mo2.Treat(mc2, "虚构"); mo2.Reward(mc2, 14, MoraleWhy.QuestDone); mo2.Reward(mc2, 10, MoraleWhy.Milestone); mo2.Petted(t2.AddMinutes(1), mc2); mo2.Fed(t2.AddMinutes(1), mc2, 3, 1);
        Check(nudges.Count == 0 && mo2.Value > 60, "好事只加心气，不碰 VPet 的心情");
        mo2.UserSaid("闭嘴", t2.AddMinutes(2), mc2); mo2.Ignored(mc2); mo2.Scored(2, mc2); mo2.Scored(6, mc2);
        Check(string.Join(",", nudges.Select(n => n.ToString(System.Globalization.CultureInfo.InvariantCulture))) == "0.03,0.03,0.03", "被凶、被晾、低分：心情也掉一点，6 分不动：" + string.Join(",", nudges));
        var off = new LolisChat.Features.Companion.Morale(60, null, t2); int n0 = 0; off.FeelingDropped += _ => n0++;
        off.Ignored(new LolisChat.Features.Companion.MoraleConfig { FeelingLink = false });
        Check(n0 == 0, "关了挂钩：心情不动");
        var mcm = new LolisChat.Features.Companion.MonologueConfig();
        Check(Math.Abs(LolisChat.Features.Companion.Monologue.Chance(60, mcm, true) - 0.70) < 1e-9 && LolisChat.Features.Companion.Monologue.Chance(95, mcm, true) == 0.95, "不在时嘀咕 +0.3，最高 0.95");
        Check(StateExtras.IdleAwayFragment(9 * 60, 10) == null && StateExtras.IdleAwayFragment(25 * 60, 10).Contains("好一阵没碰键鼠"), "空闲片段 10 分钟起才出现");
    }

    private static void MonologueTest()
    {
        Console.WriteLine("[自言自语] 心气定几率和情绪；不等回、不扣心气；调度、补看、聊天记录分得开");
        var mc = new LolisChat.Features.Companion.MonologueConfig();
        double C(double m) => LolisChat.Features.Companion.Monologue.Chance(m, mc);
        Check(Math.Abs(C(20) - 0.15) < 1e-9 && Math.Abs(C(60) - 0.40) < 1e-9 && Math.Abs(C(90) - 0.65) < 1e-9, "三个锚点");
        Check(Math.Abs(C(40) - 0.275) < 1e-9 && Math.Abs(C(75) - 0.525) < 1e-9, "锚点之间线性");
        Check(C(0) == 0.15 && C(100) == 0.65, "两端外取端点");
        Check(C(30) < C(60) && C(60) < C(80), "心气越高越常嘀咕");
        Check(LolisChat.Features.Companion.Monologue.Chance(90, new LolisChat.Features.Companion.MonologueConfig { Enabled = false }) == 0, "关了几率为 0");
        Check(LolisChat.Features.Companion.Monologue.Mood(90).Contains("哼着歌") && LolisChat.Features.Companion.Monologue.Mood(85).Contains("哼着歌")
            && LolisChat.Features.Companion.Monologue.Mood(84.9).Contains("轻快") && LolisChat.Features.Companion.Monologue.Mood(70).Contains("悠哉") && LolisChat.Features.Companion.Monologue.Mood(50) == "平平常常"
            && LolisChat.Features.Companion.Monologue.Mood(39).Contains("蔫") && LolisChat.Features.Companion.Monologue.Mood(10).Contains("闷闷"), "情绪分档");

        var dc = new LolisChat.Features.Companion.DriveConfig { Mode = "on" };
        var drv = new LolisChat.Features.Companion.SpeakDrive(() => 0.5);
        bool ignored = false; drv.Ignored += () => ignored = true;
        var t0 = new DateTime(2026, 12, 2, 15, 0, 0);
        drv.Step(t0, dc); drv.Bump(60, dc);
        drv.Muttered(0.4);
        Check(Math.Abs(drv.Value - 24) < 1e-9, "嘀咕完开口欲留 4 成");
        Check(drv.AwaitingSince == DateTime.MinValue, "不等他回");
        drv.Step(t0.AddMinutes(10), dc); drv.Step(t0.AddMinutes(20), dc); drv.Step(t0.AddMinutes(30), dc);
        Check(!ignored, "过了 20 分钟也不算被晾着");
        var uns = new LolisChat.Features.Companion.SpeakDrive(() => 0.5) { Unseen = () => true };
        uns.Step(t0, dc); uns.SheSpoke(t0, true, dc);
        for (int i = 1; i <= 25; i++) uns.Step(t0.AddMinutes(i), dc);
        Check(uns.ColdUntil == DateTime.MinValue && Math.Abs(uns.Value - 25) < 1e-9 && uns.AwaitingSince == DateTime.MinValue, "没看见：开口欲不冷、不清零");

        var pcfg = new LolisChat.Features.Companion.ProactiveConfig { DailyCap = 1, AllowWhenWorking = true, ProactiveMinGapMinutes = 15 };
        pcfg.Drive.Mode = "on";
        var sch = new LolisChat.Features.Companion.ProactiveScheduler(new LolisChat.Features.Companion.ProactiveState { TodayKey = "2026-12-02", TodayCount = 1 }, t0);
        var env = new LolisChat.Features.Companion.ProactiveEnv { IsActiveApi = true, DriveWants = true, MonologueWants = true, PetState = "Nomal" };
        var d1 = sch.Check(pcfg, t0.AddMinutes(40), env);
        Check(d1.Kind == LolisChat.Features.Companion.ProactiveKind.Monologue, "每日上限到了也能嘀咕");
        Check(sch.State.TodayCount == 1 && sch.State.LastProactive == DateTime.MinValue && sch.LastActivity == t0, "嘀咕不占上限、不算主动开口、不算对话");
        var d2 = sch.Check(pcfg, t0.AddMinutes(45), env);
        Check(d2.Kind == LolisChat.Features.Companion.ProactiveKind.None && d2.Reason.Contains("嘀咕"), "两次嘀咕至少隔 10 分钟");
        Check(sch.Check(pcfg, t0.AddMinutes(51), env).Kind == LolisChat.Features.Companion.ProactiveKind.Monologue, "隔够了再嘀咕");
        env.MonologueWants = false;
        Check(sch.Check(pcfg, t0.AddMinutes(70), env).Kind == LolisChat.Features.Companion.ProactiveKind.None, "对他说话照旧受每日上限管");
        env.MonologueWants = true; env.PetState = "Sleep";
        Check(sch.Check(pcfg, t0.AddMinutes(90), env).Kind == LolisChat.Features.Companion.ProactiveKind.None, "睡着不嘀咕");
        env.QuietRest = "安静时段"; env.PetState = "Nomal";
        Check(sch.Check(pcfg, t0.AddMinutes(100), env).Kind == LolisChat.Features.Companion.ProactiveKind.None, "安静时段不嘀咕");

        string pp = Path.Combine(Path.GetTempPath(), "lolis_mono_prompt.txt");
        File.WriteAllText(pp, "[proactive]\n说\n[monologue]\n嘀咕一句，心情：{mood}\n");
        string mt = LolisChat.Features.Companion.ProactivePrompts.Load(pp, LolisChat.Features.Companion.ProactiveKind.Monologue);
        Check(LolisChat.Features.Companion.ProactivePrompts.Fill(mt, t0, 0, null, "悠哉") == "嘀咕一句，心情：悠哉", "读 [monologue] 节并填 {mood}");
        File.WriteAllText(pp, "[proactive]\n说\n");
        Check(LolisChat.Features.Companion.ProactivePrompts.Load(pp, LolisChat.Features.Companion.ProactiveKind.Monologue) == LolisChat.Features.Companion.ProactivePrompts.MonologueText, "缺这节用内置默认");
        File.Delete(pp);

        var bcfg = new LolisChat.Features.Expression.BubbleConfig();
        var bb = new LolisChat.Features.Expression.BubbleReplayLogic();
        bb.NoteMonologue("进度条怎么还没走完");
        Check(!bb.OnSay("进度条怎么还没走完", t0, 600, bcfg) && bb.PendingCount == 0, "嘀咕的话他不在也不记未读");
        Check(bb.OnSay("主人回来啦", t0, 600, bcfg), "对他说的照记");

        var vis = ChatLog.Visible(new List<Msg>
        {
            Msg.User("［实况 12-02］\n" + LolisChat.Features.Companion.ProactivePrompts.MonologueStub), Msg.Assistant("进度条怎么还没走完"),
            Msg.User("［实况 12-02］\n［系统·主动搭话｜静默 30 分钟，你自己开了口］"), Msg.Assistant("主人在干嘛"),
            Msg.User("［实况 12-02］\n" + LolisChat.Features.Companion.ProactivePrompts.MonologueStub), Msg.Assistant("（伸懒腰）"),
        });
        Check(vis.Count == 3 && vis[0].IsMonologue && !vis[1].IsMonologue && vis[2].IsMonologue, "聊天记录认出嘀咕，主动搭话不算");
        Check(vis[0].DisplayText == "（进度条怎么还没走完）" && vis[1].DisplayText == "主人在干嘛" && vis[2].DisplayText == "（伸懒腰）", "嘀咕套括号，已带括号的不重复套");
        var letters = ChatLog.Visible(new List<Msg> { Msg.User("［实况 12-02］\n" + LolisChat.Features.Bond.QuestPrompts.NoteStub("第一次")), Msg.Assistant("今天很开心。\n——她"), Msg.User("看到了"), Msg.Assistant("哼") });
        Check(letters.Count == 3 && letters[0] is { IsLetter: true, IsSpoken: false } && letters[2] is { IsLetter: false, IsSpoken: true }, "聊天记录认出小纸条，下一句又是平常的话");
        var five = LolisChat.Features.Bond.Looks.All.Take(2).ToList();
        var xmas = LolisChat.Features.Calendar.SpecialDays.Table.First(d => d.Id == "xmas");
        string S(string gifts) => "［实况 12-25］\n" + LolisChat.Features.Calendar.SpecialDays.Stub(xmas, gifts);
        var notice = Msg.User(S(LolisChat.Features.Bond.QuestPrompts.GiftsSaid(five)));
        var thinking = Msg.Assistant("准备中"); thinking.ToolCalls = new List<ToolCall> { new ToolCall { Id = "1" } };
        var final = ChatLog.Visible(new[] { notice, thinking, Msg.Tool("1", "完成"), Msg.Assistant("结果") });
        Check(final.Count == 2 && !final[0].ToLooks && final[1].ToLooks, "工具轮有文字时只在最终回复下挂装扮链接");
        var changed = ChatLog.Visible(new[] { notice, thinking, Msg.User("换个问题"), Msg.Assistant("答复") });
        Check(changed.All(l => !l.ToLooks), "中途换话题不把装扮链接挂到别的回复");
        var links = ChatLog.Visible(new List<Msg>
        {
            Msg.User(S(LolisChat.Features.Bond.QuestPrompts.GiftsSaid(five))), Msg.Assistant("圣诞快乐，装扮给你放好了"), Msg.User("好看"), Msg.Assistant("嘿嘿"),
            Msg.User(S(null)), Msg.Assistant("圣诞快乐"),
            Msg.User("［实况 12-26］\n" + LolisChat.Features.Bond.QuestPrompts.GiftsStub("圣诞节", five)), Msg.Assistant("专属到手啦"),
            Msg.User("［实况 12-26］\n" + LolisChat.Features.Bond.QuestPrompts.LooksStub(five)), Msg.Assistant("攒贴纸换来的"),
            Msg.User("你告诉他专属装扮到手了：什么意思"), Msg.Assistant("没什么"),
        });
        Check(five.Count == 2 && string.Join("", links.Select(l => l.IsUser ? "他" : l.ToLooks ? "链" : "她")) == "链他她她链链他她", "并进祝贺的、单独说的、攒贴纸解锁的三种带链接；平常的祝贺、后面的话、他自己打的不带", string.Join("", links.Select(l => l.IsUser ? "他" : l.ToLooks ? "链" : "她")));
        var tr = Diary.Transcript(new List<Msg>
        {
            new Msg { Role = "user", Content = LolisChat.Features.Companion.ProactivePrompts.MonologueStub, At = t0 },
            new Msg { Role = "assistant", Content = "好困", At = t0 },
        }, t0);
        Check(tr.Count == 1 && tr[0].Contains("我（自己嘀咕）：好困"), "日记里标出嘀咕");
        Check(LolisChat.Features.Abilities.UsageBook.TagName("monologue") == "自言自语", "用量页名字");
    }

    private static void BubbleTests()
    {
        DateTime At(int h, int m, int s = 0) => new DateTime(2026, 11, 30, h, m, s);
        var cfg = new LolisChat.Features.Expression.BubbleConfig();
        string[] hints = { "（想一想…）" };

        Console.WriteLine("[气泡补看·记] 他不在 / 主动开口窗口内才记；噪声不记；连说同一句只记一次");
        {
            var b = new LolisChat.Features.Expression.BubbleReplayLogic();
            Check(!b.OnSay("你好呀", At(14, 0), 10, cfg), "他在电脑前、不是主动开口：不记");
            Check(b.OnSay("你好呀", At(14, 0), 120, cfg), "空闲 120 秒：记");
            Check(!b.OnSay("你好呀", At(14, 0, 5), 120, cfg), "连着同一句只记一次");
            Check(!b.OnSay("（想一想…）", At(14, 1), 120, cfg, hints), "她自己的过程提示不记");
            Check(!b.OnSay("你的好友 xx 邀请你一起玩游戏", At(14, 1), 120, cfg), "VPet 系统提示不记");
            Check(!b.OnSay("学书法完成啦, 累计获得 2274.53 经验 共计花费了20分钟", At(14, 1), 120, cfg), "活动结算不记");
            var c2 = new LolisChat.Features.Expression.BubbleConfig { IgnoreKeywords = new List<string> { "广告" } };
            Check(!b.OnSay("这是广告", At(14, 1), 120, c2), "ignoreKeywords 生效");
            b.NoteProactive(At(14, 2));
            Check(b.OnSay("我刚想到一件事", At(14, 3), 1, cfg), "主动开口后 180 秒内，人在也记");
            Check(!b.OnSay("又一句", At(14, 5, 30), 1, cfg), "主动窗口过了：人在不记");
            Check(b.PendingCount == 2, "共记 2 条");
            Check(b.NoteUserSpoke() == 1 && b.PendingCount == 1, "他开口：作废主动那条，他不在时那条保留");
        }

        Console.WriteLine("[气泡补看·弹] 回来即弹（等说完 8 秒）；在电脑前按冷却；全屏只记不弹、退出即弹");
        {
            var b = new LolisChat.Features.Expression.BubbleReplayLogic();
            b.OnSay("第一句", At(14, 0), 200, cfg);
            Check(b.Tick(At(14, 0, 2), 202, false, cfg, out _) == null, "人还没回来：不弹");
            b.OnSay("第二句", At(14, 0, 10), 210, cfg);
            Check(b.Tick(At(14, 0, 12), 1, false, cfg, out _) == null, "刚回来但最后一句才说完 2 秒：先等");
            var l = b.Tick(At(14, 0, 20), 1, false, cfg, out _);
            Check(l != null && l.Count == 2, "说完 8 秒后补上两句");

            Console.WriteLine("  （修旧版：回来那一拍被「等说完」挡住，不能因此等满冷却）");
            var b5 = new LolisChat.Features.Expression.BubbleReplayLogic();
            b5.NoteProactive(At(10, 0));
            b5.OnSay("早上那句", At(10, 0), 1, cfg);
            Check(b5.Tick(At(10, 1), 1, false, cfg, out _) != null, "先弹过一次（冷却开始）");
            b5.Tick(At(10, 5), 200, false, cfg, out _);
            b5.OnSay("走开时说的", At(10, 5, 55), 200, cfg);
            Check(b5.Tick(At(10, 6), 1, false, cfg, out _) == null, "回来时那句才说完 5 秒：先等");
            Check(b5.Tick(At(10, 6, 5), 1, false, cfg, out _) != null, "等够 8 秒就补，不用等满 15 分钟冷却");
            var b2 = new LolisChat.Features.Expression.BubbleReplayLogic();
            b2.Tick(At(13, 0), 500, false, cfg, out _);
            b2.OnSay("夜里那句", At(13, 0), 500, cfg);
            l = b2.Tick(At(13, 1), 1, false, cfg, out _);
            Check(l != null && l.Count == 1 && l[0].Text == "夜里那句", "离开 → 回来：立刻弹");
            b2.OnSay("又一句", At(13, 2), 200, cfg);
            b2.Tick(At(13, 2, 30), 230, false, cfg, out _);
            Check(b2.Tick(At(13, 3), 1, false, cfg, out _) != null, "再次离开回来：照样立刻弹（不受冷却限制）");
            var b3 = new LolisChat.Features.Expression.BubbleReplayLogic();
            b3.OnSay("全屏时说的", At(15, 0), 200, cfg);
            Check(b3.Tick(At(15, 1), 1, true, cfg, out var ch) == null && ch == true, "全屏：只记不弹");
            l = b3.Tick(At(15, 2), 1, false, cfg, out ch);
            Check(l != null && ch == false, "退出全屏：立刻弹");
            var b4 = new LolisChat.Features.Expression.BubbleReplayLogic();
            b4.NoteProactive(At(16, 0));
            b4.OnSay("主动念叨", At(16, 0), 1, cfg);
            Check(b4.Tick(At(16, 1), 1, false, cfg, out _) != null, "一直在电脑前：从没弹过 → 按冷却可以弹");
            b4.NoteProactive(At(16, 2));
            b4.OnSay("再念叨", At(16, 2), 1, cfg);
            Check(b4.Tick(At(16, 2, 9), 1, false, cfg, out _) != null, "她主动说的：人在就马上补，不受 15 分钟冷却限制（他可能在置顶的窗口里看不到气泡）");
            b4.OnSay("走开时的原生台词", At(16, 6), 200, cfg);
            b4.Tick(At(16, 6, 30), 200, false, cfg, out _);
            b4.Tick(At(16, 7), 50, false, cfg, out _);
            Check(b4.Tick(At(16, 8), 1, false, cfg, out _) == null, "不是她主动说的、他也没离开够久：照旧按冷却");
            Check(b4.Tick(At(16, 18), 1, false, cfg, out _) != null, "冷却过了再弹");
        }

        Console.WriteLine("[气泡补看·原生台词] 不是自己回复的那几句，下一轮实况带上一次");
        {
            var b = new LolisChat.Features.Expression.BubbleReplayLogic();
            b.NoteOwnReply("我自己的回复\n第二行");
            b.OnSay("我自己的回复\n第二行", At(23, 0), 200, cfg);
            b.OnSay("晚安~明天见！做个好梦。", At(23, 1), 200, cfg);
            Check(b.TakeNativeFragment() == "你刚才自己念叨过：「晚安~明天见！做个好梦。」", "只收原生台词");
            Check(b.TakeNativeFragment() == null, "取走即清空");
            var off = new LolisChat.Features.Expression.BubbleConfig { NativeToHistory = false };
            b.OnSay("另一句原生", At(23, 2), 200, off);
            Check(b.TakeNativeFragment() == null, "nativeToHistory=false 不收");
        }

        Console.WriteLine("[角落卡片·全屏] 进全屏马上藏，离开要稳住 3 秒才露");
        {
            var g = new FullscreenGate();
            var t = new DateTime(2026, 12, 24, 21, 0, 0);
            bool On(FrontWindow f, double at) => g.Feed(f, t.AddSeconds(at));
            Check(!On(FrontWindow.Plain, 0) && !On(FrontWindow.Unclear, 1) && !On(FrontWindow.Ours, 2), "没进过全屏：不算");
            Check(On(FrontWindow.Full, 3), "进全屏：马上算");
            Check(On(FrontWindow.Plain, 4) && On(FrontWindow.Plain, 6.9) && On(FrontWindow.Full, 7) && On(FrontWindow.Plain, 8) && On(FrontWindow.Plain, 10.5), "切出去不到 3 秒又回来：一直算，重新数");
            Check(On(FrontWindow.Unclear, 11.5) && On(FrontWindow.Ours, 30) && !On(FrontWindow.Plain, 31), "说不准、点了她：不改变，也不打断数秒");
            Check(On(FrontWindow.Full, 40) && On(FrontWindow.Ours, 60) && On(FrontWindow.Plain, 61) && !On(FrontWindow.Plain, 64), "离开满 3 秒：退出了");
            Check(On(FrontWindow.Full, 70) && On(FrontWindow.Plain, 71) && On(FrontWindow.Plain, 5) && !On(FrontWindow.Plain, 8), "时钟往回跳：从头数，不会一直卡着");
            On(FrontWindow.Full, 80);
            Check(!g.MayShow(FrontWindow.Ours, false, true) && !g.MayShow(FrontWindow.Plain, false, true), "普通卡片：没稳住就不露");
            Check(g.MayShow(FrontWindow.Ours, true, false) && g.MayShow(FrontWindow.Plain, true, false) && !g.MayShow(FrontWindow.Full, true, true), "他刚点出来的：前面不是全屏就露");
            Check(!g.MayShow(FrontWindow.Unclear, true, false) && g.MayShow(FrontWindow.Unclear, true, true), "…焦点正在换手：照旧");
        }
        Console.WriteLine("[气泡补看·全屏判定] 盖满且非最大化才算");
        {
            Check(LolisChat.Features.Expression.BubbleReplayLogic.IsFullscreenRect(0, 0, 1920, 1080, 0, 0, 1920, 1080, false), "无边框盖满");
            Check(!LolisChat.Features.Expression.BubbleReplayLogic.IsFullscreenRect(0, 0, 1920, 1080, 0, 0, 1920, 1080, true), "最大化不算");
            Check(LolisChat.Features.Expression.BubbleReplayLogic.IsFullscreenRect(-1, 1, 1921, 1079, 0, 0, 1920, 1080, false), "2 像素容差");
            Check(!LolisChat.Features.Expression.BubbleReplayLogic.IsFullscreenRect(0, 0, 1920, 1040, 0, 0, 1920, 1080, false), "留出任务栏不算");
        }
    }
}
