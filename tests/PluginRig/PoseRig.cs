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
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LinePutScript;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;
using PetMain = VPet_Simulator.Core.Main;

/// <summary>
/// 姿势接得对不对：真的 VPet 主控件放在屏幕外面，装一套小色块做的假动画（名字、分段和真的一样，一段零点几秒），看它一段段播了什么。
/// 坐着答、侧躺着答、听他打字、准备睡觉时说话、说梦话、悄悄话、举牌子，伸着手等他点（PoseHand.cs）；说到一半被摸头、被叫醒；没装动作包时和以前一样。
/// 顺便看气泡的回执（IShowReceipt）准不准：起手播到一半改主意、被打断、下一句开头一模一样。
///   PluginRig pose &lt;dll 文件夹&gt; &lt;工作文件夹&gt;             PART=坐 | 听 | 睡 | 举 | 说（气泡的回执）| 低落 | 伸手 | 事、想（PoseCue.cs）| 忙、应（PoseBusy.cs）| 账（PoseLedger.cs）| 没装（没装动作包）| 真包（PoseReal.cs，要另给 PACK）；几段分开跑，可以同时
/// </summary>
internal static partial class Program
{
    private static readonly string Part = Environment.GetEnvironmentVariable("PART");
    private static bool NoPack => Part == "没装";
    /// <summary>这一段里她会低落：要有低落的站姿、样子跟着心气走。</summary>
    private static bool Blue => Part is "低落" or "事" or "待" or "起" || RulesPart || RealPack != null && Part is not ("真包4" or "真包5" or "真包6" or "真包7");
    private static Main _main;
    private static string Pack => RealPack ?? Path.Combine(_root, "pack");

    /// <summary>做一段假动画：几张纯色小图。</summary>
    private static void Clip(string root, string folder, int frames = 3, int ms = 80)
    {
        string dir = Directory.CreateDirectory(Path.Combine(root, folder)).FullName;
        for (int i = 0; i < frames; i++)
        {
            var bmp = BitmapSource.Create(16, 16, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, Enumerable.Repeat((byte)(40 + i * 30 + folder.Length), 16 * 16 * 4).ToArray(), 64);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using var f = File.Create(Path.Combine(dir, $"x_{i:000}_{ms}.png"));
            png.Save(f);
        }
    }

    private static Main RealPet(GameCore core)
    {
        string pet = Path.Combine(_root, "pet");
        if (WithCore)   // 真的 VPet 动画，加真的动作包
        {
            GraphCore.CachePath = Directory.CreateDirectory(Path.Combine(_root, "..", "..", "真动画的缓存")).FullName; TakeCache();
            var all = new PetLoader(new LpsDocument("pet#vup:|intor#x:|path#x:|petname#小测:|\ntouchhead:|px#159:|py#16:|sw#189:|sh#178:|\ntouchbody:|px#166:|py#206:|sw#163:|sh#136:|\nraisepoint:|happy_x#290:|happy_y#128:|\n"), new DirectoryInfo(_root));
            all.path.Clear();
            all.path.Add(Path.Combine(Pack, "pet", "vup"));
            return Open(core, all, 250, also: g => { foreach (string part in LibraryPart ? AllParts : CoreParts.Append(@"WORK\Study").Concat(CutParts)) PetLoader.LoadGraph(g, new DirectoryInfo(Path.Combine(CoreArt, part)), CoreArt); });
        }
        Clip(pet, @"Default\Nomal\1");
        foreach (string three in new[] { @"State\StateONE", @"State\StateTWO", "Sleep", "Think", "Touch_Head", @"Say\Self", @"Say\Shy", @"Say\Serious", @"Say\Shining", @"WORK\Study", @"Music", @"MOVE\walk" })
            foreach (string part in "ABC".Select(c => c + "_Nomal")) Clip(pet, Path.Combine(three, part), three.StartsWith("Say") && part[0] == 'A' ? 10 : 3);   // 说话的起手长一点，来得及在中间打断
        if (Part == "低落") { Clip(pet, @"IDEL\squat\Nomal"); Clip(pet, @"IDEL\squat\PoorCondition"); Clip(pet, @"IDEL\bubbles"); }   // 蹲下有低落的画，吹泡泡没有（和 VPet 自带的一样）
        else Clip(pet, @"IDEL\squat");
        if (Blue) Clip(pet, @"Default\PoorCondition\1");
        if (!NoPack && RealPack == null)
        {
            foreach (string pose in new[] { "sittalk", "listen", "talkwhisper", "sleeptalk", "dreamtalk", "showcard" }) foreach (string part in "ABC".Select(c => c.ToString())) Clip(Pack, Path.Combine(@"pet\vup\Common", pose, part));
            Clip(Pack, @"pet\vup\Common\nod\Nomal"); Clip(Pack, @"pet\vup\Common\pout\Nomal"); Clip(Pack, @"pet\vup\Common\pout\PoorCondition");
            Clip(Pack, @"pet\vup\IDEL\tea\Nomal"); Clip(Pack, @"pet\vup\IDEL\tea\PoorCondition", 1, 1000);   // 低落那份只有一张：占位的
            foreach (string pose in new[] { "sittalk", "talkwhisper", "sleeptalk", "dreamtalk" }) Clip(Pack, Path.Combine(@"pet\vup\Common", pose + "hold", "B"));
            HandClips();
            if (Part is "事" or "试" or "想" or "页") CueClips();
            if (Part == "页") Clip(Pack, @"pet\vup\Common\giggle\Nomal");
            if (Part is "忙" or "应") BusyClips();
            if (Part == "事") Clip(pet, @"IDEL\pinch");
            if (Part is "零点动作" or "零点不做")   // VPet 自己升级那段的真图，和真的一样放在 pet\vup 里
                foreach (var f in new DirectoryInfo(Path.Combine(CoreArt, "LevelUP", "Happy")).GetFiles("*.png")) f.CopyTo(Path.Combine(Directory.CreateDirectory(Path.Combine(Pack, "pet", "vup", "LevelUP", "Happy")).FullName, f.Name), true);
            if (Part == "过节") Clip(Pack, @"pet\vup\Common\cheer\Nomal", 6, 100);
            if (RulesPart) { RuleClips(pet); Clip(Pack, @"pet\vup\Common\sleeppeek\Nomal", 4); }
            if (Part is "待" or "起") StayClips();
            if (Part == "低落") { Clip(Pack, @"pet\vup\IDEL\snack\Nomal"); Clip(Pack, @"pet\vup\IDEL\snack\PoorCondition"); LowClips(); }
            File.WriteAllText(Path.Combine(Pack, "pet", "showcard.json"), """{"left":0.3,"top":0.5,"width":0.4,"height":0.25}""");
        }
        GraphCore.CachePath = Folder("cache");
        var loader = new PetLoader(new LpsDocument("pet#vup:|intor#x:|path#x:|petname#小测:|\ntouchhead:|px#159:|py#16:|sw#189:|sh#178:|\ntouchbody:|px#166:|py#206:|sw#163:|sh#136:|\nraisepoint:|happy_x#290:|happy_y#128:|\n"), new DirectoryInfo(_root));
        loader.path.Clear();
        loader.path.Add(pet);
        if (!NoPack) loader.path.Add(Path.Combine(Pack, "pet", "vup"));
        return Open(core, loader, RealPack != null || Part is "零点动作" or "零点不做" ? 250 : 100);
    }

    /// <summary>真的主控件，放在屏幕外面。</summary>
    /// <param name="alive">让它自己过日子：VPet 的十五秒一拍也接上（数值会动、自己动一动、干完活收工）。</param>
    private static Main Open(GameCore core, PetLoader loader, int size, bool alive = false, Action<GraphCore> also = null)
    {
        core.Graph = loader.Graph(size, Dispatcher.CurrentDispatcher);
        also?.Invoke(core.Graph);
        core.Controller = alive ? DispatchProxy.Create<IController, Living>() : DispatchProxy.Create<IController, Presser>();
        if (Blue) core.Save = new GameSave_VPet("小测") { Likability = 50 };   // 样子跟着心气的补丁挂在它上面
        core.TouchEvent = new List<TouchArea>();
        var main = new Main(core);
        new HarmonyLib.Harmony("lolischat.rig.pose").Patch(typeof(MessageBar).GetMethods().First(m => m.Name == "Show" && m.GetParameters().Length == 4),
            postfix: new HarmonyLib.HarmonyMethod(typeof(Program).GetMethod(nameof(OnOpen), Any)));
        main.GraphDisplayHandler += OnShown;
        var window = new Window { Width = 500, Height = 500, Left = -6000, Top = -6000, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None, Content = main };
        window.Show();
        main.Load_0_BaseConsole();
        main.Load_2_WaitGraph().Wait();
        if (alive) main.Load_3_BindingTimer();
        main.Load_4_Start();
        return _main = main;
    }

    /// <summary>低落的画：记笔记两份都有；摊手只有低落那一份。</summary>
    private static void LowClips()
    {
        Clip(Pack, @"pet\vup\IDEL\note\Nomal"); Clip(Pack, @"pet\vup\IDEL\note\PoorCondition"); Clip(Pack, @"pet\vup\Common\shrug\PoorCondition");
    }

    private static async Task Pose(object mod)
    {
        void Ok(bool ok, string what, string got = null) { Console.WriteLine((ok ? "通过" : "不对") + "  " + what + (ok || got == null ? "" : "\n    实际：" + got)); if (!ok) _wrong++; }
        Task<bool> Till(Func<bool> ok, double seconds = 8) => Soon(ok, seconds);
        bool At(GraphInfo.GraphType type, GraphInfo.AnimatType? part = null) => _main.DisplayType.Type == type && (part == null || _main.DisplayType.Animat == part);
        bool In(string name, GraphInfo.AnimatType part) => _main.DisplayType.Name == name && _main.DisplayType.Animat == part;
        Task<bool> Home() => Till(() => At(GraphInfo.GraphType.Default), 20);
        void Fresh() { lock (_played) _played.Clear(); }
        // 刚站好的那一下就叫她坐，两段动画会撞在一起：等她站稳，没坐成再坐一次
        async Task Sit()
        {
            for (int i = 0; i < 3; i++)
            {
                await Home(); await Task.Delay(200);
                await Ui(() => _main.DisplayIdel_StateONE());
                if (await Till(() => At(GraphInfo.GraphType.StateONE, GraphInfo.AnimatType.B_Loop), 3)) break;
            }
            Fresh();
        }
        async Task Stand() { await Ui(() => { _main.State = PetMain.WorkingState.Nomal; _main.DisplayToNomal(); }); await Home(); await Task.Delay(200); Fresh(); }
        TextBox input = await Ui(() => (TextBox)Fields(Get(mod, "TalkBox").GetType()).First(f => f.Name == "tbTalk").GetValue(Get(mod, "TalkBox")));
        async Task Type(string text) { foreach (char c in text) { await Ui(() => input.Text += c); await Task.Delay(150); } }
        void Slow(int ms = 900) => _onAsk = () => Thread.Sleep(ms);
        Task Say(string text) => Task.Run(() => Call(mod, "Say", text));
        string Bubble() => (_main.MsgBar as MessageBar) is { IsVisible: true } b ? b.TText.Text : "";
        const string C = @"\+?";
        async Task Match(string what, string pattern, double seconds = 20)
        {
            var want = new Regex(@"^((Default|StateONE\.B|StateTWO\.B)\+? )*" + pattern.Replace(".", @"\.").Replace(" ", C + " ") + C + "( |$)");
            // 起手时赶上她原来那段动画（站着、坐着、睡着）正好播完，会再起手（最多两次）：当一次看。干着活、跟着音乐跳时，顶掉它的是那一段
            string Once() => Regex.Replace(Regex.Replace(Played(), @"(\S+\.[AC])(?: (?:StateONE\.B|StateTWO\.B|sleep\.B|Default)\+? \1)+", "$1"), @"\b(proud|wavehi)(?: (?:study|music|walk)\.B\+? \1){1,2}(?= |$)", "$1");
            bool ok = await Till(() => want.IsMatch(Once()), seconds);
            Ok(ok, what, Played() + (ok ? "" : "\n    时间：" + Timeline()));
        }
        await Home(); await FreeCache();

        if (NoPack)
        {
            await Sit(); Slow(); _script.Enqueue("好呀。");
            await SayAs(mod, "在吗");
            await Match("没装动作包：坐着时照旧站起来想、站着答", "think.A think.B think.C self.A self.B self.C Default");
            await Sit(); _script.Enqueue("[悄悄话]告诉你一个秘密。");
            await Type("在吗在吗"); await Task.Delay(600);
            Ok(!Played().Contains("listen") && !Played().Contains("sittalk"), "没装动作包：打字时什么都不做", Played());
            string rule = (string)T("LolisChat.Core.MoodTag").GetProperty("TalkRule", Any).GetValue(null);
            Ok(!rule.Contains("悄悄话") && !rule.Contains("泄气") && !rule.Contains("击掌"), "没装动作包：给她的规矩里没有新动作");
            await Done(); return;
        }

        if (Part == "坐") await Sitting();
        else if (Part == "听") await Listening();
        else if (Part == "睡") await Sleeping();
        else if (Part == "举") await Showing();
        else if (Part == "说") await Receipts();
        else if (Part == "让路")
        {
            await Stand();
            var ask = new Ask();
            var sent = Midway(() =>
            {
                _main.NowWork = new GraphHelper.Work { Type = GraphHelper.Work.WorkType.Study, Name = "虚构活", Graph = "study", Time = 60 };
                _main.State = PetMain.WorkingState.Work; _main.DisplayToNomal();
                Shoved();
            });
            const string work = "起手被干活和摸头接连打断。";
            await Task.Run(() => Call(Get(mod, "Speech"), "Say", work, null, ask.Receipt));
            bool began = await sent;
            await Task.Delay(1200);
            Ok(began && Played().Contains("study") && Played().Contains("touch_head") && Opens(work) == 0, "干活后还未补气泡就被别的动作打断：不再补", Played());
            await Stand();
            await Ui(() => Set(Get(Get(Get(mod, "Settings"), "Bubble"), "Value"), "OwnBubble", true));
            var cancel = new Ask { Last = false };
            const string text = "这句最终取消。";
            await Task.Run(() => Call(Get(mod, "Speech"), "Say", text, null, cancel.Receipt));
            bool dropped = await Till(() => cancel.Said == "问 再问");
            var bar = (MessageBar)_main.MsgBar;
            await Ui(() => bar.Show("别人", new string(text.AsSpan()), null, null));
            await Task.Delay(450);
            Ok(dropped && await Ui(() => Pixels(bar) > 1000), "取消后其他模组说出相同文字：原气泡仍然可见", await Ui(() => Pixels(bar).ToString()));
        }
        else if (Part == "低落") await Downcast();
        else if (Part == "伸手") await Reaching(mod, Stand, Sit, async text => { if (text.Length == 0) await Ui(() => input.Text = ""); else await Type(text); }, Match, (good, what, got) => Ok(good, what, got));
        else if (Part == "事") await Cues(mod, Stand, (good, what, got) => Ok(good, what, got));
        else if (Part == "页") await ActsPage(mod, Stand, (good, what, got) => Ok(good, what, got));
        else if (Part == "试") await CueCommand(mod, Stand, (good, what, got) => Ok(good, what, got));
        else if (Part is "饿" or "插话") await Hungry(mod, Stand, (good, what, got) => Ok(good, what, got));
        else if (Part == "想") await Thoughts(mod, Stand, Sit, Match, (good, what, got) => Ok(good, what, got));
        else if (Part == "忙") await Busy(mod, Stand, Match, (good, what, got) => Ok(good, what, got));
        else if (Part == "应") await Answering(mod, Stand, Sit, Match, (good, what, got) => Ok(good, what, got));
        else if (Part is "待" or "起") await Staying(mod, Stand, async text => { if (text.Length == 0) await Ui(() => input.Text = ""); else await Type(text); }, Match, (good, what, got) => Ok(good, what, got));
        else if (Part == "账") await Ledger(mod, Stand, (when, seconds) => Till(when, seconds), (good, what, got) => Ok(good, what, got));
        else if (RulesPart) await Rules(mod, Stand, (good, what, got) => Ok(good, what, got));
        else if (CutsPart) await Cuts(mod, Stand, SayAndSit, (good, what, got) => Ok(good, what, got));
        else if (LibraryPart) await WholeLibrary(mod, (good, what, got) => Ok(good, what, got));
        else if (Part is "真包4" or "真包5" or "真包6" or "真包7") await RealFine(mod, Stand, (good, what, got) => Ok(good, what, got));
        else if (RealPack != null) await RealLow(mod, Stand, Type, (good, what, got) => Ok(good, what, got));
        else throw new ArgumentException("PART 要给一段");
        await Done();

        async Task SayAndSit(string text) { await Sit(); await Say(text); }

        async Task Sitting()
        {
            await Sit(); Slow(); _script.Enqueue("好呀，那我就在这儿陪你待一会儿。");
            await SayAs(mod, "陪我坐会儿");
            await Match("坐着时来了话：坐着等、坐着答，停一会儿再起来；全程没有站姿", "sittalk.A sittalkhold.B sittalk.B sittalkhold.B sittalk.C StateONE.B StateONE.C Default");

            await Home(); await Ui(() => _main.DisplayIdel_StateONE()); await Till(() => At(GraphInfo.GraphType.StateONE, GraphInfo.AnimatType.B_Loop));
            await Ui(() => _main.DisplayIdel_StateTWO(_main.DisplayType.Name)); await Till(() => At(GraphInfo.GraphType.StateTWO, GraphInfo.AnimatType.B_Loop)); Fresh();
            await Say("（懒洋洋）怎么啦？");
            await Match("侧躺着开口：先坐起来再说，说完回到坐着", "StateTWO.C sittalk.A sittalk.B sittalkhold.B sittalk.C StateONE.B StateONE.C");

            await Sit(); string sat = _main.DisplayType.Name; await Say("赶巧的一句。"); await Till(() => In("sittalk", GraphInfo.AnimatType.A_Start));
            await Task.Run(() => _main.Display(sat, GraphInfo.AnimatType.B_Loop, _main.DisplayBLoopingForce));
            bool again = await Till(() => In("sittalk", GraphInfo.AnimatType.B_Loop), 3);
            Ok(again && Regex.IsMatch(Played(), @"^(sittalk\.A State(ONE|TWO)\.B )+sittalk\.A sittalk\.B"), "起手时她原来那段动画正好也接了下一段：再起手一次，照样坐着说", Played());

            await Sit(); await Say("嗯");
            await Match("只说一个字：说一轮就闭嘴停住", "sittalk.A sittalk.B sittalkhold.B sittalk.C");

            await Sit(); await Say("第一句，说得稍微长一点点。"); await Till(() => In("sittalkhold", GraphInfo.AnimatType.B_Loop)); await Say("第二句接着说。");
            await Match("连着两句：不重新起手", "sittalk.A sittalk.B sittalkhold.B sittalk.B sittalkhold.B sittalk.C");

            await Sit(); await Say("这句话说到一半的时候会被摸头，要说得长一点，再长一点点才行。"); await Till(() => In("sittalk", GraphInfo.AnimatType.B_Loop));
            await Ui(() => _main.DisplayTouchHead());
            await Home(); await Task.Delay(1500);
            Ok(!Played().Substring(Played().IndexOf("touch_head", StringComparison.Ordinal)).Contains("sittalk"), "说到一半被摸头：马上换成摸头，之后不抢回来", Played());
            Ok(await Ui(() => Bubble().StartsWith("这句话说到一半")), "…气泡照样说完", await Ui(Bubble));

            await Sit(); Slow(); _script.Enqueue("[蹲下]哼。");
            await SayAs(mod, "逗你玩");
            await Match("坐着时她自己选了动作：照做动作", "sittalk.A sittalkhold.B squat Default");
            await Ui(() => Set(Get(Get(Get(mod, "Settings"), "Bubble"), "Value"), "SitTalk", false));
            await Sit(); _script.Enqueue("好呀。"); Slow(300);
            await SayAs(mod, "在吗");
            await Match("关掉「坐着也能聊」：和以前一样站起来答", "think.A think.B think.C self.A");   // 后面是 VPet 自己的：话短、电脑忙的时候，它会跳过中间那段直接收尾
            // 「想」的循环和收尾两条线程一起换动画，VPet 会把收尾停掉、不报播完：那句话照样要出来
            await Home(); _script.Enqueue("虚构：我在呢。"); Slow(300);
            var lost = Task.Run(async () => { bool there = await Soon(() => In("think", GraphInfo.AnimatType.C_End), 15); await Ui(() => { foreach (var g in new[] { _main.PetGrid, _main.PetGrid2 }) (g.Tag as IGraph)?.Stop(true); }); return there; });
            await SayAs(mod, "在吗");
            Ok(await lost && await Till(() => Bubble().StartsWith("虚构：我在呢"), 6), "收起「想」的那一段没了回音：话照样说出来", Played());
        }

        async Task Listening()
        {
            await Stand(); await Type("虚构的几个字");
            Ok(await Till(() => In("listen", GraphInfo.AnimatType.B_Loop)), "他在打字：站着听", Played());
            await Task.Delay(500); Forward(6);
            await Match("停手 6 秒：收起来，回到站着", "listen.A listen.B listen.C Default");
            await Type("接着写"); await Task.Delay(500);
            Ok(!Regex.IsMatch(Played(), "listen.*Default.*listen"), "同一次输入：不再来第二回", Played());
            await Ui(() => input.Text = ""); await Stand();
            await Type("听到一半"); await Till(() => In("listen", GraphInfo.AnimatType.B_Loop)); await Ui(() => _main.DisplayTouchHead()); await Home();
            await Type("他接着打没有停手过"); await Task.Delay(400);
            Ok(Played().Contains("listen.B") && !Regex.IsMatch(Played(), "touch_head.*listen"), "听到一半被摸头：他接着打，也不抢回来", Played());
            await Ui(() => input.Text = ""); await Task.Delay(300); Fresh();
            await Type("重新写一句"); await Till(() => In("listen", GraphInfo.AnimatType.B_Loop)); Slow(); _script.Enqueue("听到啦。");
            await Ui(() => input.Text = ""); await SayAs(mod, "重新写一句");
            await Match("发出去：从听直接接到想，不先站直", "listen.A listen.B think.A think.B think.C self.A self.B");
            string log = System.IO.Path.Combine(_root, "data", "logs", "log.txt");
            int Noted(string name) => Regex.Matches(ReadShared(log), "姿势：做了「" + name + "」").Count;
            Ok(Noted("听你说") > 0, "听他打字：日志里记了", Noted("听你说") + " 次");
            int sat = Noted("坐着聊");
            await Sit(); await Type("坐着听吗"); await Till(() => In("sittalkhold", GraphInfo.AnimatType.B_Loop)); Slow(300); _script.Enqueue("坐着听呢。");
            await Ui(() => input.Text = ""); await SayAs(mod, "坐着听吗");
            await Match("坐着听、坐着答：一次起手到底", "sittalk.A sittalkhold.B sittalk.B sittalkhold.B sittalk.C StateONE.B");
            Ok(Noted("坐着聊") == sat + 1, "…日志里只记一次", Noted("坐着聊") - sat + " 次");

            // 一开口就断线：「开始想」还排着队，「不想了」就来了
            await Stand(); var think = Get(mod, "Think");
            await Ui(() => { Task.Run(() => { Call(think, "Begin"); Call(think, "End"); }).Wait(); });
            await Match("刚要想就断线了：想一下就收，不一直想下去", "think.A think.C Default");
            // 收起「想」的那一段正播着，他摸了她：话照样说出来
            await Stand(); await Task.Run(() => Call(think, "Begin")); await Till(() => In("think", GraphInfo.AnimatType.B_Loop));
            await Ui(() => { Call(Get(mod, "Speech"), "AfterThinking", (Action<bool>)(force => Call(mod, "Say", "想好了" + (force ? "，没被打断。" : "，被摸了也要说。")))); _main.DisplayTouchHead(); });
            Ok(await Till(() => Bubble().StartsWith("想好了，被摸了")), "收起「想」时被摸头：那句话照样出来", await Ui(Bubble) + "｜" + Played());

            await Stand(); await Ui(() => { _main.State = PetMain.WorkingState.Work; _main.Display("study", GraphInfo.AnimatType.B_Loop, _main.DisplayBLoopingForce); }); Fresh();
            await Type("干活时打字"); await Task.Delay(400); await Say("在忙呢。"); await Task.Delay(1200);
            Ok(Played().Split(' ').All(p => p.StartsWith("study", StringComparison.Ordinal)), "她在干活：打字、说话都不插手", Played());
        }

        async Task Sleeping()
        {
            await Stand(); await Ui(() => _main.DisplaySleep(true)); await Till(() => At(GraphInfo.GraphType.Sleep, GraphInfo.AnimatType.B_Loop)); Fresh();
            await Say("唔……小鱼干……");
            await Match("准备睡觉时说话：露出脸说完，接着睡，不重新躺下", "sleeptalk.A sleeptalk.B sleeptalkhold.B sleeptalk.C sleep.B");
            await Task.Delay(500);
            Ok(await Ui(() => _main.State == PetMain.WorkingState.Sleep && At(GraphInfo.GraphType.Sleep, GraphInfo.AnimatType.B_Loop)), "…还算睡着，没被叫醒", Played());
            Fresh(); int pats = 0; Action count = () => pats++; _main.Event_TouchHead += count;
            await Task.Run(() => _main.DisplayTouchHead()); await Task.Delay(1200); _main.Event_TouchHead -= count;
            Ok(!Played().Contains("touch") && Played().Split(' ').All(p => p.StartsWith("sleep.B")) && _main.State == PetMain.WorkingState.Sleep, "睡着时摸她：接着睡，不站起来", Played());
            Ok(pats == 1, "…摸到了照样算", $"{pats} 次");
            await Refuses(mod, Fresh, (good, what, got) => Ok(good, what, got));
            await Speaks("主人……鱼……", murmur: true);
            await Match("说梦话：用另一套，说完接着睡", "dreamtalk.A dreamtalk.B dreamtalkhold.B dreamtalk.C sleep.B");
            await Task.Delay(500);
            Fresh(); await Say("别抢……那条是我的……慢慢说长一点……"); await Till(() => In("sleeptalk", GraphInfo.AnimatType.B_Loop));
            await Ui(() => { _main.State = PetMain.WorkingState.Nomal; _main.DisplayCEndtoNomal("sleep"); });
            await Home(); await Task.Delay(1000);
            Ok(Played().EndsWith("sleep.C Default+") || Played().EndsWith("sleep.C Default"), "说到一半被叫醒：起来，不回去睡", Played());
            await Ui(() => { new Item { Name = "虚构的球拍", ItemType = "Toy" }.Use(null); new Item { Name = "指南针", ItemType = "Tool" }.Use(null); });
            Ok(_usedByVPet.Contains("虚构的球拍") && _usedByVPet.Contains("指南针"), "醒着时用玩具、用指南针：照 VPet 自己的来", string.Join("、", _usedByVPet));

            await Stand(); await Ui(() => _main.DisplaySleep(true)); await Till(() => At(GraphInfo.GraphType.Sleep, GraphInfo.AnimatType.B_Loop)); Fresh();
            await Say("迷迷糊糊说着的一句，要说得长一点点……"); await Till(() => In("sleeptalk", GraphInfo.AnimatType.B_Loop));
            await Task.Run(() => Call(Get(mod, "Think"), "Begin"));
            await Match("睡着说到一半，他又发来一句：接着睡着等，不停在半截", "sleeptalk.A sleeptalk.B sleep.B");
            await Ui(() => { _main.State = PetMain.WorkingState.Nomal; _main.DisplayCEndtoNomal("sleep"); }); await Home();
            await Stand(); await Task.Run(() => _main.DisplayTouchHead());
            Ok(await Till(() => At(GraphInfo.GraphType.Touch_Head)), "醒着时摸她：照旧做被摸的动作", Played());
        }

        async Task Downcast()
        {
            var speech = Get(mod, "Speech");
            Task<bool> Do(string tag) => Ui(() => (bool)Call(speech, "ActNow", tag));
            void Mood(IGameSave.ModeType mode) => _main.Core.Save.Mode = mode;
            await Stand();
            Ok(await Do("点头") && await Till(() => Played().Contains("nod")), "平常：包里的动作照做", Played());
            await Stand(); Mood(IGameSave.ModeType.PoorCondition);
            Ok(!await Do("捂耳朵") && await Do("委屈") && Call(speech, "LowNote") == null, "饿久了身体差、没伤心：低落专用的不做，有低落那份画的照做，也不告诉她「你低落着」", Played());
            Heartbroken(mod, true); await Stand();
            Ok(!await Do("点头") && !await Do("喝茶") && !Played().Contains("nod") && !Played().Contains("tea"), "低落：没有为低落画过的不做，只放了一张占位的也不算", Played());
            Ok(await Do("委屈") && await Till(() => Played().Contains("pout")) && _main.DisplayType.Name == "pout", "低落：画过低落那份的照做", Played());
            await Stand(); Ok(await Do("摊手") && await Till(() => Played().Contains("shrug")), "低落：只有低落那份的照做", Played());
            await Stand(); Ok(await Do("蹲下") && await Till(() => Played().Contains("squat")), "低落：VPet 自带的动作，有低落那份画的照做", Played());
            await Stand(); Ok(!await Do("吹泡泡") && !Played().Contains("bubbles"), "低落：VPet 自带的动作，没有低落的画就不做（不然是一张笑脸）", Played());
            await Stand(); await Say("[点头]嗯。"); await Ui(() => Call(speech, "Say", "嗯，知道了。", "点头", null));
            Ok(await Till(() => Played().Contains(".A")) && !Played().Contains("nod"), "低落：她还是选了点头，就改成普通的说话动作", Played());
            await Stand(); await Type("低落时打字"); await Task.Delay(500);
            Ok(!Played().Contains("listen"), "低落：听他打字的姿势也不摆", Played());
            await Ui(() => input.Text = ""); await Sit(); await Say("坐着说一句。");
            Ok(await Till(() => Regex.IsMatch(Played(), @"(self|shy|serious|shining)\.C\+? Default")) && !Played().Contains("sittalk"), "低落时坐着开口：和没装动作包一样，用 VPet 自己的说话动作", Played());
            await Stand(); await Ui(() => _main.Display("tea", GraphInfo.AnimatType.Single, (Action)_main.DisplayToNomal));
            Ok(await Till(() => Played().Contains("tea")) && await Till(() => Played().EndsWith("Default")), "低落时 VPet 自己挑中喝茶：站一秒就过去，不卡住", Played());
            Ok(_main.Core.Save.Mode == IGameSave.ModeType.PoorCondition, "到这儿她一直是低落的");
            await Soothed(mod, Stand, (good, what, got) => Ok(good, what, got));
            Mood(IGameSave.ModeType.Nomal);
        }

        Task Speaks(string text, bool murmur)   // 走她自己开口的那条路：仲裁挑中一句，交给 VPetSpeaker
        {
            Fresh();
            var line = Activator.CreateInstance(mod.GetType().Assembly.GetType("LolisChat.Kernel.Voice.SpokenLine"), text);
            line.GetType().GetProperty("Murmur").SetValue(line, murmur);
            var speaker = Activator.CreateInstance(mod.GetType().Assembly.GetType("LolisChat.Plugin.VPetSpeaker"), mod);
            return Task.Run(() => Call(speaker, "Speak", line));
        }

        async Task Receipts()
        {
            Task Tell(string text, Ask ask) => Task.Run(() => Call(Get(mod, "Speech"), "Say", text, null, ask.Receipt));
            await Stand(); var a = new Ask(); await Tell("普通的一句话。", a);
            Ok(await Till(() => a.Log.Count == 3) && a.Said == "问 再问 画了", "平常的一句：起手前问一次、出字前问一次，字出来了回一次", a.Said);
            Ok(await Ui(() => Bubble().Length > 0) && a.Text.StartsWith("普通"), "…回的时候字已经在气泡里了", a.Text);

            await Stand(); a = new Ask(); var hearted = Midway(() => { Call(Get(mod, "Speech"), "PlayMood", "点头"); Call(Get(mod, "Think"), "Begin"); }); await Tell("刚要开口就让她点头。", a);
            Ok(await hearted && await Till(() => a.Log.Count == 3) && a.Said == "问 再问 画了" && !Played().Contains("nod") && !Played().Contains("think"), "起手播到一半别处叫她做动作、他又发来一句：都让着，这句照样出来", a.Said + "；" + Played());

            await Stand(); a = new Ask { Last = false }; await Tell("这句最后没说出来。", a);
            await Till(() => a.Log.Count == 2); await Task.Delay(1500);
            Ok(a.Said == "问 再问" && await Ui(() => !Bubble().StartsWith("这句")), "起手播到一半他动了手：气泡不开", a.Said + "；" + await Ui(Bubble));
            Ok(await Ui(() => At(GraphInfo.GraphType.Default)), "…张着的嘴收回来，站好", Played());

            await Stand(); a = new Ask(); var touched = Midway(Shoved); await Tell("开头一模一样的话，前一句。", a);
            Ok(await touched, "起手播到一半时别的动画硬顶上来", Played());
            var b = new Ask(); await Task.Delay(1500); await Tell("开头一模一样的话，后一句。", b);
            Ok(await Till(() => b.Log.Count == 3) && b.Said == "问 再问 画了" && a.Said == "问", "起手被顶掉，下一句开头一样：不会认成前一句", a.Said + "｜" + b.Said);
            Ok(await Till(() => a.Log.Count == 2, 14) && a.Said == "问 没画", "…前一句等够时间，记成没说", a.Said);

            await Stand(); a = new Ask(); int felt = 0; Action pat = () => Interlocked.Increment(ref felt); _main.Event_TouchHead += pat;
            var patted = Midway(() => Task.Run(() => _main.DisplayTouchHead())); await Tell("正张嘴时被摸了一下。", a);
            Ok(await patted && await Till(() => a.Said == "问 再问 画了") && felt == 1 && !Played().Contains("touch"), "起手播到一半时他摸她：算摸到了，话照说", $"{a.Said}，{felt} 下；{Played()}");
            _main.Event_TouchHead -= pat;

            // 正要开口就被叫去干活（自己到点、他派的、会派活的 mod）：嘴让给干活，话照样冒出来
            await Stand(); a = new Ask(); const string called = "刚要开口就去干活了。";
            var sent = Midway(() => { _main.NowWork = new GraphHelper.Work { Type = GraphHelper.Work.WorkType.Study, Name = "虚构活", Graph = "study", Time = 60 }; _main.State = PetMain.WorkingState.Work; _main.DisplayToNomal(); });
            await Tell(called, a);
            Ok(await sent && await Till(() => a.Log.Count == 3) && a.Said == "问 再问 画了" && await Till(() => Bubble() == called), "起手播到一半去干活了：这句照样冒气泡", a.Said + "；" + await Ui(Bubble));
            await Task.Delay(2200);   // 等到字打完、VPet 要她收嘴那一下以后
            Ok(Opens(called) == 1 && await Ui(() => _main.State == PetMain.WorkingState.Work && At(GraphInfo.GraphType.Work)) && Regex.IsMatch(Played(), @"^(self|shy|serious|shining)\.A study\S*( study\S*)*$"), "…气泡只开一次，手里的活不停，不回头张嘴", Opens(called) + " 次；" + Played());
            await Stand(); a = new Ask { Last = false };
            sent = Midway(() => { _main.State = PetMain.WorkingState.Work; _main.DisplayToNomal(); }); await Tell("去干活了，也不用说了。", a);
            Ok(await sent && await Till(() => a.Log.Count >= 2) && a.Said == "问 再问" && !await Till(() => Bubble().StartsWith("去干活"), 1), "…这时候已经不用说了的：不冒", a.Said);

            // 起手刚换上，她原来那段闲着的动画正好也播完，VPet 在后台接着播下一段：晚一点点（起手已经换上去了）就把起手停掉，气泡本来就一直不来了
            foreach (int late in new[] { 60, 0 })
            {
                await Stand(); a = new Ask(); int spoken = 0; Action<SayInfo> heard = _ => spoken++; _main.SayProcess.Add(heard);
                _onMouth = () => Task.Delay(late).ContinueWith(_ => _main.DisplayToNomal());
                string line = $"起手被顶掉的这一句，晚了{late}毫秒。";
                await Tell(line, a);
                Ok(await Till(() => a.Log.Count == 3) && a.Said == "问 再问 画了", $"起手换上 {late} 毫秒被她原来那段动画顶掉：气泡照样出来", a.Said + "；" + Played());
                Ok(await Till(() => Bubble() == line) && spoken == 1 && Opens(line) == 1, "…字打全了，只念一遍（读出声的 mod 听到的），气泡只开一次", $"念 {spoken} 遍，开 {Opens(line)} 次；" + await Ui(Bubble));
                _main.SayProcess.Remove(heard);
            }

            // 上一句收嘴和这句起手挤在同一下（两条线程，收嘴那边问的时候这句还没起手）：收嘴紧跟在起手后面、抢在前面，都照样说出来
            foreach (bool first in new[] { false, true })
            {
                await Stand(); a = new Ask();
                string line = "和上一句收嘴撞上的一句" + (first ? "，收嘴在前。" : "，收嘴在后。");
                Action<SayInfo> shut = s => { if (s is SayInfoWithOutStream o && o.Text == line) _main.Display("self", GraphInfo.AnimatType.C_End, _main.DisplayToNomal); };
                if (first) await Ui(() => _main.SayProcess.Add(shut)); else _onMouth = () => Task.Run(() => _main.DisplayCEndtoNomal("self"));
                await Tell(line, a);
                Ok(await Till(() => a.Log.Count == 3) && a.Said == "问 再问 画了", "上一句收嘴和起手挤在一起（收嘴在" + (first ? "前" : "后") + "）：气泡照样出来", a.Said + "；" + Played());
                await Task.Delay(600);
                Ok(Opens(line) == 1, "…气泡只开一次", Opens(line) + " 次");
                if (first) await Ui(() => _main.SayProcess.Remove(shut));
            }

            // 读出声的 mod 把她这句拖着；这时别人说了一句，别人的起手正好被闲着的动画顶掉：不是她的起手，别抢着补，不然轮到她时又开一次
            await Stand(); a = new Ask();
            const string held = "被读出声的 mod 拖了一会儿的一句。";
            Action<SayInfo> slow = s => { if (s is SayInfoWithOutStream o && o.Text == held) { _onMouth = () => Task.Delay(60).ContinueWith(_ => _main.DisplayToNomal()); _main.Say("别人的话", "self", true); Thread.Sleep(1500); } };
            await Ui(() => _main.SayProcess.Add(slow));
            await Tell(held, a);
            Ok(await Till(() => a.Log.Count == 3) && a.Said == "问 再问 画了", "这句被别的 mod 拖着、别人的起手先被顶掉：轮到了照样说", a.Said + "；" + Played());
            await Task.Delay(600);
            Ok(Opens(held) == 1, "…气泡只开一次", Opens(held) + " 次");
            await Ui(() => _main.SayProcess.Remove(slow));

            // 起手被顶掉、正等着再起手的那一小会儿，别的 mod 直接开了个气泡：让给它，不把它盖掉
            await Stand(); a = new Ask();
            const string giveWay = "等着再起手的一句。";
            _onMouth = () => Task.Delay(60).ContinueWith(_ => { _main.DisplayToNomal(); _main.Dispatcher.BeginInvoke(new Action(() => _main.MsgBar.Show("别人", "别人直接开的气泡", null, null))); });
            await Tell(giveWay, a);
            Ok(await Till(() => Bubble().StartsWith("别人直接")), "等着再起手时，别人开了气泡", await Ui(Bubble));
            await Task.Delay(1200);
            Ok(Opens(giveWay) == 0 && await Ui(() => Bubble().StartsWith("别人直接")), "…让给它，不盖掉", Opens(giveWay) + " 次；" + await Ui(Bubble));
            Ok(await Till(() => a.Said == "问 没画", 14), "…她这句记成没说", a.Said);

            // 再起手播完、排队等着开气泡的工夫里别的动画顶上来：让路，气泡不开，也不接着张嘴
            await Stand(); a = new Ask();
            const string late2 = "补到一半被顶掉了。";
            _onMouth = () =>
            {
                _onMouth = () => Task.Delay(650).ContinueWith(_ => _main.Dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() => { Thread.Sleep(350); Shoved(); })));
                Task.Delay(60).ContinueWith(_ => _main.DisplayToNomal());
            };
            await Tell(late2, a);
            Ok(await Till(() => Played().Contains("touch_head", StringComparison.OrdinalIgnoreCase)), "再起手快播完时别的动画顶上来", Played());
            await Task.Delay(1500);
            string after = Played().Substring(Math.Max(0, Played().IndexOf("touch_head", StringComparison.OrdinalIgnoreCase)));
            Ok(Opens(late2) == 0 && !after.Contains("self."), "…让路：气泡不开，不抢回去张嘴", Opens(late2) + " 次；" + Played());
            Ok(await Till(() => a.Said == "问 没画", 14), "…记成没说", a.Said);

            // 上一句字打完一秒多，VPet 让她收嘴，正赶上下一句在起手：不能把下一句的嘴收了
            await Stand(); await Tell("上一句。", new Ask()); await Till(() => Bubble() == "上一句。"); await Task.Delay(1100);
            Fresh(); a = new Ask(); await Tell("紧接着的下一句。", a);
            Ok(await Till(() => a.Log.Count == 3) && a.Said == "问 再问 画了", "上一句到点收嘴，下一句正在起手：照样说出来", a.Said + "；" + Played());

            // 别的 mod 用流式气泡说话，正好插在气泡开了、第一个字还没出来的时候，头几个字还一样
            await Stand(); a = new Ask { OnLast = () => _main.Dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() => ((MessageBar)_main.MsgBar).Show("别人", new SayInfoWithStream { CurrentText = new System.Text.StringBuilder("开头几个字一样") }))) };
            await Tell("开头几个字一样，后面不同。", a);
            await Till(() => a.Log.Count == 3); await Task.Delay(800);
            Ok(a.Said == "问 再问 没画", "气泡刚开就被别人的流式气泡顶掉：记成没说", a.Said + "；" + await Ui(Bubble));
            await Ui(() => _main.MsgBar.ForceClose());

            // 别的 mod 的流式气泡没收尾，她接着说一句：VPet 会把它晚到的字写进她的气泡，头几个字还一样
            async Task<Ask> AfterStream(string late, bool replaced = false, bool closed = false)
            {
                await Stand();
                var old = new SayInfoWithStream();
                await Ui(() => ((MessageBar)_main.MsgBar).Show("别人", old));
                var ask = new Ask
                {
                    OnLast = () => _main.Dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() =>
                    {
                        _ = Task.Run(() => old.UpdateAllText(late));   // 她的气泡开了、字还没出来的时候到
                        // 界面忙了一下：她的字在后台数着，还没画上来，他双击把气泡关了
                        if (closed) { Thread.Sleep(350); _main.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() => _main.MsgBar.ForceClose())); }
                        if (replaced) _ = Task.Delay(70).ContinueWith(_ => _main.Dispatcher.BeginInvoke(new Action(() => _main.MsgBar.Show("别人", "换成别的了", null, null))));
                    })),
                };
                await Tell("晚到的字，后面不同。", ask);
                await Till(() => ask.Log.Count == 3); await Task.Delay(800);
                await Ui(() => _main.MsgBar.ForceClose());
                return ask;
            }
            a = await AfterStream("晚到", replaced: true);
            Ok(a.Said == "问 再问 没画", "旧的流式气泡晚到的字和她的开头一样，她的字没来得及出：记成没说", a.Said);
            a = await AfterStream("晚到", closed: true);
            Ok(a.Said == "问 再问 没画", "…她的字正要画上来，他把气泡关了：记成没说", a.Said);
            a = await AfterStream("别人的话");
            Ok(a.Said == "问 再问 画了", "旧的流式气泡先写了别的字，她的字随后出来：算说过", a.Said);

            // 「交流优化 2」换掉了打字的计时器：一次一个字从「还没打的字」里拿，直接接到气泡上，不记打了几个
            var bar = (MessageBar)_main.MsgBar;
            object Hid(string name) => typeof(MessageBar).GetField(name, Any).GetValue(bar);
            var plain = bar.ShowTimer; var typing = new System.Timers.Timer(85);
            typing.Elapsed += (_, __) =>
            {
                var left = (List<char>)Hid("outputtext");
                if (left.Count == 0) { typing.Stop(); return; }
                char c = left[0]; left.RemoveAt(0);
                _main.Dispatcher.Invoke(() => bar.TText.Text += c);
            };
            await Stand(); await Ui(() => bar.ShowTimer = typing); a = new Ask(); await Tell("打字的计时器被别的 mod 换掉了。", a);
            Ok(await Till(() => a.Log.Count == 3, 14) && a.Said == "问 再问 画了" && a.Text.StartsWith("打"), "别的 mod 换掉了打字的计时器：说出来了就算说过", a.Said + "；" + a.Text);
            await Stand(); a = new Ask { OnLast = () => _main.Dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() => bar.Show("别人", "被别人的一句换掉了", null, null))) }; await Tell("还没出字就被顶掉。", a);
            await Till(() => a.Log.Count == 3); Ok(a.Said == "问 再问 没画", "…还没出字就被别人换掉：照样记成没说", a.Said);
            await Ui(() => { bar.ForceClose(); typing.Stop(); bar.ShowTimer = plain; });

            await Sit(); a = new Ask(); await Tell("坐着说的一句。", a);
            Ok(await Till(() => a.Log.Count == 3) && a.Said == "问 再问 画了" && Played().Contains("sittalk"), "坐着说：一样", a.Said + "；" + Played());
            await Ui(() => Set(Get(Get(Get(mod, "Settings"), "Bubble"), "Value"), "OwnBubble", true));
            await Stand(); a = new Ask(); await Tell("用她自己的气泡说。", a);
            Ok(await Till(() => a.Log.Count == 3) && a.Said == "问 再问 画了" && a.Own.StartsWith("用她"), "换成她自己的气泡：一样，回的时候字已经在里面了", a.Said + "；" + a.Own);
            // VPet 的气泡：读出声的 mod 看着是开着、字正在打，屏幕上看不见，也不挡鼠标
            int Dots() => Pixels(bar);
            bool Hit() { var p = bar.TranslatePoint(new Point(bar.ActualWidth / 2, bar.ActualHeight - 20), _main); return _main.InputHitTest(p) is DependencyObject d && Up(d).Contains(bar); }
            Ok(await Ui(() => bar.Visibility == Visibility.Visible && bar.ShowTimer.Enabled && "用她自己的气泡说。".StartsWith(bar.TText.Text) && bar.ActualHeight > 0), "…VPet 那个照样开着、照样打字：读出声的 mod 认得出来", await Ui(() => $"{bar.Visibility}，{bar.ShowTimer.Enabled}，{bar.TText.Text}"));
            Ok(await Ui(() => Dots() == 0 && !Hit()), "…但屏幕上看不见，也不挡鼠标", await Ui(() => $"{Dots()} 点，{Hit()}"));
            await Ui(() => bar.Show("别人", "别的 mod 说的一句", null, null)); await Task.Delay(400);
            Ok(await Ui(() => Dots() > 1000 && Hit()), "…接着别人说一句：VPet 的气泡照常看得见、点得着", await Ui(() => $"{Dots()} 点，{Hit()}"));
            await Stand(); a = new Ask { OnLast = () => _main.Dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() => ((MessageBar)_main.MsgBar).Show("别人", new SayInfoWithStream { CurrentText = new System.Text.StringBuilder("插一句") }))) };
            await Tell("用她自己的气泡说，别人插了一句。", a);
            await Till(() => a.Log.Count == 3); await Task.Delay(600);
            Ok(a.Said == "问 再问 画了", "…别人的气泡插进来，她自己的那个照样在说：算说过", a.Said);
        }

        async Task Showing()
        {
            await Stand(); Slow(); _script.Enqueue("[悄悄话]其实我偷吃了一块小饼干。");
            await SayAs(mod, "有什么秘密");
            await Match("悄悄话：凑过来说，说完站好", "think.A think.B think.C talkwhisper.A talkwhisper.B talkwhisperhold.B talkwhisper.C Default");
            Forward(400); await Stand(); await Ui(() => Call(Get(mod, "Speech"), "Say", "这句悄悄话说到一半，他又在打字了呀。", "悄悄话", null)); await Till(() => In("talkwhisper", GraphInfo.AnimatType.B_Loop)); await Type("他在打字");
            await Match("说悄悄话时他打字：先说完，不半路换姿势", "talkwhisper.A talkwhisper.B talkwhisperhold.B talkwhisper.C"); await Ui(() => input.Text = "");
            string picture = Path.Combine(_root, "画.png");
            File.Copy(Directory.GetFiles(Path.Combine(_root, "pet"), "*.png", SearchOption.AllDirectories)[0], picture, true);
            Grid Layer() => ((Panel)_main.PetGrid.Parent).Children.OfType<Grid>().FirstOrDefault(g => g.ColumnDefinitions.Count == 3 && g.RowDefinitions.Count == 3);
            await Stand(); await Task.Run(() => Call(mod, "SayWithImage", "看，我画好了！", picture, "闪亮"));
            bool up = await Till(() => In("showcard", GraphInfo.AnimatType.B_Loop) && Layer() is { IsHitTestVisible: false, Opacity: > 0.9 });
            Ok(up && await Ui(() => Layer().Children[0] is Image && _main.MsgBar is MessageBar { IsVisible: true } bar && bar.MessageBoxContent.Children.Count == 1), "给他看画：举起牌子，画在牌面上，不挡鼠标；气泡里的图照旧", Played());
            await Match("…停一会儿放下", "showcard.A showcard.B showcard.C Default");
            Ok(await Till(() => Layer() == null, 2), "…牌面上的东西跟着收掉");
            await Stand(); await Task.Run(() => Call(mod, "SayWithCard", "写了篇笔记。", "关于猫为什么喜欢纸箱", "开头", picture, null)); await Till(() => Layer() != null);
            Ok(await Ui(() => Layer()?.Children[0] is Viewbox { Child: TextBlock { Text: "关于猫为\n什么喜…" } }), "给他看笔记：牌子上写标题");
            await Ui(() => _main.DisplayTouchHead());
            Ok(await Till(() => Layer() == null, 1), "举着牌子被摸头：牌面马上收掉，不留在屏幕上", Played());
        }

        async Task Done()
        {
            await Task.Delay(100);
            string log = ReadShared(Path.Combine(_root, "data", "logs", "log.txt"));
            Ok(!log.Contains("没接上") && !log.Contains("没播成") && !log.Contains("气泡显示失败"), "日志里没有报错");
            Console.WriteLine(_wrong == 0 ? "全部通过" : $"有 {_wrong} 条不对");
            if (_wrong > 0) throw new InvalidOperationException("姿势有不对的");
        }
    }

    /// <summary>一张回执：问了几回、最后画没画。Last = false：第二次问的时候说不画了。</summary>
    private sealed class Ask
    {
        public readonly List<string> Log = new List<string>();
        public bool Last = true;
        /// <summary>第二次问的时候顺手做的事。</summary>
        public Action OnLast;
        public string Text = "", Own = "";
        public readonly object Receipt;
        public string Said { get { lock (Log) return string.Join(" ", Log); } }
        public Ask() { Receipt = DispatchProxy.Create(T("LolisChat.Kernel.Voice.IShowReceipt"), typeof(Asked)); ((Asked)Receipt).Of = this; }
    }

    public class Asked : DispatchProxy
    {
        internal object Of;
        protected override object Invoke(MethodInfo m, object[] args)
        {
            var ask = (Ask)Of;
            bool yes = (bool)args[0];
            lock (ask.Log) ask.Log.Add(m.Name == "Before" ? (yes ? "再问" : "问") : yes ? "画了" : "没画");
            if (m.Name == "After" && yes && _main.MsgBar is MessageBar bar) ask.Text = bar.TText.Text;
            if (m.Name == "After" && yes) ask.Own = string.Join("", Application.Current.Windows.OfType<Window>().Where(w => w.Title == "LolisChat 气泡" && w.IsVisible).SelectMany(w => Inside(w).OfType<TextBlock>()).Select(t => t.Text));
            if (m.Name == "Before" && yes) ask.OnLast?.Invoke();
            return m.Name != "Before" || !yes || ask.Last;
        }
    }

    /// <summary>这样东西在屏幕上占了多少个看得见的点（连它身上裁掉的一起算）。</summary>
    private static int Pixels(FrameworkElement what)
    {
        what.UpdateLayout();
        var shot = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(what.ActualWidth), (int)Math.Ceiling(what.ActualHeight), 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        var sheet = new System.Windows.Media.DrawingVisual();
        using (var draw = sheet.RenderOpen()) draw.DrawRectangle(new System.Windows.Media.VisualBrush(what) { Stretch = System.Windows.Media.Stretch.None }, null, new Rect(0, 0, what.ActualWidth, what.ActualHeight));
        shot.Render(sheet);
        var raw = new int[shot.PixelWidth * shot.PixelHeight]; shot.CopyPixels(raw, shot.PixelWidth * 4, 0);
        return raw.Count(x => x != 0);
    }

    private static IEnumerable<DependencyObject> Up(DependencyObject d) { for (; d != null; d = System.Windows.Media.VisualTreeHelper.GetParent(d)) yield return d; }

    private static IEnumerable<FieldInfo> Fields(Type t) => t == null ? Enumerable.Empty<FieldInfo>() : t.GetFields(Any | BindingFlags.DeclaredOnly).Concat(Fields(t.BaseType));
    private static void Set(object o, string name, object value) => o.GetType().GetProperty(name, Any).SetValue(o, value);
}
