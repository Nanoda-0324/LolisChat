using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using LolisChat.Core;
using LolisChat.Features.Bond;
using LolisChat.Features.Companion;
using LolisChat.Features.Expression;
using LolisChat.Features.Life;

/// <summary>数值飘字：一口算多少、哪些飘在一块、怎么累加、怎么排。</summary>
internal static partial class Program
{
    private static void FloatTests()
    {
        Console.WriteLine("[数值飘字] 一口算多少");
        ValueShot Shot(double now, double stored, double max, double feeling = 50, double like = 10, double? exp = 0) =>
            new ValueShot(new Gauge(now, stored, max), new Gauge(0, 0, max), new Gauge(0, 0, max), feeling, like, exp);
        double Got(ValueShot a, ValueShot b, PetValue k = PetValue.Strength) => Math.Round(ValueShot.Diff(a, b).Where(x => x.Kind == k).Sum(x => x.Amount), 6);
        Check(Got(Shot(40, 0, 100), Shot(55, 15, 100)) == 30, "吃一口：马上加的和存着慢慢消化的一起算");
        Check(Got(Shot(90, 0, 100), Shot(100, 15, 100)) == 10, "顶到上限：装不下的不算");
        Check(Got(Shot(95, 20, 100), Shot(100, 35, 100)) == 0, "早就存满了再吃：不飘");
        Check(Got(Shot(3, 0, 100), Shot(0, -7, 100)) == -3, "扣到零为止");
        Check(Got(Shot(3, -8, 100), Shot(13, 2, 100)) == 20, "本来还欠着慢慢往下掉的：这一口加多少算多少");
        Check(Got(Shot(100, 40, 100), Shot(100, 40, 120)) == 0, "只加经验升了级、上限涨了：早先存着的不算成这一口的");
        Check(Got(Shot(80, 0, 100), Shot(115, 15, 120)) == 40, "这一口正好升了级：按新的上限装");
        Check(Got(Shot(0, 0, 100, exp: 90), Shot(0, 0, 130, exp: 890), PetValue.Exp) == 800, "连升两级：经验按一共拿过多少算");
        Check(!ValueShot.Diff(Shot(0, 0, 100, exp: null), Shot(0, 0, 100, exp: 5)).Any(), "读不到总经验：经验那项不飘");
        Check(Got(Shot(0, 0, 100, like: 99.5), Shot(0, 0, 100, like: 100), PetValue.Likability) == 0.5 && !ValueShot.Diff(Shot(0, 0, 100, like: 9), Shot(0, 0, 100, like: 8)).Any(), "好感：只飘真加上的，减的不飘");
        Check(PetValues.Text(PetValue.Strength, -6) == "体力 −6" && PetValues.Text(PetValue.Food, 0.4) == null && PetValues.Text(PetValue.Food, 0.5) == "饱食 +1" && PetValues.Text(PetValue.Exp, double.NaN) == null, "写法：取整，不到 0.5 的不写");
        Check(PetValues.All.Select(x => x.Kind).SequenceEqual(Enum.GetValues<PetValue>()) && PetValues.All.All(x => x.Name.Length > 0 && Regex.IsMatch(x.Color, "^#[0-9A-F]{6}$")), "每种数值表里都有一行");
        Check(WorkGain.Real(120, 0.2, finished: true) == 120 && Math.Abs(WorkGain.Real(120, 0.2, finished: false) - 100) < 1e-9 && WorkGain.Real(50, 0, false) == 50, "收工：半路停的除掉没给的完成奖励");

        var off = new BubbleConfig();
        var both = new[] { new ValueDelta(PetValue.Strength, -2), new ValueDelta(PetValue.Feeling, 1) };
        Check(PetValues.Wanted(off, both).Count == 2, "开关：默认都开");
        off.FloatStrength = false;
        Check(PetValues.Wanted(off, both).Single().Kind == PetValue.Feeling, "开关：关掉体力只剩心情");
        off.FloatValues = false;
        Check(PetValues.Wanted(off, both).Count == 0, "开关：总开关关了一样都没有");
        foreach (var info in PetValues.All)
        {
            var c = new BubbleConfig();
            string key = "Float" + info.Kind;
            typeof(BubbleConfig).GetProperty(key)!.SetValue(c, false);
            if (info.On(c) || PetValues.All.Count(x => !x.On(c)) != 1) Check(false, $"开关 {key} 只管「{info.Name}」一种");
        }

        Console.WriteLine("[数值飘字] 哪件事的飘在哪一块");
        var t = new DateTime(2026, 12, 23, 20, 0, 0);
        ValueDelta D(PetValue k, double n) => new ValueDelta(k, n);
        var runs = new FloatRuns();
        var eat = runs.Values(FloatFrom.Eat, new[] { D(PetValue.Food, 60), D(PetValue.Likability, 2) }, t);
        Check(runs.Morale(MoraleWhy.Fed, 2, t.AddSeconds(0.1)) == eat && eat.MoraleText == "喂了她 · 心气 +2" && eat.LikeText == "好感 +2" && eat.Values.Single().Text == "饱食 +60", "数值先到、心气后到：还是同一块，心气在上");
        var quest = runs.Morale(MoraleWhy.QuestDone, 5, t.AddSeconds(0.2));
        Check(quest != eat && runs.Values(FloatFrom.Quest, new[] { D(PetValue.Likability, 1) }, t.AddSeconds(0.3)) == quest && quest.LikeText == "好感 +1" && eat.LikeText == "好感 +2", "喂的这一口完成了委托：两块，好感各归各的");
        Check(runs.Morale(MoraleWhy.Wish, 15, t.AddSeconds(0.4)) == eat && eat.MoraleText == "心愿成真 · 心气 +17", "喂到心愿上的：数相加，写「心愿成真」");
        Check(runs.Morale(MoraleWhy.Fed, 0, t.AddSeconds(0.5)).MoraleText == "心愿成真 · 心气 +17", "反过来先后也一样，不换回「喂了她」");
        var alone = new FloatRuns();
        Check(alone.Values(FloatFrom.Quest, new[] { D(PetValue.Likability, 1) }, t) != alone.Values(FloatFrom.Eat, new[] { D(PetValue.Food, 5) }, t) && alone.Live.Count == 2, "心气飘字关着时，委托的好感也不会混进吃的那块");

        var pat = new FloatRuns();
        var first = pat.Morale(MoraleWhy.Pat, 0, t);
        for (int i = 1; i < 5; i++) pat.Morale(MoraleWhy.Pat, 0, t.AddSeconds(i));
        pat.Values(FloatFrom.Touch, new[] { D(PetValue.Strength, -2), D(PetValue.Feeling, 1) }, t.AddSeconds(4.2));
        pat.Values(FloatFrom.Touch, new[] { D(PetValue.Strength, -2), D(PetValue.Feeling, 1) }, t.AddSeconds(4.4));
        Check(pat.PatGain(2) == first && first.MoraleText == "摸摸头 ×5 · 心气 +2" && string.Join(" ", first.Values.Select(x => x.Text)) == "体力 −4 心情 +2" && first.Still && !first.Down, "连着摸：在原地累加，心气晚到也补进去，不多算一下");
        pat.Morale(MoraleWhy.Body, 0, t.AddSeconds(5));
        Check(first.MoraleText == "摸摸" && first.Values[0].Text == "体力 −4", "换成摸身体：次数从头数，数值接着加");
        Check(pat.Morale(MoraleWhy.Body, 0, t.AddSeconds(6.5)) != first, "停了一秒半：另起一块");
        var twice = new FloatRuns();
        twice.Morale(MoraleWhy.QuestDone, 5, t); twice.Morale(MoraleWhy.QuestDone, 11, t);
        Check(twice.Live.Single().MoraleText == "委托完成 ×2 · 心气 +16", "一下完成两个委托：合成一块");
        var bit = new FloatRuns();
        var small = bit.Values(FloatFrom.Touch, new[] { D(PetValue.Strength, -0.4) }, t);
        Check(small.Empty && bit.Values(FloatFrom.Touch, new[] { D(PetValue.Strength, -0.4) }, t.AddSeconds(1)) == small && small.Values.Single().Text == "体力 −1", "一下只有 0.4：先不写，攒够了再出来");
        bit.Leave(small);
        Check(bit.Values(FloatFrom.Touch, both, t.AddSeconds(1.1)) != small, "开始散了的不再往里加");
        var line = new FloatRuns();
        Check(line.Line("陪聊 1/3", true, t) != line.Line("陪聊 1/3", true, t) && line.Live.Count == 2 && line.Live[0].MoraleText == "陪聊 1/3" && line.Live[0].MoraleUp, "写好的一行：各自一块，原样");
        FloatBlock One(Action<FloatRuns> act) { var r = new FloatRuns(); act(r); return r.Live[0]; }
        Check(One(r => r.Morale(MoraleWhy.Ignored, -12, t)) is { Down: true, MoraleUp: false, MoraleText: "被晾着 · 心气 −12" } && !One(r => r.Morale(MoraleWhy.Fed, 0, t)).Down
            && One(r => r.Values(FloatFrom.Eat, new[] { D(PetValue.Drink, -5) }, t)).Down && !One(r => r.Values(FloatFrom.Eat, new[] { D(PetValue.Drink, -5), D(PetValue.Food, 5) }, t)).Down
            && !One(r => { r.Morale(MoraleWhy.Fed, 0, t); r.Values(FloatFrom.Eat, new[] { D(PetValue.Drink, -5) }, t); }).Down, "全是减的才往下沉");

        // 说法、由来两张表对得上：心气会动的每一种都在表里
        var seen = new HashSet<string>();
        var c2 = new MoraleConfig { ContentHours = 0 };
        var m = new Morale(50, null, t);
        m.Moved += (_, why) => seen.Add(why);
        foreach (string said in new[] { "今天天气不错", "你真可爱", "你滚" }) m.UserSaid(said, t = t.AddHours(5), c2);
        m.Petted(t, c2); m.Fed(t, c2, 2, 0); m.Treat(c2, "买给她的"); m.Answered(c2); m.Answered(c2, late: true); m.Ignored(c2);
        m.Scored(2, c2); m.Scored(9, c2);
        foreach (var q in new[] { new Quest { Daily = true }, new Quest() })
        {
            m.Reward(c2, QuestBook.DoneReward(q).Morale, QuestBook.DoneReward(q).Why);
            if (QuestBook.ExpiredReward(q) is { } gone) m.Letdown(c2, gone.Morale, gone.Why);
        }
        var strange = seen.Where(w => !MoraleWhy.Written.ContainsKey(w)).ToList();
        Check(seen.Count >= 13 && strange.Count == 0, "心气会动的每一种都在说法表里" + (strange.Count == 0 ? "" : "：漏了 " + string.Join("、", strange)));
        var loose = Directory.EnumerateFiles(Path.Combine(RepoRoot(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => Regex.IsMatch(File.ReadAllText(f), @"\bMorale = [^,;]+, Why = """)).Select(Path.GetFileName).ToList();
        Check(loose.Count == 0, "给心气的奖励，说法用 MoraleWhy 里的，不另写一份" + (loose.Count == 0 ? "" : "：" + string.Join("、", loose)));
        Check(MoraleWhy.Formal(MoraleWhy.Pat) == "摸头" && MoraleWhy.Formal("别的 mod 加的") == "别的 mod 加的" && FloatFrom.Of(MoraleWhy.QuestGone) != FloatFrom.Quest && FloatFrom.Of("甲") != FloatFrom.Of("乙"), "没归进来的各是各的，不认得的原样写");

        Console.WriteLine("[数值飘字] 排在头边");
        SideSlot S(double natural, double height, double top = double.NaN) => new SideSlot { Natural = natural, Height = height, Top = top };
        var a = S(100, 20); var b = S(110, 20); var d = S(300, 20);
        SideColumn.Stack(new[] { a, b, d });
        Check(a.Top == 100 && b.Top == 126 && d.Top == 300, "几块同时来：不重叠，够不着的不动");
        a.Height = 60;
        SideColumn.Stack(new[] { a, b, d });
        Check(a.Top == 100 && b.Top == 166 && d.Top == 300, "上面那块多了一格、换了行：下面的往下让");
        SideColumn.Stack(new[] { b, d });
        Check(b.Top == 166, "上面的没了：下面的不往上跳");
        b.Sinking = true; var e = S(170, 20); var g = S(110, 20);
        SideColumn.Stack(new[] { b, e, g });
        Check(b.Top == 166 && e.Top == 166 + 20 + SideColumn.Sink + SideColumn.Gap, "正往下沉的，连沉到的地方一起让开");
        Check(g.Top == 110, "上面空得下：新来的就在它该在的高度");
        // 一直有字来（连着喂、边喂边摸）：前一块还在淡，后一块就来了；上面空出来就回上面，不会越排越低
        double low = 0;
        foreach (double every in new[] { 1.0, 1.3, 1.6, 2.0, 2.2 })
        {
            var live = new System.Collections.Generic.List<(SideSlot slot, double end)>();
            for (int i = 0; i < 60; i++)
            {
                live.RemoveAll(x => x.end <= i * every);
                live.Add((S(100, 50), i * every + 2.3));
                SideColumn.Stack(live.Select(x => x.slot));
                low = System.Math.Max(low, live.Max(x => x.slot.Top));
                foreach (var x in live) foreach (var y in live) if (x.slot != y.slot && x.slot.Top < y.slot.Top + 50 && y.slot.Top < x.slot.Top + 50) low = 9999;
            }
        }
        Check(low <= 100 + 3 * 56, $"一直有字来：谁也不压谁，也不越排越低（最低 {low:0}）");
        var up = S(100, 20); SideColumn.Stack(new[] { up }); up.Rising = true;
        var high = S(60, 20); SideColumn.Stack(new[] { up, high });
        Check(high.Top == 126, "正往上飘的，它要经过的地方也让开");
        Check(SideColumn.Way(0, 2, false, false) == LeaveWay.Up && SideColumn.Way(1, 2, false, false) == LeaveWay.Stay && SideColumn.Way(1, 2, false, true) == LeaveWay.Down
            && SideColumn.Way(0, 2, false, true) == LeaveWay.Stay && SideColumn.Way(0, 1, true, false) == LeaveWay.Stay, "散的时候不从别的字上穿过去；摸的那块原地淡掉");
        // 她 0.5 倍大小：窗口 250，四周各多 160，头在 236~334
        Check(SideColumn.Side(234, 336, 4, 566) == (false, 230) && SideColumn.X(false, 234, 336, 4, 566, 150) == 336 && SideColumn.X(false, 234, 336, 4, 566, 240) == 326, "平常在头的右边；太长就往左挪一点");
        Check(SideColumn.Side(234, 336, 4, 440) == (true, 230) && SideColumn.X(true, 234, 336, 4, 440, 150) == 84 && SideColumn.X(true, 234, 336, 4, 440, 300) == 4, "她靠着屏幕右边：整列换到左边，右对齐");
        Check(!SideColumn.Side(60, 336, 4, 440).Left, "左边更窄：不换");
    }
}
