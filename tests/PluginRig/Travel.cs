using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;
using Going = VPet_Simulator.Core.Main.WorkingState;

/// <summary>
/// 旅行 DLC：真插件、真的 VPet 主控件，DLC 的接口是假的（成员照着真的写）。看路上她照常说话、谁都不会把旅行打断、出门回来记得对。
/// 环境变量 DLC = 真 DLC 的文件夹（mod\1004_DLC_TravelPet）：另外查真接口少没少要用的、用 DLC 自己的旅行画面试说话。DLC 是要买的，不带在仓库里。
///   PluginRig travel &lt;dll 文件夹&gt; &lt;工作文件夹&gt;
/// </summary>
internal static partial class Program
{
    // ---------------- 假的 DLC 接口 ----------------

    public enum FakePhase { Idle, Travelling, Story, Settlement }
    public class FakeStatus
    {
        public FakePhase Phase { get; set; }
        public string TripId { get; set; } = "";
        public string DestinationId { get; set; } = "";
        public string RegionName { get; set; } = "";
        public string VehicleName { get; set; } = "";
        public bool IsPaused { get; set; }
        public string PauseReason { get; set; } = "";
        public double RemainingSeconds { get; set; }
        public string ActiveRoadEventId { get; set; }
    }
    public class FakePlace { public string Id { get; set; } public string Name { get; set; } }
    public class FakeCatalog { public List<FakePlace> Destinations { get; set; } = new List<FakePlace> { new FakePlace { Id = "d1", Name = "虚构山" } }; }
    public class FakeEvent { public string Name { get; set; } }
    public class FakeStory { public FakeEvent RoadEvent { get; set; } }
    public class FakeLog
    {
        public string TripId { get; set; }
        public DateTime DepartureUtc { get; set; }
        public DateTime? EndedUtc { get; set; }
        public string ResultTitle { get; set; }
        public List<string> Entries { get; set; }
    }
    public class FakeTravel
    {
        public FakeStatus Status = new FakeStatus();
        public List<FakeLog> Logs = new List<FakeLog>();
        public FakeStatus GetStatus() => Status;
        public FakeCatalog GetCatalog() => new FakeCatalog();
        public FakeStory GetStoryState() => new FakeStory { RoadEvent = Status.ActiveRoadEventId == null ? null : new FakeEvent { Name = "虚构的路边摊" } };
        public List<FakeLog> GetTravelLogs() => Logs;
    }

    /// <summary>名字和 DLC 的故事窗口一样：插件认它开没开着。</summary>
    private class winGalGame : Window { }

    private static readonly FakeTravel _travel = new FakeTravel();
    private static readonly List<Window> _windows = new List<Window>();

    private static void ReadyTravel(IMainWindow host)
    {
        var shared = new Dictionary<string, object>();
        if (NoDlc != "没装") shared["VPet.TravelPet.Api"] = NoDlc == "坏了" ? new BrokenTravel() : _travel;
        FakeWindow.Of(host).Give("DynamicResources", shared);
        FakeWindow.Of(host).Give("Windows", _windows);
    }

    /// <summary>环境变量 NODLC：没装 = 没有旅行 DLC；坏了 = 有 DLC，可是它的接口改了、一叫就出错。不设就是装着、好着。</summary>
    private static readonly string NoDlc = Environment.GetEnvironmentVariable("NODLC");

    /// <summary>接口还在，成员少了大半，剩下的一叫就出错。</summary>
    public class BrokenTravel { public object GetStatus() => throw new InvalidOperationException("虚构的 DLC 坏了"); }

    /// <summary>没有 DLC、或者 DLC 坏了：每个模块都起得来，聊天、自己开口、睡觉干活照常，一个字都不提旅行。</summary>
    private static async Task WithoutDlc(object mod)
    {
        int bad = 0;
        void Ok(bool ok, string what, string got = null) { Console.WriteLine((ok ? "通过" : "不对") + "  " + NoDlc + "：" + what + (ok || got == null ? "" : "\n    实际：" + got)); if (!ok) bad++; }
        string Log(string word) => string.Join("\n", ReadShared(Path.Combine(_root, "data", "logs", "log.txt")).Split('\n').Where(l => l.Contains(word)));
        string Asked() { lock (Bodies) return Bodies.Count == 0 ? "" : string.Join("\n", System.Text.Json.Nodes.JsonNode.Parse(Bodies[^1])["messages"].AsArray().Select(m => (string)m["content"])); }
        Set(Get(Get(Get(mod, "Settings"), "Body"), "Value"), "IdleActions", false);
        await Till(() => _main.DisplayType.Type == GraphInfo.GraphType.Default);
        var ready = System.Text.RegularExpressions.Regex.Match(Log("就绪：历史"), @"模块 (\d+)/(\d+)");
        Ok(ready.Success && ready.Groups[1].Value == ready.Groups[2].Value, "模块一个不少 " + ready.Value, Log("就绪：历史"));

        await SayAs(mod, "在干嘛");
        Ok(!Asked().Split("［实况")[^1].Contains("旅行"), "聊天照常，实况里不提旅行", Tail(Asked()));
        await Ui(() => _main.MsgBar.ForceClose());
        Forward(600);
        await Command(mod, "说 照常的一句");
        Ok(await Till(() => Opens("照常的一句") > 0), "自己开口照常");
        _script.Enqueue("""control_pet {"action":"sleep"}"""); _script.Enqueue("晚安。");
        await SayAs(mod, "去睡吧");
        Ok(await Till(() => _main.State == Going.Sleep), "让她睡：照常睡下", _main.State.ToString());
        await Ui(() => { _main.State = Going.Nomal; _main.DisplayToNomal(); });
        await Till(() => _main.DisplayType.Type == GraphInfo.GraphType.Default);

        // VPet 本体自己也有「旅行」这个状态，没有 DLC 时别的 mod 也可能用它
        await Ui(() => _main.State = Going.Travel);
        await Task.Delay(4000);
        await SayAs(mod, "人呢");
        Ok(Asked().Split("［实况")[^1].Contains("旅行"), "别的 mod 让她进了旅行状态：不靠 DLC 也认得", Tail(Asked()));
        await Ui(() => { _main.State = Going.Nomal; _main.DisplayToNomal(); });
        await Task.Delay(4000);
        await SayAs(mod, "回来啦");
        Ok(!Asked().Split("［实况")[^1].Contains("在旅行"), "回来以后照常", Tail(Asked()));

        string compat = await Ui(() => (string)T("LolisChat.Plugin.CompatCheck").GetMethod("Report", Any).Invoke(null, new[] { mod }));
        Ok(compat.Contains("旅行 DLC") == (NoDlc == "坏了"), NoDlc == "坏了" ? "「兼容检查」说得出接口少了什么" : "「兼容检查」不提旅行 DLC", string.Join("\n", compat.Split('\n').Where(l => l.Contains("旅行"))));
        Ok(Log("出错").Length == 0 && Log("异常").Length == 0, "日志里没有报错", Log("出错") + Log("异常"));
        Console.WriteLine(bad == 0 ? "全部通过" : $"有 {bad} 条不对");
        if (bad > 0) throw new InvalidOperationException("没有 DLC 时有不对的");
    }

    private static async Task Travel(object mod)
    {
        if (NoDlc is "没装" or "坏了") { await WithoutDlc(mod); return; }
        int bad = 0;
        void Ok(bool ok, string what, string got = null) { Console.WriteLine((ok ? "通过" : "不对") + "  " + what + (ok || got == null ? "" : "\n    实际：" + got)); if (!ok) bad++; }
        object world = Get(Get(mod, "Kernel"), "World");
        object Trip() => GetOrNull(Get(world, "Current"), "Trip");
        string Activity() => Get(Get(world, "Current"), "Activity").ToString();
        string Log(string word) => string.Join("\n", ReadShared(Path.Combine(_root, "data", "logs", "log.txt")).Split('\n').Where(l => l.Contains(word)));
        string Asked() { lock (Bodies) return Bodies.Count == 0 ? "" : string.Join("\n", System.Text.Json.Nodes.JsonNode.Parse(Bodies[^1])["messages"].AsArray().Select(m => (string)m["content"])); }
        string State() => _main.State.ToString();
        Set(Get(Get(Get(mod, "Settings"), "Body"), "Value"), "IdleActions", false);

        await Till(() => _main.DisplayType.Type == GraphInfo.GraphType.Default);
        if (Part == "游记")
        {
            var notes = ((System.Collections.IEnumerable)GetField(mod, "_started")).Cast<object>().First(m => m.GetType().Name == "TravelNoteModule");
            var cfg = Get(Get(Get(mod, "Settings"), "Travel"), "Value");
            Set(cfg, "Card", false);
            var trip = Activator.CreateInstance(T("LolisChat.Features.Life.TravelTrip"));
            var at = (DateTime)Get(mod, "Now");
            Set(trip, "End", at);
            Set(trip, "Minutes", 40.0);
            string dir = Folder(Path.Combine("笔记", "游记"));
            string first = Path.Combine(dir, $"游记_{at:yyyyMMdd_HHmm}_山行.md");
            File.WriteAllText(first, "先前写的");
            _writes = _ => "山行\n这次写的。";
            SetField(notes, "_waiting", trip);
            await (Task)Call(notes, "WriteWaitingAsync");
            string[] files = Directory.GetFiles(dir, "*.md");
            Ok(files.Length == 2 && File.ReadAllText(first) == "先前写的" && files.Any(f => File.ReadAllText(f).Contains("这次写的")),
                "游记：同一分钟、同标题也分别留下两篇", $"找到 {files.Length} 篇，原文件是 {File.ReadAllText(first)}");
            // 线路恢复时，今天已经在另一趟回来时写够了。
            Set(cfg, "DailyMax", 1);
            int sent = Count();
            Set(trip, "End", at.AddHours(-1));
            SetField(notes, "_waiting", trip);
            await (Task)Call(notes, "WriteWaitingAsync");
            Ok(Count() == sent && Directory.GetFiles(dir, "*.md").Length == 2,
                "游记：补写前复核今天的上限，不多问一次", $"额外请求 {Count() - sent}");
            Call(Get(Get(mod, "Settings"), "Store"), "PatchSection", "hours", new System.Collections.Generic.Dictionary<string, System.Text.Json.Nodes.JsonNode>
            {
                ["profiles"] = System.Text.Json.Nodes.JsonNode.Parse("""[{"id":"busy","name":"忙","enabled":true,"write":false,"quest":false,"needs":false,"spans":[{"days":"Daily","from":"00:00","to":"24:00"}]}]""")
            });
            var test = await (Task<string>)Call(Get(Get(mod, "Kernel"), "Console"), "RunAsync", "游记 试写 山里 40");
            Ok(Count() == sent + 1 && test.Contains("这次写的") && Directory.GetFiles(dir, "*.md").Length == 2,
                "时段停用自动写作时，手动试写照发且不落盘", test);
            foreach (var command in new[] { "委托 试说 pat", "委托 试说 note", "讨吃的 试说 饿" })
            {
                int beforeTry = Count();
                var line = await (Task<string>)Call(Get(Get(mod, "Kernel"), "Console"), "RunAsync", command);
                Ok(Count() == beforeTry + 1 && !line.Contains("没说成"), command + " 不被自动时段拦下", line);
            }
            Console.WriteLine(bad == 0 ? "全部通过" : $"有 {bad} 条不对");
            if (bad > 0) throw new InvalidOperationException("游记有不对的");
            return;
        }
        // 出门：DLC 把 VPet 的状态换成旅行
        _travel.Status = new FakeStatus { Phase = FakePhase.Travelling, TripId = "t1", DestinationId = "d1", RegionName = "虚构地区", VehicleName = "电单车", RemainingSeconds = 5400 };
        await Ui(() => _main.State = Going.Travel);
        Ok(await Till(() => Activity() == "Traveling" && Trip() != null, 12), "她在路上：世界快照认得", Activity());
        Ok(await Till(() => Log("旅行：").Contains("出门旅行 · 去虚构山"), 12), "事件簿：出门记到景点的名字", Log("旅行："));

        await SayAs(mod, "到哪了");
        Ok(Asked().Contains("在旅行的路上，去虚构山（载具：电单车），还要 1.5 小时到"), "聊天时她知道去哪、坐什么、还要多久", Tail(Asked()));
        Ok(State() == "Travel", "聊完：旅行没被打断", State());
        _script.Enqueue("""control_pet {"action":"sleep"}"""); _script.Enqueue("好，那先不睡。");
        await SayAs(mod, "你去睡觉吧");
        Ok(State() == "Travel" && Asked().Contains("睡下旅行就停了"), "他让她去睡：她知道会停掉旅行，没睡", State() + Tail(Asked()));
        _script.Enqueue("start_activity {}"); _script.Enqueue("好，回来再干。");
        await SayAs(mod, "去干活");
        Ok(State() == "Travel" && Asked().Contains("一开活旅行就停了"), "他让她去干活：也没停掉旅行", State() + Tail(Asked()));

        int before; lock (Bodies) before = Bodies.Count;
        await Ui(() => _main.MsgBar.ForceClose());
        Forward(600);
        string said = await Command(mod, "说 路上的一句");
        Ok(await Till(() => Opens("路上的一句") > 0), "路上她自己开口：说得出来", said);

        _travel.Status.ActiveRoadEventId = "e1";
        await Task.Delay(3500);
        await SayAs(mod, "怎么停下来了");
        Ok(Asked().Contains("碰上了「虚构的路边摊」，正等他选"), "路上碰上了事：她知道", Tail(Asked()));
        _travel.Status.ActiveRoadEventId = null;

        // 停在半路：DLC 把状态还回去
        (_travel.Status.IsPaused, _travel.Status.PauseReason) = (true, "他点了暂停");
        await Ui(() => { _main.State = Going.Nomal; _main.DisplayToNomal(); });
        Ok(await Till(() => Activity() == "Idle" && Trip() is object t && (bool)Get(t, "Paused"), 12), "停在半路：她闲着，那一趟还在");
        await Task.Delay(5500);
        Ok(!Log("旅行：").Contains("旅行回来"), "停在半路：不记回来", Log("旅行："));
        await SayAs(mod, "怎么不走了");
        Ok(Asked().Contains("桌宠：空闲；旅行停在半路（去虚构山；他点了暂停）"), "停在半路：她知道，也知道要他点继续", Tail(Asked()));

        // 到了：等他看故事，看着的时候她不插嘴
        (_travel.Status.Phase, _travel.Status.IsPaused) = (FakePhase.Story, false);
        var story = await Ui(() => { var w = new winGalGame { Width = 10, Height = 10, Left = -6000, Top = -6000, ShowActivated = false, ShowInTaskbar = false }; w.Show(); _windows.Add(w); return w; });
        Ok(await Till(() => Trip() is object t && (bool)Get(t, "Watching"), 12), "故事窗口开着：认得他正在看");
        await SayAs(mod, "这是哪");
        Ok(Asked().Contains("旅行到了虚构山，他正陪你看这一站的故事"), "他边看边问：她知道看到哪了", Tail(Asked()));
        await Ui(() => story.WindowState = WindowState.Minimized);
        Ok(await Till(() => Trip() is object t && !(bool)Get(t, "Watching"), 12), "窗口最小化了：不算在看了");
        await Ui(() => { story.Close(); _windows.Clear(); });

        // 回来：DLC 的记录进事件簿、进游记
        _travel.Logs.Add(new FakeLog { TripId = "t1", DepartureUtc = DateTime.UtcNow.AddHours(-2), Entries = new List<string>() });   // 等他看结算时，真 DLC 先列一条「正在进行的」
        _travel.Logs.Add(new FakeLog { TripId = "t1", DepartureUtc = DateTime.UtcNow.AddHours(-2), EndedUtc = DateTime.UtcNow, ResultTitle = "虚构的结局", Entries = new List<string> { "[10:20] 小测 从旅行书包吃了 面包 x1", "[10:31] 路上遇到了「虚构的路边摊」：买了一串丸子" } });
        _script.Enqueue("虚构的标题\n虚构的正文，写了一串丸子。");
        _travel.Status.Phase = FakePhase.Settlement;
        Ok(await Till(() => Log("旅行：").Contains("旅行回来 · 虚构山（走了 2 小时）"), 14), "回来：走了多久按 DLC 记的算", Log("旅行："));
        Ok(await Till(() => { lock (Bodies) return Bodies.Any(b => System.Text.RegularExpressions.Regex.Unescape(b).Contains("买了一串丸子")); }, 14), "游记的素材里有路上真的碰到的事", Log("游记"));
        Ok(await Till(() => Log("游记：《").Length > 0, 14), "游记写好了", Log("游记"));
        _travel.Status = new FakeStatus();
        Ok(await Till(() => Trip() == null, 12) && Log("旅行：").Split('\n').Length == 2, "结算完：没有多记", Log("旅行："));
        string compat = await Ui(() => (string)T("LolisChat.Plugin.CompatCheck").GetMethod("Report", Any).Invoke(null, new[] { mod }));
        Ok(compat.Contains("在　　旅行 DLC 的接口"), "「兼容检查」：接口都在", Tail(compat));
        Ok(Log("出错").Length == 0 && Log("异常").Length == 0, "日志里没有报错", Log("出错") + Log("异常"));

        if (Environment.GetEnvironmentVariable("DLC") is { Length: > 0 } dlc) await RealScene(mod, dlc, Ok);
        Console.WriteLine(bad == 0 ? "全部通过" : $"有 {bad} 条不对");
        if (bad > 0) throw new InvalidOperationException("旅行有不对的");
    }

    private static string Tail(string s) => s[^Math.Min(500, s.Length)..];
    private static Task<bool> Till(Func<bool> ok, double seconds = 10) => Soon(ok, seconds);

    // ---------------- 真的 DLC ----------------

    /// <summary>用 DLC 自己的旅行画面：她在路上说话，画面不换、状态不变。</summary>
    private static async Task RealScene(object mod, string folder, Action<bool, string, string> ok)
    {
        Assembly Load(string name) => Assembly.LoadFrom(Directory.GetFiles(folder, name, SearchOption.AllDirectories).First());
        var api = Load("VPet.TravelPet.Interface.dll").GetType("VPet.TravelPet.Interface.ITravelPetApi", true);
        var dll = Load("VPet.TravelPet.dll");
        var used = (IReadOnlyDictionary<string, string[]>)T("LolisChat.Plugin.VPetTravel").GetField("Used", Any).GetValue(null);
        var gone = used.SelectMany(u => api.GetMethod(u.Key, Type.EmptyTypes) is MethodInfo m ? u.Value.Where(p => ((Type)T("LolisChat.Plugin.VPetTravel").GetMethod("Item", Any).Invoke(null, new object[] { m.ReturnType })).GetProperty(p) == null).Select(p => u.Key + "." + p) : new[] { u.Key }).ToList();
        ok(gone.Count == 0, "真 DLC：要用的接口都在", string.Join("、", gone));
        ok((string)api.GetField("DynamicResourceKey").GetRawConstantValue() == (string)T("LolisChat.Plugin.VPetTravel").GetField("Key", Any).GetRawConstantValue(), "真 DLC：接口放在说好的地方", null);
        ok(dll.GetTypes().Any(t => t.Name == nameof(winGalGame)), "真 DLC：故事窗口还叫这个名字", null);

        object scene = null;
        IGraph walk = null;
        await Ui(() =>
        {
            var pet = _main.MainGrid; var outside = new Grid();
            scene = Activator.CreateInstance(dll.GetType("VPet.TravelPet.Views.TravelSceneHost", true), _main, outside, _main.PetGrid.Parent as Grid ?? pet, null, null);
            scene.GetType().GetMethod("Attach").Invoke(scene, new object[] { new Canvas(), new Canvas(), 500.0 });
            walk = _main.Core.Graph.FindGraph("nod", GraphInfo.AnimatType.Single, _main.Core.Save.Mode);   // DLC 的赶路画面都是 Common 这一类，借一个同类的
            scene.GetType().GetMethod("DisplaySubject", Any).Invoke(scene, new object[] { walk, new Viewbox() });
        });
        _travel.Status = new FakeStatus { Phase = FakePhase.Travelling, TripId = "t2", DestinationId = "d1", VehicleName = "电单车", RemainingSeconds = 5400 };
        bool OnRoad() => _main.State == Going.Travel && !(bool)Get(scene, "IsInteracting");
        ok(await Till(() => OnRoad() && Get(Get(Get(mod, "Kernel"), "World"), "Current") is object w && Get(w, "Activity").ToString() == "Traveling", 12), "真 DLC 的画面：她上路了", State2());
        var cut = new List<string>();   // 顶掉过赶路画面的动画
        await Ui(() => { _main.GraphDisplayHandler += g => { if (g != walk.GraphInfo) lock (cut) cut.Add($"{g.Type}:{g.Name}:{g.Animat}"); }; });
        await SayAs(mod, "风大不大");
        await Task.Delay(1500);
        ok(await Ui(OnRoad) && cut.Count == 0, "她回他的话：赶路的画面一直在", State2() + "，被顶掉：" + string.Join(" ", cut));
        await Ui(() => _main.MsgBar.ForceClose());
        Forward(600);
        await Command(mod, "说 真的路上一句");
        ok(await Till(() => Opens("真的路上一句") > 0) && await Ui(OnRoad) && cut.Count == 0, "她自己开口：气泡出来，画面一直在", State2() + "，被顶掉：" + string.Join(" ", cut));
        await Command(mod, "动作 点头");
        await Task.Delay(800);
        ok(await Ui(OnRoad), "让她做动作：不抢旅行的画面", State2());
        await Ui(() => ((IDisposable)scene).Dispose());
        ok(await Till(() => _main.State == Going.Nomal && _main.DisplayType.Type == GraphInfo.GraphType.Default), "下车：站回来了", State2());
        string State2() => _main.State + " " + _main.DisplayType?.Name;
    }
}
