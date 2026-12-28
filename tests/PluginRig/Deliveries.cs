using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;

/// <summary>
/// 到点提醒从定下到送达，用真插件走一遍（CoreTest 里测的是送达的规矩，这里测插件那层有没有接对）。
/// 一个场景开几次插件（重启、断电都是真的换一个进程），气泡和卡片换成记一笔，最后数一数各出现了几次。
/// </summary>
internal static partial class Program
{
    private sealed class Case
    {
        public string Name, Want;
        /// <summary>开插件之前（按第几次开）：摆存档、占住文件。</summary>
        public Action<int> Before = _ => { };
        /// <summary>插件开着时做什么（按第几次开）。</summary>
        public Func<object, int, Task> Act = (_, __) => Task.Delay(12000);
        public int Runs = 1;
        /// <summary>气泡、卡片各出现了几次，算不算对。</summary>
        public Func<List<string>, bool> Ok;
    }

    private const string Tag = "虚构提醒";
    private static readonly List<IDisposable> _held = new List<IDisposable>();
    private static string _events, _kind;
    private static int _turn;
    private static Case _case;
    private static Func<object, string, Task<string>> Command => (mod, line) => (Task<string>)Call(Get(Get(mod, "Kernel"), "Console"), "RunAsync", line);

    private static string StateFile(string name) => Path.Combine(_root, "data", "state", name);
    private static void Put(string name, string json) { Directory.CreateDirectory(Path.GetDirectoryName(StateFile(name))); File.WriteAllText(StateFile(name), json); }
    /// <summary>占住一个存档。readable：别人能读、换不掉（存盘失败）；否则读也读不到。</summary>
    private static void Hold(string name, bool readable) => _held.Add(new FileStream(StateFile(name), FileMode.OpenOrCreate, FileAccess.Read, readable ? FileShare.Read : FileShare.None));
    private static void Release() { foreach (var f in _held) f.Dispose(); _held.Clear(); }
    private static Task Wait(double seconds) => Task.Delay(TimeSpan.FromSeconds(seconds));
    private static void Forward(double seconds) => _skew += TimeSpan.FromSeconds(seconds);

    private static int Bubbles(List<string> e) => e.Count(x => x.Contains(" 气泡 "));
    private static int Cards(List<string> e) => e.Count(x => x.Contains(" 卡片 "));

    private static readonly Case[] Cases =
    {
        // 他走开着，到点时一个存档存不上，紧接着断电；再开两次
        new Case { Name = "P1-01-待送达存不上", Want = "卡片一张", Runs = 3, Before = Away, Act = (m, n) => PowerLoss(m, n, "nudges.json"), Ok = e => Cards(e) == 1 },
        new Case { Name = "P1-01-原提醒删不掉", Want = "卡片一张", Runs = 3, Before = Away, Act = (m, n) => PowerLoss(m, n, "reminders.json"), Ok = e => Cards(e) == 1 },
        // 同样删不掉就断电，但这次他在跟前、气泡已经看见了：不能再来一遍
        new Case { Name = "P1-01-说过了又断电", Want = "气泡一次，以后不再出现", Runs = 3, Act = (m, n) => PowerLoss(m, n, "reminders.json", after: 10), Ok = e => Bubbles(e) == 1 && Cards(e) == 0 },
        // 他在跟前，冒气泡时 VPet 抛错
        new Case { Name = "P1-02-气泡抛错", Want = "卡片一张", Before = _ => _kind = "throw", Act = async (m, _) => { await Set(m, 1); Forward(61); await Wait(26); }, Ok = e => Cards(e) == 1 },
        // 启动时待送达读不到，过几秒才读得到：一条没说过的、一条等着上卡片的
        new Case
        {
            Name = "P1-03-启动时读不到", Want = "两条各一次，不用再重启", Runs = 2,
            Before = n =>
            {
                if (n == 1) Put("nudges.json", $$"""{"items":[{"key":"timer:901","at":"2026-12-22T14:50:00","text":"{{Tag}}没说过","forCard":false},{"key":"timer:902","at":"2026-12-22T14:51:00","text":"{{Tag}}等卡片","forCard":true}]}""");
                if (n == 1) Hold("nudges.json", readable: false);
            },
            Act = async (_, n) => { if (n == 1) { await Wait(6); Release(); } await Wait(14); },
            Ok = e => Cards(e) == 2 && e.All(x => x.StartsWith("第1次开")) && e.Count(x => x.Contains("没说过")) == 1 && e.Count(x => x.Contains("等卡片")) == 1,
        },
        // 心跳取出到点的、还没交出去时，他点了取消
        new Case { Name = "P2-01-取消撞上到点", Want = "说取消了就不响，没取消成就响一次", Before = _ => _kind = "pause-due", Act = CancelRace, Ok = e => Bubbles(e) + Cards(e) == (e.Any(x => x.Contains("取消 成了")) ? 0 : 1) },
        // 轮到它说了、还没开始想词时，过了 60 秒
        new Case { Name = "P2-02-跨过六十秒", Want = "气泡一次", Before = _ => _kind = "pause-compose", Act = async (m, _) => { await Set(m, 1); Forward(61); await Until(() => _paused); Forward(70); await Wait(5); _go.Set(); await Wait(12); }, Ok = e => Bubbles(e) == 1 && Cards(e) == 0 },
        // 同上，这时他还切进了全屏；退出全屏以后补
        new Case { Name = "P2-02-跨过六十秒时全屏", Want = "他看得见的只有一次：气泡不超过一次、卡片一张", Before = _ => _kind = "pause-compose", Act = async (m, _) => { await Set(m, 1); Forward(61); await Until(() => _paused); _full = true; Forward(70); await Wait(5); _go.Set(); await Wait(12); Log("退出全屏"); _full = false; await Wait(16); }, Ok = e => Bubbles(e) <= 1 && Cards(e) == 1 && e.FindIndex(x => x.Contains("卡片")) > e.FindIndex(x => x.Contains("退出全屏")) },
        // 专心到点时电脑关着，31 分钟后才开
        new Case { Name = "P2-03-专心迟到31分钟", Want = "卡片一张", Runs = 2, Before = n => { if (n == 1) Put("focus.json", """{"phase":"Single","until":"2026-12-22T14:29:00","minutes":45,"started":"2026-12-22T13:44:00"}"""); }, Act = (_, __) => Wait(16), Ok = e => Cards(e) == 1 },
        // 五条同时到点，模型一直不回
        new Case { Name = "P2-04-五条同时到点", Want = "五条各一次，八秒左右词就全备好", Act = async (m, _) => { _hang = true; for (int i = 0; i < 5; i++) await Set(m, 1, i + 1); await Wait(3); Forward(56); await Wait(48); foreach (string l in ReadyLines()) Log("词备好了 " + l); }, Ok = e => Bubbles(e) == 5 && Enumerable.Range(1, 5).All(i => e.Count(x => x.Contains(Tag + i)) == 1) && ReadySpread(e) < 4 },
    };

    private static void Away(int run) => _idle = 9999;

    private static async Task Set(object mod, int minutes, int n = 0)
    {
        if (n < 2) await Command(mod, "小助手 开");
        await Command(mod, $"小助手 定 {minutes} {Tag}{(n == 0 ? "" : n.ToString())}");
    }

    /// <param name="after">到点后几秒断电。气泡冒出来要再过两秒、等下一次心跳才算他看见了（NudgeDesk.ConfirmSeconds），要测「看见以后」就得等够。</param>
    private static async Task PowerLoss(object mod, int run, string file, double after = 5)
    {
        if (run == 1)
        {
            await Set(mod, 1);
            if (!File.Exists(StateFile(file))) Put(file, """{"items":[]}""");
            Hold(file, readable: true);
            Forward(61); await Wait(after);
            Environment.Exit(0);   // 断电：不走收尾
        }
        await Wait(11); _idle = 0; await Wait(9);   // 开机时还没回来，过一会儿回来了
    }

    private static async Task CancelRace(object mod, int run)
    {
        await Set(mod, 1);
        Forward(61);
        await Until(() => _paused);
        var cancel = Task.Run(() => (bool)Call(Get(mod, "Errand"), "Cancel", 1));
        await Task.WhenAny(cancel, Wait(2));
        _go.Set();
        Log("取消 " + (await cancel ? "成了" : "没成"));
        await Wait(22);
    }

    /// <summary>各条的词是几点备好的，从运行日志里找：新版写着「话好 几点」；早先的版本在「还没想好，说现成的」那一刻。</summary>
    private static IEnumerable<string> ReadyLines()
    {
        var log = File.ReadAllLines(Path.Combine(_root, "data", "logs", "log.txt"));
        var told = log.Select(l => Regex.Match(l, @"话好 (\d\d:\d\d:\d\d)")).Where(m => m.Success).Select(m => m.Groups[1].Value).ToList();
        return told.Count > 0 ? told : log.Where(l => l.Contains("还没想好，说现成的")).Select(l => l.Substring(12, 8));
    }

    /// <summary>第一条和最后一条的词相差几秒备好。</summary>
    private static double ReadySpread(List<string> e)
    {
        var t = e.Where(x => x.Contains("词备好了")).Select(x => TimeSpan.Parse(x.Split(' ').Last()).TotalSeconds).ToList();
        return t.Count < 5 ? double.MaxValue : t.Max() - t.Min();
    }

    // ---------------- 钩子：气泡、卡片记一笔 ----------------

    private static readonly ManualResetEventSlim _go = new ManualResetEventSlim();
    private static volatile bool _paused;

    private static void BeforeStart(string state, string outDir)
    {
        var p = state.Split(':');
        _case = Cases.First(c => c.Name == p[1]);
        _turn = int.Parse(p[2]);
        _events = Path.Combine(outDir, "events.txt");
        _ticking = true;
        _skew = TimeSpan.FromMinutes(10 * (_turn - 1));
        _case.Before(_turn);

        var h = new Harmony("lolischat.rig.deliver");
        void Hook(string type, string member, string prefix) => h.Patch(T(type).GetMethods(Any).First(m => m.Name == member && (member != "Show" || m.GetParameters().Length == 1)), new HarmonyMethod(typeof(Program).GetMethod(prefix, Any)));
        Hook("LolisChat.Plugin.PetSpeech", "Say", nameof(OnBubble));
        Hook("LolisChat.Plugin.CornerCards", "Show", nameof(OnCard));
        if (_kind == "pause-due") Hook("LolisChat.Plugin.NudgeModule", "Due", nameof(Pause));
        if (_kind == "pause-compose")   // 轮到它、还没开始想词：新版在 NudgeDesk.Take，早先在 NudgeModule.ComposeAsync
            if (_mod.GetType("LolisChat.Features.Companion.NudgeDesk") != null) Hook("LolisChat.Features.Companion.NudgeDesk", "Take", nameof(Pause));
            else Hook("LolisChat.Plugin.NudgeModule", "ComposeAsync", nameof(Pause));
    }

    private static Task Act(object mod) => _case.Act(mod, _turn);

    private static void Log(string what)
    {
        var t = Fixed + _skew + _run.Elapsed;
        lock (_events) File.AppendAllText(_events, FormattableString.Invariant($"第{_turn}次开 {t:HH:mm:ss} {what}\n"));
    }

    private static void Pause() { if (_paused) return; _paused = true; _go.Wait(20000); }

    /// <summary>问回执还说不说：现在的版本起手前、出字前各问一次，早先的只问一次。</summary>
    private static bool StillWanted(object receipt)
    {
        bool twice = receipt.GetType().GetMethods(Any).First(m => m.Name == "Before").GetParameters().Length > 0;
        return twice ? (bool)Call(receipt, "Before", false) && (bool)Call(receipt, "Before", true) : (bool)Call(receipt, "Before");
    }

    private static bool OnBubble(string text, object[] __args)
    {
        if (!text.Contains(Tag) && !text.Contains("专心")) return true;
        object receipt = __args.Length > 2 ? __args[2] : null;   // 早先的版本没有回执：叫了就当说了
        if (_kind == "throw") { if (receipt != null) { StillWanted(receipt); Call(receipt, "After", false); } Log("（VPet 抛错，没冒出来）"); return false; }
        if (receipt != null && !StillWanted(receipt)) return false;
        Log("气泡 " + text);
        if (receipt != null) Call(receipt, "After", true);
        return false;
    }

    private static bool OnCard(object card)
    {
        if ((string)card.GetType().GetField("Key").GetValue(card) != "nudge") return false;
        var body = (System.Windows.Controls.Panel)((Delegate)card.GetType().GetField("Body").GetValue(card)).DynamicInvoke();
        foreach (var t in Inside(body).OfType<System.Windows.Controls.Border>().Select(b => b.Child).OfType<System.Windows.Controls.TextBlock>()) Log("卡片 " + t.Text);   // 一句一个话框
        return false;
    }

    // ---------------- 一个场景开几个进程 ----------------

    private static int Deliver(string dll, string work, string[] only)
    {
        var picked = Cases.Where(c => only.Length == 0 || only.Any(o => c.Name.Contains(o))).ToList();
        int bad = 0;
        var lines = new string[picked.Count];
        Parallel.For(0, picked.Count, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
        {
            var c = picked[i];
            string dir = Path.Combine(work, c.Name), log = "";
            Directory.CreateDirectory(dir);
            for (int run = 1; run <= c.Runs; run++)
            {
                var info = new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
                foreach (string a in new[] { dll, dir, $"deliver:{c.Name}:{run}", dir }) info.ArgumentList.Add(a);
                using var p = Process.Start(info);
                log += p.StandardOutput.ReadToEnd();
                p.WaitForExit();
            }
            string file = Path.Combine(dir, "events.txt");
            var events = File.Exists(file) ? File.ReadAllLines(file).ToList() : new List<string>();
            bool ok = log.Length == 0 && c.Ok(events);
            if (!ok) Interlocked.Increment(ref bad);
            lines[i] = $"{(ok ? "通过" : "不对")}  {c.Name}：气泡 {Bubbles(events)} 次，卡片 {Cards(events)} 条（应该：{c.Want}）\n" + string.Concat(events.Select(e => "    " + e + "\n")) + log;
        });
        foreach (string l in lines) Console.Write(l);
        return bad == 0 ? 0 : 1;
    }
}
