#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Features.Bond;

/// <summary>会动的皮肤：飘着的落得下来、堆得住、会散；雪不会越积越高；小猫不走出卡片、摸得着；星星、纸飞机、阳光、烟各自的规矩。画得好不好看在 PluginRig shop 动效 里看图。</summary>
internal static partial class Program
{
    private static void LiveTests()
    {
        Console.WriteLine("[会动的皮肤] 飘落和堆积、积雪、小猫、星星、纸飞机、阳光");
        const double wide = 700, high = 600, left = 14, top = 480, card = 672;
        void Run(double seconds, Action<double> step, double each = 0.04) { for (double t = 0; t < seconds; t += each) step(each); }

        // ---------------- 飘落、堆积 ----------------
        var heap = new Heap(16, 60, seed: 1); heap.Fit(card);
        var drift = new Drift(new[] { 14.0, 12, 10 }, 1.6, soft: false, seed: 1);
        int landed = 0, bad = 0;
        drift.Landed = b => { if (b.Depth == 0 || b.X < left || b.X > left + card) bad++; bool took = heap.Add(b.X - left, top + Ledge.Dip(b.X - left, card) - b.Y, b.Kind, b.Scale, b.Size, b.Size * 0.8, b.Turn, b.Flip); if (took) landed++; return took; };
        double? Floor(double x) => x < left + 4 || x > left + card - 4 ? null : top + Ledge.Dip(x - left, card) - heap.Top(x - left);
        void Both(double t) { drift.Step(t, wide, high, Floor); heap.Step(t); }
        Run(30, Both);
        int early = heap.Pieces.Count;
        Run(120, Both);
        Check(landed > 40 && bad == 0 && early > 0, "近处的落在卡片上沿，远处的从后面落下去", $"{landed} {bad} {early}");
        Check(drift.Bits.Count == drift.Count(wide, high) && drift.Bits.All(b => b.Y >= -b.Size - 1 && b.Y <= high + b.Size && b.X > -60 && b.X < wide + 60), "一直是那么多片，都在页面里", drift.Bits.Count.ToString());
        Check(heap.Pieces.Count > early && heap.Pieces.All(p => p.Up is >= 0 and <= 16 && p.X >= 5 && p.X <= card - 5) && Enumerable.Range(0, (int)card).All(x => heap.Count(x) <= Heap.Layers && heap.Top(x) <= 16), "越积越多，但一处最多两片，不超过最厚", $"{early} → {heap.Pieces.Count}，最高 {heap.Pieces.Max(p => p.Up):0.0}");
        int full = heap.Pieces.Count;
        Run(60, Both);
        Check(Math.Abs(heap.Pieces.Count - full) < full * 0.5, "躺够了的散掉，新的补上：数目稳住", $"{full} → {heap.Pieces.Count}");
        Run(40, heap.Step);
        var fading = heap.Pieces.Where(p => p.Fade < 1).ToList();
        Check(fading.Count > 0 && fading.All(p => p.Fade > 0), "不再落了：一片一片淡掉，不是一下全没");
        Run(120, heap.Step, 0.2);
        Check(heap.Pieces.Count == 0 && heap.Top(300) == 0, "过一阵全散了，上沿空出来", heap.Pieces.Count.ToString());

        var pile = new Heap(20, 500, seed: 2); pile.Fit(200);
        int kept = 0;
        for (int i = 0; i < 60; i++) { if (pile.Add(100, 0, 0, 1, 12, 10, i * 37, 1)) kept++; pile.Step(0.5); }
        Check(pile.Pieces.Max(p => p.X) - pile.Pieces.Min(p => p.X) > 40 && kept is > 6 and < 60 && kept == pile.Pieces.Count, "都落在一处：往两边找空的，附近叠满了就不收", $"{kept} 片，{pile.Pieces.Min(p => p.X):0}～{pile.Pieces.Max(p => p.X):0}");
        for (int i = 0; i < 600; i++) pile.Add(20 + i % 160, 0, 0, 1, 12, 10, i * 53, 1);
        Run(3, pile.Step);
        Check(Enumerable.Range(0, 200).All(x => pile.Count(x) <= Heap.Layers) && Enumerable.Range(0, 200).Max(x => pile.Top(x)) <= 2 * 12 * Heap.Flat, "落再多，一处也不超过两片高", $"{pile.Pieces.Count} 片，最高 {Enumerable.Range(0, 200).Max(x => pile.Top(x)):0.0}");
        double Tilt(double turn) => Math.Abs(turn - Math.Round(turn / 180) * 180);
        Check(pile.Pieces.All(p => Tilt(p.Turn) <= 15) && pile.Pieces.All(p => pile.Count(p.X) == 1 ? p.Up <= p.Tall / 2 + 12 * Heap.Flat * 0.5 : p.Up <= p.Tall / 2 + 12 * Heap.Flat) && pile.Pieces.Count(p => p.Up <= p.Tall / 2) > pile.Pieces.Count / 3, "都平平地躺着，底下那层挨着框，不悬空", $"最歪 {pile.Pieces.Max(p => Tilt(p.Turn)):0}°");
        var tall = new Heap(20, 500, seed: 2); tall.Fit(200); tall.Add(100, 30, 0, 1, 6, 14, 10, 0.4);
        double from = tall.Pieces[0].Up; tall.Step(0.04); double next = tall.Pieces[0].Up; Run(6, tall.Step);
        Check(from == 30 && next is < 30 and > 29 && Math.Abs(Tilt(tall.Pieces[0].Turn - 90)) <= 15 && tall.Pieces[0].Up < 4, "从碰着的地方慢慢沉下去，竖长的横过来躺", $"{from} {next:0.0} {tall.Pieces[0].Up:0.0} {tall.Pieces[0].Turn:0}°");
        pile.Fit(120);
        Check(pile.Pieces.All(p => p.X <= 116), "卡片窄了：外头的没了");
        Check(!pile.Add(2, 0, 0, 1, 12, 10, 0, 1) && !pile.Add(119, 0, 0, 1, 12, 10, 0, 1), "圆角尖上不躺");
        Check(Ledge.Dip(100, 200) == 0 && Math.Abs(Ledge.Dip(0, 200) - Ledge.Corner) < 0.01 && Ledge.Dip(5, 200) == Ledge.Dip(195, 200) && Ledge.Dip(5, 200) > Ledge.Dip(12, 200), "两头照圆角往下弯");

        var none = new Drift(new[] { 5.0 }, 1, soft: true, seed: 3);
        int down = 0; none.Landed = _ => { down++; return true; };
        Run(60, t => none.Step(t, wide, high, _ => null), 0.1);
        Check(down == 0 && none.Bits.All(b => b.Flip == 1), "没有输入卡片的那几栏：一直往下落，不堆；雪不翻面");
        none.Step(1, 0, 0, _ => null);
        none.Step(0.1, 100, 80, _ => null);
        Check(none.Bits.Count is > 0 and < 10 && none.Count(4000, 3000) <= 72, "窗口再大再小，片数都在范围里");

        var over = new Drift(new[] { 8.0 }, 1, soft: false, seed: 5); double deepest = 0; Drift.Bit? turned_ = null;
        over.Landed = b => { turned_ ??= b; return false; };
        Run(40, t => { double y = turned_?.Y ?? 0; over.Step(t, wide, high, _ => top); if (turned_ != null && y > 0) deepest = Math.Max(deepest, turned_.Y); });
        Check(turned_ != null && deepest > high - 10, "堆满了不收的：从卡片后面接着落，不会忽然没了", $"{deepest:0}");

        // ---------------- 积雪 ----------------
        var bank = new SnowBank(14); bank.Fit(card);
        Check(bank.Deep.All(h => h is > 2 and < 14) && bank.Deep.Distinct().Count() > 20, "一穿上就有薄薄一层，高低不平");
        var roll = new Random(4);
        Run(600, t => { if (roll.NextDouble() < t * 1.2) bank.Add(roll.NextDouble() * card, 9); bank.Step(t); }, 0.1);
        Check(bank.Deep.All(h => h is >= 0 and <= 14) && bank.Deep.Average() is > 2 and < 13.5, "一直下：停在差不多的厚度，不会越积越高", $"{bank.Deep.Average():0.0}");
        double jag = Enumerable.Range(1, bank.Deep.Length - 1).Max(i => Math.Abs(bank.Deep[i] - bank.Deep[i - 1]));
        Check(jag < 4, "自己摊平，没有尖", $"{jag:0.0}");
        double before = bank.Deep.Average(); Run(300, bank.Step, 0.2);
        Check(bank.Deep.Average() < before * 0.5, "不下了就慢慢化");
        int drawn = bank.Version; Run(60, bank.Step, 0.2); int again = bank.Version - drawn;
        Check(again is > 0 and < 100, "化了会重画，不是每一步都画", $"{again}");
        bank.Add(-5, 9); bank.Add(9999, 9);
        Check(bank.Top(-3) >= 0 && bank.Top(9999) >= 0, "落在外头的不算");

        // ---------------- 小猫 ----------------
        var cat = new Stroll((4, 3, 4, 2, 5, 2), seed: 6);
        var did = new Dictionary<Stroll.Doing, double>(); double least = 9999, most = 0, jump = 0, was = double.NaN; bool wrong = false, back = false, forth = false; var last = Stroll.Doing.Sit;
        Run(900, t =>
        {
            cat.Step(t, card);
            did[cat.Does] = did.GetValueOrDefault(cat.Does) + t;
            (least, most) = (Math.Min(least, cat.X), Math.Max(most, cat.X));
            if (!double.IsNaN(was)) { jump = Math.Max(jump, Math.Abs(cat.X - was)); if (cat.X > was) { forth = true; wrong |= !cat.Right; } if (cat.X < was) { back = true; wrong |= cat.Right; } }
            was = cat.X;
            wrong |= cat.Frame < 0 || cat.Frame >= cat.Does switch { Stroll.Doing.Walk => 4, Stroll.Doing.Sit => 3, Stroll.Doing.Lick => 4, Stroll.Doing.Stretch => 5, _ => 2 };
            if (cat.Does == Stroll.Doing.Stretch && last != cat.Does) wrong |= last != Stroll.Doing.Nap;
            last = cat.Does;
        });
        Check(did.Count == 5 && did.Values.All(v => v > 1.5), "走、坐、舔爪子、睡都做，睡醒了伸个懒腰", string.Join(" ", did.Select(p => $"{p.Key} {p.Value:0}")));
        Check(least >= 34 && most <= card - 34 && jump < 2 && back && forth && !wrong, "来回走，不出卡片、不瞬移，脸朝着走的方向", $"{least:0}～{most:0} {jump:0.0}");
        cat.Step(0.04, 200);
        Check(cat.X <= 166, "卡片突然变窄：退回里头");
        var lazy = new Stroll((0, 1, 0, 0, 0, 0), seed: 1); Run(60, t => lazy.Step(t, card));
        Check(lazy.Does == Stroll.Doing.Sit && lazy.Frame == 0, "只画了一张坐着的：就坐着");
        Check(lazy.Touch() == Stroll.Answer.Happy && Enumerable.Range(0, 12).Select(_ => lazy.Touch()).All(a => a == Stroll.Answer.Happy) && lazy.Frame == 0, "没有走的图：摸多少下都不溜");
        void Until(Stroll c, Stroll.Doing what) { for (int i = 0; i < 40000 && c.Does != what; i++) c.Step(0.04, card); }
        var pet = new Stroll((4, 3, 4, 2, 5, 2), seed: 6); pet.Step(0.04, card); Until(pet, Stroll.Doing.Sit);
        double stood = pet.X, hop = 0; var first = pet.Touch();
        Run(0.6, t => { pet.Step(t, card); hop = Math.Max(hop, pet.Lift); });
        Check(first == Stroll.Answer.Happy && pet.Does == Stroll.Doing.Pet && hop > 3 && pet.Lift == 0 && pet.X == stood, "摸一下：停下来，高兴得蹦一下", $"{hop:0.0}");
        Run(2, t => pet.Step(t, card)); Check(pet.Does == Stroll.Doing.Sit, "过一会儿接着坐着");
        Run(6, t => pet.Step(t, card)); Until(pet, Stroll.Doing.Sit);
        var many = Enumerable.Range(0, 7).Select(_ => { var a = pet.Touch(); pet.Step(0.2, card); return a; }).ToList(); double fled = pet.X; Run(1, t => pet.Step(t, card));
        Check(many.Take(6).All(a => a == Stroll.Answer.Happy) && many[6] == Stroll.Answer.Away && Math.Abs(pet.X - fled) > 40, "摸个没完：溜到另一头去，走得比平常快", $"{Math.Abs(pet.X - fled):0}");
        pet.Step(0.04, card); Until(pet, Stroll.Doing.Sit); for (int i = 0; i < 7; i++) pet.Touch();
        Check(pet.Does == Stroll.Doing.Walk && pet.Touch() == Stroll.Answer.Away && pet.Does == Stroll.Doing.Walk, "正溜着时再摸：叫不住");
        Until(pet, Stroll.Doing.Sit); pet.Touch(); pet.Touch();
        Until(pet, Stroll.Doing.Nap); Run(6, _ => { }); var soft = pet.Touch(); bool still = pet.Does == Stroll.Doing.Nap; pet.Touch();
        Check(soft == Stroll.Answer.Purr && still && pet.Touch() == Stroll.Answer.Wake && pet.Does == Stroll.Doing.Stretch, "睡着时摸：先哼一声接着睡，连摸几下才醒，醒了伸懒腰", $"{soft} {pet.Does}");

        // ---------------- 星星、纸飞机、阳光 ----------------
        var sky = new Twinkle(3, seed: 2); var lit = new List<int>(); var spots = new HashSet<string>();
        Run(60, t => { sky.Step(t, wide, high); lit.Add(sky.Stars.Count(s => s.Glow > 0.3)); foreach (var s in sky.Stars) { spots.Add($"{s.X:0.000} {s.Y:0.000}"); if (s.Glow is < 0 or > 1) bad++; } });
        Check(bad == 0 && lit.Min() >= 1 && lit.Average() > 3 && lit.Average() < sky.Stars.Count * 0.8, "有亮有暗，不会一齐亮、一齐灭", $"{lit.Min()} {lit.Average():0.0} / {sky.Stars.Count}");
        Check(spots.Count > sky.Stars.Count * 4, "每回换个地方亮");

        var flight = new Flight(seed: 8); int groups = 0, sizes = 0, single = 0; bool quiet = true, idle = false, lost = false; double turned = 0, thick = 0; var paces = new List<double>();
        var seen = new Dictionary<Glider, (double x, double y)>(); var pitch = new Dictionary<Glider, double>(); double step = 0;
        Run(500, t =>
        {
            flight.Step(t, wide, high);
            if (flight.Planes.Count > 0 && quiet) { groups++; sizes += flight.Planes.Count; if (flight.Planes.Count == 1) single++; }
            quiet = flight.Planes.Count == 0; idle |= quiet;
            foreach (var p in flight.Planes)
            {
                if (seen.TryGetValue(p, out var at) && p.X != at.x) { double far = Math.Sqrt((p.X - at.x) * (p.X - at.x) + (p.Y - at.y) * (p.Y - at.y)); step = Math.Max(step, far); paces.Add(far / t); }
                (seen[p], pitch[p]) = ((p.X, p.Y), Math.Max(pitch.GetValueOrDefault(p), p.Pitch));
                lost |= p.Y < 0 || p.Y > high + 40 || p.X < -Glider.Outside - 20 || p.X > wide + Glider.Outside + 20 || p.Trail.Any(d => d.Age is < 0 or > 1);
                thick = Math.Max(thick, p.Trail.Count());
            }
        });
        Check(groups > 15 && idle && !lost && sizes > groups * 1.7 && single > 0 && single < groups / 2, "隔一会儿来一拨，多半两三架，偶尔单飞；不飞出页面上下", $"{groups} 拨 {sizes} 架，单飞 {single}");
        turned = pitch.Values.Count(v => v > 300) / (double)pitch.Count;
        Check(turned is > 0.15 and < 0.7 && paces.Average() is > 140 and < 230 && step < 12, "有的打个圈，有的直接飞过去；飞得利落，一步一步接得上", $"{turned:0.00} {paces.Average():0} {step:0.0}");
        Check(thick is > 8 and < 60, "身后留着一段线", $"{thick}");
        var small = new Flight(seed: 3); double top_ = 999;
        Run(400, t => { small.Step(t, 640, 330); foreach (var p in small.Planes) top_ = Math.Min(top_, p.Y); });
        Check(top_ > 0, "页面矮的时候不打圈，不冲出上沿", $"{top_:0}");

        var sun = new Sunbeams(seed: 9); double steady = 1, both = 0, all_ = 0; bool out_ = false; var second = new List<double>();
        Run(300, t => { sun.Step(t, wide, high); steady = Math.Min(steady, sun.Beams[0].Glow); second.Add(sun.Beams[1].Glow); all_ += t; if (sun.Beams[1].Glow > 0.5) both += t; out_ |= sun.Motes.Any(m => m.Glow is < 0 or > 1.01 || m.Y < -12 || m.Y > high + 8); });
        Check(sun.Beams.Count == 2 && steady == 1 && second.Min() == 0 && second.Max() == 1 && both / all_ is > 0.25 and < 0.8 && !out_, "一束一直一样亮，第二束时有时无；浮尘在页面里", $"{both / all_:0.00} {sun.Motes.Count}");
        Check(second.Zip(second.Skip(1)).All(p => Math.Abs(p.Second - p.First) < 0.02) && Sunbeams.Across(0) == 1 && Sunbeams.Across(0.2) == 1 && Sunbeams.Across(1) == 0 && Sunbeams.Across(0.6) is > 0.2 and < 0.8, "来去都是慢慢的；一束里头一样匀，边上化开");
        Check(sun.Motes.Max(m => m.Glow) > sun.Motes.Min(m => m.Glow) * 2, "飘进光里的才亮");

        // ---------------- 烟、z、小心 ----------------
        var smoke = new Wisps(seed: 1); double peak = 0, widest = 0, faint = 1; int crowd = 0; double due = 0;
        Run(40, t => { if ((due -= t) <= 0) { due = 0.5; smoke.Add(Wisps.Smoke, 0, 90, 0); } smoke.Step(t); foreach (var w in smoke.All) { peak = Math.Min(peak, w.Y); widest = Math.Max(widest, w.Size); if (w.Y < peak * 0.95) faint = Math.Min(faint, w.Opacity); bad += w.Opacity is < 0 or > 1 ? 1 : 0; } crowd = Math.Max(crowd, smoke.All.Count); });
        Check(bad == 0 && peak < -42 && widest > 12 && faint < 0.1 && crowd is > 5 and < 20, "烟升得高、越升越大，到顶上淡没了", $"升 {-peak:0} 大 {widest:0} 淡 {faint:0.00} 同时 {crowd}");
        Run(8, smoke.Step); Check(smoke.All.Count == 0, "不冒了：散干净");
        PatPathTests();

        // ---------------- 内容包里怎么写 ----------------
        const string panel = "\"id\": \"p\", \"kind\": \"panel\", \"name\": \"会动\", \"fill\": \"#FFFFFF\", \"edge\": \"#AACCEE\"";
        LookPack Read(string live, params string[] files) => LookPacks.Read("{ \"id\": \"demo\", \"looks\": [ { " + panel + ", " + live + " } ] }", World(files));
        var all = Read("\"live\": { \"stars\": [\"art/a.svg\"], \"flyer\": \"art/b.png\", \"light\": \"#FFE8A0\", \"waves\": [\"art/a.svg\"], \"boat\": \"art/b.png\", \"glow\": \"art/a.svg\", \"trim\": [\"art/a.svg\"], \"pile\": \"snow\", \"high\": 99, \"smoke\": { \"x\": 90, \"y\": -3, \"color\": \"#DDDDDD\" }, \"walker\": { \"sit\": [\"art/a.svg\"] } }", "art/a.svg", "art/b.png");
        Check(all.Looks.Count == 1 && all.Looks[0].Dress!.Live is { Pile: PileKind.Snow, PileHigh: 26, Flyer: "art/b.png", Light: not null, Smoke: { X: 90, Y: 0 }, Walker: { Walk.Length: 0, Sit.Length: 1, Pet.Length: 0 } } && all.Problems.Count == 1 && all.Problems[0].Contains("26"), "会动的每一样都读得进，太厚的收到上限、说一声", string.Join("；", all.Problems));
        Check(Read("\"fall\": [\"art/a.svg\"]", "art/a.svg").Looks[0].Dress is { Live: null, Fall.Length: 1 }, "只写 fall 也行");
        foreach (var (live, word, what) in new[]
        {
            ("\"live\": []", "大括号", "live 写成了方括号"), ("\"live\": { \"walker\": { \"walk\": [\"art/a.svg\"] } }", "sit", "走来走去的没有坐着的图"), ("\"live\": { \"pile\": \"sand\" }", "无法识别", "堆法没有"),
            ("\"live\": { \"light\": \"黄\" }", "#RRGGBB", "光的颜色写错"), ("\"live\": { \"smoke\": 5 }", "smoke", "烟写错了"), ("\"live\": { \"waves\": [\"art/b.png\"] }", "要是", "浪要接起来，只收 svg"), ("\"live\": { \"stars\": [\"art/no.svg\"] }", "没找到", "图不在"),
        })
            Check(Read(live, "art/a.svg", "art/b.png") is { Looks.Count: 0 } p && p.Problems.Any(x => x.Contains(word)), what + "：这一件不要了，说清楚为什么");
        var pats = LookPacks.Read("{ \"id\": \"demo\", \"looks\": [ { \"id\": \"a\", \"kind\": \"pat\", \"name\": \"落\", \"move\": \"burst\", \"art\": [{ \"file\": \"art/a.svg\" }] }, { \"id\": \"b\", \"kind\": \"pat\", \"name\": \"飘\", \"art\": [{ \"file\": \"art/a.svg\" }] }, { \"id\": \"c\", \"kind\": \"pat\", \"name\": \"错\", \"move\": \"spin\", \"art\": [{ \"file\": \"art/a.svg\" }] } ] }", World("art/a.svg"));
        Check(pats.Looks.Count == 2 && pats.Looks[0].Bursts && !pats.Looks[1].Bursts && pats.Problems.Single().Contains("spin"), "摸头特效：写 burst 喷出来再落下，不写往上飘，写错的不要");
        var signed = LookPacks.Read("{ \"id\": \"demo\", \"looks\": [ { \"id\": \"a\", \"kind\": \"pat\", \"name\": \"配\", \"size\": 9, \"word\": \"#FFF2B0\", \"sign\": \"art/b.png\", \"art\": [{ \"file\": \"art/a.svg\" }] }, { \"id\": \"b\", \"kind\": \"pat\", \"name\": \"素\", \"art\": [{ \"file\": \"art/a.svg\" }] }, { \"id\": \"c\", \"kind\": \"pat\", \"name\": \"错\", \"word\": \"粉\", \"art\": [{ \"file\": \"art/a.svg\" }] } ] }", World("art/a.svg", "art/b.png"));
        Check(signed.Looks.Count == 2 && signed.Looks[0] is { Size: 1.5, Sign: "art/b.png", Word: { } ink } && LookColor.Contrast(ink, LookColor.White) >= LookColor.ReadsWell && signed.Looks[1] is { Size: 1, Sign: "art/a.svg", Word: null } && signed.Problems.Count == 3 && signed.Problems[2].Contains("#RRGGBB"),
            "摸头那行字：前头的图、颜色跟着特效；没写用头一种图案、照旧粉色；太大收住、太淡调深都说一声", string.Join("；", signed.Problems));
        Check(OurPack().Looks.Where(l => l.Kind == LookKind.Pat).All(l => l.Word != null), "自带的摸头特效每件都配了字的颜色");
        var ours = OurPack().Looks.Where(l => l.Kind == LookKind.Panel).ToList();
        Check(ours.All(l => l.Dress is { } d && (d.Live != null || d.Fall.Length > 0)) && ours.All(l => l.Dress!.Fall.Length == 0 || l.Dress.Tile == null), "自带的皮肤每款都会动；会飘的底上不再铺静止的花纹", string.Join(" ", ours.Where(l => l.Dress!.Fall.Length > 0 && l.Dress.Tile != null).Select(l => l.Name)));
    }

    /// <summary>摸头特效一颗怎么走：往上飘的散开着升，喷出来的先冲上去再落下来。</summary>
    private static void PatPathTests()
    {
        var roll = new Random(5);
        var up = Enumerable.Range(0, 200).Select(i => (side: i % 3 - 1, path: PatPath.Rise(i % 3 - 1, roll))).ToList();
        Check(up.All(p => p.path.Spots[0] is { X: 0, Y: 0, At: 0 } && p.path.Spots[^1] is { At: 1, Opacity: 0 } && p.path.Spots[^1].Y < -40 && p.path.Seconds is > 1 and < 2.2), "往上飘的：从冒出来的地方起，升上去，没了才停", $"{up.Max(p => p.path.Spots[^1].Y):0}");
        double End(int side) => up.Where(p => p.side == side).Average(p => p.path.Spots[^1].X);
        Check(End(-1) < -25 && End(1) > 25 && Math.Abs(End(0)) < 15, "左边的往左散，右边的往右散", $"{End(-1):0} {End(0):0} {End(1):0}");
        double Bend(PatPath.Path p) => p.Spots.Max(s => Math.Abs(s.X - p.Spots[^1].X * s.Y / p.Spots[^1].Y));
        Check(up.Average(p => Bend(p.path)) > 5 && up.All(p => p.path.Spots.Max(s => s.Turn) - p.path.Spots.Min(s => s.Turn) > 8), "摇着升、带着转，不是直上直下", $"{up.Average(p => Bend(p.path)):0.0}");
        var full = up.Select(p => p.path.Spots.Max(s => s.Opacity)).ToList();
        Check(full.Min() is >= 0.6 and < 0.68 && full.Max() > 0.95 && up.All(p => p.path.Spots.All(s => s.Opacity is >= 0 and <= 1)), "刚冒出来就有浓有淡", $"{full.Min():0.00}～{full.Max():0.00}");

        var shot = Enumerable.Range(0, 200).Select(i => (side: i % 2 * 2 - 1, path: PatPath.Burst(i % 2 * 2 - 1, roll))).ToList();
        var tops = shot.Select(p => p.path.Spots.Min(s => s.Y)).ToList(); var when = shot.Select(p => p.path.Spots.MinBy(s => s.Y).At * p.path.Seconds).ToList();
        Check(tops.All(y => y is < -25 and > -190) && tops.Min() < tops.Max() - 50 && when.All(t => t is > 0.15 and < 0.8), "喷出来的：一下冲上去，有高有低", $"{tops.Min():0}～{tops.Max():0}，{when.Min():0.00}～{when.Max():0.00} 秒到顶");
        Check(shot.All(p => p.path.Spots.All(s => s.X * p.side >= 0) && p.path.Spots[^1].Y > p.path.Spots.Min(s => s.Y) + 60 && p.path.Spots[^1].Opacity == 0), "各往自己那一边，再落下来，边落边淡");
        Check(shot.All(p => { var x = p.path.Spots.Select(s => s.X * p.side).ToList(); return x.Zip(x.Skip(1)).All(z => z.Second >= z.First); }), "落的时候不左右飘");
    }
}
