using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using HarmonyLib;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;

/// <summary>
/// 装着真插件的台架：所有模块都启动，VPet 是假的，接口是本机的假接口。不碰他的数据目录，不发真实请求；窗口都开在一个看不见的桌面里（HiddenDesktop.cs）。
///   PluginRig &lt;装着 LolisChat.dll 的文件夹&gt; &lt;工作文件夹&gt; &lt;状态&gt; &lt;输出文件夹&gt;     抓请求（Requests.cs，由 compare.sh 调）
///   PluginRig deliver &lt;装着 LolisChat.dll 的文件夹&gt; &lt;工作文件夹&gt; [场景……]          到点提醒送没送到（Deliveries.cs）
///   PluginRig paint &lt;装着 LolisChat.dll 的文件夹&gt; &lt;工作文件夹&gt; 模板.txt 题材……   换一份画画提示词真出几张（PaintTry.cs，花钱）
///   PluginRig errands | talk &lt;装着 LolisChat.dll 的文件夹&gt; &lt;工作文件夹&gt; [话……]   打开网站、记收藏、看屏幕（Errands.cs）
///   PluginRig panel &lt;装着 LolisChat.dll 的文件夹&gt; &lt;工作文件夹&gt;                      设置页：没存就要走时问不问（Panel.cs）
///   PluginRig work &lt;装着 LolisChat.dll 的文件夹&gt; &lt;工作文件夹&gt;                       工作台：从聊天带来的活动手前问不问（Work.cs）
///   PluginRig codemate &lt;装着 LolisChat.dll 的文件夹&gt; &lt;工作文件夹&gt;                   陪写代码：打开项目、停下手才说（Codemate.cs）
///   PluginRig pose &lt;装着 LolisChat.dll 的文件夹&gt; &lt;工作文件夹&gt;                       姿势：坐着答、听他打字、说梦话接得对不对（PoseRig.cs）
///   PluginRig first &lt;装着 LolisChat.dll 的文件夹&gt; &lt;工作文件夹&gt;                      第一次用：空的数据目录，从引导走到第一句话（Newcomer.cs）
///   PluginRig marks &lt;装着 LolisChat.dll 的文件夹&gt; &lt;工作文件夹&gt;                      里程碑：补齐、当天提一次、存不进去、重启（Marks.cs）
///   PluginRig floats &lt;装着 LolisChat.dll 的文件夹&gt; &lt;工作文件夹&gt;                     数值飘字：摸、喂、收工、委托（Floats.cs）
///   PluginRig play &lt;装着 LolisChat.dll 的文件夹&gt; &lt;工作文件夹&gt;                       小游戏：开局、她来叫、关掉、没装动作包（Play.cs）
///   PluginRig cards &lt;装着 LolisChat.dll 的文件夹&gt; &lt;工作文件夹&gt;                      右下角的卡片在全屏时闪不闪（Cards.cs）
///   PluginRig travel &lt;装着 LolisChat.dll 的文件夹&gt; &lt;工作文件夹&gt;                   旅行 DLC：路上照常说话、不打断旅行、回来记全（Travel.cs）
///   PluginRig festive &lt;装着 LolisChat.dll 的文件夹&gt; &lt;工作文件夹&gt;                  日历：过节祝贺、跨年夜（Festive.cs）
///   PluginRig looks &lt;装着 LolisChat.dll 的文件夹&gt; &lt;工作文件夹&gt;                    装扮：攒贴纸解锁、换气泡、连着做的动作（Dressing.cs）
///   PluginRig shop &lt;装着 LolisChat.dll 的文件夹&gt; &lt;工作文件夹&gt;                     小铺：星糖的账、换、过节送、别人的内容包（Shop.cs）
///   PluginRig schedule &lt;装着 LolisChat.dll 的文件夹&gt; &lt;工作文件夹&gt;                 日程套餐：没签先来问，签了自己去、照套餐抽成（Schedule.cs）
///   PluginRig days &lt;装着 LolisChat.dll 的文件夹&gt; &lt;工作文件夹&gt;                     快几十倍过完一天：数她做了多少动作（Days.cs）
///   PluginRig chat &lt;装着 LolisChat.dll 的文件夹&gt; &lt;工作文件夹&gt;                     连着发几条：问几次、回几句、聊天页上什么样（Chatting.cs）
/// 同一个工作文件夹再开一次 = 重启。固定住的：时钟、前台窗口、键鼠空闲、人设、记忆、历史、模型配置；虚构的内容都写在 <see cref="Seed"/> 里。
/// 旧提交的 dll 也能装：内部名字对不上的地方就地分辨。
/// </summary>
internal static partial class Program
{
    private static readonly DateTime Fixed = new DateTime(2026, 12, 22, 15, 0, 0, DateTimeKind.Local);
    private const string Note = "虚构备注甲乙丙";
    private static readonly List<string> Bodies = new List<string>(), Strangers = new List<string>();
    private static Type T(string name) => _mod.GetType(name, throwOnError: true);
    private static Assembly _mod;
    /// <summary>工作台：12-25 起是主面板的一栏，之前是单独的窗口（拿旧版对照请求时还要认）。</summary>
    private static Type Workbench => _mod.GetType("LolisChat.Plugin.WorkbenchView") ?? T("LolisChat.Plugin.WorkbenchWindow");

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args[0] == "diff") return Diff.Run(args[1], args[2], args.Skip(3).ToArray());
        if (args[0] == "pure") return Diff.Pure(args[1], args[2], args[3]);
        if (HiddenDesktop.Rerun(args) is int done) return done;
        if (args[0] == "deliver") return Deliver(args[1], args[2], args.Skip(3).ToArray());
        bool errands = args[0] is "errands" or "talk";
        string[] lines = args.Skip(3).ToArray();
        if (errands || args[0] is "paint" or "panel" or "work" or "codemate" or "pose" or "first" or "marks" or "floats" or "play" or "cards" or "travel" or "schedule" or "growth" or "panes" or "pics" or "festive" or "mods" or "load" or "looks" or "shop" or "days" or "chat") args = new[] { args[1], args[2], args[0], args[2] };
        string root = Path.GetFullPath(args[1]), state = args[2], outDir = Path.GetFullPath(args[3]);
        bool deliver = state.StartsWith("deliver:", StringComparison.Ordinal);
        _root = root;
        // 她会往临时文件夹里放截图、启动时还会清旧的：指到自己的工作文件夹，不碰真机正用着的
        foreach (string v in new[] { "TEMP", "TMP" }) Environment.SetEnvironmentVariable(v, Folder("temp"));
        if (!Path.GetTempPath().StartsWith(root, StringComparison.OrdinalIgnoreCase)) { Console.WriteLine("临时文件夹没换过来，不跑：" + Path.GetTempPath()); return 2; }
        string data = Path.Combine(root, "data"), plugin = Path.Combine(root, "mod", "plugin");
        bool again = Directory.Exists(plugin);   // 同一个工作文件夹第二次开：重启
        Directory.CreateDirectory(plugin);
        Directory.CreateDirectory(outDir);
        File.Copy(Path.Combine(args[0], "LolisChat.dll"), Path.Combine(plugin, "LolisChat.dll"), true);
        // 自带的样子是 mod 文件夹里的普通文件（早先的提交没有）
        string looks = Path.Combine(args[0], "lolischat");
        if (Directory.Exists(looks)) foreach (string f in Directory.GetFiles(looks, "*", SearchOption.AllDirectories))
        {
            string to = Path.Combine(root, "mod", "lolischat", Path.GetRelativePath(looks, f));
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            File.Copy(f, to, true);
        }
        File.WriteAllText(Path.Combine(root, "mod", "data-dir.txt"), data);

        _mod = Assembly.LoadFrom(Path.Combine(plugin, "LolisChat.dll"));
        string dir = (string)T("LolisChat.Plugin.LolisChatPlugin").GetField("DataDir").GetValue(null);
        if (!string.Equals(Path.GetFullPath(dir), data, StringComparison.OrdinalIgnoreCase)) { Console.WriteLine("数据目录没换过来，不跑：" + dir); return 2; }

        int port = StartEndpoint();
        FreezeWorld(realBench: state is "work" or "codemate", scenes: state is "codemate" or "play");
        if (errands) HookErrands(state);
        if (state is "talk" or "paint") _talkFrom = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LolisChat");
        if (state is "work" or "codemate") HookWork();
        if (state == "codemate") HookCodemate();
        if (state is "pose" or "first" or "marks" or "floats" or "play" or "cards" or "travel" or "schedule" or "growth" or "panes" or "pics" or "festive" or "mods" or "looks" or "shop" or "days" or "load" or "chat") { _ticking = true; _alsoSet = Hushed; }
        if (state == "schedule" && Part == "日程排") _alsoSet = OldRows;
        if (state == "chat") HookChat();
        if (state == "marks") HookMarks();
        if (state is "play" or "mods") HookPlay();
        if (state == "cards") HookCards();
        if (state == "festive") { HookPlay(); _writes = FestiveScript; }
        if (state == "looks") _writes = LooksScript;
        if (state == "days") BeforeDay();
        if (state == "load") _alsoSet = _ => { };   // 设置全照默认
        if (state == "shop" && again) SpoilShop();
        if (state == "first") SeedNothing(port); else if (!again) Seed(port); else Repoint(port);
        if (state == "marks" && !again) SeedMarks();
        if (state == "growth" && !again) SeedGrowth();
        if (deliver) BeforeStart(state, outDir);

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        if (state == "first" || (state is "panel" or "chat" && Environment.GetEnvironmentVariable("LOLIS_RIG_SHOTS") != null)) Dress(app.Resources);
        else app.Resources["SecondaryButtonStyle"] = new Style(typeof(System.Windows.Controls.Button));   // VPet 的输入框要这个样式
        var host = FakeWindow.Create(Dispatcher.CurrentDispatcher, state == "days" ? WholePet : state is "pose" or "first" or "floats" or "play" or "travel" or "schedule" or "panes" or "pics" or "festive" or "mods" or "looks" or "shop" or "load" or "chat" ? RealPet : null, state == "pose" && WithCore ? new List<DirectoryInfo> { CoreMod, new DirectoryInfo(Pack) } : new List<DirectoryInfo> { new DirectoryInfo(Pack) });
        if (state == "floats") ReadyFloats(host);
        if (state == "travel") ReadyTravel(host);
        if (state == "schedule") ReadySchedule(host);
        if (state == "days") ReadyDay(host);
        var mod = (MainPlugin)Activator.CreateInstance(T("LolisChat.Plugin.LolisChatPlugin"), host);
        FakeWindow.Of(host).Plugins.Add(mod);
        if (state == "mods") GuestFirst(host);
        if (state == "shop") ReadyShop(host);
        if (_ticking) WatchLocks(mod);
        mod.LoadPlugin();
        // VPet 装完插件才把自己的检查写进 WorkCheck（会盖掉插件早先挂的），最后才叫 GameLoaded：照这个顺序来
        if (host.Main is { } pet) pet.WorkCheck = _ => { Interlocked.Increment(ref _workChecked); return true; };
        if (state == "first") host.ActivityLogs.Add(new ActivityLog("hostsay", "虚构的旧记录"));   // VPet 读存档时会把以前的活动记录放回来
        mod.GameLoaded();
        // 道具的用法登记得比 GameLoaded 还晚，用的是 Add：插件抢先建了同名的格子，这里就会报错，和真的 VPet 一样
        foreach (string kind in new[] { "Food", "Toy", "Mail", "Tool" }) Item.UseAction.Add(kind, new List<Func<IMainWindow, Item, bool>> { (_, item) => { _usedByVPet.Add(item.Name); return true; } });
        int code = 1;
        Task.Run(async () =>
        {
            try { await (deliver ? Act(mod) : state == "errands" ? Errands(mod) : state == "talk" ? Talk(mod, lines) : state == "paint" ? TryPaint(mod, lines) : state == "panel" ? Panel(mod) : state == "panes" ? Panes(mod) : state == "pics" ? Pics(mod) : state == "festive" ? Festive(mod) : state == "looks" ? Dressing(mod, again) : state == "shop" ? Shopping(mod) : state == "days" ? Days(mod) : state == "chat" ? Chatting(mod) : state == "load" ? Load(mod) : state == "mods" ? Mods(mod) : state == "work" ? Work(mod) : state == "codemate" ? Coding(mod) : state == "pose" ? Pose(mod) : state == "first" ? First(mod) : state == "marks" ? Marks(mod, again) : state == "floats" ? Floats(mod) : state == "play" ? Play(mod) : state == "cards" ? Cards(mod) : state == "travel" ? Travel(mod) : state == "schedule" ? Schedule(mod) : state == "growth" ? Growing(mod, again) : Run(mod, state, outDir)); code = 0; }
            catch (Exception ex) { Console.WriteLine(ex); }
            finally { _ = app.Dispatcher.BeginInvoke(new Action(() => { try { mod.EndGame(); } catch (Exception ex) { Console.WriteLine("收尾：" + ex.Message); } app.Shutdown(); })); }
        });
        app.Run();
        foreach (string s in Strangers) Console.WriteLine("！有别的请求（没放行）：" + s);
        if (Stuck()) code = 1;
        Environment.Exit(code);
        return code;
    }

    private static int Count() { lock (Bodies) return Bodies.Count; }

    private static async Task Until(Func<bool> ok)
    {
        for (int i = 0; i < 400; i++) { if (ok()) { await Task.Delay(100); if (ok()) return; } await Task.Delay(50); }
        throw new TimeoutException("等了 20 秒没等到");
    }

    // ---------------- 固定的条件（全是虚构的） ----------------

    private static string _root;
    /// <summary>这个场景另外要定的设置。</summary>
    private static Action<JsonObject> _alsoSet;
    /// <summary>她不自己找话说（委托、自言自语、小报……都关）：场景里出的声只有场景自己安排的。</summary>
    private static void Hushed(JsonObject s)
    {
        foreach (string other in new[] { "quests", "moments", "selfcare", "morning", "recap" }) s[other] = new JsonObject { ["enabled"] = false };
        s["days"] = new JsonObject { ["greet"] = false };   // 台架这天正好是冬至
        s["companion"] = new JsonObject { ["monologue"] = new JsonObject { ["enabled"] = false } };
    }
    private static string Folder(string name) => Directory.CreateDirectory(Path.Combine(_root, name)).FullName;

    private static void Seed(int port)
    {
        object layout = T("LolisChat.Plugin.LolisChatPlugin").GetField("Layout", Any).GetValue(null);
        Call(layout, "InitFresh", Fixed);
        Call(layout, "ForgetVersion");
        string F(string name) { string p = (string)T("LolisChat.Plugin.LolisChatPlugin").GetMethod("DataFile", Any).Invoke(null, new object[] { name }); Directory.CreateDirectory(Path.GetDirectoryName(p)); return p; }
        File.WriteAllText(F("holidays.txt"), "2026-12-22 冬至");   // 早先的版本不会自己算冬至：写上，两边知道的才一样
        File.WriteAllText(F("persona.txt"), "你叫小测，是桌面上的一只虚构角色。说话短一点。");
        File.WriteAllText(F("memory.json"), """[{"Id":1,"Type":"preference","Tier":"core","Content":"他喜欢吃面","Summary":"爱吃面","Topic":"口味","Timestamp":"2026-12-01T10:00:00"}]""");
        File.WriteAllText(F("history.json"), """[{"Role":"user","Content":"［实况 12-22 周二 14:00｜桌宠：空闲］\n早","At":"2026-12-22T14:00:00"},{"Role":"assistant","Content":"早呀。","Mood":"自若","At":"2026-12-22T14:00:05"}]""");
        bool lean = Environment.GetEnvironmentVariable("LEAN") == "1";   // 精简上下文、精简工具：按次计费的线路常开着
        File.WriteAllText(F("config.json"), new JsonObject { ["LeanContext"] = lean, ["LeanTools"] = lean, ["ApiBaseUrl"] = $"http://127.0.0.1:{port}", ["ApiKey"] = "test-only", ["Model"] = "mock", ["Profile"] = "假接口", ["WorkingDirectory"] = Folder("工作目录") }.ToJsonString());
        // 万一有别的地方要出网：代理也指到假接口，那边一律拒绝并记下来
        // 画和笔记默认在桌面：指到空文件夹，不数他真实的作品
        var settings = new JsonObject
        {
            ["network"] = new JsonObject { ["mode"] = "custom", ["address"] = $"http://127.0.0.1:{port}" },
            ["paint"] = new JsonObject { ["outputDir"] = Folder("画") },
            ["research"] = new JsonObject { ["outputDir"] = Folder("笔记") },
            ["search"] = new JsonObject { ["provider"] = "searxng", ["endpoint"] = $"http://127.0.0.1:{port}" },
            ["senses"] = new JsonObject { ["music"] = false, ["machine"] = false },   // 不看这台电脑上真的在放什么歌
        };
        _alsoSet?.Invoke(settings);
        File.WriteAllText((string)Get(layout, "SettingsFile"), settings.ToJsonString());
        if (_talkFrom != null) SeedTalk(F, (string)Get(layout, "SettingsFile"));
        string file = Path.Combine(Folder("工作目录"), "虚构文件.txt");
        File.WriteAllText(file, "虚构");
        File.SetLastWriteTime(file, Fixed);   // 列文件夹时会写出修改时间，不固定的话跨分钟就不一样
    }

    /// <summary>重启后假接口换了端口。</summary>
    private static void Repoint(int port)
    {
        foreach (string f in Directory.GetFiles((string)T("LolisChat.Plugin.LolisChatPlugin").GetField("DataDir").GetValue(null), "*.json", SearchOption.AllDirectories))
        {
            string s = File.ReadAllText(f), t = System.Text.RegularExpressions.Regex.Replace(s, @"http://127\.0\.0\.1:\d+", $"http://127.0.0.1:{port}");
            if (s != t) File.WriteAllText(f, t);
        }
    }

    /// <summary>时钟停在一刻，不看他真实的桌面：前台窗口、全屏、键鼠、在放的歌、电脑负载都换成固定的。</summary>
    private static void FreezeWorld(bool realBench, bool scenes)
    {
        var h = new Harmony("lolischat.request-compare");
        var bench = Workbench.GetMethod("Open", Any);
        if (!realBench) h.Patch(bench, Bench(bench));
        void Fix(string type, string member, string prefix)
        {
            var t = T(type);
            var m = t.GetMethod(member, Any) ?? t.GetProperty(member, Any)?.GetGetMethod(true) ?? throw new MissingMemberException(type, member);
            h.Patch(m, new HarmonyMethod(typeof(Program).GetMethod(prefix, Any)));
        }
        Fix("LolisChat.Kernel.Time.SystemClock", "Now", nameof(Now));
        if (!scenes) Fix("LolisChat.Plugin.Desktop", "Foreground", nameof(Window));
        Fix("LolisChat.Plugin.Desktop", "IsFullscreen", nameof(Full));
        if (T("LolisChat.Plugin.Desktop").GetMethod("Front", Any) is MethodInfo front)   // 早先的版本没有
            h.Patch(front, new HarmonyMethod(typeof(Program).GetMethod(nameof(Front), Any).MakeGenericMethod(front.ReturnType)));
        Fix("LolisChat.Plugin.Desktop", "IdleSeconds", nameof(Idle));
        if (_mod.GetType("LolisChat.Plugin.CompanyClock") != null) Fix("LolisChat.Plugin.CompanyClock", "SteamFile", nameof(Steam));   // 早先的版本没有
        if (!scenes) Fix("LolisChat.Plugin.SceneModule", "Start", nameof(Skip));
    }

    /// <summary>工作台窗口不真的弹出来：直接回答「任务放进去了没有」。早先的版本这个方法不返回东西，不管草稿一律盖掉。</summary>
    private static HarmonyMethod Bench(MethodInfo open) => new HarmonyMethod(typeof(Program).GetMethod(open.ReturnType == typeof(bool) ? nameof(Filled) : nameof(Skip), Any));
    private static bool _draft;
    private static bool Filled(ref bool __result) { __result = !_draft; return false; }

    /// <summary>抓请求时停着不动（心跳也就不跳）；试提醒时照常走，还能往前拨。</summary>
    private static bool Now(ref DateTime __result) { __result = Fixed + _skew + (_ticking ? _run.Elapsed * _fast : TimeSpan.Zero); return false; }
    private static readonly System.Diagnostics.Stopwatch _run = System.Diagnostics.Stopwatch.StartNew();
    private static TimeSpan _skew;
    private static volatile bool _ticking, _full;
    private static int _workChecked;   // VPet 自己那道检查问过几次
    private static readonly System.Collections.Concurrent.ConcurrentBag<string> _usedByVPet = new();   // 轮到 VPet 自己去用的道具
    private static double _idle;

    private static bool Window(ref (int, string, string)? __result) { __result = (4, "notepad", "虚构文档 - 记事本"); return false; }
    private static bool Full(ref bool __result) { __result = _full; return false; }
    /// <summary>最前面的窗口：不另外说（<see cref="_frontIs"/>）就跟着全屏没全屏。</summary>
    private static volatile string _frontIs;
    private static bool Front<TKind>(ref TKind __result) where TKind : struct { __result = Enum.Parse<TKind>(_frontIs ?? (_full ? "Full" : "Plain")); return false; }
    private static bool Idle(ref double __result) { __result = _idle; return false; }
    private static bool Skip() => false;
    /// <summary>不看他真的在 Steam 上玩了多久：工作文件夹里有一份假的才读（Marks.cs 写）。</summary>
    private static string SteamConfig => Path.Combine(_root, "steam.vdf");
    private static bool Steam(out string account, ref string __result) { account = "1"; __result = File.Exists(SteamConfig) ? SteamConfig : null; return false; }

    // ---------------- 假接口 ----------------

    private static volatile bool _hang, _fail;
    /// <summary>假接口有哪些模型。</summary>
    private static string[] _models = { "mock" };

    private static int StartEndpoint()
    {
        HttpListener listener = null;
        int port = 0;
        for (int i = 0; listener == null; i++)
        {
            port = Random.Shared.Next(20000, 60000);
            var l = new HttpListener();
            l.Prefixes.Add($"http://127.0.0.1:{port}/");
            try { l.Start(); listener = l; } catch (HttpListenerException) when (i < 50) { }
        }
        new Thread(() =>
        {
            while (true)
            {
                var c = listener.GetContext();
                string body = new StreamReader(c.Request.InputStream, Encoding.UTF8).ReadToEnd();
                if (c.Request.Url.IsLoopback && c.Request.Url.AbsolutePath == "/search")
                {
                    Did("搜 " + c.Request.QueryString["q"]);
                    c.Response.ContentType = "application/json";
                    Answer(c, Encoding.UTF8.GetBytes(FakeResults)); continue;
                }
                if (c.Request.Url.IsLoopback && c.Request.Url.AbsolutePath.EndsWith("/models"))
                {
                    Did("抓模型 " + c.Request.Headers["Authorization"]);
                    Answer(c, Encoding.UTF8.GetBytes("{\"data\":[" + string.Join(",", _models.Select(m => $"{{\"id\":\"{m}\"}}")) + "]}")); continue;
                }
                if (!c.Request.RawUrl.Contains("chat/completions") || !c.Request.Url.IsLoopback)
                {
                    Strangers.Add(c.Request.HttpMethod + " " + c.Request.RawUrl);
                    c.Response.StatusCode = 502; c.Response.Close(); continue;
                }
                lock (Bodies) Bodies.Add(body);
                var asked = JsonNode.Parse(body);
                bool image = asked["messages"].AsArray().Last()["content"] is JsonArray;   // 带着图：问看图模型的
                if (image) Did("看图");
                bool stream = (bool?)asked["stream"] == true;   // 工作台边写边显示，走流式
                byte[] reply = Encoding.UTF8.GetBytes(Reply(asked["messages"].AsArray().Last(), stream, image ? Seen : NextStep(asked)));
                c.Response.ContentType = stream ? "text/event-stream" : "application/json";
                if (_hang) continue;   // 模型一直不回
                if (_rejects?.Invoke(asked) == true) { c.Response.StatusCode = 400; Answer(c, Encoding.UTF8.GetBytes("""{"error":{"message":"不支持的参数"}}""")); continue; }
                if (_fail) { c.Response.StatusCode = 500; c.Response.Close(); continue; }   // 模型那边出错
                if (!image && !((string)asked["messages"].AsArray().Last()["content"] ?? "").Contains(Tag) && Interlocked.Exchange(ref _onAsk, null) is { } meanwhile) { Task.Run(() => { meanwhile(); Answer(c, reply); }); continue; }
                Answer(c, reply);
            }
        }) { IsBackground = true }.Start();
        return _port = port;
    }

    private static void Answer(HttpListenerContext c, byte[] reply)
    {
        try { c.Response.OutputStream.Write(reply); c.Response.Close(); }
        catch (HttpListenerException) { }   // 那边不等了
    }

    /// <summary>接口不认的请求（回 400）；平时都认。</summary>
    private static Func<JsonNode, bool> _rejects;
    private const string ThinkingEnable = "enable_thinking";

    /// <summary>旁路请求里要她写东西的：给出整段回答；不归它管的返回 null。</summary>
    private static Func<string, string> _writes;

    /// <summary>她固定的回答；他说了那两句特定的话时先调一次工具，好看见工具结果那一轮请求。</summary>
    private static string Reply(JsonNode last, bool stream, string step = null)
    {
        int cut = step?.IndexOf(" {", StringComparison.Ordinal) ?? -1;   // 剧本里的一步：「工具名 {参数}」或者一句话
        string said = (string)last["role"] == "user" && last["content"] is JsonValue ? (string)last["content"] : "";
        string tool = cut > 0 ? step.Substring(0, cut) : step != null ? null : said.EndsWith(OpenBench) ? "open_workbench" : said.EndsWith(LookAround) ? "list_directory" : null;
        var message = new JsonObject { ["role"] = "assistant", ["content"] = tool != null ? "" : step != null ? (step.StartsWith('[') ? "" : "[自若]") + step : _writes?.Invoke(said) ?? (said.Contains(Tag) ? $"[自若]{Tag}，她写的。" : "[自若]好呀，听你的。") };
        if (tool != null) message["tool_calls"] = new JsonArray(new JsonObject
        {
            ["index"] = 0, ["id"] = "call_1", ["type"] = "function",
            ["function"] = new JsonObject { ["name"] = tool, ["arguments"] = cut > 0 ? step.Substring(cut + 1) : tool == "open_workbench" ? """{"task":"整理虚构文件"}""" : """{"path":"."}""" },
        });
        string json = new JsonObject
        {
            ["choices"] = new JsonArray(new JsonObject { ["index"] = 0, [stream ? "delta" : "message"] = message, ["finish_reason"] = tool == null ? "stop" : "tool_calls" }),
            ["usage"] = new JsonObject { ["prompt_tokens"] = 10, ["completion_tokens"] = 5, ["total_tokens"] = 15 },
        }.ToJsonString();
        return stream ? $"data: {json}\n\ndata: [DONE]\n\n" : json;
    }

    // ---------------- 反射 ----------------

    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private static object GetOrNull(object o, string name) => o.GetType().GetProperty(name, Any)?.GetValue(o);
    private static object Get(object o, string name) => GetOrNull(o, name) ?? throw new InvalidOperationException($"{o.GetType().Name}.{name} 是空的");
    /// <summary>调一个方法；给的参数比声明的少时，后面的用默认值（各版本后加的可选参数不一样多）。</summary>
    private static object Call(object o, string name, params object[] args)
    {
        var m = o.GetType().GetMethods(Any).Where(x => x.Name == name && x.GetParameters().Length >= args.Length).OrderBy(x => x.GetParameters().Length).First();
        return m.Invoke(o, args.Concat(m.GetParameters().Skip(args.Length).Select(p => p.DefaultValue)).ToArray());
    }
}
