#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Expression;

/// <summary>姿势：什么时候用哪个、一段接一段怎么走、他是不是在打字。真的播出来在 PluginRig pose 里看。</summary>
internal static partial class Program
{
    private static void StayTests()
    {
        Console.WriteLine("[官方画面] 从 VPet 自带的画里挑出来的几段");
        var cuts = OfficialCuts.Always.Concat(OfficialCuts.WithPack).ToList();
        Check(cuts.All(c => c.Parts.Length > 0 && c.Parts.All(p => p.Order.All(i => i >= 0 && i < p.Whole)) && c.Parts.Sum(p => p.Order.Length == 0 ? p.Whole : p.Order.Length) is > 0 and <= 60), "取的张数都在原来那段里，一段不超过 60 张（再多 VPet 会缩小）");
        Check(new CutPart("x", 3, 2, 0).Pick(new[] { "a", "b", "c" })!.SequenceEqual(new[] { "c", "a" }) && new CutPart("x", 3).Pick(new[] { "a", "b", "c" })!.Length == 3 && new CutPart("x", 4, 0).Pick(new[] { "a", "b", "c" }) == null, "照写的先后取；张数对不上（VPet 改过画）就不取");
        var known = LolisChat.Core.MoodActions.All.Select(a => a.Graphs[0]).Concat(Stays.All.Select(x => x.Pose)).Concat(new[] { Poses.Sit, Poses.Hold(Poses.Sit) }).ToHashSet();
        Check(cuts.All(c => known.Contains(c.Graph)), "每一段都有动作在用，而且排在后备的前面", string.Join("、", cuts.Select(c => c.Graph).Where(g => !known.Contains(g))));
        Check(cuts.Where(c => c.Step != "Single").GroupBy(c => (c.Graph, c.Mood)).Where(g => !g.Key.Graph.EndsWith("hold")).All(g => g.Select(c => c.Step).Distinct().Count() == 3), "分段的，起手、循环、收尾都有");

        Console.WriteLine("[待着] 低落时蹲着：待多久、什么时候抬头、什么时候起来");
        var t0 = new DateTime(2026, 12, 25, 15, 0, 0);
        var stay = Stays.Of("squat")!;
        Check(Stays.Posing(stay.Pose) == stay && Stays.Of(stay.Pose) == null && Stays.Of("yawning") == null && Stays.Of(null) == null, "名字对得上：整段的、待着的各认各的");
        Check(Stays.Minutes(true, 0) == 3 && Stays.Minutes(true, 1) == 8 && Stays.Minutes(false, 1) == 2, "自己闲着时待三到八分钟，说着话做的一两分钟");
        StayRun Down(double minutes = 5) { var r = new StayRun(stay, t0, minutes); r.Next(t0, false, false); return r; }

        var run = new StayRun(stay, t0, 5);
        Check(run.Step == PoseStep.Start && !run.Settled && run.Next(t0, false, false) == PoseStep.Stay && run.Settled, "蹲下去，接着待着");
        Check(run.Next(t0.AddMinutes(4.9), false, false) == PoseStep.Stay && run.Next(t0.AddMinutes(5), false, false) == PoseStep.End && run.Rising && run.Next(t0.AddMinutes(5), false, false) == PoseStep.Done, "时候到了才起来");
        run = Down(); run.Extend(t0.AddMinutes(4), 2);
        Check(run.Next(t0.AddMinutes(5.5), false, false) == PoseStep.Stay, "又想这么待着：接着待");
        run.Extend(t0.AddMinutes(5), 0.1);
        Check(run.Next(t0.AddMinutes(5.9), false, false) == PoseStep.Stay, "…不会反而缩短");
        Check(Down().Next(t0.AddMinutes(-30), false, false) == PoseStep.End, "时钟往回拨了：起来，不一直蹲着");

        run = Down(); run.Speak();
        Check(run.Next(t0.AddSeconds(10), true, true) == PoseStep.Hold && run.Next(t0.AddSeconds(12), true, true) == PoseStep.Hold && run.Next(t0.AddSeconds(14), false, true) == PoseStep.Hold, "她自己说一句：抬头看着他说");
        Check(run.Next(t0.AddSeconds(19), false, true) == PoseStep.Stay, "…说完低头接着画，不起来");
        run = Down(); run.Waiting = true;
        Check(run.Next(t0.AddSeconds(5), false, false) == PoseStep.Hold && run.Next(t0.AddMinutes(20), false, false) == PoseStep.Hold, "他在打字：一直抬头等着，过了点也不走");
        run.Waiting = false;
        Check(run.Next(t0.AddMinutes(1), false, false) == PoseStep.Stay, "…没发出来：低头接着画");
        run = Down(); run.Talked();
        Check(run.Next(t0.AddSeconds(1), false, false) == PoseStep.Hold, "他发了话：抬头等回复");
        run.Speak(); run.Next(t0.AddSeconds(6), true, true); run.Waiting = false;
        Check(run.Next(t0.AddSeconds(8), true, true) == PoseStep.Hold && run.Next(t0.AddSeconds(9), false, false) == PoseStep.End, "…答完就站起来");
        run = Down(); run.Leave();
        Check(run.Next(t0, false, false) == PoseStep.End, "要去做别的：马上起来");
        run = new StayRun(stay, t0, 5); run.Speak(); run.Leave();
        Check(run.Next(t0, true, true) == PoseStep.End, "刚蹲下去就要起来：不待了，有话也不等");
    }

    private static void PoseTests()
    {
        Console.WriteLine("[姿势] 什么时候用哪个");
        var all = new HashSet<string> { Poses.Sit, Poses.Listen, Poses.Whisper, Poses.Asleep, Poses.Dream, Poses.Board };
        PoseScene S(Posture at, bool free = true, string? act = null, bool card = false, HashSet<string>? have = null) =>
            new PoseScene(at, (have ?? all).Contains) { Free = free, Act = act, Card = card, SitOn = true, ListenOn = true, DreamOn = true, BoardOn = true };
        Check(PoseChoice.ToSpeak(S(Posture.Sitting)) == Poses.Sit && PoseChoice.ToSpeak(S(Posture.Lying)) == Poses.Sit, "坐着、侧躺着开口：坐着聊");
        Check(PoseChoice.ToSpeak(S(Posture.Standing)) == null, "站着：照平常");
        Check(PoseChoice.ToSpeak(S(Posture.Sitting, act: "squat")) == null, "坐着时她选了动作：照做动作");
        Check(PoseChoice.ToSpeak(S(Posture.Standing, act: Poses.Whisper)) == Poses.Whisper && PoseChoice.ToSpeak(S(Posture.Other, free: false, act: Poses.Whisper)) == null, "悄悄话：闲着才摆，干活时照旧冒小表情");
        var asleep = S(Posture.Sleeping, free: false);
        Check(PoseChoice.ToSpeak(asleep) == Poses.Asleep && PoseChoice.ToSpeak(asleep with { Murmur = true }) == Poses.Dream, "睡着时跟他说话露出脸；说梦话埋着头");
        Check(PoseChoice.ToSpeak(asleep with { Murmur = true, Have = p => p == Poses.Asleep }) == Poses.Asleep, "包里没有梦话那套：照准备睡觉时说话的来");
        Check(PoseChoice.ToSpeak(asleep with { DreamOn = false }) == null && PoseChoice.ToSpeak(asleep with { DreamOn = false, Murmur = true }) == null, "被窝里说话关了：只冒气泡");
        Check(PoseChoice.ToSpeak(S(Posture.Standing) with { Murmur = true }) == null && PoseChoice.ToSpeak(S(Posture.Sitting) with { Murmur = true }) == Poses.Sit, "开口时她已经醒了：照醒着的来");
        Check(PoseChoice.ToSpeak(S(Posture.Standing, card: true)) == Poses.Board && PoseChoice.ToSpeak(S(Posture.Sitting, card: true)) == Poses.Sit
            && PoseChoice.ToSpeak(S(Posture.Other, free: false, card: true)) == null && PoseChoice.ToSpeak(S(Posture.Standing, card: true) with { BoardOn = false }) == null, "给他看东西：站着举牌子，坐着就坐着说，忙着不举");
        Check(PoseChoice.ToWait(S(Posture.Sitting)) == Poses.Sit && PoseChoice.ToWait(S(Posture.Standing)) == null && PoseChoice.ToWait(S(Posture.Sleeping)) == null, "等回复：坐着的坐着等");
        Check(PoseChoice.ToListen(S(Posture.Standing)) == Poses.Listen && PoseChoice.ToListen(S(Posture.Sitting)) == Poses.Sit
            && PoseChoice.ToListen(S(Posture.Other, free: false)) == null && PoseChoice.ToListen(S(Posture.Sleeping, free: false)) == null && PoseChoice.ToListen(S(Posture.Standing) with { ListenOn = false }) == null, "他打字：闲着才听");
        var none = new HashSet<string>();
        Check(new[] { Posture.Sitting, Posture.Lying, Posture.Sleeping, Posture.Standing }.All(p => PoseChoice.ToSpeak(S(p, card: true, have: none)) == null && PoseChoice.ToListen(S(p, have: none)) == null && PoseChoice.ToWait(S(p, have: none)) == null)
            && PoseChoice.ToSpeak(S(Posture.Standing, act: Poses.Whisper, have: none)) == null, "没装动作包：一个都不用");

        Console.WriteLine("[姿势] 一段接一段");
        var now = new DateTime(2026, 12, 23, 13, 0, 0);
        string Walk(PoseRun run, params (double after, bool typing, bool bubble)[] ends) => string.Join(" ", ends.Select(e => { now = now.AddSeconds(e.after); return run.Next(now, e.typing, e.bubble).ToString(); }));
        var r = new PoseRun(Poses.Sit, rise: true);
        r.Speak();
        Check(r.Step == PoseStep.Rise && Walk(r, (0.5, true, true), (0.5, true, true), (1, true, true), (1, false, true), (1, false, true), (3.2, false, true), (0.5, false, true)) == "Start Talk Talk Hold Hold End Done", "侧躺着：坐起来 → 起手 → 说完字就闭嘴 → 停够 4 秒 → 收尾");
        r = new PoseRun(Poses.Sit); r.Speak();
        Check(Walk(r, (0.3, false, true), (1, false, false), (0.1, false, false)) == "Talk Hold End", "很短的一句：至少说一轮；气泡收了就收尾");
        r = new PoseRun(Poses.Sit) { Waiting = true };
        Check(Walk(r, (0.3, false, false), (60, false, false), (60, false, false)) == "Hold Hold Hold", "等回复：一直停着");
        r.Speak(); r.Waiting = false;
        Check(Walk(r, (0.1, true, true), (1, false, true)) == "Talk Hold", "回复来了：直接张嘴，不重新起手");
        r.Speak();
        Check(Walk(r, (0.1, true, true)) == "Talk", "停着时又来一句：直接接上");
        Walk(r, (1, false, true), (5, false, true));
        Check(r.Step == PoseStep.End, "说完停够了：收尾");
        r.Speak();
        Check(Walk(r, (0.3, true, true), (0.3, true, true)) == "Start Talk", "收尾播到一半又来一句：播完再起手一次");
        r = new PoseRun(Poses.Listen) { Waiting = true };
        Walk(r, (0.3, false, false), (1, false, false));
        r.Waiting = false;
        Check(Walk(r, (0.1, false, false), (0.2, false, false)) == "End Done", "他不打字了：马上收");
        r = new PoseRun(Poses.Listen) { Waiting = true };
        Walk(r, (0.3, false, true), (1, false, true)); r.Waiting = false;
        Check(Walk(r, (0.1, false, true), (4, false, true)) == "Hold End", "身边还挂着上一句的气泡：多停几秒再收");

        Console.WriteLine("[姿势] 他是不是在打字");
        var t0 = now;
        var w = new TypingWatch();
        bool At(double sec, bool? changed = null) { var at = t0.AddSeconds(sec); if (changed is bool has) w.Changed(at, has); return w.Tick(at); }
        Check(!At(0, true) && !At(0.2, true) && At(0.5, true), "连着打 0.4 秒才算");
        Check(At(6), "停下来想一会儿：还算");
        Check(!At(6.6) && !At(7, true) && !At(8, true), "停手 6 秒：不算了；这次输入里不再来");
        Check(!At(9, false) && !At(10, true) && At(10.5, true), "清空过再打：重新算一次");
        Check(At(11, false) && !At(11.5), "框空了：等一下才收（可能是按了发送）");
        w = new TypingWatch();
        Check(!At(20, true) && !At(23, true) && !At(23.1) && !At(26, true), "隔几秒才敲一下：不算连着打");
        w = new TypingWatch();
        At(30, true); At(30.5, true); w.Sent();
        Check(!At(30.6) && w.Idle, "发出去了：交给等回复那边");

        Console.WriteLine("[姿势] 牌面和标签");
        string dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "lolis-board-" + Guid.NewGuid().ToString("N"))).FullName, file = Path.Combine(dir, ShowBoard.FileName);
        try
        {
            Check(ShowBoard.Read(file) == null, "没有牌面的位置：不举牌子");
            File.WriteAllText(file, """{"left":0.35,"top":0.5,"width":0.3,"height":0.2}""");
            Check(ShowBoard.Read(file) is { } one && one == new ShowBoard(0.35, 0.5, 0.3, 0.2) && one.For(low: true) == one, "读得出牌面的位置；没另写低落那份就两套共用");
            File.WriteAllText(file, """{"left":0.35,"top":0.5,"width":0.3,"height":0.2,"low":{"left":0.4,"top":0.5,"width":0.2,"height":0.1}}""");
            Check(ShowBoard.Read(file) is { } two && two.For(low: true) == new ShowBoard(0.4, 0.5, 0.2, 0.1) && two.For(low: false).Left == 0.35, "低落时的牌子另有大小：按那一份放");
            File.WriteAllText(file, """{"left":0.35,"top":0.5,"width":0.3,"height":0.2,"low":{"left":0.9,"top":0.5,"width":0.2,"height":0.1}}""");
            Check(ShowBoard.Read(file) is { } bad && bad.For(low: true).Left == 0.35, "低落那份写错了：用平常那份");
            File.WriteAllText(file, """{"left":0.8,"top":0.5,"width":0.3,"height":0.2}"""); var wide = ShowBoard.Read(file);
            File.WriteAllText(file, "坏的");
            Check(wide == null && ShowBoard.Read(file) == null, "超出画面、读不懂：当没有");
        }
        finally { Directory.Delete(dir, recursive: true); }
        Check(ShowBoard.Words("《小王子》") == "小王子" && ShowBoard.Words("百年孤独的一家人") == "百年孤独\n的一家人" && ShowBoard.Words("关于猫为什么喜欢纸箱") == "关于猫为\n什么喜…", "牌子上写两行，一行四个字");
        string[] before = { "yawning", "switch_down", "nod" };
        Check(!MoodActions.Resolve(before).ContainsKey("泄气") && MoodActions.Resolve(before.Append("sittalk")).ContainsKey("泄气"), "泄气是官方动画：装了第二批动作才列给她，没装和以前一样");
        Check(MoodActions.All.All(a => a.Cues.Length > 0) && MoodActions.All.Select(a => a.Tag).Distinct().Count() == MoodActions.All.Count, "每个动作都写了旁白里的说法，标签不重复");
        Check(Narration.ActionOf("（伸手摸摸你的头）辛苦啦", new[] { "安慰", "抱抱" }) == "安慰" && Narration.ActionOf("（摸摸自己的头）", new[] { "安慰", "抱抱" }) == null, "写了摸他的头：做安慰那个；摸自己的不算");
        Check(Narration.ActionOf("（张开手）抱一下嘛", new[] { "抱抱", "贴贴" }) == "抱抱" && Narration.ActionOf("（蹭了蹭你）", new[] { "抱抱", "贴贴" }) == "贴贴" && Narration.ActionOf("（悄悄凑近）", new[] { "悄悄话", "探头" }) == "悄悄话", "旁白：抱抱、贴贴、悄悄话分得开");
    }
}
