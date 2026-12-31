using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HarmonyLib;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;
using PetMain = VPet_Simulator.Core.Main;

/// <summary>
/// 小游戏：真的 VPet 主控件和那张卡片放在屏幕外面，从菜单开局、点到分出胜负，看卡片、动作、话、心气、事件簿对不对；
/// 她来叫他玩、他打字答；全屏、睡着、关掉、没装动作包、模型不回时怎么样。输赢、记账、认不认得出「来猜拳」在 CoreTest 里测。
///   PluginRig play &lt;dll 文件夹&gt; &lt;工作文件夹&gt;       PART=玩 | 叫（催她来，他怎么答）| 自来（轮到她自己来）| 时候（什么时候不来、不说）| 没装（没装动作包，模型也一直不回）
///   设 LOLIS_RIG_SHOTS=文件夹：顺手把卡片的几种样子存成 PNG
/// </summary>
internal static partial class Program
{
    /// <summary>她「写好」的那几句，每种五句，看得出是哪种。</summary>
    private static string PlayScript(string asked) => !asked.Contains("你和他有时候会玩桌面上的小游戏") ? null
        : string.Join("\n", new[] { "开局", "你赢了", "你输了", "平了", "找他玩" }.Select(c => $"【{c}】\n" + string.Join("\n", Enumerable.Range(1, 5).Select(i => $"{c}第{i}句"))));

    private static Rect _room = new Rect(-7000, -7000, 3000, 3000);
    private static bool OnRoom(ref Rect __result) { __result = _room; return false; }

    /// <summary>屏幕外面也算一块屏：卡片不会被挪回他真的屏幕上。</summary>
    private static void HookPlay()
    {
        new Harmony("lolischat.rig.play").Patch(T("LolisChat.Plugin.PetPlace").GetMethod("WorkArea", Any), new HarmonyMethod(typeof(Program).GetMethod(nameof(OnRoom), Any)));
        HookEyes(new Harmony("lolischat.rig.play.eyes"));   // 前台是记事本，不是他真的在用的
        if (!NoPack) _writes = PlayScript;
        if (!NoPack) foreach (string one in new[] { "rpsready", "rpsrock", "rpsscissors", "rpspaper", "dice", "proud", "shrug" }) Clip(Pack, Path.Combine(@"pet\vup\Common", one), one == "rpsready" ? 5 : 3, 100);
    }

    private static async Task Play(object mod)
    {
        void Ok(bool ok, string what, string got = null) { Console.WriteLine((ok ? "通过" : "不对") + "  " + what + (ok || got == null ? "" : "\n    实际：" + got)); if (!ok) _wrong++; }
        object play = Get(mod, "Play"), kernel = Get(mod, "Kernel"), drive = Get(mod, "SpeakDrive"), morale = Get(mod, "Morale");
        object Cfg() => Get(Get(Get(mod, "Settings"), "Play"), "Value");
        void Calm() => Call(drive, "Restore", 0.0, DateTime.MinValue);   // 她别自己找话说
        Window Card() => Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.Title == "LolisChat 小游戏" && w.IsVisible);
        string Face() => Card() is not Window w ? "" : string.Join(" ", Inside(w).Select(e => e is Button { Content: string s } b ? (b.IsEnabled ? $"[{s}]" : $"<{s}>") : e is TextBlock { Text: var t } && t.Trim().Length > 0 ? t : null).Where(s => s != null));
        Button Knob(string name) => Card() is not Window w ? null : Inside(w).OfType<Button>().FirstOrDefault(b => b.IsEnabled && (b.Content as string == name || b.Content is not string && Inside(b).OfType<TextBlock>().Any(t => t.Text == name)));
        async Task<bool> Tap(string name) => await Soon(() => Knob(name) != null) && await Ui(() => { Knob(name).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); return true; });
        object Match() => GetField(play, "_match");
        int Rounds() => Match() is object m ? ((System.Collections.ICollection)Get(m, "Rounds")).Count : 0;
        bool Idle() => _main.DisplayType.Type == GraphInfo.GraphType.Default;
        List<string> Kinds(string kind) => ((System.Collections.IEnumerable)Call(Get(kernel, "Journal"), "Recent", 500, new[] { kind })).Cast<object>().Select(e => (string)Get(e, "Text")).ToList();
        string[] TakeOpens() { lock (_opens) { var s = _opens.ToArray(); _opens.Clear(); return s; } }
        void Fresh() { lock (_played) _played.Clear(); }
        async Task Pass(double seconds) { Calm(); Forward(seconds); await Task.Delay(1300); }   // 心跳跟上
        string[] hands = { "石头", "剪刀", "布" };
        // 她已经定好的那一下：赢它、输给它、平
        async Task<bool> Hand(int beat)   // 1 他赢，0 平，-1 他输
        {
            int hers = (int)GetField(Match(), "_hers"), n = Rounds();
            return await Tap(hands[(hers + (beat == 1 ? 2 : beat == 0 ? 0 : 1)) % 3]) && await Soon(() => Match() is not object m || Rounds() == n + 1 && (Knob("石头") != null || Knob("再来一局") != null), 10);
        }
        string LastState() { lock (Bodies) return Bodies.Count == 0 ? "" : System.Text.Json.Nodes.JsonNode.Parse(Bodies[^1])["messages"].AsArray().Select(m => (string)m["content"]).LastOrDefault(t => t != null && t.Contains("［实况")) ?? ""; }
        Task<bool> Heard(string start) => Soon(() => { lock (_opens) return _opens.Any(s => s.StartsWith(start)); });
        async Task Settle() { await Soon(Idle, 12); await Task.Delay(150); await Soon(Idle, 12); }
        async Task Quiet() { await Settle(); await Ui(() => _main.MsgBar.ForceClose()); await Task.Delay(100); }
        async Task<bool> Win() { await Begin("猜拳"); return await Hand(1) && await Hand(1); }
        async Task Due() { await Ui(() => { var t = (System.Windows.Threading.DispatcherTimer)GetField(play, "_expire"); t.Interval = TimeSpan.FromMilliseconds(30); }); await Task.Delay(300); }   // 不真的等那几分钟
        async Task Begin(string game) { await Command(mod, "小游戏 " + game); await Soon(() => Knob(game == "骰子" ? "掷" : "石头") != null); }
        MenuItem Menu()
        {
            var root = _main.ToolBar.MenuDIY.Items.OfType<MenuItem>().First(m => m.Header as string == "小功能");
            root.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent));
            return root.Items.OfType<MenuItem>().First(m => m.Header as string == "和她玩");
        }

        await Soon(Idle, 20);
        await Ui(() => { ((MainPlugin)mod).LoadDIY(); ((MainPlugin)mod).LoadDIY(); });
        await Ui(() => { var win = Application.Current.MainWindow; win.Width = win.Height = 250; });
        await Task.Delay(1500);

        if (NoPack) await Bare();
        else if (Part is "叫" or "自来" or "时候") await Invited();
        else { await Games(); await Modes(); }
        string log = ReadShared(Path.Combine(_root, "data", "logs", "log.txt"));
        Ok(!log.Contains("小游戏出错") && !log.Contains("小游戏：这一局没记上") && !log.Contains("气泡显示失败"), "日志里没有报错", string.Join("\n", log.Split('\n').Where(l => l.Contains("出错") || l.Contains("没记上"))));
        Console.WriteLine(_wrong == 0 ? "全部通过" : $"有 {_wrong} 条不对");
        if (_wrong > 0) throw new InvalidOperationException("小游戏有不对的");

        // ---------------- 菜单「快捷设置」 ----------------
        MenuItem Quick() => _main.ToolBar.MenuDIY.Items.OfType<MenuItem>().First(m => m.Header as string == "快捷设置");
        async Task Flip(string name) => await Ui(() => { var m = Quick().Items.OfType<MenuItem>().Where(x => x.IsCheckable).First(x => ((string)x.Header).Split(" · ")[0] == name); m.IsChecked = !m.IsChecked; m.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); });
        async Task Switches()
        {
            Task Unfold() => Ui(() => Quick().RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent)));
            string Marks() => string.Join("、", Quick().Items.OfType<MenuItem>().Where(x => x.IsCheckable).Select(m => (m.IsChecked ? "✓" : "") + m.Header));
            await Unfold();
            string first = await Ui(Marks);
            Ok(first == "被动应答、✓主动搭话、✓气泡补看、小委托、自己找事、✓安静时段、✓夜间睡眠、✓低落动作、小助手、陪写代码", "「快捷设置」：十个，勾的和设置里一样（这里先关了小委托、自己找活）", first);
            foreach (var name in new[] { "低落动作", "小委托", "陪写代码" }) await Flip(name);
            await Unfold();
            string then = await Ui(Marks), saved = File.ReadAllText(Path.Combine(_root, "data", "settings.json"));
            Ok(then.Contains("、✓小委托") && then.Contains("、低落动作") && then.Contains("✓陪写代码") && saved.Contains("\"lowActions\": false"), "拨一下：写进设置，再展开还是拨过的", then);
            foreach (var name in new[] { "低落动作", "小委托", "陪写代码" }) await Flip(name);
            await Unfold();
            Ok(await Ui(Marks) == first, "拨回来", await Ui(Marks));
        }

        // 对话模式：勾上「被动应答」，她就不起头；他说话照回；拨回来照旧
        async Task Modes()
        {
            await Quiet();
            object kernel = Get(mod, "Kernel"), voice = Get(kernel, "Voice");
            object World() => Get(Get(kernel, "World"), "Current");
            string Waiting() => string.Join("｜", ((System.Collections.IEnumerable)Call(voice, "Pending", World())).Cast<object>().Select(u => Get(u, "Source") + "：" + Get(u, "Waiting")));
            await Flip("被动应答");
            Ok(File.ReadAllText(Path.Combine(_root, "data", "settings.json")).Contains("\"talk\": \"asked\"", StringComparison.OrdinalIgnoreCase), "勾上「被动应答」：写进设置");
            Ok(await Soon(() => (bool)Get(World(), "OnlyAsked") && !(bool)Get(World(), "MayStart"), 8), "…她这会儿不能起头");
            int asks = Count();
            await (Task<string>)Call(Get(kernel, "Console"), "RunAsync", "嘀咕");
            await Task.Delay(4000);
            Ok(Count() == asks && Waiting().Contains("自言自语：对话模式是「被动应答」"), "…想说的排着不说，也不去问模型", Waiting());
            _script.Enqueue("在呀。");
            Call(voice, "Withdraw", "companion:monologue");
            int replies = Count();
            await SayAs(mod, "在吗");
            Ok(Count() > replies, "…他说话，照样回");
            await Flip("被动应答");
            Ok(await Soon(() => (bool)Get(World(), "MayStart"), 8), "拨回来：又能来找他了", Waiting());
            await Marks();
            await TalkWindows(mod);
        }

        // 停着的要标出来：不收菜单，拨一下当场就变；设置页跟着变
        async Task Marks()
        {
            string Names() => string.Join("、", Quick().Items.OfType<MenuItem>().Where(x => x.IsCheckable).Select(m => (m.IsEnabled ? "" : "×") + m.Header));
            string Tip(string name) => (Quick().Items.OfType<MenuItem>().Where(x => x.IsCheckable).First(x => ((string)x.Header).StartsWith(name)).ToolTip as TextBlock)?.Text ?? "";
            await Ui(() => Quick().RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent)));
            string plain = await Ui(Names);
            string talking = await Ui(() => Call(mod, "Talking")?.ToString());
            Ok(talking == "Original" && !plain.Contains('·') && !plain.Contains('×'), "桌面上是 VPet 原版的选项对话、接着模型：快捷设置一项都不停", talking + "：" + plain);
            await Flip("被动应答");
            string now = await Ui(Names);
            Ok(now == "被动应答、×主动搭话 · 暂停、气泡补看、×小委托 · 暂停、自己找事、×安静时段 · 不生效、夜间睡眠、低落动作、小助手、陪写代码 · 部分暂停", "勾上「被动应答」：菜单没收起来，停着的当场标出来", now);
            Ok(await Ui(() => Tip("小委托")) == "「被动应答」时不发布新委托，进行中的照常计算" && await Ui(() => Tip("陪写代码")) == "「被动应答」时她不插话，打开项目照常", "…指上去说得清停了什么、还剩什么", await Ui(() => Tip("小委托") + "｜" + Tip("陪写代码")));
            await Flip("被动应答");
            Ok(await Ui(Names) == plain, "…拨回来，标记都没了", await Ui(Names));
            // 没接模型
            object cfg = Get(mod, "Config"); var key = cfg.GetType().GetProperty("ApiKey"); object was = key.GetValue(cfg);
            key.SetValue(cfg, "");
            await Ui(() => Quick().RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent)));
            string bare = await Ui(Names);
            key.SetValue(cfg, was);
            Ok(bare == "被动应答、主动搭话 · 暂停、气泡补看 · 部分暂停、小委托 · 暂停、自己找事、安静时段、夜间睡眠、低落动作、小助手 · 暂停、陪写代码 · 部分暂停", "没接模型：要模型的都标出来，照样能先拨好", bare);
            await Ui(() => Quick().RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent)));
        }

        // ---------------- 从菜单开局，点到底 ----------------
        async Task Games()
        {
            Ok(Count() == 0 && !File.Exists(Path.Combine(_root, "data", "state", "play.json")), "没玩过：一次请求都没有，也不存东西", Count() + " 次请求");
            Ok(await Ui(() => string.Join("、", _main.ToolBar.MenuDIY.Items.OfType<MenuItem>().Select(m => m.Header))) is "LolisChat、小功能、快捷指令、快捷设置", "右键菜单「自定」里四项，重建也不多出来", await Ui(() => string.Join("、", _main.ToolBar.MenuDIY.Items.OfType<MenuItem>().Select(m => m.Header))));
            Ok((await Ui(() => string.Join("、", _main.ToolBar.MenuDIY.Items.OfType<MenuItem>().First(m => m.Header as string == "快捷指令").Items.OfType<MenuItem>().Select(m => m.Header)))) is "聊天记录　/1、熄屏　/2、截图　/3、工作台　/4、给她看　/6、她的作品　/作品、自定义", "「快捷指令」：开着的都在，小功能里有的不重复", await Ui(() => string.Join("、", _main.ToolBar.MenuDIY.Items.OfType<MenuItem>().First().Items.OfType<MenuItem>().Select(m => m.Header))));
            await Switches();
            Ok(await Ui(() => Menu().Visibility == Visibility.Visible && string.Join("、", Menu().Items.OfType<MenuItem>().Select(m => m.Header)) == "猜拳、掷骰子"), "菜单里有「和她玩」：猜拳、掷骰子");
            double before = (double)Get(morale, "Value");
            int talks = 0;
            Get(mod, "Events").GetType().GetEvent("UserSpoke", Any).AddEventHandler(Get(mod, "Events"), (Action<string>)(_ => talks++));
            Fresh();
            await Ui(() => Menu().Items.OfType<MenuItem>().First().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)));
            bool open = await Soon(() => Knob("石头") != null);
            Ok(open && (await Ui(Face)).Contains("三局两胜") && (await Ui(Face)).Contains("0 : 0") && (await Ui(Face)).Contains("选一个出"), "点「猜拳」：卡片出来了，等他出", await Ui(Face));
            await Where();
            await Shot("1_开局");
            bool wrote = await Soon(() => (bool)Call(GetField(play, "_talk"), "Has", Enum.Parse(T("LolisChat.Features.Play.PlayCue"), "Start")));
            Ok(wrote && Count() == 1, "第一次开局：请她把话写好，只发一次请求", Count() + " 次请求");
            await Shot("2_她出手前");

            Fresh(); TakeOpens();
            int hers = (int)GetField(Match(), "_hers");
            string knob = hands[(hers + 2) % 3];
            await Soon(() => Knob(knob) != null);
            await Ui(() => { var b = Knob(knob); for (int i = 0; i < 3; i++) b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); });
            string mid = await Ui(Face);
            await Shot("3_等她亮");
            Ok(!mid.Contains("[石头]") && await Ui(() => Knob("石头") == null) && mid.Contains("0 : 0"), "他出了手、还没亮：不能再点，比分还是原来的", mid);
            await Soon(() => Knob("石头") != null, 10);
            string face = await Ui(Face);
            await Shot("4_赢一回合");
            Ok(face.Contains("1 : 0") && face.Contains("这回合你赢") && Rounds() == 1, "连点三下只算一次；亮出来 1:0", face + "；回合 " + Rounds());
            await Settle();
            string graphs = Regex.Replace(Played(), @"(Default\+? ?)+", "");
            Ok(Regex.IsMatch(graphs, @"rpsready rps" + new[] { "rock", "scissors", "paper" }[hers]), "动作：晃拳头，接着亮她真出的那一下（正要开口的，说出来再晃）", Played());
            await Hand(0);
            Ok((await Ui(Face)).Contains("平了") && (await Ui(Face)).Contains("1 : 0"), "平了：不计分", await Ui(Face));
            await Shot("5_平了");
            await Settle();
            await Hand(1);
            await Shot("6_赢了");
            Ok((await Ui(Face)).Contains("你赢了 2:0") && (await Ui(Face)).Contains("[再来一局]") && (await Ui(Face)).Contains("[收起]"), "两胜：写着你赢了，能再来", await Ui(Face));
            await Soon(() => Kinds("play.reward").Count == 1);
            await Heard("你输了第"); await Settle();
            Ok(Kinds("play.reward").SequenceEqual(new[] { "一起玩 · 猜拳" }) && Math.Abs((double)Get(morale, "Value") - before - 1) < 0.05, "玩一局：心气 +1，记一条", $"{before} → {Get(morale, "Value")}；{string.Join("｜", Kinds("play.reward"))}");
            Ok(talks == 0, "玩一局不算他说了话：陪聊委托、聊天的心气都不动", talks + " 次");
            string[] said = TakeOpens();
            Ok(said.Length is 1 or 2 && said[^1].StartsWith("你输了第"), "输给他：说一句输了的话（不和别的气泡抢）", string.Join("｜", said));
            Ok(await Command(mod, "小游戏") is var now && now.Contains("猜拳 1 局（他赢 1）") && now.Contains("1/3"), "记着：一局，他赢，今天发过一次", now);

            // 连玩：开场只说一次，一分钟最多一句，心气一天三次
            TakeOpens();
            for (int i = 0; i < 3; i++) { await Tap("再来一局"); await Hand(i == 1 ? -1 : 1); await Hand(i == 1 ? -1 : 1); if (i == 1) await Shot("7_输了"); await Settle(); }
            string[] quick = TakeOpens();
            Ok(quick.All(s => !s.StartsWith("开局")) && quick.Length <= 1, "接着玩：不再说开场，一分钟里最多说一句", string.Join("｜", quick));
            Ok(!NoPack && Regex.IsMatch(Played(), "rps(rock|scissors|paper) rpsready"), "他手快：她还伸着手，接着晃下一回合", Played());
            Ok(Kinds("play.reward").Count == 3, "四局：心气只发三次", Kinds("play.reward").Count.ToString());
            await Pass(61); await Quiet(); TakeOpens();
            await Tap("再来一局"); await Hand(-1); await Hand(-1); await Heard("你赢了第"); await Settle();
            said = TakeOpens();
            Ok(said.Length == 1 && said[0].StartsWith("你赢了第"), "过了一分钟，她赢了：又说一句", string.Join("｜", said) + "；" + Played());

            // 骰子
            Fresh();
            await Begin("骰子");
            await Shot("8_骰子");
            await Tap("掷");
            await Task.Delay(150); await Shot("9_骰子转着");
            for (int i = 0; i < 20 && !await Ui(() => Knob("再来一局") != null); i++) { await Soon(() => Knob("再来一局") != null || Knob("掷") != null, 8); if (await Ui(() => Knob("掷") != null)) await Tap("掷"); }
            face = await Ui(Face);
            await Shot("10_骰子亮了");
            Ok((face.Contains("你赢了") || face.Contains("你输了")) && Regex.Replace(Played(), @"(Default\+? ?)+", "").StartsWith("dice"), "掷骰子：一把定胜负，她摇骰子", face + "；" + Played());
            await Settle();

            // 她在干别的：动作照样有，做完接着干
            await Quiet(); await AtWork(); Fresh();
            await Begin("猜拳"); await Hand(1); await Hand(1); await Soon(() => _main.DisplayType.Type == GraphInfo.GraphType.Work, 10); await Task.Delay(600);
            Ok(Regex.Matches(Played(), "rpsready").Count == 2 && Regex.IsMatch(Played(), "rps(rock|scissors|paper)") && await Ui(() => _main.State == PetMain.WorkingState.Work), "她干着活时玩：每回合都晃拳头、亮出来，做完接着干", Played());
            await Ui(() => { _main.State = PetMain.WorkingState.Nomal; _main.DisplayToNomal(); }); await Quiet(); Fresh();
            await Ui(() => _main.Display("walk", GraphInfo.AnimatType.B_Loop, _main.DisplayBLoopingForce));
            await Begin("猜拳"); await Hand(1); await Hand(1); await Settle();
            Ok(Regex.Matches(Played(), "rpsready").Count == 2, "她走着路时玩：站住，照样有动作", Played());

            // 摇到一半被摸头：照样亮
            await Begin("猜拳");
            var hand = Hand(1);
            await Soon(() => _main.DisplayType.Name == "rpsready", 5);
            await Ui(() => _main.DisplayTouchHead());
            Ok(await hand && (await Ui(Face)).Contains("1 : 0"), "晃拳头时被摸头：过几秒照样亮", await Ui(Face));
            await Quiet();

            // 全屏
            _full = true; await Task.Delay(1500);
            Ok(await Ui(() => Card() == null), "他进了全屏：卡片收着");
            _full = false;
            Ok(await Soon(() => Knob("石头") != null, 4) && (await Ui(Face)).Contains("1 : 0"), "回来了：还是那一局", await Ui(Face));

            // 正聊着天
            TakeOpens(); await Pass(61);
            _onAsk = () => Thread.Sleep(9000);
            var chat = SayAs(mod, "在忙什么呢");
            await Soon(() => (bool)Get(Get(mod, "Agent"), "Busy"));
            await Soon(() => LastState().Contains("正在玩"));   // 请求到了再看
            string state = LastState();
            Ok(state.Contains("你们正在玩猜拳（三局两胜），现在你 0:1"), "玩到一半跟她说话：她知道正在玩、几比几", state);
            await Hand(1);
            bool busy = (bool)Get(Get(mod, "Agent"), "Busy");
            await Task.Delay(500);
            said = TakeOpens();
            Ok(busy && (await Ui(Face)).Contains("你赢了") && !said.Any(s => s.Contains("第")), "她正想着怎么回他：游戏照样玩完，不插话", string.Join("｜", said) + (busy ? "" : "（没赶上她在想）"));
            await chat; await Quiet();
            await Tap("收起");
            Ok(await Soon(() => Card() == null), "点「收起」：没了");

            // 关掉的 × 、没玩完的不算
            string total = await Command(mod, "小游戏");
            await Begin("猜拳"); await Hand(1); await Tap("✕");
            Ok(await Soon(() => Card() == null) && Regex.Replace(await Command(mod, "小游戏"), "现在.*", "") == Regex.Replace(total, "现在.*", ""), "玩到一半收了：不算", await Command(mod, "小游戏"));
            await Begin("猜拳"); await Due();
            Ok(await Ui(() => Card() == null), "开了一直不点：到时间自己收");
            await Settle();

            // 睡着、出门
            await Ui(() => _main.State = PetMain.WorkingState.Sleep); TakeOpens();
            await Command(mod, "小游戏 猜拳"); await Soon(() => { lock (_opens) return _opens.Count > 0; });
            said = TakeOpens();
            Ok(await Ui(() => Card() == null) && said.Any(s => s.Contains("睡着了")), "她睡着：不开，说明一句", string.Join("｜", said));
            await Ui(() => { _main.State = PetMain.WorkingState.Nomal; _main.DisplayToNomal(); }); await Quiet();

            // 打字、斜杠
            int asks = Count();
            await Ui(() => Call(Get(mod, "TalkBox"), "Responded", "来猜拳吧"));
            Ok(await Soon(() => Knob("石头") != null) && Count() == asks, "跟她说「来猜拳吧」：直接开，不问模型", Count() - asks + " 次请求");
            await Tap("✕");
            await Ui(() => Call(Get(mod, "TalkBox"), "Responded", "/骰子"));
            Ok(await Soon(() => Knob("掷") != null) && Count() == asks, "「/骰子」也行", Count() - asks + " 次请求");
            await Tap("✕"); TakeOpens();
            await SayAs(mod, "输的人学猫叫，来猜拳！");
            await Soon(() => { lock (_opens) return _opens.Count > 0; }); await Quiet();
            said = TakeOpens();
            Ok(await Soon(() => Knob("石头") != null) && Count() == asks + 1 && LastState().Contains("学猫叫") && LastState().Contains("你们正在玩猜拳") && said.Length == 1, "长一点的话里叫她玩：开一局，这句照样说给她听（实况里有在玩），她只接这一句", Count() - asks + " 次请求｜" + LastState() + "｜" + string.Join("｜", said));
            await Tap("✕");

            // 一阵一条
            Ok(Kinds("play.session").Count == 0, "还在这一阵里：先不写");
            await Pass(31 * 60); await Pass(31);
            await Soon(() => Kinds("play.session").Count > 0);
            await Pass(31);
            var sessions = Kinds("play.session");
            Ok(sessions.Count == 1 && Regex.IsMatch(sessions[0], @"^一起玩 · 猜拳 8 局（你赢 6 局），骰子 1 局（你赢 [01] 局）$"), "过了半小时：这一阵合成一条", string.Join("｜", sessions));

            // 关掉
            Cfg().GetType().GetProperty("Enabled").SetValue(Cfg(), false);
            Ok(await Ui(() => Menu().Visibility == Visibility.Collapsed), "关了：菜单里没有");
            asks = Count();
            await SayAs(mod, "来猜拳吧");
            TakeOpens();
            Ok(Count() == asks + 1 && await Ui(() => Card() == null), "关了：「来猜拳吧」当普通聊天", Count() - asks + " 次请求");
            await Ui(() => Call(Get(mod, "TalkBox"), "Responded", "/骰子")); await Heard("（没有");
            said = TakeOpens();
            Ok(said.Any(s => s.Contains("没有 /骰子 这条指令") && !s.Contains("/猜拳")) && await Ui(() => Card() == null), "关了：「/骰子」当没有这条指令", string.Join("｜", said));
        }

        // ---------------- 她来叫他玩 ----------------
        async Task Invited()
        {
            string Ask() => Path.Combine(_root, "data", "state", "play.json");
            await Command(mod, "小游戏 问"); await Task.Delay(3000);
            Ok(await Ui(() => Card() == null) && TakeOpens().Length == 0, "话还没写好：不来叫");
            await Win(); await Soon(() => Kinds("play.reward").Count == 1);
            await Soon(() => File.Exists(Ask())); await Quiet(); await Tap("收起"); await Quiet();
            TakeOpens();
            int asks = Count();
            string[] said; bool came;
            object desk = GetField(play, "_desk");
            Func<string> why = () => (string)Call(desk, "Describe");
            object Asked() => Get(Get(GetField(desk, "_file"), "Value"), "Ask");
            void Ripe() => Set(Asked(), "After", DateTime.MinValue);   // 不再等那几个小时
            async Task Reset() { object a = Asked(); foreach (var (k, v) in new (string, object)[] { ("Day", ""), ("Tries", 0), ("Said", false), ("Misses", 0), ("PausedUntil", DateTime.MinValue) }) Set(a, k, v); await Pass(31 * 60); }
            async Task<bool> Natural(int minutes) { for (int i = 0; i < minutes; i++) { Calm(); Forward(60); await Task.Delay(700); if (await Ui(() => Knob("来") != null)) return true; } return false; }
            void Invites(bool on) => Cfg().GetType().GetProperty("Invites").SetValue(Cfg(), on);

            async Task<bool> Invite() { await Pass(120); TakeOpens(); await Command(mod, "小游戏 问"); return await Soon(() => Knob("来") != null, 25); }
            if (Part == "自来") { await Herself(); return; }
            if (Part == "时候") { await Moments(); return; }

            came = await Invite();
            said = TakeOpens();
            await Shot("11_她来叫");
            Ok(came && said.Length == 1 && said[0].StartsWith("找他玩第") && Count() == asks, "她来叫他玩：说一句，卡片等他答，不花请求", string.Join("｜", said) + "；" + await Ui(Face));
            List<string> History() => ((System.Collections.IEnumerable)Get(Get(mod, "History"), "Messages")).Cast<object>().Select(m => (string)Get(m, "Content")).ToList();
            await Soon(() => History().Any(h => h.StartsWith("找他玩第")));
            Ok(History().Any(h => h.StartsWith("找他玩第")), "她说的这句进了历史", string.Join(" / ", History().TakeLast(2)));
            await Ui(() => Call(Get(mod, "TalkBox"), "Responded", "好啊"));
            Ok(await Soon(() => Knob("石头") != null || Knob("掷") != null) && Count() == asks, "打字「好啊」：开局，不问模型", await Ui(Face));
            await Task.Delay(600);
            Ok(!TakeOpens().Any(s => s.StartsWith("开局")), "她叫的那句就是开场，不再说一遍");
            await Tap("✕"); await Quiet();

            await Invite();
            await Ui(() => Call(Get(mod, "TalkBox"), "Responded", "不了"));
            Ok(await Soon(() => Card() == null) && Count() == asks, "「不了」：收了，不问模型");
            await Quiet();
            Ok(await Invite() && await Tap("来") && await Soon(() => Knob("石头") != null || Knob("掷") != null), "点「来」：开局");
            await Tap("✕"); await Quiet();
            came = await Invite();
            asks = Count();
            await SayAs(mod, "今天好冷");
            await SayAs(mod, "好啊");
            Ok(came && Count() >= asks + 2 && await Ui(() => Knob("来") != null), "聊过别的以后再说「好啊」：照常聊天，卡片还在", $"{(came ? "" : "她没来叫；")}{Count() - asks} 次请求；{await Ui(Face)}");
            await Tap("不了"); await Quiet();

            // 轮到她自己来：过了随机等的时间、他在、闲着
            async Task Herself()
            {
                await Reset(); TakeOpens();
                came = await Natural(200) || await Soon(() => Knob("来") != null, 10);
                said = TakeOpens();
                Ok(came && said.Count(s => s.StartsWith("找他玩")) == 1, "不催她：三小时里自己来叫一次", string.Join("｜", said) + "；" + why());
                await Tap("不了"); await Quiet();
                Ok(!await Natural(30), "今天叫过了：不再来", why());

                // 起手播到一半他切了全屏、关了开关：不说、不出卡片、不算问过
                foreach (var (what, spoil, mend) in new (string, Action, Action)[] { ("他切了全屏", () => _full = true, () => _full = false), ("他关了开关", () => Invites(false), () => Invites(true)) })
                {
                    bool halfway = false;
                    for (int again = 0; again < 3 && !halfway; again++)   // 机器忙，没赶上起手：再来一次
                    {
                        mend(); await Quiet(); if (await Ui(() => Knob("不了") != null)) await Tap("不了");
                        await Reset(); TakeOpens(); Ripe();
                        var mid = Midway(spoil, 90);
                        bool missed = false;   // 钩子还没挂好她就开口了：卡片都出来了，不用干等
                        for (int i = 0; i < 40 && !mid.IsCompleted && !missed; i++) { Calm(); Forward(31); await Task.Delay(1500); missed = !mid.IsCompleted && await Ui(() => Knob("不了") != null); }
                        halfway = !missed && await mid;
                    }
                    await Task.Delay(3000);
                    said = TakeOpens();
                    Ok(halfway && said.Length == 0 && await Ui(() => Card() == null) && why().Contains("还没问"), $"起手播到一半{what}：不说，不出卡片，不算问过", $"赶上起手 {halfway}；{string.Join("｜", said)}；{why()}");
                    mend(); await Quiet();
                    if (await Ui(() => Knob("不了") != null)) await Tap("不了");
            }

            }

            async Task Moments()
            {
                // 等他答的那两分钟：看见了没理，算一次没玩成；他一直在全屏、没看见，不算
                int Misses() => (int)Get(Asked(), "Misses");
                await Reset();
                came = await Invite(); await Due(); await Soon(() => Misses() == 1, 3);
                Ok(came && await Ui(() => Card() == null) && Misses() == 1, "看见了没理：卡片自己收，算一次没玩成", why());
                await Quiet();
                came = await Invite(); _full = true; await Soon(() => Card() == null, 4); await Due();
                _full = false; await Task.Delay(1500);
                Ok(came && await Ui(() => Card() == null) && Misses() == 1, "他一直在全屏、没看见：收了，不算", why());
                await Quiet();

                // 他在写代码：「陪写代码」没开也不来
                _front = (4, "code", "虚构.cs"); await Reset(); Ripe();
                bool never = !await Natural(12);
                string writing = await Command(mod, "小游戏");
                Ok(never && writing.Contains("在写代码"), "他在写代码（没开陪写）：不来", writing);
                _front = (4, "notepad", "虚构文档 - 记事本");

                // 一局没打完：再想说话也先不说；收了就照常说
                SetField(drive, "_rand", (Func<double>)(() => 0));   // 每次都摇中
                async Task<int> Urge() { int had = Count(); for (int i = 0; i < 4 && Count() == had; i++) { Call(drive, "Restore", 120.0, DateTime.MinValue); Forward(31); await Task.Delay(1500); } return Count() - had; }
                await Quiet(); Forward(50 * 60);
                Call(drive, "Restore", 80.0, DateTime.MinValue);
                await Begin("猜拳");
                Ok((double)Get(drive, "Value") < 5, "他开了一局：开口欲清零", Get(drive, "Value").ToString());
                int mum = await Urge();
                int shut = Count();   // 从收起那一刻数：等她站好的工夫，她可能已经开口了
                await Tap("✕"); await Quiet();
                if (Count() == shut) await Urge();
                int then = Count() - shut;
                Ok(mum == 0 && then >= 1, "一局没打完：不找别的话说；收了照常", $"玩着时 {mum} 次请求，收了以后 {then} 次");
                await Quiet();

                // 关了开关
                Invites(false);
                await Reset(); Ripe();   // 别的都凑齐了，只差开关
                Ok(!await Natural(15), "关了「她会主动找你玩」：不来", why());
            }
        }

        // ---------------- 没装动作包，模型也一直不回 ----------------
        async Task Bare()
        {
            _hang = true;
            double before = (double)Get(morale, "Value");
            await Win(); await Settle();
            Ok((await Ui(Face)).Contains("你赢了 2:0"), "没装动作包、模型不回：照样玩完", await Ui(Face));
            await Soon(() => Kinds("play.reward").Count == 1);
            Ok(Math.Abs((double)Get(morale, "Value") - before - 1) < 0.05 && TakeOpens().Length == 0, "心气照加，没写好的话不说", string.Join("｜", TakeOpens()));
            Ok(!Played().Contains("rps"), "没有出拳的动画：直接亮", Played());
            await Tap("再来一局"); await Hand(-1); await Hand(-1); await Settle();
            Ok(Count() == 1, "话没写成：两小时里不再写", Count() + " 次请求");
        }

        // ---------------- 位置和样子 ----------------
        async Task Where()
        {
            (double cardL, double cardR, double petL, double petR, double cardB, double petB) At() { var c = Card(); var p = Application.Current.MainWindow; return (c.Left, c.Left + c.ActualWidth, p.Left, p.Left + p.ActualWidth, c.Top + c.ActualHeight, p.Top + p.ActualHeight); }
            var a = await Ui(At);
            Ok(a.cardR <= a.petL + 8.5 && a.cardR >= a.petL && Math.Abs(a.cardB - a.petB - 8) < 1, "卡片贴在她窗口左边，底边对齐，不盖住她", a.ToString());
            _room = new Rect(a.petL - 60, -7000, 3000, 3000);
            await Ui(() => { Application.Current.MainWindow.Top += 1; });
            var b = await Ui(At);
            Ok(b.cardL >= b.petR - 8.5 && b.cardL <= b.petR, "左边放不下：去右边", b.ToString());
            _room = new Rect(-7000, -7000, 3000, 3000);
            await Ui(() => { Application.Current.MainWindow.Top -= 1; });
        }
        async Task Shot(string name)
        {
            string dir = Environment.GetEnvironmentVariable("LOLIS_RIG_SHOTS");
            if (string.IsNullOrEmpty(dir)) return;
            Directory.CreateDirectory(dir);
            await Ui(() =>
            {
                if (Card() is not Window w) return;
                w.UpdateLayout();   // 刚换的内容还没排版，直接画是空的
                var e = (FrameworkElement)w.Content;
                double W = w.ActualWidth, H = w.ActualHeight;
                var v = new DrawingVisual();
                using (var dc = v.RenderOpen())
                    foreach (int side in new[] { 0, 1 })
                    {
                        dc.PushTransform(new TranslateTransform(side * W, 0));
                        dc.DrawRectangle(new SolidColorBrush(side == 0 ? Color.FromRgb(0xF7, 0xDF, 0xE2) : Color.FromRgb(0x30, 0x38, 0x4A)), null, new Rect(0, 0, W, H));
                        dc.DrawRectangle(new VisualBrush(w) { Stretch = Stretch.None, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, W, H) }, null, new Rect(0, 0, W, H));
                        dc.Pop();
                    }
                var bmp = new RenderTargetBitmap((int)(W * 4), (int)(H * 2), 192, 192, PixelFormats.Pbgra32);
                bmp.Render(v);
                var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bmp));
                using var file = File.Create(Path.Combine(dir, name + ".png"));
                png.Save(file);
            });
        }
    }
}
