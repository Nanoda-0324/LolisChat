#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Features.Expression;
using LolisChat.Features.Play;
using LolisChat.Kernel;
using LolisChat.Kernel.Diagnostics;
using LolisChat.Kernel.Journal;

/// <summary>小游戏：判输赢、一局只结一次、心气发几次、一阵记一条、邀请认不认得对、她什么时候来问、话从哪来。</summary>
internal static partial class Program
{
    private static void PlayTests()
    {
        Console.WriteLine("[小游戏] 猜拳、掷骰子、记账、邀请");
        PlayRules();
        PlayBook();
        PlayWords();
        PlayAskRules();
        PlayLineTests();
        PlayPaceTests();
    }

    private static void PlayPaceTests()
    {
        var p = new PlayPace();
        var t = PlayNoon;
        Check(p.Opened(t, false) && !p.Opened(t.AddMinutes(5), false), "一阵只说一次开场");
        p.Played(t.AddMinutes(30));
        Check(!p.Opened(t.AddMinutes(59), false) && p.Opened(t.AddMinutes(89.5), false), "从最后一次出手起隔了半小时：又是新的一阵");
        Check(!new PlayPace().Opened(t, true), "她自己来叫的：叫的那句就是开场");
        p = new PlayPace();
        Check(p.May(PlayCue.SheWon, t) && p.May(PlayCue.Tied, t), "刚开始：都能说");
        p.Said(PlayCue.Start, t);
        Check(p.May(PlayCue.SheWon, t.AddSeconds(2)) && !p.May(PlayCue.Tied, t.AddSeconds(2)), "刚说过开场：一局完了照说，平了先不说");
        p.Said(PlayCue.SheLost, t.AddSeconds(2));
        Check(!p.May(PlayCue.SheWon, t.AddSeconds(50)) && p.May(PlayCue.SheWon, t.AddSeconds(62)), "一局完了那句：一分钟最多一次");
        Check(p.May(PlayCue.SheWon, t.AddHours(-3)), "钟往回拨过：不会一直不说");
    }

    /// <summary>按给定的顺序出，出完了一直出最后一个。</summary>
    private static Func<int, int> Script(params int[] picks)
    {
        int i = 0;
        return _ => picks[Math.Min(i++, picks.Length - 1)];
    }

    private static void PlayRules()
    {
        var rps = Games.Rps;
        string Table() => string.Join(" ", from hers in Enumerable.Range(0, 3) from his in Enumerable.Range(0, 3) select rps.Judge(hers, his) switch { Side.Tie => "平", Side.His => "他", _ => "她" });
        // 行：她出石头、剪刀、布；列：他出石头、剪刀、布
        Check(Table() == "平 她 他 他 平 她 她 他 平", "猜拳九种出法：石头赢剪刀、剪刀赢布、布赢石头（" + Table() + "）");
        Check(Games.Dice.Judge(5, 0) == Side.Hers && Games.Dice.Judge(2, 3) == Side.His && Games.Dice.Judge(4, 4) == Side.Tie, "骰子：点数大的赢，一样就平");
        Check(Games.All.Select(g => g.Key).Distinct().Count() == Games.All.Count && Games.Find(" RPS ") == rps && Games.Find("chess") == null, "编号不重、认得出");
        Check(Games.Named("") == rps && Games.Named("骰子") == Games.Dice && Games.Named(" 掷骰子 ") == Games.Dice && Games.Named("dice") == Games.Dice && Games.Named("围棋") == null, "指令里写名字：认得出，不写就是猜拳");

        var m = new Match(rps, Script(0, 1, 2, 0));
        var tie = m.Play(0);
        Check(tie is { Winner: Side.Tie } && m.HisWins == 0 && m.HerWins == 0 && !m.Over && m.Settle() == null, "平了：不计分，没完，结不了");
        Check(m.Fragment() == "你们正在玩猜拳（三局两胜）", "还没分出高下：实况里只说在玩什么");
        Check(m.Play(0) is { Hers: 1, Winner: Side.His } && !m.Over && m.HisWins == 1, "她出剪刀他出石头：他 1 分");
        Check(m.Fragment() == "你们正在玩猜拳（三局两胜），现在你 0:1", "打到一半：实况里有比分，她的在前（" + m.Fragment() + "）");
        Check(m.Play(7) == null && m.Play(-1) == null && m.Rounds.Count == 2, "没有这一样：不算出手");
        Check(m.Play(0) is { Hers: 2, Winner: Side.Hers } && m.HerWins == 1, "她出布：1:1");
        Check(m.Play(2) is { Winner: Side.His } && m.Over && m.HisWins == 2, "他先赢两回合：结束");
        Check(m.Play(0) == null && m.Rounds.Count == 4, "分出胜负以后再点：什么都不变");
        Check(m.Settle() is { His: 2, Hers: 1, HeWon: true } && m.Settle() == null && m.Settle() == null, "结一次给结果，再结都是空的");

        // 她出什么在他出手之前就定好了：换他的出法，她的不变
        var hers = Enumerable.Range(0, 3).Select(his => new Match(rps, new Random(7).Next).Play(his)!.Hers).Distinct().ToList();
        Check(hers.Count == 1, "他出什么都不影响她这回合出的");
        int asked = 0;
        var early = new Match(rps, n => { asked++; return 0; });
        Check(asked == 1, "一开局她的就定好了");
        early.Play(1);
        Check(asked == 2 && early.HerWins == 1, "判完这一回合才定下一回合的");
    }

    private static readonly DateTime PlayNoon = new DateTime(2026, 12, 23, 12, 0, 0);
    private static MatchResult Won(Game g) => new MatchResult(g, g.Wins, 0);
    private static MatchResult Lost(Game g) => new MatchResult(g, 0, g.Wins);

    private static void PlayBook()
    {
        string dir = Path.Combine(Path.GetTempPath(), "lolis-play-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string p = Path.Combine(dir, "play.json");
            var now = PlayNoon;
            StateFile<PlayState> File() => new StateFile<PlayState>(p, JsonOptions.Data, null, PlayState.Fix, keepBackup: true);
            PlayDesk Desk() => new PlayDesk(File(), () => now, DayTimeline.DayOf);
            var book = new JournalBook(Path.Combine(dir, "journal"), new LolisChat.Kernel.Time.ManualClock(now));
            void Write(JournalEntry e) => book.Import(new[] { e });
            List<JournalEntry> Said() => book.Read(PlayNoon.AddDays(-2), PlayNoon.AddDays(5)).Where(e => e.Kind == JournalKinds.PlaySession).ToList();

            var d = Desk();
            Check(!d.Played && d.Fragment() == null && d.Flush(Write) == 0 && !System.IO.File.Exists(p), "没玩过：实况里没有，也不建文件");

            // 一天三次，重启也接着数
            var gave = new List<bool>();
            for (int i = 0; i < 5; i++) { now = now.AddMinutes(1); gave.Add(Desk().Finished(i % 2 == 0 ? Won(Games.Rps) : Lost(Games.Dice), false)); }
            Check(string.Concat(gave.Select(g => g ? "1" : "0")) == "11100", "每局都重启一次：一天还是只发三次");
            Check(Desk().Flush(Write) == 0 && Said().Count == 0, "这一阵还没完：先不写");
            string frag = Desk().Fragment()!;
            Check(frag == "刚才他叫你一起玩猜拳 3 局（他赢 3 局）、骰子 2 局（他赢 0 局），最后一局猜拳你 0:2 输了", "刚玩完：实况里有一句（" + frag + "）");

            // 写成了、没清掉就退出：再写也只有一条
            now = now.AddMinutes(31);
            Check(Desk().Fragment() == null, "过了半小时：实况里没了");
            using (Hold(p, FileShare.Read)) Check(Desk().Flush(Write) == 1 && Said().Count == 1, "存不进去的时候：事件簿照样写上了");
            Check(Desk().Flush(Write) == 1 && Said().Count == 1 && Desk().Flush(Write) == 0, "没清掉，下次再写一遍：还是一条；清掉以后不再写");
            Check(Said()[0].Text == "一起玩 · 猜拳 3 局（你赢 3 局），骰子 2 局（你赢 0 局）" && Said()[0].At == PlayNoon.AddMinutes(5), "写的是最后一局的时间：" + Said()[0].Text);
            Check(DayTimeline.Build(Said()).Single().Kind == DayKind.Life, "「她的一天」里看得到");

            // 事件簿写不进：留着
            now = PlayNoon.AddHours(2);
            Desk().Finished(Won(Games.Dice), false);
            now = now.AddMinutes(40);
            bool threw = false;
            try { Desk().Flush(_ => throw new IOException("写不进")); } catch (IOException) { threw = true; }
            Check(threw && Desk().Flush(Write) == 1 && Said().Count == 2, "事件簿写不进：这一阵留着，下次写上");

            // 隔开半小时以上是两阵；跨过凌晨 4 点也是两阵，次数从头数
            now = new DateTime(2026, 12, 24, 3, 55, 0);
            Check(!Desk().Finished(Won(Games.Rps), false), "凌晨 3:55 还算前一天：三次已经发满");
            now = new DateTime(2026, 12, 24, 4, 5, 0);
            Check(Desk().Finished(Won(Games.Rps), true), "4:05 是新的一天：又能发了");
            Check(Desk().Flush(Write) == 1 && Said().Count == 3 && Desk().Fragment()!.StartsWith("刚才你叫他一起玩猜拳（三局两胜），你 0:2 输了"), "前一阵写掉，新的一阵从头数；她叫他玩的说得对");

            // 存不进去：这一局不发，次数也不算
            now = now.AddMinutes(1);
            var keep = Desk();
            using (Hold(p, FileShare.Read)) Check(!keep.Finished(Won(Games.Rps), false), "没存成：这一局不发");
            Check(keep.Finished(Won(Games.Rps), false) && keep.Finished(Won(Games.Rps), false) && !keep.Finished(Won(Games.Rps), false), "能存了：今天剩下的两次照发，没被那一局吃掉");

            // 坏了、从备份恢复：当天不发，重启也不发，第二天恢复
            System.IO.File.WriteAllText(p, "{坏了");
            Check(!Desk().Finished(Won(Games.Rps), false) && !Desk().Finished(Won(Games.Rps), false), "从备份恢复：今天不发，重启也不发");
            var free = new PlayMoment { Now = now, Allowed = true, HasLines = true, PetIdle = true, CanSee = true, HeIsFree = true, MayTalk = true, NothingOpen = true, InMood = true, SinceTalkMinutes = 60 };
            string? why = null;
            Check(!Desk().ShouldAsk(free with { Now = now.AddMinutes(31) }, 0, out why) && why == "今天问过了", "…也说不准问过没有：今天不来叫他玩（" + why + "）");
            System.IO.File.WriteAllText(p, "{坏了");
            System.IO.File.Delete(p + ".bak");
            now = now.AddDays(1);
            Check(!Desk().Finished(Won(Games.Rps), false) && !Desk().Finished(Won(Games.Rps), false), "备份也没有：今天不发");
            now = now.AddDays(1);
            Check(Desk().Finished(Won(Games.Rps), false), "第二天恢复");

            // 暂时读不到：不发；玩过的先记着，读到了补上
            now = now.AddMinutes(1);
            PlayDesk held;
            int before = File().Value.Total["rps"].Played;
            using (Hold(p, FileShare.None))
            {
                held = Desk();
                Check(!held.Finished(Won(Games.Rps), false) && held.Fragment() == null && held.Flush(Write) == 0, "读不到：不发，也不当成没玩过去存");
            }
            Check(held.Played && File().Value.Total["rps"].Played == before + 1, "读到以后：那一局补上了");
            Check(held.Finished(Won(Games.Rps), false), "…今天剩下的照发");

            // 刚玩过：半小时里不来叫；玩到一半收了的也算
            var late = Desk();
            Check(late.WhyNot(free with { Now = now.AddMinutes(29) }) == "刚玩过" && late.WhyNot(free with { Now = now.AddMinutes(30) }) == null, "一局玩完半小时里不来叫他玩，重启了也记得");
            now = now.AddHours(3);
            late.Touch();
            Check(late.WhyNot(free with { Now = now.AddMinutes(10) }) == "刚玩过" && late.WhyNot(free with { Now = now.AddMinutes(31) }) == null, "玩到一半收了的也算刚玩过");
            now = now.AddHours(-3);

            // 钟往回拨：不会一直压着不写
            now = now.AddDays(-1);
            Check(Desk().Flush(Write) >= 1, "钟拨回去：那一阵照样写掉");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    private static void PlayWords()
    {
        string[] rps = { "来猜拳", "来猜拳！", "猜拳吧", "陪我猜拳", "石头剪刀布！", "剪刀石头布～", "要不要猜拳？", "再来一局猜拳", "我们来玩猜拳吧", "敢不敢猜拳", "猜拳", "和我猜拳嘛", "来一局猜拳" };
        string[] dice = { "掷骰子吧", "来掷骰子", "陪我掷骰子", "一起摇骰子", "玩骰子吗", "来掷个骰子", "扔骰子！", "咱们比骰子", "掷一把骰子" };
        string[] not = { "猜拳是谁发明的", "昨天陪朋友掷骰子", "你会猜拳吗", "别猜拳了", "不玩猜拳", "骰子", "帮我写一个猜拳的程序", "我猜拳头很疼", "猜拳输了怎么办", "来", "陪我玩", "掷骰子的概率怎么算", "刚才猜拳你耍赖", "我们去玩骰子啦", "我去猜拳咯", "", "   " };
        string bad = string.Join("、", rps.Where(t => PlayInvite.Read(t) != Games.Rps).Concat(dice.Where(t => PlayInvite.Read(t) != Games.Dice)));
        Check(bad.Length == 0, "叫她玩的都认得" + (bad.Length > 0 ? "，漏了：" + bad : ""));
        string wrong = string.Join("、", not.Where(t => PlayInvite.Read(t) != null));
        Check(wrong.Length == 0, "不是叫她玩的不认" + (wrong.Length > 0 ? "，错认：" + wrong : ""));
        // 长一点的：开一局，这句照样说给她听
        string[] calling = { "输了的叫对方一声老大，猜拳！", "谁输了谁去倒水，剪刀石头布！", "别发呆了，快跟我包袱剪子锤", "再来一局猜拳，刚刚不算", "今天心情不错，奖励你陪我玩一把猜拳", "别睡觉了起来猜拳，输的人学猫叫" };
        string[] rolling = { "骰子赢了我我就给你买小裙子，快来", "咱俩掷骰子决定一会儿谁先睡", "别愣着啦，快把骰子拿出来摇", "来roll点，看谁手气好", "五局三胜摇色子，输了别哭哦" };
        string[] talking = { "明天下午我们有空再玩猜拳吧", "刚刚和你猜拳那局其实是我故意让你赢的", "不要丢骰子了，吵死人了", "别老叫我石头剪刀布啊，换点别的话题聊聊", "帮我写段代码，用random.randint实现掷骰子动画", "掷骰子的时候，相对的两个面点数加起来一定是七",
            "上帝不掷骰子，这句话好像是爱因斯坦说的", "两个部门抢预算，总不能靠石头剪刀布来分吧", "等我写完这篇论文，晚上再陪你掷骰子", "跟你说个事，我拳头好疼", "来帮我看看这个", "" };
        string missed = string.Join("、", calling.Where(t => PlayInvite.Overhear(t) != Games.Rps).Concat(rolling.Where(t => PlayInvite.Overhear(t) != Games.Dice)).Concat(talking.Where(t => PlayInvite.Overhear(t) != null)));
        Check(missed.Length == 0 && calling.Concat(rolling).Any(t => PlayInvite.Read(t) == null), "长句子里叫她玩的听得出来，聊游戏、说以后的不算" + (missed.Length > 0 ? "，错了：" + missed : ""));
        Check(Games.All.All(g => g.Mentioned.Length > 0), "每种游戏都写了长句子里怎么认，新加的别漏");
        Check(PlayInvite.Read(Who.Name + "，来猜拳！") == Games.Rps, "开头叫她名字也认得");
        Check(PlayInvite.Read("来猜拳啦") == Games.Rps && PlayInvite.Read("我们去掷骰子吧") == Games.Dice, "「来……啦」「去……吧」还是叫她");
        Check(Games.All.All(g => PlayInvite.Read("来" + g.Title) == g && !PlayLines.Instruction().Contains(g.Title)), "每种游戏：叫得动；写短话时不提是哪种（哪种都用这一份）");

        string yes = string.Join("、", new[] { "来", "来吧！", "好啊", "好", "行", "可以", "玩", "嗯嗯", "来来来", "OK", "走起", "走吧", "来啦" }.Where(t => PlayInvite.Answer(t) != true));
        string no = string.Join("、", new[] { "不了", "不玩", "算了", "下次吧", "没空", "不要", "在忙", "改天" }.Where(t => PlayInvite.Answer(t) != false));
        string other = string.Join("、", new[] { "好累啊", "来个外卖推荐", "不知道吃什么", "你在干嘛", "好看吗这个", "行程帮我记一下", "走啦", "行啦", "好啦" }.Where(t => PlayInvite.Answer(t) != null));
        Check(yes.Length + no.Length + other.Length == 0, $"答应、不玩、说别的分得清{(yes + no + other).PadLeft(1)}");
    }

    private static void PlayAskRules()
    {
        var ok = new PlayMoment { Now = PlayNoon, Allowed = true, Played = true, HasLines = true, PetIdle = true, CanSee = true, HeIsFree = true, MayTalk = true, NothingOpen = true, InMood = true, SinceTalkMinutes = 60 };
        var a = new AskLedger();
        Check(PlayAsk.Why(a, ok) == null, "什么都合适：可以问");
        var off = new (string what, PlayMoment m)[]
        {
            ("开关关着", ok with { Allowed = false }), ("没玩过", ok with { Played = false }), ("话没写好", ok with { HasLines = false }), ("她在忙", ok with { PetIdle = false }),
            ("他不在", ok with { CanSee = false }), ("他在专心", ok with { HeIsFree = false }), ("安静时段", ok with { MayTalk = false }), ("正玩着", ok with { NothingOpen = false }),
            ("心气低", ok with { InMood = false }), ("刚说过话", ok with { SinceTalkMinutes = 19 }), ("刚玩过", ok with { SincePlayMinutes = 29 }),
        };
        string leak = string.Join("、", off.Where(x => PlayAsk.Why(a, x.m) == null || PlayAsk.Next(a, x.m, "2026-12-23", 0, out _, out _)).Select(x => x.what));
        Check(leak.Length == 0 && a.Day == "", "差一样就不问，账也不动" + (leak.Length > 0 ? "，漏了：" + leak : ""));

        bool Try(double minutes, double roll = 0.5, string day = "2026-12-23") => PlayAsk.Next(a, ok with { Now = PlayNoon.AddMinutes(minutes) }, day, roll, out _, out _);
        Check(!Try(0) && a.After == PlayNoon.AddMinutes(90), "第一次都合适：再随机等一阵（这次 90 分钟）");
        Check(!Try(89) && Try(91) && !Try(92), "到点去问一次；刚试过不接着问");
        Check(Try(102) && !Try(200), "没说出口：隔十分钟再试一次，一天最多两次");
        Check(!Try(24 * 60, 0, "2026-12-24") == false && a.Tries == 1, "第二天重来（随机到 0 就马上问）");
        PlayAsk.Asked(a, "2026-12-24");
        Check(!Try(24 * 60 + 30, 0, "2026-12-24"), "问出口了：今天不再问");

        PlayAsk.Answered(a, false, PlayNoon);
        PlayAsk.Answered(a, true, PlayNoon);
        PlayAsk.Answered(a, false, PlayNoon);
        Check(a.Misses == 1 && a.PausedUntil == default, "中间玩成过：重新数");
        PlayAsk.Answered(a, false, PlayNoon);
        Check(PlayAsk.Why(a, ok with { Now = PlayNoon.AddDays(6.9) }) != null && PlayAsk.Why(a, ok with { Now = PlayNoon.AddDays(7) }) == null, "连着两次没成：停七天");

        // 一天模拟器：没玩过一次都不问；玩过的一天最多一次，玩完算理过她
        SimResult Sim(bool played, int seed, bool invites = true)
        {
            var cfg = new ProactiveConfig();
            var comp = new CompanionSim(cfg, 60, 0, PlayNoon.Date.AddHours(4), seed);
            return DaySim.Run(PlayNoon.Date, new DayScript { AtComputer = DayScript.AllDay, QuietAt = cfg.InQuietHours },
                new ISimPart[] { comp, new PlaySim(new PlayConfig { Invites = invites }, true, played, () => comp.Morale >= 50, seed) }, seed);
        }
        var runs = Enumerable.Range(1, 12).Select(i => Sim(true, i)).ToList();
        Check(Sim(false, 1).Count("邀请") == 0 && Sim(true, 1, false).Count("邀请") == 0, "一天模拟器：没玩过、关了，一次都不问");
        Check(runs.All(r => r.Count("邀请") <= 1 && r.Count("玩") <= r.Count("邀请")) && runs.Count(r => r.Count("邀请") == 1) >= 6 && runs.Any(r => r.Count("玩") == 1),
            $"…玩过的：十二天里问了 {runs.Sum(r => r.Count("邀请"))} 次，玩成 {runs.Sum(r => r.Count("玩"))} 次，每天最多一次");
        var loop = new CompanionSim(new ProactiveConfig { }, 60, 0, PlayNoon, 1);
        double was = loop.Morale;
        loop.OnEvent(new SimEvent { At = PlayNoon, Kind = "玩", Together = true });
        Check(loop.Morale == was, "玩一局算理过她，但不加聊天的心气");

        // 真的那条线：一起玩清掉开口欲；一局没打完时不找别的话说
        var pro = new ProactiveConfig();
        var real = new CompanionLoop(new ProactiveScheduler(new ProactiveState(), PlayNoon.AddHours(-3), () => 0), new SpeakDrive(() => 0), new Morale(60, null, PlayNoon), () => pro, () => 0.99);
        CompanionInputs At(double minutes, bool busy) => new CompanionInputs { Now = PlayNoon.AddMinutes(minutes), Feeling = 0.6, Busy = busy };
        real.Tick(At(0, false));
        real.Drive.Restore(120, DateTime.MinValue);
        Check(!real.Tick(At(0.5, true)).Decision.Speak, "一局没打完：再想说话也先不说");
        real.Interacted(PlayNoon.AddMinutes(1));
        Check(real.Drive.Value == 0, "他开局、出手：开口欲清零，重新攒");
        real.Drive.Restore(120, DateTime.MinValue);
        Check(real.Tick(At(1.5, false)).Decision.Speak, "…不玩了、又攒够了：照常说");
    }

    private static void PlayLineTests()
    {
        string reply = "【开局】\n1. 来就来，谁怕谁\n2、让你先出嘛\n- 别想耍赖喵\n「准备好了没」\n哼，看我的\n\n【你赢了】\n赢啦赢啦\n嘿嘿，服不服\n早说了我厉害\n【你输了】\n这次不算！\n再来，再来\n你偷看了吧\n【平了】\n哎，一样\n心有灵犀？\n重来重来\n【找他玩】\n陪我玩一局嘛\n闲着呢？来玩\n敢不敢跟我比";
        var got = PlayLines.Parse(reply);
        Check(got != null && got.Count == 5 && got[PlayCue.Start].SequenceEqual(new[] { "来就来，谁怕谁", "让你先出嘛", "别想耍赖喵", "准备好了没", "哼，看我的" }), "拆得开；编号、符号、引号去掉");
        Check(PlayLines.Parse(reply.Replace("你偷看了吧", "（叉腰）你偷看了吧")) == null, "写了动作的不要；有一种不够三句就算没写成");
        Check(PlayLines.Parse(reply.Replace("【平了】", "【平局】")) == null && PlayLines.Parse("") == null && PlayLines.Parse(null) == null, "少一种、空的：没写成");
        Check(PlayLines.Parse(reply.Replace("哎，一样", new string('长', 30))) == null, "太长的不要");
        Check(PlayLines.Instruction().Contains("【找他玩】") && PlayLines.Instruction().Contains("14 个字"), "提示词里每种场合都写了");

        string print = PlayLines.Print("人设甲");
        var s = new PlayLinesState { Print = print, At = PlayNoon, Lines = got! };
        Check(print != PlayLines.Print("人设乙") && print == PlayLines.Print("人设甲"), "人设变了，指纹就变");
        var pronoun = Who.Pronoun;
        Who.Pronoun = () => "她";
        Check(print != PlayLines.Print("人设甲"), "怎么称呼他变了，也重写");
        Who.Pronoun = pronoun;
        Check(!PlayLines.Due(s, print, PlayNoon.AddDays(29)) && PlayLines.Due(s, print, PlayNoon.AddDays(30)) && PlayLines.Due(s, "别的", PlayNoon), "满三十天、人设变了要重写");
        var none = new PlayLinesState { Failed = PlayNoon };
        Check(!PlayLines.Due(none, print, PlayNoon.AddHours(1)) && PlayLines.Due(none, print, PlayNoon.AddHours(2)) && PlayLines.Due(new PlayLinesState(), print, PlayNoon), "刚没写成：隔两小时再试");
        Check(PlayLines.Pick(none, print, PlayCue.Start, null, _ => 0) == null && PlayLines.Pick(s, "别的", PlayCue.Start, null, _ => 0) == null, "没写好、人设刚变：不说话");
        string? last = null;
        var rnd = new Random(3);
        bool repeat = false;
        for (int i = 0; i < 200; i++) { string? x = PlayLines.Pick(s, print, PlayCue.SheWon, last, rnd.Next); repeat |= x == null || x == last; last = x; }
        Check(!repeat, "挑两百次：不连着重复");
    }
}
