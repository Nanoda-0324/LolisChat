using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using LinePutScript;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;
using Going = VPet_Simulator.Core.Main.WorkingState;
using Job = VPet_Simulator.Core.GraphHelper.Work;

/// <summary>日程套餐台架里的一段：她的日程到点去做、忙着就等、没套餐来问、VPet 自己的日程表开着就停；还有 mod\pet 里那两样玩耍。
    /// 分两半一起跑：asks = 要问他的那一半。</summary>
internal static partial class Program
{
    private static async Task<System.Collections.Generic.List<Job>> OwnPlays()
    {
        string repo = Path.GetDirectoryName(typeof(Program).Assembly.Location);
        while (!File.Exists(Path.Combine(repo, "LolisChat.csproj"))) repo = Path.GetDirectoryName(repo);
        var own = new GraphCore.Config(new LpsDocument(File.ReadAllText(Path.Combine(repo, "mod", "pet", "vup.lps")))).Works;
        await Ui(() => { _main.Core.Graph.GraphConfig.Works.AddRange(own); _main.Core.Save.Exp = 1000000; });
        return own;
    }

    private static async Task Timetabled(object mod, object care, Action<bool, string, string> ok, Func<string, string> log, Func<string> doing, Func<Window> card, Func<string> words, Func<double, Task> free, Func<string, Task> press, bool asks)
    {
        // 两样玩耍：用 VPet 自己的读法读、自己的算法查超不超模
        var own = await OwnPlays();
        ok(own.Count == 2 && own.All(w => w.Type == Job.WorkType.Play && !w.IsOverLoad() && !w.Double(5).IsOverLoad()), "两样玩耍：VPet 读得出来，不超模，加倍也不超", string.Join("｜", own.Select(w => w.Name + w.IsOverLoad())));
        ok(own.All(w => w.Feeling < 0 && w.StrengthFood > 0 && w.StrengthDrink > 0 && w.Graph is "studypaint" or "studytwo"), "…涨心情，也会饿会渴", null);
        foreach (var w in own) w.Graph = "study";   // 台架的假动画只有这一套

        Set(care, "Enabled", false);   // 只看日程
        async Task<string> Plan(string line) => await Command(mod, "日程 " + line);
        async Task Clear() { while ((await Plan("")).Contains("1. ")) await Plan("删 1"); }
        string Heard() { lock (Bodies) return Bodies.Count == 0 ? "" : string.Join("\n", System.Text.Json.Nodes.JsonNode.Parse(Bodies[^1])["messages"].AsArray().Select(m => (string)m["content"])); }
        DateTime Now() => (DateTime)Get(mod, "Now");
        // 从现在起第 n 分钟的钟点；离零点太近就先挪过去
        string In(int minutes) => Now().AddMinutes(minutes).ToString("HH:mm");
        async Task Day() { await free(0); if (Now().Hour < 9 || Now().Hour >= 20) Forward((Now().Date.AddDays(Now().Hour >= 20 ? 1 : 0).AddHours(10) - Now()).TotalSeconds); await free(5); }

        if (!asks)
        {
            await Day();
            ok((await Plan("加 25:00 虚构散步")).Contains("时间写成") && (await Plan("加 15:00 没有的活")).Contains("没有"), "日程：写错的加不上", null);
            string added = await Plan("加 " + In(20) + " 随手画画");
            ok(added.Contains("随手画画（只在今天）：还没到"), "加一条：看得到", added);
            await SayAs(mod, "在吗");
            ok(Heard().Contains("今天给你排好的：") && Heard().Contains("随手画画"), "她知道今天排了什么", Tail(Heard()));
            // 离它还有 20 分钟：来不及干完的不挑（那几件都要 30 分钟以上）
            string early = await Command(mod, "挑活");
            ok(doing() == "Nomal", "离日程上的下一件太近：她自己不另找事做", early + doing());
            Forward(21 * 60);
            ok(await Till(() => doing() == "随手画画", 40), "到点了：没有套餐也自己去随手画画", doing() + log("日程："));
            string shown = await Plan("");
            for (int i = 0; i < 40 && !shown.Contains("：进行中"); i++) { await Task.Delay(100); shown = await Plan(""); }   // 她先动起来，那条随后才记
            ok(shown.Contains("：进行中") && !_buff.IsScheduleOn, "…写着「在做」，玩耍不抽成", shown);
            await Ui(() => _main.WorkTimer.Stop(null, WorkTimer.FinishWorkInfo.StopReason.TimeFinish));
            ok(await Till(() => Plan("").Result.Contains("已完成")), "做到时间：做完了", await Plan(""));

            // 忙着就等，等过头算错过
            await Clear(); await Day();
            await Ui(() => _main.StartWork((Job)_main.Core.Graph.GraphConfig.Works.First(w => w.Name == "虚构散步").Clone()));
            await Plan("加 " + In(1) + " 翻资料");
            Forward(90); await Task.Delay(20000);
            ok(doing() == "虚构散步" && (await Plan("")).Contains("等她空下来"), "到点时她在忙：等着，不打断", doing() + await Plan(""));
            await Ui(() => _main.WorkTimer.Stop(null, WorkTimer.FinishWorkInfo.StopReason.MenualStop));
            ok(await Till(() => doing() == "翻资料", 40), "忙完了：接着去", doing() + log("日程："));
            await Clear(); await Day();
            await Ui(() => _main.StartWork((Job)_main.Core.Graph.GraphConfig.Works.First(w => w.Name == "虚构散步").Clone()));
            await Plan("加 " + In(1) + " 翻资料");
            Forward(90); await Task.Delay(18000);
            Forward(46 * 60);
            ok(await Till(() => log("日程：").Contains("错过了（她在忙「虚构散步」）"), 40), "一直腾不出空：过了四十五分钟算错过，写清为什么", log("日程："));
            return;
        }

        // 学习没套餐：来问，点了才去；说先不去就算了
        await Day();
        await Ui(() => _plan.PackageWork = null);
        await Plan("加 " + In(1) + " 虚构书法"); Forward(90);
        ok(await Till(() => card() != null, 50) && Heard().Contains("给你排好的日程到点了") && doing() == "Nomal", "学习没签套餐：到点先来问，没有自己开工", words() + Tail(Heard()));
        await press("去吧");
        ok(await Till(() => doing() == "虚构书法" && Plan("").Result.Contains("进行中"), 20), "点「去吧」：去了", doing() + await Plan(""));
        await Clear(); await Day();
        await Plan("加 " + In(1) + " 虚构书法"); Forward(90);
        ok(await Till(() => card() != null, 50), "再排一条", log("日程："));
        await press("先不去");
        ok(await Till(() => Plan("").Result.Contains("错过了：你说先不去"), 20) && doing() == "Nomal", "点「先不去」：今天不再问", await Plan(""));

        // 他点了头，VPet 那会儿没让开：等得开了就去，不再问一遍
        await Clear(); await Day();
        var gate = await Ui(() => _main.WorkCheck);
        await Plan("加 " + In(1) + " 虚构书法"); Forward(90);
        ok(await Till(() => card() != null, 50), "又排一条", log("日程："));
        await Ui(() => _main.WorkCheck = _ => false);
        await press("去吧");
        await Task.Delay(18000);
        ok(doing() == "Nomal" && card() == null && !(await Plan("")).Contains("错过"), "点了「去吧」，VPet 没让开：不再问一遍，先等着", doing() + await Plan(""));
        Forward(46 * 60); await Task.Delay(18000);
        ok(card() == null && !(await Plan("")).Contains("错过"), "…过了四十五分钟：点过头的再等等，不算错过", await Plan(""));
        await Ui(() => _main.WorkCheck = gate);
        ok(await Till(() => doing() == "虚构书法", 40) && card() == null, "…能开了：自己就去了", doing() + log("日程："));
        await Clear(); await free(1);
        await Plan("加 " + In(1) + " 虚构书法"); Forward(90);
        ok(await Till(() => card() != null, 50) && doing() == "Nomal", "一小时里又排了一条同名的：那次点头不算它的，另问", doing() + log("日程："));
        await press("先不去");

        // VPet 自己的日程表开着：整个停下
        await Clear(); await Day();
        await Ui(() => _plan.IsOn = true);
        await Plan("加 " + In(1) + " 翻资料"); Forward(90);
        ok(await Till(() => Plan("").Result.Contains("她的活停着"), 40) && doing() == "Nomal", "VPet 的日程表开着：这边停着，不插队", await Plan(""));
        await Ui(() => _plan.IsOn = false);
        ok(await Till(() => doing() == "翻资料", 40), "关了：接着来", doing() + log("日程："));
        await Clear(); await free(0);

        // 她睡着，日程表开着：他从菜单派的照样回绝，日程表自己到点开的放行
        var walk = (Job)_main.Core.Graph.GraphConfig.Works.First(w => w.Name == "虚构散步").Clone();
        await Ui(() => { _main.DisplaySleep(true); _plan.IsOn = true; });
        ok(!await Ui(() => _main.StartWork((Job)walk.Clone())) && doing() == "Sleep", "她睡着，日程表开着：从菜单派活也回绝", doing());
        await Ui(() =>
        {
            var item = (ScheduleTask.PlayScheduleItem)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ScheduleTask.PlayScheduleItem));   // 构造时要找图，台架里没有
            Set(item, "Work", walk); Set(item, "DBL", 1);
            _plan.ScheduleItems.Add(item);
            _plan.StartWork();
        });
        ok(doing() == "虚构散步", "…日程表到点自己开的：照开", doing());
        await Ui(() => { _plan.IsOn = false; _plan.ScheduleItems.Clear(); _main.WorkTimer.Stop(null, WorkTimer.FinishWorkInfo.StopReason.MenualStop); });
        await free(0);
        await SayAs(mod, "在吗");
        ok(!Heard().Split("［实况")[^1].Contains("今天给你排好的"), "都删了：请求里一个字也不多", Tail(Heard()));
    }
}
