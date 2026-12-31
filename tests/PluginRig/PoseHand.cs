using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;
using PetMain = VPet_Simulator.Core.Main;

/// <summary>
/// 姿势台架的「伸手」和「低落」后半：真的鼠标事件发给真的 VPet 主控件，看手怎么举、怎么接、怎么放，VPet 自己那边有没有再当成摸头；
/// 她低落着时告诉她哪些动作、低落专用的动作、「被哄好」什么时候放。
/// </summary>
internal static partial class Program
{
    /// <summary>长按多久算拎起来（毫秒）。VPet 默认是半秒左右。</summary>
    private const int PressMs = 400;

    public class Presser : Quiet
    {
        protected override object Invoke(MethodInfo m, object[] args) => m.Name == "get_PressLength" ? PressMs : base.Invoke(m, args);
    }

    /// <summary>这一套要用的假动画。抱抱只有伸手没有接到以后的那段：当没有。</summary>
    private static void HandClips()
    {
        foreach (string whole in new[] { "highfive", "hug", "pinky" }) Clip(Pack, $@"pet\vup\Common\{whole}\Nomal");
        foreach (string hand in new[] { "highfivereach", "hugreach", "pinkyreach" }) foreach (string part in "ABC".Select(c => c.ToString())) Clip(Pack, Path.Combine(@"pet\vup\Common", hand, part), part == "A" ? 8 : 3);
        foreach (string got in new[] { "highfivegot", "pinkygot" }) Clip(Pack, $@"pet\vup\Common\{got}\Nomal", 12);
        Clip(Pack, @"pet\vup\Common\coverears\PoorCondition");
        Clip(Pack, @"pet\vup\Common\cheerup\Nomal", 6);
    }

    /// <summary>不走「摸她」的口子，直接放 VPet 的摸头动画：别的事、别的 mod 就是这么硬顶上来的。</summary>
    private static void Shoved() => _main.DisplayToTouchHead();

    private static void Send(System.Windows.RoutedEvent preview, System.Windows.RoutedEvent real)
    {
        foreach (var what in new[] { preview, real })
            _main.PetGrid.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = what, Source = _main.PetGrid });
    }

    /// <summary>在她身上按下，过 ms 毫秒松开。</summary>
    private static async Task Click(int ms = 60)
    {
        await Ui(() => Send(Mouse.PreviewMouseDownEvent, Mouse.MouseDownEvent));
        await Task.Delay(ms);
        await Ui(() => Send(Mouse.PreviewMouseUpEvent, Mouse.MouseUpEvent));
    }

    private static async Task Reaching(object mod, Func<Task> stand, Func<Task> sit, Func<string, Task> type, Func<string, string, double, Task> match, Action<bool, string, string> ok)
    {
        int clicks = 0, presses = 0;   // VPet 自己认出来、没被收下的
        _main.DefaultClickAction = () => Interlocked.Increment(ref clicks);
        _main.DefaultPressAction = () => Interlocked.Increment(ref presses);
        object speech = Get(mod, "Speech");
        bool In(string name, GraphInfo.AnimatType part) => _main.DisplayType.Name == name && _main.DisplayType.Animat == part;
        Task<bool> Holding(string hand = "highfivereach") => Soon(() => In(hand, GraphInfo.AnimatType.B_Loop));
        Task Do(string line) => Task.Run(() => Call(speech, "Say", line, "击掌", null, false));
        async Task<string> Body() => await Command(mod, "身体");
        void Forget() { var recent = speech.GetType().GetField("_recentActions", Any).GetValue(speech); recent.GetType().GetMethod("Clear").Invoke(recent, null); }   // 五分钟内不重复做同一个动作
        async Task Again() { await stand(); Forget(); clicks = presses = 0; }

        await Again(); await Do("我们做到啦！");
        ok(await Holding(), "她说要击掌：举起手等着", Played());
        ok(await Ui(() => _main.PetGrid.Cursor == Cursors.Hand && _main.PetGrid2.ToolTip is System.Windows.Controls.ToolTip { Content: "点一下，和她击掌" }), "…鼠标放到她身上是手形，有一句提示", null);
        await Task.Delay(1500); Forward(9);
        await match("…没人接：过一会儿放下", "highfivereach.A highfivereach.B highfivereach.C Default", 12);
        ok(await Ui(() => _main.PetGrid.Cursor == null && _main.PetGrid.ToolTip == null) && !(await Body()).Contains("击"), "…提示拿掉，什么都不记", await Body());

        await Again(); await Do("击个掌！"); await Holding(); await Click();
        ok(await Soon(() => In("highfivegot", GraphInfo.AnimatType.Single), 0.3), "点她一下：当场接上，不等 VPet 认出这一下", Played());
        ok(await Ui(() => _main.PetGrid.Cursor == null), "…手形收掉", null);
        await match("…演完站好", "highfivereach.A highfivereach.B highfivegot Default", 12);
        await Task.Delay(600);
        ok(clicks == 0 && !Played().Contains("touch"), "…VPet 半秒后认出这一下：不再当成摸头", $"{clicks} 下；{Played()}");
        ok((await Body()).Contains("他和你击了掌"), "…记进实况", await Body());
        await Click(); await Task.Delay(PressMs + 300);
        ok(clicks == 1, "…手放下以后再点：照旧归 VPet", clicks + " 下");

        await Again(); await Do("再来一次！"); await Soon(() => In("highfivereach", GraphInfo.AnimatType.A_Start)); await Click();
        await match("手举到一半就点：举起来马上接，不等", "highfivereach.A highfivegot Default", 12);
        ok(clicks == 0, "…也不算摸头", clicks + " 下");

        await Again(); await Do("双击也行！"); await Holding(); await Click(30); await Task.Delay(60); await Click(30);
        await Task.Delay(300); await Click(30);
        await match("双击、演着时又点：只接一次，不打断", "highfivereach.A highfivereach.B highfivegot Default", 12);
        await Task.Delay(600);
        ok(clicks == 0 && presses == 0, "…三下都不算摸头", $"点 {clicks}，按 {presses}");
        ok((await Body()).Contains("他和你击了掌 3 次"), "…实况里一次只记一回", await Body());

        await Again(); await Do("按住不放。"); await Holding(); await Click(PressMs + 200); await Task.Delay(200);
        ok(presses == 1 && clicks == 0 && !Played().Contains("highfivegot"), "按住不放：归 VPet（拎起来），不算接", $"点 {clicks}，按 {presses}；{Played()}");

        await Again(); await Do("你打字我也等着。"); await Holding(); await type("他在打字呢"); await Task.Delay(500);
        ok(In("highfivereach", GraphInfo.AnimatType.B_Loop) && !Played().Contains("listen"), "他开始打字：手接着举，不换成听", Played());
        await Click(); await Task.Delay(400);
        ok(In("highfivegot", GraphInfo.AnimatType.Single) && !Regex.IsMatch(Played(), "got.*listen"), "…演着时也不换", Played());
        await type("");

        await Again(); await Do("等一下再说。"); await Holding(); await Task.Run(() => Call(mod, "Say", "对了，还有一件事。"));
        ok(await Soon(() => Regex.IsMatch(Played(), @"highfivereach\.B\+? (self|shy|serious|shining)\.A")), "举着手又说一句：放下手，说新的", Played());
        await Soon(() => Regex.IsMatch(Played(), @"(self|shy|serious|shining)\.B"));   // 等她真说上了再下一段：起手还没落稳就叫她站好，起手会再来一次，混进后面

        await Again(); var no = new Ask { Last = false }; await Task.Run(() => Call(speech, "Say", "这句没说出来。", "击掌", no.Receipt, false));
        await match("那句话最后没说出来：手放下，不傻等", "highfivereach.A highfivereach.C Default", 12);

        await sit(); Forget(); await Do("坐着也要击掌。"); await Holding(); await Click();
        await match("坐着时：接完坐回去", "highfivereach.A highfivereach.B highfivegot StateONE.B", 12);

        await Again(); string say = await Command(mod, "动作 击掌");
        ok(await Holding() && say.StartsWith("做了"), "调试命令「动作 击掌」：也是伸手等", say + "；" + Played());
        await Again(); say = await Command(mod, "动作 抱抱"); await match("包里只有伸手、没有接到以后的：照旧一口气演完", "hug Default", 12);
        await Ui(() => Set(Get(Get(Get(mod, "Settings"), "Bubble"), "Value"), "ReachHand", false));
        await Again(); await Do("关了设置。"); await match("设置关了：照旧一口气演完", "highfive Default", 12);
        await Ui(() => Set(Get(Get(Get(mod, "Settings"), "Bubble"), "Value"), "ReachHand", true));
        await Again(); await Do("来回摸着。"); await Holding(); await Task.Run(() => _main.DisplayTouchHead()); await Task.Delay(300);
        ok(In("highfivereach", GraphInfo.AnimatType.B_Loop) && !Played().Contains("touch"), "举着手时在她头上来回摸：手接着举", Played());
        await Again(); await Do("最后一次。"); await Holding(); await Ui(Shoved); await Task.Delay(1500);
        ok(Regex.IsMatch(Played(), "touch_head") && !Regex.IsMatch(Played(), "touch_head.*highfive") && await Ui(() => _main.PetGrid.Cursor == null), "举着手时别的动画硬顶上来：让路，不抢回来，提示也收掉", Played());
    }

    /// <summary>让她马上伤心 / 马上好（和调试命令「低落 来」「低落 好」一样）。</summary>
    private static void Heartbroken(object mod, bool on) => Call(Get(mod, "Morale"), "Force", on, Get(Get(mod, "ProactiveConfig"), "Morale"));

    /// <summary>设置页里拨「低落时的动作」。</summary>
    private static Task LowActions(object mod, bool on)
    {
        object section = Get(Get(mod, "Settings"), "Proactive");
        var type = Get(section, "Value").GetType();
        var change = Delegate.CreateDelegate(typeof(Action<>).MakeGenericType(type), typeof(Program).GetMethod(on ? nameof(TurnOn) : nameof(TurnOff), Any));
        Call(section, "Update", change);
        return Ui(() => { });   // 插件把换画排在界面线程上，等它换完
    }
    private static void TurnOn(object proactive) => Set(Get(proactive, "Morale"), "LowActions", true);
    private static void TurnOff(object proactive) => Set(Get(proactive, "Morale"), "LowActions", false);

    /// <summary>「低落」的后半段。进来时她低落着。</summary>
    private static async Task Soothed(object mod, Func<Task> stand, Action<bool, string, string> ok)
    {
        object morale = Get(mod, "Morale"), speech = Get(mod, "Speech");
        string note = (string)Call(speech, "LowNote");
        ok(note.StartsWith("你低落着") && note.Contains("[蹲下]") && note.Contains("[委屈]") && note.Contains("另外多了 [捂耳朵]") && !note.Contains("[点头]") && !note.Contains("[喝茶]") && !note.Contains("[抹眼泪]"), "低落：告诉她这会儿做得出哪些，没画过的不列", note);
        object state = Get(mod, "State");
        ok(((string)Call(state, "Line", false, true, true)).Contains("动作标签") && !((string)Call(state, "Line", false, true, false)).Contains("动作标签"), "…写小报、回顾这类不许标动作的，不告诉它", (string)Call(state, "Line", false, true, false));
        await stand(); await Ui(() => Call(speech, "Say", "算了。", "捂耳朵", null, false));
        ok(await Soon(() => Played().Contains("coverears")), "低落专用的动作：做得出来", Played());

        // 关掉「低落时的动作」：我们不做，VPet 自己闲着时挑中的也换成站着
        Task Idle(string name) => Ui(() => _main.Display(name, GraphInfo.AnimatType.Single, (Action)_main.DisplayToNomal));
        await stand(); await Idle("snack");
        ok(await Soon(() => _main.DisplayType.Name == "snack") && _main.DisplayType.ModeType == IGameSave.ModeType.PoorCondition, "开着：VPet 闲着时挑中吃零食，播低落那一份", Played());
        await LowActions(mod, false); await stand();
        ok(!await Ui(() => (bool)Call(speech, "ActNow", "委屈")) && !await Ui(() => (bool)Call(speech, "ActNow", "捂耳朵")) && await Ui(() => (bool)Call(speech, "ActNow", "蹲下")), "关掉「低落时的动作」：包里的都不做，VPet 自带的照做", Played());
        note = (string)Call(speech, "LowNote") ?? "";
        ok(!note.Contains("[委屈]") && !note.Contains("[捂耳朵]"), "…也不告诉她做得出", note);
        await stand(); await Idle("snack"); await Task.Delay(300);
        ok(!Played().Contains("snack"), "…VPet 闲着时挑中吃零食，只站着", Played());
        await LowActions(mod, true); await stand(); await Idle("snack");
        ok(await Soon(() => _main.DisplayType.Name == "snack") && await Ui(() => (bool)Call(speech, "ActNow", "委屈")), "再打开：都回来了", Played());

        // 他哄好了她：VPet 来算这一档时先拦着，等她闲站着再换，顺便演「被哄好」
        var save = (GameSave_VPet)_main.Core.Save;
        void Value(double v) => Set(morale, "Value", v);
        async Task Cared(params string[] how) { foreach (string what in how) Call(morale, "Petted", Get(mod, "Now"), Get(Get(mod, "ProactiveConfig"), "Morale"), what); await Task.Delay(50); }
        string[] whole = { "摸摸头", "抱抱", "击掌" };   // 默认哄三下
        void Broken() { Heartbroken(mod, true); save.Mode = IGameSave.ModeType.PoorCondition; }
        IGameSave.ModeType Turn() => save.Mode = save.CalMode();   // VPet 每 15 秒做的就是这一步

        await stand(); await Cared("摸摸头", "摸摸头", "被拎起来"); Value(60);
        ok(await Ui(Turn) == IGameSave.ModeType.PoorCondition, "只哄了一下：心气再高也照旧低落", save.Mode.ToString());
        await Cared("抱抱", "击掌"); await Ui(() => { _main.State = PetMain.WorkingState.Work; _main.Display("study", GraphInfo.AnimatType.B_Loop, _main.DisplayBLoopingForce); });
        ok(await Ui(Turn) == IGameSave.ModeType.PoorCondition, "缓过来了，可她在干活：先不换样子", save.Mode.ToString());
        await Task.Delay(1800);
        ok(save.Mode == IGameSave.ModeType.PoorCondition && !Played().Contains("cheerup"), "…一直等着", Played());
        await Ui(() => { _main.State = PetMain.WorkingState.Nomal; _main.DisplayToNomal(); });   // 不用 stand()：它站好以后才清记录，机器忙时她已经演上了
        ok(await Soon(() => Played().Contains("cheerup"), 5) && save.Mode == IGameSave.ModeType.Nomal, "…闲下来：演「被哄好」，样子同时换过来", save.Mode + "；" + Played());
        ok(await Soon(() => Played().EndsWith("Default")), "…演完站好", Played());

        Broken(); await stand(); await Cared(whole);
        ok(await Ui(Turn) == IGameSave.ModeType.Nomal, "刚演过，又低落又缓过来：只换样子，不再演", save.Mode.ToString());
        Broken(); Forward(3 * 3600); await stand(); Heartbroken(mod, false);
        ok(await Ui(Turn) == IGameSave.ModeType.Nomal, "不是他哄好的（设置里把「不理她会失落」关了）：只换样子", save.Mode.ToString());
        Broken(); await Cared(whole);
        await Ui(() => { _main.State = PetMain.WorkingState.Work; _main.Display("study", GraphInfo.AnimatType.B_Loop, _main.DisplayBLoopingForce); });
        var held = await Ui(Turn); Forward(61);
        ok(held == IGameSave.ModeType.PoorCondition && await Ui(Turn) == IGameSave.ModeType.Nomal, "等了一分钟还腾不出来：只换样子", held + " → " + save.Mode);
        ok(!Played().Contains("cheerup"), "…不演", Played());
        await stand();
    }
}
