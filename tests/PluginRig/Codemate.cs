using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using HarmonyLib;

/// <summary>
/// 陪写代码：「/项目」和小助手各开各关四种情况下打开了什么；写够了、停下手她才说，生成时、冒气泡前他又动了手就不说，气泡没画出来不记账，急事插得进来。
/// 前台窗口、键鼠是假的（<see cref="_front"/>、<see cref="_input"/>、<see cref="_idle"/>），一分钟一分钟往前拨。规矩本身在 CoreTest 里测，这里看几层有没有接对。
///   PluginRig codemate &lt;dll 文件夹&gt; &lt;工作文件夹&gt;
/// </summary>
internal static partial class Program
{
    private static (int, string, string) _front = (4, "notepad", "虚构文档 - 记事本");
    private static long _input;
    /// <summary>模型那边收到聊天请求、还没回之前做什么；气泡要画之前做什么。只用一次。</summary>
    private static Action _onAsk, _onDraw;
    private static bool _bubbleFails;
    private static readonly List<string> _said = new List<string>();

    private static bool OnFront(ref (int, string, string)? __result) { __result = _front; return false; }
    private static bool OnInput(ref long __result) { __result = _input; return false; }
    private static bool OnEditor(string dir, ref object __result)
    {
        Did("编辑器 " + Path.GetFileName(dir));
        __result = Activator.CreateInstance(T("LolisChat.Features.Abilities.OpenedFolder"), true, false, null);
        return false;
    }
    private static bool OnSay(string text, object receipt)
    {
        if (text.StartsWith("（", StringComparison.Ordinal) || text.StartsWith("工作台在", StringComparison.Ordinal)) { if (!text.Contains('…')) Did("说 " + text); return false; }
        if (receipt != null && !(bool)Call(receipt, "Before", false)) return false;
        if (Interlocked.Exchange(ref _onDraw, null) is { } act) act();   // 起手的动画播到一半
        if (receipt != null && !(bool)Call(receipt, "Before", true)) return false;
        if (_bubbleFails) { if (receipt != null) Call(receipt, "After", false); return false; }
        lock (_said) _said.Add(text);
        if (receipt != null) Call(receipt, "After", true);
        return false;
    }

    private static void HookCodemate()
    {
        _ticking = true;
        _idle = 1;
        // 只留陪写这一样会自己开口的
        _alsoSet = Hushed;
        var h = new Harmony("lolischat.rig.codemate");
        void Hook(string type, string member, string prefix, Func<System.Reflection.MethodInfo, bool> which = null) =>
            h.Patch(T(type).GetMethods(Any).First(m => m.Name == member && (which?.Invoke(m) ?? true)), new HarmonyMethod(typeof(Program).GetMethod(prefix, Any)));
        HookEyes(h);
        Hook("LolisChat.Plugin.ProjectOpener", "Open", nameof(OnEditor));
        Hook("LolisChat.Plugin.PetSpeech", "Say", nameof(OnSay));
        Hook("LolisChat.Plugin.CornerCards", "Show", nameof(OnErrandCard), m => m.GetParameters().Length == 1);
        HookOpening(h);
    }

    private static async Task Coding(object mod)
    {
        void Ok(bool ok, string what, string got = null) { Console.WriteLine((ok ? "通过" : "不对") + "  " + what + (ok || got == null ? "" : "\n    实际：" + got)); if (!ok) _wrong++; }
        object projects = Get(mod, "Projects"), kernel = Get(mod, "Kernel");
        string Now() => (string)Get(projects, "Current");
        string LastAsked() { lock (Bodies) return string.Join("\n", JsonNode.Parse(Bodies[^1])["messages"].AsArray().Select(m => (string)m["content"])); }
        foreach (string name in new[] { "虚构甲", "虚构乙" }) Call(projects, "Add", Folder(name));
        string mate = "陪写代码";
        async Task Turn(string name, bool on)
        {
            if (name == "小助手") { await Command(mod, "小助手 " + (on ? "开" : "关")); return; }
            object section = Get(Get(mod, "Settings"), "Codemate");
            Get(section, "Value").GetType().GetProperty("Enabled").SetValue(Get(section, "Value"), on);
        }
        async Task Typed(string text) { await Ui(() => Call(Get(mod, "TalkBox"), "Responded", text)); for (int i = 0; i < 100; i++) { lock (_did) if (_did.Any(x => x.StartsWith("说 "))) break; await Task.Delay(50); } }
        async Task Asked(string name) { _script.Enqueue("open_thing " + new JsonObject { ["name"] = name, ["site"] = "" }.ToJsonString()); _script.Enqueue("说完了。"); await SayAs(mod, "帮我打开" + name); _script.Clear(); }

        // ---- 两个开关，四种情况 ----
        await Turn(mate, false); await Turn("小助手", false);
        await SayAs(mod, "/项目 虚构甲");
        string did = TakeDid();
        Ok(did == "" && Now() == "默认" && LastAsked().EndsWith("/项目 虚构甲"), "都关着：「/项目」和以前一样当他说的一句话，什么都不动", did + "，当前项目 " + Now());
        await Asked("虚构甲");
        Ok((did = TakeDid()) == "" && Now() == "默认", "都关着：叫她打开项目也不动", did);
        await Turn(mate, true);
        await Typed("/项目 虚构甲");
        did = TakeDid();
        Ok(did.Contains("编辑器 虚构甲") && did.Contains("工作台在「虚构甲」了，编辑器也打开了") && Now() == "虚构甲", "只开陪写代码：「/项目」工作台切过去、编辑器打开", did + "，当前项目 " + Now());
        await Asked("虚构乙");
        Ok((did = TakeDid()) == "" && Now() == "虚构甲", "只开陪写代码：叫她打开不动（那是小助手的事）", did);
        await Turn(mate, false); await Turn("小助手", true);
        await Asked("虚构乙");
        did = TakeDid();
        Ok(did == "打开 " + Folder("虚构乙") && Now() == "虚构甲", "只开小助手：叫她打开项目，和以前一样开文件夹，工作台不动", did + "，当前项目 " + Now());
        await Turn(mate, true);
        await Asked("虚构乙");
        did = TakeDid();
        Ok(did == "编辑器 虚构乙" && Now() == "虚构乙", "都开着：叫她打开项目，工作台和编辑器一起", did + "，当前项目 " + Now());
        await Typed("/项目 没有这个");
        did = TakeDid();
        Ok(did.Contains("没有叫「没有这个」的项目") && Now() == "虚构乙", "没有的项目：列出现有的，不动", did);
        await Turn("小助手", false);

        // ---- 写够了、停下手才说 ----
        object scenes = Get(mod, "Scenes"), drive = Get(mod, "SpeakDrive"), history = Get(mod, "History");
        SetField(drive, "_rand", (Func<double>)(() => 0));   // 每次都摇中
        // 陪写记在「主动开口」的账上，嘀咕记在后台小请求的账上：两本一起数，一次请求正好一次
        object[] books = new[] { "Proactive", "Side" }.Select(n => Enum.Parse(T("LolisChat.Kernel.Budget.CostKind"), n)).ToArray();
        int Used() => books.Sum(b => (int)Call(Get(kernel, "Budget"), "Used", b));
        List<string> History() => ((System.Collections.IEnumerable)Get(history, "Messages")).Cast<object>().Select(m => (string)Get(m, "Content")).ToList();
        int Journal() => ((System.Collections.IEnumerable)Call(Get(kernel, "Journal"), "Recent", 500, new[] { "talk.initiative", "talk.monologue" })).Cast<object>().Count();
        string[] Said() { lock (_said) { var s = _said.ToArray(); _said.Clear(); return s; } }
        async Task Minutes(int n) { for (int i = 0; i < n; i++) { Forward(60); _input++; Call(scenes, "Tick"); await Task.Delay(20); } }
        Task<string> Why() => Command(mod, "陪写");
        void Eager() => Call(drive, "Restore", 100.0, DateTime.MinValue);
        async Task<bool> Soon(Func<bool> ok, double seconds = 12) { for (int i = 0; i < seconds * 20; i++) { if (ok()) return true; await Task.Delay(50); } return false; }
        (int asks, int used, int lines, int journal) Books() => (Count(), Used(), History().Count, Journal());
        string Show((int asks, int used, int lines, int journal) a, (int asks, int used, int lines, int journal) b) => $"请求 +{b.asks - a.asks}，次数 +{b.used - a.used}，历史 +{b.lines - a.lines}，事件簿 +{b.journal - a.journal}";

        _front = (4, "code", "虚构.cs - 虚构乙");
        _idle = 1;
        Said();
        await Minutes(6);
        Eager(); _idle = 40;
        string why = await Why();
        Ok(why.Contains("还没写够"), "写了几分钟就停手：还没写够，不说", why);
        _idle = 1;
        await Minutes(30);
        Eager();
        await Task.Delay(2500);
        why = await Why();
        Ok(Said().Length == 0 && why.Contains("手上没停"), "写够了、手上没停：不说", why);
        var before = Books();
        _idle = 40;
        for (int i = 0; i < 4 && Count() == before.asks; i++) { Eager(); Forward(31); await Task.Delay(1500); }   // 下一拍（30 秒一次）
        await Soon(() => Journal() > before.journal);
        var after = Books();
        string[] said = Said();
        string asked = LastAsked();
        bool tools; lock (Bodies) tools = JsonNode.Parse(Bodies[^1])["tools"] != null;
        Ok(said.Length == 1 && Show(before, after) == "请求 +1，次数 +1，历史 +2，事件簿 +1", "停下手：说一句，请求、次数、历史、事件簿各记一次", string.Join("｜", said) + "；" + Show(before, after));
        Ok(History()[^2].Contains("［系统·陪写代码") && History()[^1] == said.FirstOrDefault(), "历史里是一句短的来由和她说的", string.Join(" / ", History().TakeLast(2)));
        Ok(!asked.Contains("虚构甲") && !asked.Contains("虚构乙") && !asked.Contains("虚构.cs") && !asked.Contains("［实况") && !tools, "请求里没有项目名、窗口标题、实况，也不带工具", asked);
        Ok((double)Get(drive, "Value") < 60, "开口欲降下来了", Get(drive, "Value").ToString());
        why = await Why();
        Ok(why.Contains("离上一句话还不到"), "刚说过：过半小时再说", why);

        // ---- 他又动了手、气泡没画出来：不说、不记，请求发出去了的次数照算 ----
        async Task Quiet(string what, string want, Action arrange, Action start = null)
        {
            _idle = 1; await Minutes(32); _idle = 40;
            Eager(); Said(); TakeDid();
            var a = Books();
            double wish = (double)Get(drive, "Value");
            arrange();
            if (start == null) await Command(mod, "陪写 说"); else start();
            await Soon(() => Count() > a.asks);
            await Soon(() => Show(a, Books()) == want);   // 电脑忙的时候账记得慢
            await Task.Delay(2500);
            var b = Books();
            string[] s = Said();
            double left = (double)Get(drive, "Value");
            Ok(s.Length == 0 && Show(a, b) == want && left > wish - 1, what, string.Join("｜", s) + "；" + Show(a, b) + $"；开口欲 {wish:0} → {left:0}");
            _onAsk = _onDraw = null; _bubbleFails = false;
        }
        const string Spent = "请求 +1，次数 +1，历史 +0，事件簿 +0";
        await Quiet("她还在想的时候他又打字了：不冒气泡，历史、事件簿都不动", Spent, () => _onAsk = () => _input++);
        await Quiet("话想好了、要画气泡那一下他动了手：不画", Spent, () => _onDraw = () => _input++);
        await Quiet("气泡没画出来：当没说过", Spent, () => _bubbleFails = true);
        // 写代码时的另外两种嘀咕：没说成也一样，请求和次数照算，历史、事件簿、开口欲都不动
        object moments = ((System.Collections.IEnumerable)GetField(mod, "_started")).Cast<object>().First(m => (string)Get(m, "Name") == "心气小事");
        object Coded() => Call(Get(mod, "Codemate"), "Look", Get(Get(kernel, "Clock"), "Now"), "code");
        void Mutter() => Call(Get(mod, "Companion"), "OfferMonologue", Get(Get(kernel, "Clock"), "Now"), 1.0, Coded());
        void Sink() => Call(moments, "OfferBandLine", T("LolisChat.Features.Companion.MoraleBand").GetMethods(Any).First(m => m.Name == "Of" && m.GetParameters().Length == 1).Invoke(null, new object[] { 30.0 }), "低落", Get(Get(kernel, "Clock"), "Now"), Coded());
        foreach (var (name, start) in new (string, Action)[] { ("自言自语", Mutter), ("掉档嘀咕", Sink) })
        {
            await Quiet(name + "，要画气泡那一下他动了手：当没说过，开口欲不降", Spent, () => _onDraw = () => _input++, start);
            await Quiet(name + "，气泡没画出来：一样", Spent, () => _bubbleFails = true, start);
        }

        object then = Call(Get(mod, "Codemate"), "Look", Get(Get(kernel, "Clock"), "Now"), "code");
        string free = (string)Call(Get(mod, "Codemate"), "Moved", then);
        Forward(1); Call(Get(mod, "Codemate"), "Talked");
        Ok(free == null && (string)Call(Get(mod, "Codemate"), "Moved", then) == "刚说过话", "陪写和嘀咕同时排着：前一句说完，后一句作罢", free);

        // 提醒到点插进来：陪写那句让开，提醒照说
        await Turn("小助手", true);
        _idle = 1; await Minutes(32); _idle = 40;
        await Command(mod, $"小助手 定 1 {Tag}");
        Said();
        before = Books();
        _onAsk = () => { Forward(61); for (int i = 0; i < 300; i++) { lock (_said) if (_said.Any(x => x.Contains(Tag))) break; Thread.Sleep(50); } };
        await Command(mod, "陪写 说");
        bool told = await Soon(() => { lock (_said) return _said.Any(x => x.Contains(Tag)); }, 30);
        await Task.Delay(2500);
        said = Said();
        Ok(told && said.Length == 1 && Journal() == before.journal, "她正想着，提醒到点了：只说提醒，陪写那句作罢", string.Join("｜", said) + "；" + Show(before, Books()));
        await Turn("小助手", false);

        // 关掉开关、切去打游戏
        _idle = 1; await Minutes(2);
        await Turn(mate, false);
        why = await Why();
        Ok(why.Contains("关着") && why.Contains("现在不算在写代码"), "关掉开关：不再判断", why);
        await Turn(mate, true);
        _front = (4, "PotPlayerMini64", "虚构的片子"); await Minutes(1);
        _front = (4, "code", "虚构.cs"); await Minutes(1); _idle = 40;
        why = await Why();
        Ok(why.Contains("还没写够"), "中途去看了个视频：重新算这一段", why);

        // 设置可以从文件刷新，不一定会有本机键鼠输入。先挡住开口，等项目名入队再撤销分享。
        var voice = Get(kernel, "Voice");
        var cfg = Get(Get(Get(mod, "Settings"), "Codemate"), "Value");
        var at = (DateTime)Get(Get(kernel, "Clock"), "Now");
        Call(voice, "Hold", at.AddMinutes(1), "等一下");
        Set(cfg, "ShareProject", true);
        Call(Get(mod, "Codemate"), "Opened", "虚构丙");
        var queued = Coded();
        Ok((string)GetOrNull(queued, "Project") == "虚构丙" && Call(Get(mod, "Codemate"), "Moved", queued) == null, "允许提项目名时能排队");
        before = Books();
        Call(Get(mod, "Companion"), "OfferCoding", queued, at);
        Set(cfg, "ShareProject", false);
        Call(voice, "Hold", null, "");
        bool drained = await Soon(() => (int)Get(Call(voice, "Pending", Get(Get(kernel, "World"), "Current")), "Count") == 0 && GetOrNull(voice, "Composing") == null);
        after = Books();
        Ok(drained && before == after, "排队后撤回项目名授权：不发请求、不扣次数、不记历史和事件",
            Show(before, after) + "，假模型收到项目名 " + (after.asks > before.asks && LastAsked().Contains("虚构丙")));

        // 假装上一次采样还在，听歌和机器状态始终关闭，不读真播放器。
        var senses = Get(Get(mod, "Settings"), "Senses");
        string Snapshot(bool side) => (string)Call(Get(mod, "State"), "Line", false, side);
        SetField(scenes, "_sceneNote", "虚构场景");
        Ok(Snapshot(false).Contains("虚构场景") && !Snapshot(false).Contains("虚构场景"), "感知开关：允许的场景只提示一次");
        Call(senses, "Patch", "scene", false);
        SetField(scenes, "_song", "虚构歌曲");
        SetField(scenes, "_loadNote", "虚构负载");
        SetField(scenes, "_uptimeNote", "虚构开机");
        SetField(scenes, "_sceneNote", "虚构场景");
        foreach (bool side in new[] { true, false })
        {
            string line = Snapshot(side);
            var seen = new[] { "虚构歌曲", "虚构负载", "虚构开机", "虚构场景" }.Where(line.Contains).ToArray();
            Ok(seen.Length == 0, "感知开关：下一次采样前不带旧缓存，旁路=" + side, string.Join("、", seen));
        }

        Console.WriteLine(_wrong == 0 ? "全部通过" : $"有 {_wrong} 条不对");
        if (_wrong > 0) throw new InvalidOperationException("陪写代码有不对的");
    }
}
