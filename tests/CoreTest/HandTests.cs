#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Expression;
using LolisChat.Features.Senses;

/// <summary>伸手等他来接：什么时候伸、怎么走、点击的账。真的点、真的播在 PluginRig pose 的「伸手」里看。</summary>
internal static partial class Program
{
    private static void HandTests()
    {
        Console.WriteLine("[伸手] 什么时候伸");
        var pack = Hands.All.Select(h => h.Reach).Append(Poses.Sit).ToHashSet();
        PoseScene S(string act, bool free = true, Posture at = Posture.Standing) => new PoseScene(at, pack.Contains) { Free = free, Act = act, SitOn = true, ReachOn = true };
        Check(PoseChoice.ToSpeak(S("highfive")) == "highfivereach" && PoseChoice.ToSpeak(S("hug", at: Posture.Sitting)) == "hugreach", "击掌、抱抱：伸着手等；坐着也一样");
        Check(PoseChoice.ToSpeak(S("highfive", free: false)) == null && PoseChoice.ToSpeak(S("highfive") with { ReachOn = false }) == null && PoseChoice.ToSpeak(S("clap")) == null
            && PoseChoice.ToSpeak(S("highfive") with { Have = _ => false }) == null, "她忙着、设置关了、别的动作、包里没有：照旧");
        Check(Hands.All.All(h => MoodActions.All.Any(a => a.Packed && a.Graphs.Contains(h.Graph)) && MoraleWhy.Written.ContainsKey(h.Why) && FloatFrom.Of(h.Why) == FloatFrom.Touch && BodyLog.Describe(h.Why, null!) != null),
            "每只手：动作表里有、心气和身体记事都有说法、飘在摸她那一块");

        Console.WriteLine("[伸手] 怎么走");
        var hand = Hands.All[0];
        var now = new DateTime(2026, 12, 24, 5, 0, 0);
        string Walk(HandRun run, params (double after, bool typing)[] ends) => string.Join(" ", ends.Select(e => { now = now.AddSeconds(e.after); return run.Next(now, e.typing, true).ToString(); }));
        var r = new HandRun(hand); r.Speak();
        Check(r.Pose == "highfivereach" && r.Open && Walk(r, (0.5, true), (3, true), (3, false), (4.9, false), (0.2, false)) == "Hold Hold Hold Hold End" && !r.Open && !r.Busy, "没人接：话说完 8 秒放下手，气泡还在也一样");
        Check(!r.Take() && Walk(r, (0.5, false)) == "Done", "已经在放下了：这时候点不算，播完就完");
        r = new HandRun(hand);
        Check(Walk(r, (0.5, true), (29, true), (1.1, true)) == "Hold Hold End", "话再长，举手不超过 30 秒");
        r = new HandRun(hand); Walk(r, (0.5, false));
        Check(r.Take() && r.Busy && !r.Open && !r.Take() && Walk(r, (0.1, false)) == "Got" && r.Busy && Walk(r, (2, false)) == "Done" && !r.Busy, "他点了：接着演完就完，不再放一遍手；再点几下只算一次，也不算摸她");
        r = new HandRun(hand, rise: true);
        Check(r.Take() && Walk(r, (0.4, false), (0.4, false), (2, false)) == "Start Got Done", "手还没举好就点了：举起来马上接");
        r = new HandRun(hand); Walk(r, (0.5, false)); r.Lower();
        Check(!r.Open && !r.Busy && Walk(r, (0.1, false)) == "End", "那句话最后没说出来：放下手");
        r = new HandRun(hand); r.Take(); r.Lower();
        Check(r.Busy && Walk(r, (0.5, false)) == "Got", "已经接上了：话没说成也演完");
        r = new HandRun(hand, rise: true); r.Lower();
        Check(Walk(r, (0.4, false)) == "Done", "还没起身就不用伸了：不再举手");

        Console.WriteLine("[伸手] 点击的账");
        var owed = new OwedClicks();
        Check(!owed.Settle(0), "没收下过：VPet 那边照旧");
        owed.Owe(1500); owed.Owe(1700);
        Check(owed.Settle(1500) && owed.Settle(1700) && !owed.Settle(1800), "双击收下两下，抵掉两下，第三下照旧");
        owed.Owe(5000);
        Check(!owed.Settle(5000 + OwedClicks.LateMs + 1), "过了时候还没来抵：作废，不吞后来真的摸头");
        owed.Owe(8000); owed.Owe(20000);
        Check(owed.Settle(20010) && !owed.Settle(20020), "作废的不和新的攒在一起");
        owed.Owe(30300);   // 他先随手点了一下（VPet 30000 来问），她伸出手，他又点了一下
        Check(!owed.Settle(30000) && owed.Settle(30290) && !owed.Settle(30310), "她伸手以前点的那一下照旧算摸头，不拿后面这一下的账去抵");
    }
}
