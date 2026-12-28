using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Features.Life;

/// <summary>自己去工作、学习要有套餐；没有的先来问他。</summary>
internal static partial class Program
{
    private static void WorkPassTests()
    {
        Console.WriteLine("[日程套餐] 有套餐才自己去工作、学习；没有就来问");
        var t0 = new DateTime(2026, 12, 24, 10, 0, 0);
        ActOption Act(ActKind k, string name, int level = 0, int minutes = 30) => new ActOption { Kind = k, Name = name, LevelLimit = level, Minutes = minutes };
        ActOption copy = Act(ActKind.Work, "文案"), hard = Act(ActKind.Work, "高级文案", 60), study = Act(ActKind.Study, "学书法"), tv = Act(ActKind.Play, "看电视", 90);
        var all = new List<ActOption> { copy, hard, study, tv };
        WorkPass Pass(int level = 50, bool active = true) => new WorkPass("虚构套餐", active, level, 0.2, t0.AddDays(3));

        Check(WorkPasses.None.Allowed(all).SequenceEqual(new[] { tv }), "一张都没签：只能自己去玩");
        var work = new WorkPasses(Pass(), null);
        Check(work.Allowed(all).SequenceEqual(new[] { copy, tv }), "签了工作的：等级够的工作能去，学习照样不行");
        Check(work.WhyNot(ActKind.Work, 50) == null && work.WhyNot(ActKind.Work, 51) == "工作套餐只到 50 级", "等级刚好够算够");
        Check(new WorkPasses(null, Pass(active: false)).WhyNot(ActKind.Study, 0) == "学习套餐到期了" && work.WhyNot(ActKind.Study, 0) == "没签学习套餐", "到期、没签：说得出为什么");
        Check(work.Describe() == "工作：虚构套餐，到 50 级，抽 20%，12-27 10:00 到期；学习：没签", "一行写清楚签了什么：" + work.Describe());

        // 谁点的头
        var l = new SelfCareLogic(new Random(1));
        void Start(ActSource s, ActKind k) { l.SetPendingSource(s); l.OnWorkStart("x", k, 30, t0); }
        Start(ActSource.Self, ActKind.Work); bool self = l.OnOwnAccord;
        Start(ActSource.Model, ActKind.Study); bool model = l.OnOwnAccord;
        Start(ActSource.Self, ActKind.Play); bool play = l.OnOwnAccord;
        Start(ActSource.Agreed, ActKind.Work); bool agreed = l.OnOwnAccord, own = l.OwnActivity;
        string line = l.Fragment(t0.AddMinutes(1), true);
        l.OnWorkEnd();
        Check(self && model && !play && !agreed && !l.OnOwnAccord, "自己跑去的工作、学习才抽成；玩、他点了头的、干完了不抽");
        Check(own && line.Contains("他点了头的"), "他点了头的也是她自己想做的（夜里照样停下去睡），实况里说得出来：" + line);
        var idle = new SelfCareEnv { PetState = "Nomal", Mode = "Nomal", FoodRatio = 1, DrinkRatio = 1, ScheduleOn = true };
        var quick = new SelfCareConfig { RestMinMinutes = 0, RestMaxMinutes = 0 };
        Check(!l.Tick(quick, t0, idle).Pick && l.Tick(quick, t0, idle with { ScheduleOn = false }).Pick, "VPet 的日程表开着：不插队");

        // 什么时候来问
        var a = new WorkAsk();
        DateTime At(double m) => t0.AddMinutes(m);
        Check(a.CanAsk(At(0), 4) && !a.CanAsk(At(0), 0) && a.Open(study, At(0)) && !a.Open(copy, At(0)) && !a.CanAsk(At(200), 4), "一次只问一件；一天 0 次就是不问");
        Check(!a.Waiting && a.Fragment(At(1)) == null && a.Answer(true, At(1)) == null, "还没说出口：不算在等他答");
        Check(a.Said(study, At(1)) && a.Waiting && a.Fragment(At(1)).Contains("在等他点头") && !a.Late(At(3)) && a.Late(At(4)), "说出口了：等三分钟");
        Check(a.Answer(true, At(2)) == study && a.Asking == null && a.Today(At(2)) == 1 && a.Fragment(At(2)) == null, "他说去吧：就是这件");
        Check(!a.CanAsk(At(61), 4) && a.CanAsk(At(62), 4), "答应了的：隔一小时能再问");
        a.Open(copy, At(62)); a.Said(copy, At(62)); a.Answer(false, At(62));
        Check(a.Fragment(At(70)).Contains("他让你先别去") && a.Fragment(At(78)) == null, "他说先不去：她记得一会儿");
        var c = new WorkAsk(); c.Open(copy, At(0)); c.Said(copy, At(0)); c.Answer(false, At(1)); c.Went();
        Check(c.Fragment(At(2)) == null, "他后来又让去了：不再说他不让");
        Check(!a.CanAsk(At(181), 4) && a.CanAsk(At(182), 4), "没答应：隔两小时");
        a.Open(copy, At(182)); a.Said(copy, At(182)); a.Answer(null, At(185));
        Check(!a.CanAsk(At(364), 4) && a.CanAsk(At(365), 4) && a.Fragment(At(186)) == null, "又没理：隔三小时，也不说他不让");
        a.Open(copy, At(365)); a.Drop(copy, At(366));
        Check(a.Today(At(366)) == 3 && !a.CanAsk(At(375), 4) && a.CanAsk(At(376), 4), "没说成的：次数还回来，十分钟后再试");
        Check(!a.Said(copy, At(367)) && a.Asking == null, "作罢以后那句才冒出来：不开卡片");
        a.Open(copy, At(376)); a.Said(copy, At(376)); a.Answer(true, At(377));
        Check(!a.CanAsk(At(600), 4) && a.CanAsk(At(376 + 24 * 60), 4), "一天四次问满了：明天再说");
        var b = new WorkAsk(); b.Open(copy, At(0));
        Check(!b.Late(At(4.9)) && b.Late(At(5)), "话一直没想出来：五分钟就算了");

        Check(new[] { "去吧", "好的！", "可以～", "行吧。", "准了", "OK" }.All(t => WorkAsk.Read(t) == true), "这些算答应");
        Check(new[] { "先别去", "不行", "不准去！", "晚点再去" }.All(t => WorkAsk.Read(t) == false), "这些算不让");
        Check(new[] { "", "去吧台坐坐", "好的呀那你帮我看看这个", "你去过吗", "不行了好困", "可以帮我查个东西吗" }.All(t => WorkAsk.Read(t) == null), "说别的事的不算");
        Check(WorkAsk.Instruction(study).Contains("学书法") && WorkAsk.Instruction(study).Contains("要他点头才去"), "来问的说明里有那件活");
    }
}
