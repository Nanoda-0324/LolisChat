using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;
using Going = VPet_Simulator.Core.Main.WorkingState;
using Job = VPet_Simulator.Core.GraphHelper.Work;
using VPetActivity = VPet_Simulator.Windows.Interface.PetActivity;

/// <summary>
/// 日程套餐：真插件、真的 VPet 主控件，日程表（ScheduleTask）和抽成（Buff）也是 VPet 自己的。
/// 看没签套餐时她先来问、他点头才去；签了的自己去、照套餐抽成。设 LOLIS_RIG_SHOTS=文件夹：顺手把卡片存成 PNG。
///   PluginRig schedule &lt;dll 文件夹&gt; &lt;工作文件夹&gt;
/// </summary>
internal static partial class Program
{
    private static ScheduleTask _plan;
    private static Buff _buff;
    private static GameSave_v2 _saved;

    private static void ReadySchedule(IMainWindow w)
    {
        var f = FakeWindow.Of(w);
        _saved = new GameSave_v2("小测");
        _saved.GameSave.Money = 1000;
        _main.Core.Save = _saved.GameSave;
        _main.Core.Controller = DispatchProxy.Create<IController, Counting>();   // 数值在动：等级、抽成都算
        Job New(string name, Job.WorkType type, int level) => new Job { Name = name, Type = type, Graph = "study", LevelLimit = level, Time = 30, MoneyBase = 5, StrengthFood = 1, StrengthDrink = 1, Feeling = 1 };
        _main.Core.Graph.GraphConfig.Works.Clear();
        _main.Core.Graph.GraphConfig.Works.AddRange(new[] { New("虚构打工", Job.WorkType.Work, 0), New("虚构书法", Job.WorkType.Study, 0), New("虚构散步", Job.WorkType.Play, 0) });
        f.Give("GameSavesData", _saved);
        f.Give("SchedulePackage", new List<ScheduleTask.PackageFull> { new ScheduleTask.PackageFull { Name = "虚构中介", WorkType = Job.WorkType.Work, Commissions = 0.2, Duration = 7, LevelInNeed = 1, Price = 0.2 } });
        f.Give("Activity", new Func<object>(() => _main.State != Going.Work ? VPetActivity.Idle : _main.NowWork.Type switch { Job.WorkType.Work => VPetActivity.Work, Job.WorkType.Study => VPetActivity.Study, _ => VPetActivity.Play }));
        f.Give("Buff", _buff = new Buff(w));
        f.Give("ScheduleTask", _plan = new ScheduleTask(w));
    }

    private static async Task Schedule(object mod)
    {
        int bad = 0;
        void Ok(bool ok, string what, string got = null) { Console.WriteLine((ok ? "通过" : "不对") + "  " + what + (ok || got == null ? "" : "\n    实际：" + got)); if (!ok) bad++; }
        string Log(string word) => string.Join("\n", ReadShared(Path.Combine(_root, "data", "logs", "log.txt")).Split('\n').Where(l => l.Contains(word)));
        string Asked() { lock (Bodies) return Bodies.Count == 0 ? "" : string.Join("\n", System.Text.Json.Nodes.JsonNode.Parse(Bodies[^1])["messages"].AsArray().Select(m => (string)m["content"])); }
        T UiNow<T>(Func<T> f) => Application.Current.Dispatcher.Invoke(f);
        Window Card() => UiNow(() => Application.Current.Windows.OfType<Window>().FirstOrDefault(x => x.Title == "LolisChat 想去干活" && x.IsVisible));
        string Words() => UiNow(() => Card() is { } c ? string.Join("｜", Inside(c).OfType<TextBlock>().Select(t => t.Text)) : "");
        Task Press(string text) => Ui(() => Inside(Card()).OfType<Button>().First(b => (b.Content as string) == text).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)));
        string Doing() => _main.State == Going.Work ? _main.NowWork.Name : _main.State.ToString();
        double Paid(VPetActivity a) => _buff.GetAttributeMultipliers(a).Money;
        Task Stop() => Ui(() => { if (_main.State == Going.Work) _main.WorkTimer.Stop(null, WorkTimer.FinishWorkInfo.StopReason.MenualStop); _main.MsgBar.ForceClose(); });
        async Task Free(double minutes) { await Stop(); Forward(minutes * 60); await Till(() => _main.State == Going.Nomal && _main.DisplayType.Type == GraphInfo.GraphType.Default, 15); await Task.Delay(1200); }
        async Task<bool> Asks(string what) { string said = await Command(mod, "想去 " + what); return said.Contains("交给") && await Till(() => Card() != null, 12); }
        async Task<string> Sign(double commission, int level, DateTime end, bool renew = false) { await Ui(() => _plan.PackageWork = new ScheduleTask.Package { Name = "虚构中介", Commissions = commission, Level = level, EndTime = end, AutoRenew = renew }); return await Command(mod, "套餐"); }
        Set(Get(Get(Get(mod, "Settings"), "Body"), "Value"), "IdleActions", false);
        Set(Get(mod, "ProactiveConfig"), "Enabled", false);   // 出的声只能是来问他的
        Set(Get(Get(Get(mod, "Settings"), "Plan"), "Value"), "Enabled", false);   // 别让小计划替她挑
        object care = Get(Get(Get(mod, "Settings"), "SelfCare"), "Value");
        Set(care, "ModelPickChance", 0.0);   // 都在本地挑，结果才定得住
        _main.Core.Save.Feeling = _main.Core.Save.FeelingMax;   // 心情满：挑的只会是工作、学习

        if (Environment.GetEnvironmentVariable("PART") is string part && part.StartsWith("日程"))
        {
            if (part == "日程次数")
            {
                var picking = ((System.Collections.IEnumerable)GetField(mod, "_started")).Cast<object>().First(m => m.GetType().Name == "SelfCareModule");
                string path = (string)GetField(picking, "_statePath");
                string day = ((DateTime)Get(mod, "Now")).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                void SeedCount(int n) => File.WriteAllText(path, JsonSerializer.Serialize(new { Day = day, Count = n }));
                int SavedCount() => JsonDocument.Parse(File.ReadAllText(path)).RootElement.GetProperty("Count").GetInt32();
                Set(care, "AskToWork", false);
                Set(care, "ModelPickDailyCap", 1);
                async Task Pick(int expected, string why)
                {
                    int before = Count();
                    _script.Enqueue("歇");
                    string s = await Command(mod, "挑活 问她");
                    await Until(() => (int)GetField(picking, "_modelRunning") == 0);
                    _script.Clear();
                    int calls = Count() - before;
                    Ok(calls == expected && (expected != 0 || Doing() == "虚构散步"), why, $"请求 {calls}，{s}");
                    await Stop();
                    await Until(() => _main.State == Going.Nomal);
                }
                SeedCount(1);
                using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    Call(picking, "LoadModelUse");
                    await Pick(0, "挑活：读不到旧次数，先在本地挑");
                }
                await Pick(0, "挑活：恢复读取后认出今天已经用完");
                Ok(SavedCount() == 1, "挑活：不多记已用完的次数");
                SeedCount(0);
                Call(picking, "LoadModelUse");
                using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                    await Pick(0, "挑活：次数存不进去，不发收费请求");
                Ok(SavedCount() == 0, "挑活：写失败原文件没动");
                await Pick(1, "挑活：解除占用后可以正常问一次");
                Ok(SavedCount() == 1, "挑活：问过了记进文件");

                // 离日程只剩 1 分钟，三件虚构的活都至少要 30 分钟。
                Set(care, "ModelPickDailyCap", 2);
                Set(mod, "NextPlanned", (Func<double?>)(() => 1));
                int beforeEmpty = Count();
                _script.Enqueue("歇");
                await Command(mod, "挑活 问她");
                await Until(() => (int)GetField(picking, "_modelRunning") == 0);
                Ok(Count() == beforeEmpty && SavedCount() == 1 && Doing() == "Nomal",
                    "挑活：没有来得及做的事就不问、不花次数", $"请求 {Count() - beforeEmpty}，累计 {SavedCount()} 次");
            }
            else if (part == "日程说") await Reminding(mod, care, Ok, Log);
            else if (part == "日程排") await Arranging(mod, care, Ok, Log);
            else await Timetabled(mod, care, Ok, Log, Doing, Card, Words, Free, Press, part == "日程问");
            Ok(Log("出错").Length == 0 && Log("异常").Length == 0, "日志里没有报错", Log("出错") + Log("异常"));
            Console.WriteLine(bad == 0 ? "全部通过" : $"有 {bad} 条不对");
            if (bad > 0) throw new InvalidOperationException("日程有不对的");
            return;
        }
        await Free(10);
        Ok((await Command(mod, "套餐")).Contains("工作：没签；学习：没签"), "一张都没签：说得清楚", await Command(mod, "套餐"));

        // 没签：来问，点了「去吧」才去
        string did = await Command(mod, "挑活");
        Ok(did.Contains("来问他") && Doing() == "Nomal", "没签套餐，挑中了工作或学习：先来问，没有自己开工", did + "｜" + Doing());
        Ok(await Till(() => Card() != null, 12) && Words().Contains("想去「虚构"), "话说出来了，身边开了卡片", Words() + Log("想去干活"));
        Ok(Asked().Contains("要他点头才去"), "那一句是她自己想的，知道要去干什么", Tail(Asked()));
        if (Environment.GetEnvironmentVariable("LOLIS_RIG_SHOTS") is { Length: > 0 } shots)
            await Ui(() =>
            {
                var c = Card();
                var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(c.ActualWidth * 2), (int)(c.ActualHeight * 2), 192, 192, System.Windows.Media.PixelFormats.Pbgra32);
                bmp.Render((System.Windows.Media.Visual)c.Content);
                var png = new System.Windows.Media.Imaging.PngBitmapEncoder(); png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                using var file = File.Create(Path.Combine(shots, "想去干活.png")); png.Save(file);
            });
        await Press("去吧");
        Ok(await Till(() => _main.State == Going.Work) && Card() == null, "点「去吧」：去了，卡片收起", Doing());
        Ok(Paid(VPetActivity.Work) == 1 && !_buff.IsScheduleOn, "他点了头的：不算自动，不抽成", Paid(VPetActivity.Work).ToString());

        // 打字答
        await Free(5);
        Ok(await Asks("虚构书法"), "再来问一件", Log("想去"));
        await SayAs(mod, "先别去");
        Ok(Card() == null && Doing() == "Nomal" && Asked().Contains("他让你先别去"), "打字说「先别去」：不去，她也知道", Doing() + Tail(Asked()));
        await Free(5);
        Ok(await Asks("虚构书法"), "又来问", Log("想去"));
        await SayAs(mod, "去吧！");
        Ok(Doing() == "虚构书法" && Card() == null && Asked().Contains("你正在学：虚构书法（他点了头的"), "打字说「去吧」：马上去，接话时知道自己已经在学", Doing() + Tail(Asked()));

        // 没理、去忙别的
        await Free(5);
        Ok(await Asks("虚构打工"), "再问一次，这回不理她", Log("想去"));
        Forward(200);
        Ok(await Till(() => Card() == null, 9) && Doing() == "Nomal" && Log("自理：").Contains("他没理"), "三分钟没理：收了，没去", Log("自理："));
        await Free(5);
        Ok(await Asks("虚构打工"), "再来", Log("想去"));
        await Ui(() => _main.StartWork((Job)_main.Core.Graph.GraphConfig.Works[2].Clone()));
        Ok(await Till(() => Card() == null) && Doing() == "虚构散步", "他从菜单让她去散步了：卡片自己收", Doing());

        // 不能问的时候只去玩
        await Free(5);
        Set(care, "AskToWork", false);
        did = await Command(mod, "挑活");
        Ok(Doing() == "虚构散步", "关了「来问你」：只自己去玩", did);
        await Free(5);
        Set(care, "AskToWork", true);
        _full = true; Forward(24 * 3600);
        await Task.Delay(3500);
        did = await Command(mod, "挑活");
        Ok(Doing() == "虚构散步" && Card() == null, "他在全屏：不来问，自己去玩", did);
        _full = false;

        // 聊天里：他让去就去；她自己找话说的那一轮不行
        await Free(5);
        _script.Enqueue("""start_activity {"name":"虚构打工"}"""); _script.Enqueue("好，我去啦。");
        await SayAs(mod, "你去打会儿工吧，晚点陪你");
        Ok(Doing() == "虚构打工" && Paid(VPetActivity.Work) == 1, "他聊天里让她去：去了，不抽成", Doing() + Tail(Asked()));
        await Free(5);
        object agent = Get(mod, "Agent");
        var turn = agent.GetType().GetProperty("Turn", Any);
        object own = Activator.CreateInstance(turn.PropertyType, "proactive", null), was = turn.GetValue(agent);
        turn.SetValue(agent, own);
        object tool = Activator.CreateInstance(T("LolisChat.Plugin.StartActivityTool"), ((System.Collections.IEnumerable)GetField(mod, "_started")).Cast<object>().First(m => m.GetType().Name == "SelfCareModule"));
        async Task<string> Use(string name) => await (Task<string>)Call(tool, "ExecuteAsync", JsonDocument.Parse($$"""{"name":"{{name}}"}""").RootElement, CancellationToken.None);
        string refused = await Use("虚构打工");
        Ok(Doing() == "Nomal" && refused.Contains("没签工作套餐") && refused.Contains("问他一句"), "她自己找话说时想用工具开工：不行，叫她先问", refused);
        Ok((await Use("虚构散步")).Contains("开始了") && Doing() == "虚构散步", "…去玩随她", Doing());
        turn.SetValue(agent, was);

        // 签了：自己去，照套餐抽成
        await Free(5);
        Ok((await Sign(0.2, 50, DateTime.Now.AddDays(3))).Contains("工作：虚构中介，到 50 级，抽 20%"), "签了工作套餐：认得", await Command(mod, "套餐"));
        Ok(Paid(VPetActivity.Work) == 1, "套餐签着、她没在自己开的活上：不抽", Paid(VPetActivity.Work).ToString());
        Set(care, "AskToWork", false);
        for (int i = 0; i < 12 && Doing() != "虚构打工"; i++) { await Stop(); await Till(() => _main.State == Going.Nomal); did = await Command(mod, "挑活"); }
        Ok(Doing() == "虚构打工" && did.Contains("自己去工作"), "签了：不用问，自己去了", did);
        Ok(_buff.IsScheduleOn && Math.Abs(Paid(VPetActivity.Work) - 0.8) < 1e-9, "自己去的：VPet 照套餐抽两成", Paid(VPetActivity.Work).ToString());
        await Ui(() => _buff.RebuildModifiers());
        Ok(Math.Abs(_main.AttributeModifier.Money - 0.8) < 1e-9, "…真的扣在她这会儿的收入上", _main.AttributeModifier.Money.ToString());
        await Stop();
        Ok(!_buff.IsScheduleOn && Paid(VPetActivity.Work) == 1, "干完了：抽成停了，日程表那边没动", _buff.IsScheduleOn.ToString());

        // 等级不够、到期、自动续费
        await Sign(0.2, -1, DateTime.Now.AddDays(3));
        did = await Command(mod, "挑活");
        Ok(Doing() == "虚构散步", "套餐等级不够：不去", did);
        await Stop(); await Till(() => _main.State == Going.Nomal);
        await Sign(0.2, 50, DateTime.Now.AddDays(-1));
        did = await Command(mod, "挑活");
        Ok(Doing() == "虚构散步" && _saved.GameSave.Money == 1000, "到期了、没勾自动续费：不去，也不花钱", did);
        await Stop(); await Till(() => _main.State == Going.Nomal);
        await Sign(0.2, 5, DateTime.Now.AddDays(-1), renew: true);
        await Command(mod, "挑活");
        Ok(_plan.PackageWork.IsActive() && _saved.GameSave.Money < 1000 && Log("日程套餐：到期了").Length > 0, "他勾了自动续费：照官方的续上", _saved.GameSave.Money + Log("日程套餐"));

        // 日程表自己开着
        await Free(5);
        await Ui(() => _plan.IsOn = true);
        Set(care, "Enabled", true); Set(care, "RestMinMinutes", 0.0); Set(care, "RestMaxMinutes", 0.0);
        Ok(await Till(() => Log("照日程来").Length > 0, 12) && Doing() == "Nomal", "VPet 的日程表开着：她不插队", Doing() + Log("自理："));
        Ok(_buff.IsScheduleOn, "日程表的抽成没被我们关掉");
        await Ui(() => _plan.IsOn = false);
        Ok(await Till(() => _main.State == Going.Work, 12), "日程表关了：照常自己找事做", Doing() + Tail(Log("自理：")));

        string compat = await Ui(() => (string)T("LolisChat.Plugin.CompatCheck").GetMethod("Report", Any).Invoke(null, new[] { mod }));
        Ok(compat.Contains("在　　日程表.PackageWork") && compat.Contains("在　　日程表.AutoRenew"), "「兼容检查」：日程表的接口都在", Tail(compat));
        Ok(Log("出错").Length == 0 && Log("异常").Length == 0, "日志里没有报错", Log("出错") + Log("异常"));
        Console.WriteLine(bad == 0 ? "全部通过" : $"有 {bad} 条不对");
        if (bad > 0) throw new InvalidOperationException("日程套餐有不对的");
    }
}
