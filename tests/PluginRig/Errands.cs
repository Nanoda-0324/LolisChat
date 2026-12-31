using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using HarmonyLib;

/// <summary>
/// 小助手：没听过的网站上网查、记进收藏、下次直接开；说「看看这个」请他框一块屏幕；开始菜单里的 Steam 游戏和网址图标。真插件走一遍（规矩本身在 CoreTest 里测，这里看几层有没有接对）。
///   PluginRig errands &lt;dll 文件夹&gt; &lt;工作文件夹&gt;             照剧本：她每一步调什么工具是写好的，搜索结果、开始菜单、他框的图、看图的回答也是假的
///   PluginRig talk &lt;dll 文件夹&gt; &lt;工作文件夹&gt; 一句 又一句……   拿你自己的模型接口和搜索真说几句，看她怎么答（花几次对话的钱）。
///                                                                他框的那块用环境变量 LOOK 指的图代替，不给就当他取消了；「!小助手 关」这样开头的是调试命令
/// 两种都不会真打开东西，数据在工作文件夹里，不碰你真的记忆、历史和收藏。
/// </summary>
internal static partial class Program
{
    private static readonly List<string> _did = new List<string>();      // 打开了什么、搜了什么、出了什么卡片
    private static readonly Queue<string> _script = new Queue<string>(); // 她接下来每一步：「工具名 {参数}」或者一句话
    private static object _lastCard;
    private static string _talkFrom;
    private static int _wrong;

    private const string FakeResults = """
        {"results":[{"title":"样例站","url":"https://www.example.com/","content":"虚构的视频网站"},{"title":"样例站 排行","url":"https://example.com/top","content":""},
        {"title":"样例站国际版","url":"https://www.example.net/","content":""},{"title":"路由器","url":"http://192.168.1.1/","content":""}]}
        """;

    private static void Did(string what) { lock (_did) _did.Add(what); }
    private static string TakeDid() { lock (_did) { string s = string.Join("；", _did); _did.Clear(); return s; } }

    private static void HookErrands(string state)
    {
        _ticking = true;
        var h = new Harmony("lolischat.rig.errands");
        void Hook(string type, string member, string prefix) => h.Patch(T(type).GetMethods(Any).First(m => m.Name == member && (member != "Show" || m.GetParameters().Length == 1)), new HarmonyMethod(typeof(Program).GetMethod(prefix, Any)));
        HookOpening(h);
        Hook("LolisChat.Plugin.CornerCards", "Show", nameof(OnErrandCard));
        Hook("LolisChat.Plugin.RegionPicker", "Pick", nameof(OnPick));
        if (state == "errands") Hook("LolisChat.Plugin.LolisChatPlugin", "SearchWebAsync", nameof(OnSearch));   // 免费的网页搜索不出网，当没搜到
        if (state == "errands") Hook("LolisChat.Plugin.LolisChatPlugin", "ReadPageAsync", nameof(OnPage));
        if (state == "errands") Hook("LolisChat.Plugin.StartMenu", "Folders", nameof(OnFolders));
    }

    private static bool OnSearch(bool free, ref Task<string> __result) { if (free) __result = Task.FromResult(""); return !free; }
    private static bool OnPage(string url, ref Task<string> __result) { Did("核对 " + url); __result = Task.FromResult("样例论坛\n" + url + "\n\n虚构"); return false; }
    /// <summary>打开网站、程序、文件夹的那一下（在 Launch 里面，前后的规矩照走）。</summary>
    private static void HookOpening(Harmony h) =>
        h.Patch(T("LolisChat.Plugin.ErrandModule").GetMethod("Start", Any, null, new[] { T("LolisChat.Features.Abilities.OpenEntry") }, null), new HarmonyMethod(typeof(Program).GetMethod(nameof(OnLaunch), Any)));
    private static bool OnLaunch(object e, ref string __result) { __result = null; Did("打开 " + Get(e, "Target")); return false; }
    /// <summary>假的开始菜单：不管这台电脑上装了什么，结果都一样。</summary>
    private static bool OnFolders(ref IEnumerable<string> __result) { __result = new[] { Folder("开始菜单") }; return false; }
    private static string PutUrl(string name, string url)
    {
        string file = Path.Combine(Folder("开始菜单"), name + ".url");
        File.WriteAllText(file, "[{000214A0-0000-0000-C000-000000000046}]\r\nProp3=19,0\r\n[InternetShortcut]\r\nIDList=\r\nURL=" + url + "\r\nIconFile=C:\\a.ico\r\n");
        return file;
    }
    /// <summary>他框好了（图是 <see cref="_frame"/>）还是取消了（null）。</summary>
    private static string _frame = Environment.GetEnvironmentVariable("LOOK");
    private static string _frameDir;
    private static bool OnPick(string dir, string prefix, ref string __result)
    {
        Did(_frame == null ? "框选（取消）" : "框选");
        __result = null;
        if (_frame == null) return false;
        Directory.CreateDirectory(_frameDir = dir);
        File.Copy(_frame, __result = Path.Combine(dir, prefix + "台架.png"), true);
        return false;
    }
    /// <summary>他框的图用完有没有删干净。</summary>
    private static bool FrameGone() => Directory.GetFiles(_frameDir, "看_台架.png").Length == 0;

    private static bool OnErrandCard(object card)
    {
        string key = (string)card.GetType().GetField("Key").GetValue(card);
        if (key.StartsWith("errand", StringComparison.Ordinal)) { _lastCard = card; Did("卡片 " + key); }
        return false;
    }

    /// <summary>真说几句：只带走接口、密钥（还是加密的）、人设，和搜索、网络两节设置；工作目录、画、笔记仍是空文件夹。</summary>
    private static void SeedTalk(Func<string, string> dataFile, string settingsFile)
    {
        JsonObject Read(string path) => JsonNode.Parse(File.ReadAllText(path)).AsObject();
        var config = Read(Path.Combine(_talkFrom, "connections", "config.json"));
        config["WorkingDirectory"] = Folder("工作目录");
        File.WriteAllText(dataFile("config.json"), config.ToJsonString());
        string keys = Path.Combine(_talkFrom, "connections", "keys");
        if (Directory.Exists(keys)) foreach (string f in Directory.GetFiles(keys)) File.Copy(f, dataFile(Path.GetFileName(f)), true);
        // 模型档案（密钥还是加密的）：绘画、搜索按域名借里面的密钥
        string models = Path.Combine(_talkFrom, "connections", "models.json");
        if (File.Exists(models)) File.Copy(models, dataFile("models.json"), true);
        string persona = Path.Combine(_talkFrom, "persona", "persona.txt");
        if (File.Exists(persona)) File.Copy(persona, dataFile("persona.txt"), true); else File.Delete(dataFile("persona.txt"));
        JsonObject mine = Read(Path.Combine(_talkFrom, "settings.json")), settings = Read(settingsFile);
        foreach (string s in new[] { "network", "search" }) { settings.Remove(s); if (mine[s] != null) settings[s] = mine[s].DeepClone(); }
        File.WriteAllText(settingsFile, settings.ToJsonString());
    }

    /// <summary>他说一句，等她说完；返回她说的。</summary>
    private static async Task<string> SayAs(object mod, string text)
    {
        object agent = Get(mod, "Agent");
        List<object> Items() => ((System.Collections.IEnumerable)Get(Get(mod, "History"), "Messages")).Cast<object>().ToList();
        int before = Items().Count;
        Call(Get(mod, "TalkBox"), "Responded", text);
        for (int i = 0; i < 2400 && (Items().Count <= before || (bool)Get(agent, "Busy")); i++) await Task.Delay(50);
        await Task.Delay(300);
        return (string)Get(Items().Last(), "Content");
    }

    private static string Favorites(object mod) => string.Join("｜", (IEnumerable<string>)Get(Get(Get(Get(mod, "Settings"), "Errand"), "Value"), "Favorites"));

    private static async Task Talk(object mod, string[] lines)
    {
        await Command(mod, "小助手 开");
        foreach (string line in lines)
        {
            if (line.StartsWith("!!")) { await Unasked(mod, line.Substring(2)); continue; }
            if (line.StartsWith('!')) { Console.WriteLine("（" + await Command(mod, line.Substring(1)) + "）"); continue; }
            TakeDid();
            Console.WriteLine("他：" + line);
            string said = await SayAs(mod, line), did = TakeDid();
            if (did.Length > 0) Console.WriteLine("    （" + did + "）");
            object last = ((System.Collections.IEnumerable)Get(Get(mod, "History"), "Messages")).Cast<object>().Last();
            string Mark(string name) => (string)last.GetType().GetProperty(name)?.GetValue(last);
            string marks = string.Join(" ", new[] { Mark("Tone") is string tone ? "他" + tone : null, Mark("Mood") }.Where(x => x != null));
            Console.WriteLine("她" + (marks.Length > 0 ? "［" + marks + "］" : "") + "：" + said);
        }
        Console.WriteLine("收藏：" + Favorites(mod));
        foreach (string l in File.ReadLines(Path.Combine(_root, "data", "logs", "log.txt")).Where(l => l.Contains("小助手：") || l.Contains("请求组成（聊天"))) Console.WriteLine("  " + l);
    }

    /// <summary>叫她自己来说一句的调试命令（讨吃的、搭话……）：等她说完，再把时间拨过去一段，下一句不用等开口间隔。</summary>
    private static async Task Unasked(object mod, string command)
    {
        string log = Path.Combine(_root, "data", "logs", "log.txt");
        List<string> Spoken() { using var r = new StreamReader(new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)); return r.ReadToEnd().Split('\n').Where(l => l.Contains("] 开口：")).ToList(); }
        int before = Spoken().Count;
        await Command(mod, command);
        for (int i = 0; i < 600 && Spoken().Count == before; i++) await Task.Delay(100);
        object last = ((System.Collections.IEnumerable)Get(Get(mod, "History"), "Messages")).Cast<object>().Last();
        Console.WriteLine($"（{command}）她［{last.GetType().GetProperty("Mood")?.GetValue(last)}］：" + (Spoken().Count == before ? "没说成 " : "") + (string)Get(last, "Content"));
        Forward(1800); await Task.Delay(300);
    }

    private static async Task Errands(object mod)
    {
        string LastBody() { lock (Bodies) return string.Join("\n", JsonNode.Parse(Bodies[^1])["messages"].AsArray().Select(m => (string)m["content"])); }
        async Task Step(string what, string said, string[] script, string did, string favorites, Func<string, bool> last = null)
        {
            foreach (string s in script) _script.Enqueue(s);
            if (said != null) await SayAs(mod, said);
            string gotDid = TakeDid(), gotFav = Favorites(mod), body = LastBody();
            bool ok = gotDid == did && gotFav == favorites && _script.Count == 0 && (last?.Invoke(body) ?? true);
            Console.WriteLine($"{(ok ? "通过" : "不对")}  {what}" + (ok ? "" : $"\n    做了：{gotDid}\n    收藏：{gotFav}\n    剩下没走的步骤：{_script.Count}\n    最后一个请求的结尾：{body.Substring(Math.Max(0, body.Length - 500))}"));
            if (!ok) _wrong++;
            _script.Clear();
        }
        string Open(string name, string site = null) => "open_thing " + new JsonObject { ["name"] = name, ["site"] = site ?? "" }.ToJsonString();
        string Keep(string names, string site) => "add_favorite " + new JsonObject { ["names"] = names, ["site"] = site }.ToJsonString();
        const string Card = "卡片 errand-kept", One = "小破站 = https://www.example.com";

        await Command(mod, "小助手 开");
        const string Check = "核对 https://example.com/；搜 小破站 官网";
        await Step("没听过的：查一次、她想到的核对过，记下、出卡片，不打开", "帮我打开小破站", new[] { Open("小破站", "example.com"), Keep("小破站、样例站", "example.com"), "是样例站呀，加到收藏里了，下次直接给你打开喵。" },
            Check + "；" + Card, "小破站、样例站 = https://example.com", b => b.Contains("记进收藏了") && !b.Contains("192.168"));
        await Step("下次说另一个叫法：直接开，不再查", "帮我打开样例站", new[] { Open("样例站"), "开啦。" }, "打开 https://example.com/", "小破站、样例站 = https://example.com", b => !b.Contains("你上一句说"));
        await Step("说记错了：另一个只是搜来的，先问", "不对，是国际版那个", new[] { Keep("小破站", "www.example.net"), "是 example.net 这个吗？" }, "", "小破站、样例站 = https://example.com", b => b.Contains("没核对过"));
        await Step("…他点头：改那一条，不多出一行", "对", new[] { Keep("小破站", "www.example.net"), "改好了。" }, Card, "小破站 = https://www.example.net");
        await Step("说不要了：撤掉", "把刚才那条收藏删了", new[] { """add_favorite {"undo":true}""", "去掉了。" }, "", "");
        await Step("没记却说记了…", "帮我打开小破站", new[] { Open("小破站"), Keep("小破站", "example.com"), "已经把 example.com 加到收藏里了哦。" }, "搜 小破站 官网", "", b => b.Contains("这一轮记不了") && b.Contains("没核对过"));
        await Step("…下一轮提醒她，这时他点头了再记", "对，就是它", new[] { Keep("小破站", "example.com"), "这回真记了。" }, Card, One, b => b.Contains("其实没有记进收藏"));
        await Click("现在打开");
        await Step("卡片上点「现在打开」", null, Array.Empty<string>(), "打开 https://www.example.com/", One);
        await Step("…下一轮告诉她", "在吗", new[] { "在呀。" }, "", One, b => b.Contains("他点了卡片，「小破站」已经交给系统打开了"));
        await Step("只是提到网址：记不了", "example.org 今天崩了", new[] { Keep("崩了的", "example.org"), "哦。" }, "", One, b => b.Contains("没有记："));
        await Step("他自己给网址要记", "把 example.org/docs 加到收藏，叫文档站", new[] { Keep("文档站", "example.org"), "记好了。" }, Card, One + "｜文档站 = https://example.org/docs");
        // 设置文件能读、暂时不能换掉。别把写盘异常抛到界面上，松开以后同一个按钮还能撤。
        using (File.Open(Path.Combine(_root, "data", "settings.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Exception thrown = null;
            try { await Click("取消收藏"); } catch (Exception ex) { thrown = ex.GetBaseException(); }
            bool saved = thrown == null && Favorites(mod) == One + "｜文档站 = https://example.org/docs" && GetField(Get(mod, "Errand"), "_kept") != null;
            Console.WriteLine((saved ? "通过" : "不对") + "  收藏撤销写不进去时保留原项和重试机会，界面无异常 " + thrown?.GetType().Name);
            if (!saved) _wrong++;
        }
        await Click("取消收藏");
        await Step("卡片上点「不要了」，下一轮告诉她", "好了", new[] { "嗯。" }, "", One, b => b.Contains("从收藏里去掉了"));
        await Step("没查过、只说了名字要记：先问是不是", "把样例网盘加到收藏", new[] { Keep("样例网盘", "pan.example.com"), "是 pan.example.com 吗？" }, "", One, b => b.Contains("没核对过"));
        await Step("…他点头：记", "嗯", new[] { Keep("样例网盘", "pan.example.com"), "记好啦。" }, Card, One + "｜样例网盘 = https://pan.example.com");
        await Step("…说不要了：撤掉", "刚才那条不要了", new[] { """add_favorite {"undo":true}""", "去掉了。" }, "", One);
        await Step("搜不到、她自己知道是哪个：核对过就能记", "帮我打开样例论坛", new[] { Open("样例论坛", "forum.example.org"), Keep("样例论坛", "forum.example.org"), "记下了，下次直接开。" },
            "核对 https://forum.example.org/；搜 样例论坛 官网；" + Card, One + "｜样例论坛 = https://forum.example.org");
        // ---- 看屏幕 ----
        const string All = One + "｜样例论坛 = https://forum.example.org";
        const string Look = "look_screen {}";
        string png = Path.Combine(_root, "他框的.png");
        File.WriteAllBytes(png, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="));
        _frame = png;
        await Step("说看看这个：弹框选，看完接着这一句答，图不留", "看看这个报错什么意思", new[] { Look, "是虚构错误呀。" }, "框选；看图", All, b => b.Contains(Seen) && b.Contains("不是他说的话") && FrameGone());
        await Step("一轮只弹一次", "帮我看看这个", new[] { Look, Look, "看过啦。" }, "框选；看图", All, b => b.Contains("已经请他框过一次"));
        await Step("看过屏幕再要打开东西：只出卡片", "看看这个，再打开样例论坛", new[] { Look, Open("样例论坛"), "点一下卡片。" }, "框选；看图；卡片 errand-open", All);
        await Step("他没说要看：先问，不弹", "帮我弄弄它", new[] { Look, "要框给我看吗？" }, "", All, b => b.Contains("先问一句"));
        await Step("…他答应了：弹", "好呀", new[] { Look, "看到啦。" }, "框选；看图", All, b => b.Contains(Seen));
        _full = true;
        await Step("他全屏着：不弹", "看看这个", new[] { Look, "等你退出来。" }, "", All, b => b.Contains("正全屏着"));
        _full = false;
        _frame = null;
        await Step("他取消了：不发看图请求", "看看这个", new[] { Look, "那算啦。" }, "框选（取消）", All, b => b.Contains("没有看到：他没框"));

        // ---- 网址类快捷方式 ----
        const string Quest = "steam://rungameid/999001", Site = "steam://rungameid/999002", Nick = All + "｜小站二 = " + Site;
        PutUrl("样例冒险 Sample Quest 2", Quest); PutUrl("样例站", Site); PutUrl("样例面板", "https://panel.example.com/user/");
        PutUrl("虚拟桌宠模拟器", "steam://rungameid/1920960"); PutUrl("样例命令行", "file:///C:/Windows/System32/cmd.exe");
        Get(mod, "Errand").GetType().GetField("_scanned", Any).SetValue(Get(mod, "Errand"), DateTime.MinValue);   // 不等十分钟，现在就重读
        await Step("Steam 游戏的图标：第一次出卡片", "打开样例冒险", new[] { Open("样例冒险"), "点一下卡片喵。" }, "卡片 errand-open", All, b => b.Contains("样例冒险 Sample Quest 2，Steam"));
        await Click("打开", tick: true);
        await Step("勾上再点：交给 Steam", null, Array.Empty<string>(), "打开 " + Quest, All);
        await Step("…以后直接开，说英文名也行", "打开 sample quest 2", new[] { Open("Sample Quest 2"), "开啦。" }, "打开 " + Quest, All);
        await Step("网址的图标：直接开", "打开样例面板", new[] { Open("样例面板"), "开啦。" }, "打开 https://panel.example.com/user/", All);
        await Step("指着命令行的、VPet 自己的图标：当没有", "打开样例命令行", new[] { Open("样例命令行"), "没找到。" }, "搜 样例命令行 官网", All, b => b.Contains("都没有「样例命令行」"));
        await Step("…VPet", "打开虚拟桌宠模拟器", new[] { Open("虚拟桌宠模拟器"), "没找到。" }, "搜 虚拟桌宠模拟器 官网", All);
        await Step("说的是简称：查到就是他装着的游戏，出那个游戏的卡片，不记官网", "打开小站二", new[] { Open("小站二"), Open("样例站"), "点一下卡片。" }, "搜 小站二 官网；卡片 errand-open", All);
        await Click("打开", tick: true);
        await Step("勾上再点：记住这个简称", null, Array.Empty<string>(), "打开 " + Site, Nick);
        await Step("网上看不出、她知道全名：换全名再找，照样出卡片", "启动老样冒", new[] { Open("老样冒"), Open("Sample Quest 2"), "点一下卡片。" }, "搜 老样冒 官网；卡片 errand-open", Nick, b => b.Contains("正式名字") || b.Contains("装着"));
        await Step("…下次说简称直接开", "打开小站二", new[] { Open("小站二"), "开啦。" }, "打开 " + Site, Nick);

        // 收藏里写着快捷方式文件，点开其实是 VPet：开之前认得出
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        string Lnk(string name, string target, string arguments) { string f = Path.Combine(_root, name + ".lnk"); dynamic l = shell.CreateShortcut(f); l.TargetPath = target; l.Arguments = arguments; l.Save(); return f; }
        bool Pet(string file) => (bool)T("LolisChat.Plugin.StartMenu").GetMethod("StartsVPet", Any).Invoke(null, new object[] { file });
        bool guard = Pet(PutUrl("改了名的", "steam://rungameid/1920960")) && Pet(Lnk("桌宠一", @"C:\样例\steam.exe", "-applaunch 1920960")) && Pet(Lnk("桌宠二", @"C:\样例\VPet-Simulator.Windows.exe", ""))
            && !Pet(PutUrl("别的游戏", Quest)) && !Pet(Lnk("记事本", @"C:\Windows\System32\notepad.exe", "")) && !Pet(Path.Combine(_root, "没有这个.url"));
        Console.WriteLine((guard ? "通过" : "不对") + "  收藏里的快捷方式其实是 VPet：认得出");
        if (!guard) _wrong++;

        await Command(mod, "小助手 关");
        await Step("关上小助手：看屏幕也不弹", "看看这个", new[] { Look, "你按 /6 框给我看。" }, "", Nick);
        await Step("关上小助手：硬调也不执行", "帮我打开小破站", new[] { Open("小破站"), Keep("小破站", "example.com"), "现在办不了。" }, "", Nick);
        Console.WriteLine(_wrong == 0 ? "都对" : $"不对 {_wrong} 条");
        if (_wrong > 0) Environment.Exit(1);
    }

    /// <summary>点最近那张卡片上的一个按钮。tick：先把上面的勾打上。</summary>
    private static async Task Click(string button, bool tick = false)
    {
        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            var body = (FrameworkElement)((Delegate)_lastCard.GetType().GetField("Body").GetValue(_lastCard)).DynamicInvoke();
            if (tick) Parts<CheckBox>(body).First().IsChecked = true;
            Parts<Button>(body).First(b => (string)b.Content == button).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        });
        await Task.Delay(300);
    }

    private static IEnumerable<TPart> Parts<TPart>(DependencyObject o) where TPart : DependencyObject =>
        o is TPart p ? new[] { p } : LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>().SelectMany(Parts<TPart>);

    /// <summary>假的看图模型说的。</summary>
    private const string Seen = "弹窗写着：虚构错误 0x1234";

    /// <summary>剧本里的下一步；旁路请求不带工具，不占剧本。</summary>
    private static Func<JsonNode, string> _aside;   // 没带工具的请求（日记这类）怎么回；null = 老样子
    private static string NextStep(JsonNode body) => body["tools"] == null ? _aside?.Invoke(body) : _script.Count == 0 ? null : _script.Dequeue();
}
