#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Features.Abilities;
using LolisChat.Features.Companion;
using LolisChat.Kernel;
using LolisChat.Kernel.Settings;

/// <summary>到点提醒的送达（计划五返工清单 P1-01 ~ P2-04）：两份存档的交接、真画出来才算、占用后接回来、取消、六十秒补交、番茄钟过期、同时到点。</summary>
internal static partial class Program
{
    private static void NudgeDeskTests()
    {
        Console.WriteLine("[到点提醒·送达] 存不上、画不出、读不到、取消、同时到点：不丢、不重");
        // 各用各的临时文件夹，互不相干；「存不进去」要真的等重试，一起跑省时间
        Parallel.Invoke(HandOverTests, BubbleReceiptTests, LateReadTests, CancelTests, SixtySecondTests, FocusExpiryTests, ManyDueTests);
    }

    /// <summary>两次重启都不再出现（P1-01 的收尾，好几处共用）。</summary>
    private static bool QuietAfterRestarts(NudgeRig rig)
    {
        int b = rig.Bubbles.Count, c = rig.Cards.Count;
        for (int i = 0; i < 2; i++) { rig.Restart(); rig.Run(30); }
        return rig.Bubbles.Count == b && rig.Cards.Count == c && rig.DiskNudges.Count == 0 && rig.DiskReminders.Count == 0;
    }

    // ---------------- P1-01 ----------------

    private static void HandOverTests()
    {
        // 待送达列表存不进去；他不在
        using (var rig = new NudgeRig())
        {
            rig.Set("泡面"); rig.Seen = false;
            rig.Skip(58);
            using (NudgeRig.Lock(rig.NudgesPath)) rig.Run(9);
            Check(rig.DiskReminders.Single().Note == "泡面" && rig.Logged("nudges.json 存不进去"), "P1-01 待送达列表存不进去：原提醒留在盘上，日志写明是哪个文件");
            rig.Kill(); rig.Run(10);   // 这时候断电：待送达那份从没写进去过
            rig.Seen = true; rig.Run(20);
            Check(rig.Cards.SequenceEqual(new[] { "时间到啦：泡面" }) && rig.SeenBubbles == 0 && QuietAfterRestarts(rig), "P1-01 …断电重开，他回来后只补一次，再开两次都没有");
        }
        using (var rig = new NudgeRig())
        {
            rig.Set("泡面"); rig.Seen = false;
            rig.Skip(58);
            using (NudgeRig.Lock(rig.NudgesPath)) rig.Run(9);
            rig.Run(70);
            Check(rig.DiskReminders.Count == 0 && rig.DiskNudges.Count == 1, "P1-01 …不断电，过一会儿能存了：自己补存上，再划掉原提醒");
            rig.Seen = true; rig.Run(10);
            Check(rig.Cards.Count == 1 && QuietAfterRestarts(rig), "P1-01 …他回来后只补一张卡片，再开两次都没有");
        }
        // 原提醒划掉了却没存进去
        using (var rig = new NudgeRig())
        {
            rig.Set("关火"); rig.Seen = false;
            rig.Skip(58);
            using (NudgeRig.Lock(rig.RemindersPath)) rig.Run(9);
            Check(rig.DiskReminders.Count == 1 && rig.DiskNudges.Count == 1 && rig.Book.Items.Count == 0 && rig.Logged("reminders.json 存不进去"), "P1-01 原提醒没划掉（盘上两边都有）：日志写明");
            rig.Kill(); rig.Run(10);
            Check(rig.DiskReminders.Count == 0 && rig.DiskNudges.Count == 1, "P1-01 …重开又交一次：认得出是同一条，只留一份");
            rig.Seen = true; rig.Run(10);
            Check(rig.Cards.Count == 1 && rig.SeenBubbles == 0 && QuietAfterRestarts(rig), "P1-01 …他回来后只补一次，再开两次都没有");
        }
        // 同上，但断电之前他已经看到气泡了
        using (var rig = new NudgeRig())
        {
            rig.Set("关火");
            rig.Skip(58);
            using (NudgeRig.Lock(rig.RemindersPath)) rig.Run(9);
            Check(rig.Bubbles.Count == 1 && rig.DiskNudges.Count == 0 && rig.DiskReminders.Count == 1, "P1-01 他看到气泡了，原提醒却没划掉");
            rig.Kill(); rig.Run(20);
            Check(rig.Bubbles.Count == 1 && rig.Cards.Count == 0 && QuietAfterRestarts(rig), "P1-01 …重开：记着送到过，不再说");
        }
        // 两次存盘之间断电
        using (var rig = new NudgeRig())
        {
            var r = rig.Set("收衣服"); rig.Seen = false; rig.Clock.Advance(TimeSpan.FromSeconds(61));
            rig.Desk.Due(new NudgeCall { Key = NudgeRig.Key(r.Id), Source = "提醒", Tag = "timer", At = r.Due, Text = "时间到啦：收衣服" });
            rig.Kill(); rig.Run(10); rig.Seen = true; rig.Run(10);
            Check(rig.Cards.Count == 1 && rig.Bubbles.Count == 0 && QuietAfterRestarts(rig), "P1-01 交出去、还没划掉时断电：重开后只补一次，再开两次都没有");
        }
        // 气泡 / 卡片他看到了，销账没存进去
        foreach (bool card in new[] { false, true })
            using (var rig = new NudgeRig())
            {
                rig.Set("浇花"); rig.Seen = !card; rig.Run(card ? 65 : 59);
                rig.Run(1);
                if (!card) while (rig.Bubbles.Count == 0) rig.Run(1);
                using (NudgeRig.Lock(rig.NudgesPath)) { rig.Seen = true; rig.Run(8); }
                string what = card ? "卡片" : "气泡";
                Check(rig.Bubbles.Count + rig.Cards.Count == (card ? 2 : 1) && rig.Desk.Pending.Count == 0 && rig.DiskNudges.Count == 1, $"P1-01 {what}他看到了、销账没存进去：内存里销了，盘上还在");
                int before = rig.Cards.Count;
                rig.Kill(); rig.Run(10);
                Check(rig.Cards.Count == before + 1 && QuietAfterRestarts(rig), $"P1-01 …这时断电：重开后会再补一张卡片（宁可多一次，不会丢），之后再开两次都没有");
            }
        using (var rig = new NudgeRig())
        {
            rig.Set("浇花"); while (rig.Bubbles.Count == 0) rig.Run(1);
            using (NudgeRig.Lock(rig.NudgesPath)) rig.Run(6);
            rig.Run(40);
            Check(rig.DiskNudges.Count == 0 && rig.Bubbles.Count == 1 && rig.Cards.Count == 0 && QuietAfterRestarts(rig), "P1-01 …不断电：过一会儿自己补存上，不多说");
        }
    }

    // ---------------- P1-02 ----------------

    private static void BubbleReceiptTests()
    {
        foreach (var how in new[] { NudgeRig.Draw.Throw, NudgeRig.Draw.Fail })
            using (var rig = new NudgeRig { Drawing = how })
            {
                rig.Set("开会"); rig.Run(75);
                Check(rig.Bubbles.Count == 0 && rig.Cards.SequenceEqual(new[] { "时间到啦：开会" }) && QuietAfterRestarts(rig), $"P1-02 气泡{(how == NudgeRig.Draw.Throw ? "抛错" : "没画成")}：用卡片补一次，不重复");
            }
        // 思考收尾慢了几秒
        using (var rig = new NudgeRig { Drawing = NudgeRig.Draw.Hold })
        {
            rig.Set("开会"); rig.Run(68);
            Check(rig.Held.Count == 1 && rig.DiskNudges.Count == 1 && rig.Cards.Count == 0, "P1-02 交给 VPet 了、气泡还没画：盘上的记录还在，也不急着出卡片");
            Check(rig.Show(rig.Held[0].text, rig.Held[0].receipt), "P1-02 …过几秒画出来了：照画"); rig.Run(6);
            Check(rig.DiskNudges.Count == 0 && rig.Cards.Count == 0 && QuietAfterRestarts(rig), "P1-02 …画出来以后才销账，不补卡片");
        }
        // 一直没画
        using (var rig = new NudgeRig { Drawing = NudgeRig.Draw.Hold })
        {
            rig.Set("开会"); rig.Run(90);
            Check(rig.Cards.Count == 1 && rig.Logged("气泡一直没冒出来"), "P1-02 收尾回调一直没来：等 15 秒改用卡片");
            Check(!rig.Show(rig.Held[0].text, rig.Held[0].receipt) && rig.Bubbles.Count == 0 && QuietAfterRestarts(rig), "P1-02 …这时回调才来：不再画气泡");
        }
        // 发起时看得见，画的时候 / 刚画完已经全屏
        foreach (bool after in new[] { false, true })
            using (var rig = new NudgeRig { Drawing = NudgeRig.Draw.Hold })
            {
                rig.Set("开会"); while (rig.Held.Count == 0) rig.Run(1);
                rig.Seen = after; rig.Show(rig.Held[0].text, rig.Held[0].receipt); rig.Seen = false; rig.Run(30);
                Check(rig.Bubbles.Count == 1 && rig.Cards.Count == 0 && rig.DiskNudges.Single().ForCard, $"P1-02 发起时看得见，{(after ? "刚画完" : "画的时候")}已经全屏：不算送到");
                rig.Seen = true; rig.Run(6);
                Check(rig.Cards.Count == 1 && QuietAfterRestarts(rig), "P1-02 …退出全屏后补一张卡片");
            }
        using (var rig = new NudgeRig())
        {
            rig.Set("开会"); rig.Run(120);
            Check(rig.Bubbles.Count == 1 && rig.Cards.Count == 0 && QuietAfterRestarts(rig), "P1-02 全程看得见、画成了：只有一个气泡，没有卡片");
        }
        using (var rig = new NudgeRig { CardWorks = false, Seen = false })
        {
            rig.Set("开会"); rig.Run(70); rig.Seen = true; rig.Run(10);
            Check(rig.DiskNudges.Count == 1, "P1-02 卡片没画出来：记录还在");
            rig.CardWorks = true; rig.Run(4);
            Check(rig.Cards.Count == 1 && QuietAfterRestarts(rig), "P1-02 …能画了再补，一次");
        }
    }

    // ---------------- P1-03 ----------------

    private static void LateReadTests()
    {
        using var rig = new NudgeRig(open: false);
        var old = new NudgeState { Items = { new Nudge { Key = "timer:7", At = NudgeRig.T0.AddMinutes(-30), Text = "旧一" }, new Nudge { Key = "timer:8", At = NudgeRig.T0.AddMinutes(-20), Text = "旧二", ForCard = true } } };
        File.WriteAllText(rig.NudgesPath, JsonSerializer.Serialize(old, KernelJson.Settings));
        using (NudgeRig.Lock(rig.NudgesPath, read: true))
        {
            rig.Open();
            rig.Busy = true;   // 新的这条正在等气泡
            var (r, _) = rig.Book.Add(rig.Clock.Now.AddSeconds(60), "新的");
            rig.Skip(59); rig.Run(6);
            Check(r != null && rig.Cards.Count == 0 && rig.DiskReminders.Count == 1 && rig.Logged("nudges.json 暂时读不到"), "P1-03 启动时读不到待送达列表：不拿空的盖掉，新到点的先留着原提醒");
        }
        rig.Run(4);
        Check(rig.Cards.SequenceEqual(new[] { "旧一", "旧二" }) && rig.Desk.Pending.Single().Text == "时间到啦：新的", "P1-03 读得到了：两条旧的不用重启就补上，正在等气泡的那条不混进卡片");
        rig.Run(70); rig.Busy = false; rig.Run(10);
        Check(rig.Cards.Count == 2 && rig.Bubbles.Select(b => b.text).SequenceEqual(new[] { "时间到啦：新的" }) && QuietAfterRestarts(rig), "P1-03 …新的那条照常冒气泡，只一次；再开两次都没有");

        // 读不到的时候取消的，接回来也不响
        using var rig2 = new NudgeRig(open: false);
        File.WriteAllText(rig2.NudgesPath, JsonSerializer.Serialize(old, KernelJson.Settings));
        using (NudgeRig.Lock(rig2.NudgesPath, read: true)) { rig2.Open(); Check(!rig2.Desk.Withdraw("timer:7"), "P1-03 读不到的时候取消：不报成功"); }
        rig2.Run(6);
        Check(rig2.Cards.SequenceEqual(new[] { "旧二" }) && QuietAfterRestarts(rig2), "P1-03 …读到以后那条也不再补");
    }

    // ---------------- P2-01 ----------------

    private static void CancelTests()
    {
        // 心跳已经拿到「到点的两条」，正要交第一条时，他取消第二条
        using (var rig = new NudgeRig())
        {
            rig.Set("喝水"); var second = rig.Set("喝水");
            Task<bool>? cancel = null;
            rig.BeforeHandOver = r => { if (cancel != null) return; cancel = Task.Run(() => rig.Cancel(second.Id)); Thread.Sleep(80); };
            rig.Run(61);
            bool ok = cancel!.Result;
            rig.Run(40);
            Check(rig.Bubbles.Count + rig.Cards.Count == (ok ? 1 : 2) && QuietAfterRestarts(rig), $"P2-01 心跳拿到名单以后才取消（返回{(ok ? "成功" : "没成")}）：成功的不响、没卡片、重开不复活，同名的另一条照响");
        }
        using (var rig = new NudgeRig())
        {
            var a = rig.Set("喝水"); rig.Set("喝水", 65);
            Check(rig.Cancel(a.Id) && !rig.Cancel(a.Id) && rig.Book.Items.Single().Id != a.Id && rig.DiskReminders.Count == 1, "P2-01 两条同名：按编号只取消一条");
            rig.Run(90);
            Check(rig.Bubbles.Count == 1 && QuietAfterRestarts(rig), "P2-01 …另一条照常响");
        }
        // 取消没存进去
        using (var rig = new NudgeRig())
        {
            var a = rig.Set("吃药");
            using (NudgeRig.Lock(rig.RemindersPath)) Check(!rig.Cancel(a.Id) && rig.Book.Items.Single().Id == a.Id && rig.DiskReminders.Single().Id == a.Id, "P2-01 取消没存进去：不报成功，界面和盘上都还有");
            rig.Kill();
            Check(rig.Book.Items.Single().Id == a.Id, "P2-01 …重开以后也还有，前后一致"); rig.Run(75);
            Check(rig.Bubbles.Count == 1 && QuietAfterRestarts(rig), "P2-01 …到点照响一次");
        }
        // 到点了、在等空档（他在聊天）时取消；已经冒出来了再取消
        using (var rig = new NudgeRig { Busy = true })
        {
            var a = rig.Set("吃药");
            rig.Skip(58); using (NudgeRig.Lock(rig.RemindersPath)) rig.Run(6);   // 原提醒没划掉，两边都在
            rig.Kill(); rig.Clock.Set(a.Due.AddSeconds(5)); rig.Run(2);
            Check(!rig.Cancel(a.Id) || rig.Desk.Pending.Count == 0, "P2-01 已经交出去的：取消成功就两边都没有");
        }
        using (var rig = new NudgeRig { Drawing = NudgeRig.Draw.Hold })
        {
            var a = rig.Set("吃药"); while (rig.Held.Count == 0) rig.Run(1);
            Check(rig.Desk.Withdraw(NudgeRig.Key(a.Id)) && !rig.Show(rig.Held[0].text, rig.Held[0].receipt) && rig.Bubbles.Count == 0, "P2-01 气泡画之前取消：不画");
        }
        using (var rig = new NudgeRig())
        {
            var a = rig.Set("吃药"); while (rig.Bubbles.Count == 0) rig.Run(1);
            Check(!rig.Desk.Withdraw(NudgeRig.Key(a.Id)), "P2-01 已经冒出来了：不报取消成功");
        }
    }

    // ---------------- P2-02 ----------------

    private static void SixtySecondTests()
    {
        foreach (bool seen in new[] { true, false })
            using (var rig = new NudgeRig { Seen = seen })
            {
                rig.Set("泡面");
                rig.Clock.Advance(TimeSpan.FromSeconds(60)); rig.Beat();
                var gate = rig.PauseBeforeCompose();
                rig.Step(); rig.Run(64);
                Check(rig.Bubbles.Count == 0 && rig.Logged("不等了"), "P2-02 挑中了、还没开始想，拖过 60 秒：又交了一次");
                rig.Paused = false; gate.SetResult(); rig.Run(20);
                Check(rig.Bubbles.Count == 1 && rig.Queued == 0, $"P2-02 …放行以后只说一次，队里不剩（{(seen ? "看得见" : "全屏")}）");
                rig.Seen = true; rig.Run(20);
                Check(rig.Cards.Count == (seen ? 0 : 1) && rig.Bubbles.Count == 1 && QuietAfterRestarts(rig), seen ? "P2-02 …看得见：没有卡片" : "P2-02 …全屏：退出后只补一张");
            }
        using (var rig = new NudgeRig { Busy = true })
        {
            var r = rig.Set("泡面"); rig.Run(115);
            Check(rig.Bubbles.Count == 0, "P2-02 他一直在聊天：先让着");
            rig.Run(15);
            double waited = (rig.Bubbles.Single().at - r.Due).TotalSeconds;
            Check(waited is >= 60 and <= 66 && QuietAfterRestarts(rig), "P2-02 …让满 60 秒就说，只说一次");
        }
    }

    // ---------------- P2-03 ----------------

    private static void FocusExpiryTests()
    {
        // 关机期间过点：开着计时关掉 VPet，过一阵再开
        (NudgeRig rig, string card) Off(Action<NudgeRig> start, double minutesLater, bool seen = true)
        {
            var rig = new NudgeRig();
            start(rig); rig.Restart(); rig.Clock.Advance(TimeSpan.FromMinutes(minutesLater)); rig.Seen = seen; rig.Kill(); rig.Run(20);
            return (rig, string.Join("|", rig.Cards.Concat(rig.Bubbles.Select(b => "气泡：" + b.text))));
        }
        var (a, sa) = Off(r => r.Focus.StartSingle(45), 45 + 29.9);
        Check(sa == "时间到啦，专心了 45 分钟，辛苦啦，歇会儿吧。" && a.Focus.State.Phase == FocusPhase.None && QuietAfterRestarts(a), "P2-03 单次迟到 30 分钟：补一张卡片");
        var (b, sb) = Off(r => r.Focus.StartSingle(45), 45 + 31);
        Check(sb == "45 分钟的专心计时已经结束，当时没能提醒你。" && !b.Focus.State.Running && QuietAfterRestarts(b), "P2-03 单次迟到 31 分钟：也补一张，写明没叫成");
        var (c, sc) = Off(r => r.Focus.StartPomodoro(r.FocusCfg), 25 + 6);
        Check(sc == "番茄钟第 1 轮专心已经结束，当时没能提醒你，计时停在这里：一共专心 1 轮、25 分钟。" && !c.Focus.State.Running && QuietAfterRestarts(c), "P2-03 番茄钟错过整个休息：只补一张总结，不自动重开");
        void ToRest(NudgeRig r) { r.Focus.StartPomodoro(r.FocusCfg); r.Skip(25 * 60); r.Run(20); r.Bubbles.Clear(); }
        var (d, sd) = Off(ToRest, 5 + 26);
        Check(sd == "番茄钟第 1 轮后的休息已经结束，当时没能提醒你，计时停在这里：一共专心 1 轮、25 分钟。" && !d.Focus.State.Running && QuietAfterRestarts(d), "P2-03 番茄钟错过整个专心段：只补一张总结");
        var (e, se) = Off(r => r.Focus.StartPomodoro(r.FocusCfg), 300, seen: false);
        bool held = se.Length == 0;
        e.Restart(); e.Run(20); e.Seen = true; e.Run(6);
        Check(held && e.Cards.Count == 1 && QuietAfterRestarts(e), "P2-03 开起来时在全屏：先不弹，中间又重启过，退出全屏后补一张");
        var (f, sf) = Off(r => { r.Focus.StartSingle(45); r.Focus.Stop(() => r.Desk.Withdraw("focus")); }, 300);
        Check(sf.Length == 0, "P2-03 自己停掉的：不补");
        // 待送达存不进去：番茄钟这边先不存「已经切了」，断电重开还能补
        using (var rig = new NudgeRig())
        {
            rig.Focus.StartSingle(5); rig.Seen = false;
            rig.Skip(5 * 60 - 2); using (NudgeRig.Lock(rig.NudgesPath)) rig.Run(8);
            rig.Kill(); rig.Run(10); rig.Seen = true; rig.Run(20);
            Check(rig.Cards.Count == 1 && rig.SeenBubbles == 0 && QuietAfterRestarts(rig), "P2-03 到点时待送达没存进去、断电：重开后补一次");
        }
        // 启动时读不到 focus.json
        using (var rig = new NudgeRig())
        {
            rig.Focus.StartSingle(5); rig.Focus.Close();
            using (NudgeRig.Lock(rig.FocusPath, read: true)) { rig.Kill(); rig.Run(4); }
            rig.Run(4);
            Check(rig.Focus.State.Phase == FocusPhase.Single, "P2-03 启动时读不到计时、后来读到了：接着走");
        }
        foreach (var r in new[] { a, b, c, d, e, f }) r.Dispose();
    }

    // ---------------- P2-04 ----------------

    private static void ManyDueTests()
    {
        using var rig = new NudgeRig();
        var late = new TaskCompletionSource<(string, string?)?>();
        rig.Write = (_, _) => late.Task;   // 五句都一直没写好，也不理会取消
        var due = Enumerable.Range(1, 5).Select(i => rig.Set("事" + i)).ToList();
        rig.Skip(30); rig.Run(30 + 9);
        Check(rig.Bubbles.Count == 1 && (rig.Bubbles[0].at - due[0].Due).TotalSeconds is >= 8 and <= 10, "P2-04 第一条：过了原定时间 8 秒就说现成的");
        rig.Run(20);
        late.SetResult(("迟到的话", null));
        rig.Run(40);
        Check(rig.Bubbles.Select(b => b.text).SequenceEqual(due.Select(r => "时间到啦：" + r.Note)) && rig.Cards.Count == 0, "P2-04 五条都说了，一条不漏、不重，迟到的那句没说");
        var gaps = rig.Bubbles.Zip(rig.Bubbles.Skip(1), (x, y) => (y.at - x.at).TotalSeconds).ToList();
        Check(gaps.All(g => g is >= 6 and <= 9), "P2-04 后面的不再各等 8 秒，只隔着看完上一条的几秒（" + string.Join("、", gaps) + "）");
        var lines = rig.Log.Where(l => l.Contains("插上话")).ToList();
        Check(lines.Count == 5 && lines.All(l => l.Contains("到点 21:01:00") && l.Contains("现成的")) && lines[4].Contains("话好 21:01:08"), "P2-04 每条都记下到点、排到、插上话、话好、气泡：" + lines[4]);
        Check(QuietAfterRestarts(rig), "P2-04 再开两次都没有");

        // 想好了就用她的；排在后面的也不丢
        using var rig2 = new NudgeRig { Write = (r, _) => Task.FromResult<(string, string?)?>(("她写的" + r.Note, "招手")) };
        rig2.Set("一"); rig2.Set("二"); rig2.Run(90);
        Check(rig2.Bubbles.Select(b => b.text).SequenceEqual(new[] { "她写的一", "她写的二" }) && (rig2.Bubbles[0].at - NudgeRig.T0).TotalSeconds <= 63, "P2-04 提前想好的：到点就说她写的，排在后面的也用她写的");
    }
}
