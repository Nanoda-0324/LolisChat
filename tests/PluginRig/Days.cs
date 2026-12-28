using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using LinePutScript;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;
using VPetActivity = VPet_Simulator.Windows.Interface.PetActivity;
using PetMain = VPet_Simulator.Core.Main;

/// <summary>
/// 快几十倍过完一天：真插件、真的 VPet 主控件、VPet 自带的和动作包里的全部动画（照原来的长短缩小），主人照剧本来、走、说话、摸她。
/// 过完数一数她做了多少动作、哪来的、哪几个小时最密，写成一份表。设置全是默认的，模型是假的，不花钱。
///   DAY=剧本文件（一行一件事：时刻 Tab 做什么 Tab 内容 Tab 她的回答，写法见 days.sh）  DATE=哪天  FAST=快几倍  VPET=VPet 的文件夹  PACK=动作包  SMALL=小图放哪  OUTFILE=表写到哪
/// </summary>
internal static partial class Program
{
    private static string Env(string name, string otherwise = null) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : otherwise ?? throw new ArgumentException("要设 " + name);
    private sealed record Deed(DateTime At, string What, string Text, string Reply);
    private static List<Deed> _day;
    private static readonly List<(DateTime at, string name, GraphInfo.GraphType type)> _shows = new List<(DateTime, string, GraphInfo.GraphType)>();
    private static DateTime? _handsOff;   // 他几时离开的、停手的
    private static bool _gone;
    private static Exception _trouble;
    private static void Trouble(Exception __exception) => _trouble ??= __exception;   // VPet 的定时器自己不吭声

    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint ms);

    private static void BeforeDay()
    {
        timeBeginPeriod(1);
        System.Diagnostics.Process.GetCurrentProcess().PriorityClass = System.Diagnostics.ProcessPriorityClass.BelowNormal;   // 一跑二十分钟：别抢他正用着的
        _alsoSet = _ => { };   // 设置全照默认：她会自己找活、出委托、嘀咕
        var date = DateTime.ParseExact(Env("DATE", "2026-12-28"), "yyyy-MM-dd", CultureInfo.InvariantCulture);
        _day = File.ReadAllLines(Env("DAY")).Select(l => l.Split('\t')).Where(c => c.Length >= 2 && Regex.IsMatch(c[0].Trim(), @"^\d+:\d\d(:\d\d)?$"))
            .Select(c => { var t = c[0].Trim().Split(':'); return new Deed(date.AddMinutes(int.Parse(t[0]) * 60 + int.Parse(t[1])).AddSeconds(t.Length > 2 ? int.Parse(t[2]) : 0), c[1].Trim(), c.ElementAtOrDefault(2)?.Trim() ?? "", c.ElementAtOrDefault(3)?.Trim() ?? ""); }).ToList();
        if (_day.Count == 0) throw new ArgumentException("剧本里一件事都没读到");
        var own = _day.Where(d => d.Reply.StartsWith('[')).Select(d => d.Reply).ToArray();
        _writes = asked => own.Length == 0 ? null : own[Random.Shared.Next(own.Length)];   // 她自己开口的那些：从剧本里借一句，动作的比例差不多
        SpeedUp(int.Parse(Env("FAST", "40")));
        new HarmonyLib.Harmony("lolischat.rig.days").Patch(typeof(PetMain).GetMethod("EventTimer_Elapsed"), finalizer: new HarmonyLib.HarmonyMethod(typeof(Program).GetMethod(nameof(Trouble), Any)));
        _skew = _day[0].At.AddMinutes(-double.Parse(Env("LEAD", "3"), CultureInfo.InvariantCulture)) - Fixed - _run.Elapsed * _fast;
    }

    /// <summary>装齐了的 VPet：自带的形象和动作包。</summary>
    private static PetMain WholePet(GameCore core)
    {
        string vpet = Path.Combine(Env("VPET"), "mod", "0000_core", "pet"), small = Path.GetFullPath(Env("SMALL"));   // VPet 拿路径当字比：斜杠要是一种
        GraphCore.CachePath = Filming ? Directory.CreateDirectory(Env("FILMCACHE")).FullName : Folder("cache");   // 拍片用原大的图，合成一次要几分钟，留着下回用
        var loader = new PetLoader(new LpsDocument(File.ReadAllText(Path.Combine(vpet, "vup.lps"))), new DirectoryInfo(small));
        loader.path.Clear();
        loader.path.Add(Filming ? new DirectoryInfo(Path.Combine(vpet, "vup")).FullName : Small(Path.Combine(vpet, "vup"), Path.Combine(small, "自带")));
        loader.path.Add(Filming ? Path.GetFullPath(Path.Combine(Env("PACK"), "pet", "vup")) : Small(Path.Combine(Env("PACK"), "pet", "vup"), Path.Combine(small, "动作包")));
        _saved = new GameSave_v2(Filming ? "Lolis" : "小测");
        _saved.GameSave.Likability = 80; _saved.GameSave.Money = 500;
        core.Save = _saved.GameSave;
        var main = Open(core, loader, Filming ? int.Parse(Env("FILMSIZE", "1000")) : 100, alive: true);
        main.GraphDisplayHandler += g => { if (g.Animat is GraphInfo.AnimatType.A_Start or GraphInfo.AnimatType.Single) lock (_shows) _shows.Add((DateTime.Now, g.Name, g.Type)); };
        return main;
    }

    /// <summary>VPet 设置里的默认：数值会动，隔一阵自己动一动。</summary>
    public class Living : Quiet
    {
        protected override object Invoke(MethodInfo m, object[] args) => m.Name switch { "get_EnableFunction" => true, "get_InteractionCycle" => 200, "get_PressLength" => 500, "get_ZoomRatio" => 1.0, _ => base.Invoke(m, args) };
    }

    private static volatile int _unstuck;

    private static void ReadyDay(IMainWindow w)
    {
        var f = FakeWindow.Of(w);
        f.Give(nameof(IMainWindow.GameSavesData), _saved);
        f.Give("Activity", new Func<object>(() => _main.State != PetMain.WorkingState.Work ? VPetActivity.Idle : _main.NowWork.Type switch { GraphHelper.Work.WorkType.Work => VPetActivity.Work, GraphHelper.Work.WorkType.Study => VPetActivity.Study, _ => VPetActivity.Play }));
        f.Give("Buff", _buff = new VPet_Simulator.Windows.Interface.Buff(w));
        f.Give("ScheduleTask", _plan = new ScheduleTask(w));
    }

    private static async Task Days(object mod)
    {
        var scene = T("LolisChat.Plugin.SceneModule");
        var began = _run.Elapsed;
        var hands = new System.Threading.Timer(_ => _idle = _handsOff is not DateTime off ? 1 : _gone ? (DateTime.Now - off).TotalSeconds : (DateTime.Now - off).TotalSeconds % 240, null, 0, 1000);
        // 真机上她饿了渴了会自己去买；这边没有店，低到四成就当她自己吃了一顿
        var meals = new System.Threading.Timer(_ => { var s = _main.Core.Save; if (s.StrengthFood < s.StrengthMax * 0.4) s.StrengthChangeFood(45); if (s.StrengthDrink < s.StrengthMax * 0.4) s.StrengthChangeDrink(45); }, null, 60_000, 60_000);
        // 收工和那一圈动画正好同时到头的话，VPet 会接着转下一圈，再也停不下来。真机上一圈一两秒，几乎撞不上；加速以后一圈只有几十毫秒，常撞上
        var works = _main.Core.Graph.GraphConfig.Works.Select(w => w.Graph).ToHashSet();
        bool stuck = false;
        var unstick = new System.Threading.Timer(_ =>
        {
            bool again = _main.State == PetMain.WorkingState.Nomal && _main.DisplayType.Animat == GraphInfo.AnimatType.B_Loop && works.Contains(_main.DisplayType.Name);
            if (again && stuck) { _unstuck++; _main.DisplayToNomal(); }
            stuck = again;
        }, null, 20_000, 20_000);
        void Here(bool busy) { _gone = false; _handsOff = busy ? null : DateTime.Now; _idle = 1; }
        _gone = true; _handsOff = DateTime.Now.AddHours(-8);
        if (Filming) { await Task.Delay(4000); var late = DateTime.Now.AddSeconds(1) - _day[0].At; _day = _day.Select(d => d with { At = d.At + late }).ToList(); }   // 动画载完、动作认全了才开拍
        using var film = Filming ? Roll() : null;
        foreach (var d in _day)
        {
            while (DateTime.Now < d.At) Real(8);
            switch (d.What)
            {
                case "来": case "忙": Here(true); break;
                case "闲": Here(false); break;
                case "走": _gone = true; _handsOff = DateTime.Now; break;
                case "全屏": _full = true; break;
                case "窗口": _full = false; Here(true); break;
                case "放歌": scene.GetField("LastSong", Any).SetValue(null, d.Text); break;
                case "停歌": scene.GetField("LastSong", Any).SetValue(null, null); break;
                case "摸头": _ = Ui(() => _main.DisplayTouchHead()); break;
                case "摸身体": _ = Ui(() => _main.DisplayTouchBody()); break;
                case "拎": _ = Task.Run(() => LolisEventsProxy.Touch(Get(mod, "Pet"), "raised")); break;
                case "喂": await Ui(() => Feed(mod, d.Text)); break;
                case "调试": Console.WriteLine($"      调试 {d.Text}：" + await (Task<string>)Call(Get(Get(mod, "Kernel"), "Console"), "RunAsync", d.Text)); break;
                case "说": lock (_script) _script.Enqueue(d.Reply); Call(Get(mod, "TalkBox"), "Responded", d.Text); break;
                default: Console.WriteLine($"剧本里有不认识的：{d.What}"); break;
            }
        }
        var end = _day[^1].At.AddMinutes(double.Parse(Env("TAIL", "20"), CultureInfo.InvariantCulture));
        while (DateTime.Now < end) Real(8);
        hands.Dispose(); meals.Dispose(); unstick.Dispose();
        double real = (_run.Elapsed - began).TotalMinutes;
        if (_trouble is Exception ex) Console.WriteLine("VPet 那一拍出错了：" + ex);
        if (Filming) return;
        string table = Tally(real);
        File.WriteAllText(Env("OUTFILE", Path.Combine(_root, "数出来.md")), table);
        Console.WriteLine(table);
        lock (_opens) File.WriteAllLines(Path.ChangeExtension(Env("OUTFILE", Path.Combine(_root, "数出来.md")), ".说的话.txt"), _opens.Zip(_opened, (text, at) => $"{at:MM-dd HH:mm:ss}  {text}"));
    }

    private static void Feed(object mod, string what)
    {
        var food = what switch
        {
            "喝的" => new Food { Name = "虚构的汽水", Type = Food.FoodType.Drink, StrengthDrink = 40, Feeling = 3 },
            "礼物" => new Food { Name = "虚构的发卡", Type = Food.FoodType.Gift, Feeling = 20 },
            _ => new Food { Name = "虚构的蛋糕", Type = Food.FoodType.Meal, StrengthFood = 45, StrengthDrink = 5, Feeling = 5 },
        };
        _main.Core.Save.EatFood(food);
        FakeWindow.Of(((MainPlugin)mod).MW).TookItem?.Invoke(food, 1, "betterbuy");
    }

    /// <summary>她做动作的那些日志各算哪一样。</summary>
    private static readonly (string kind, string pattern)[] Kinds =
    {
        ("闲着时自己做", "身体语言：(闲着|VPet 要做闲时动作).*做了个「(?<a>.+?)」"), ("干活时歇一下", "身体语言：干活歇一下.*做了个「(?<a>.+?)」"),
        ("碰她、送她礼物", "身体语言：(被|收到|吃完).*做了「(?<a>.+?)」"), ("说话带的", "动作：(说着话)?做了「(?<a>.+?)」"), ("听见他说话当场", "听见他说话.*做了「(?<a>.+?)」"),
        ("想到一半", "想到一半做了「(?<a>.+?)」"), ("有事时", "有事时的动作：.*做了「(?<a>.+?)」"),
    };

    private static string Tally(double real)
    {
        var lines = ReadShared(Path.Combine(_root, "data", "logs", "log.txt")).Split('\n').Select(l => Regex.Match(l, @"^\[(?<t>[\d\- :]{19})\] (?<x>.*)")).Where(m => m.Success)
            .Select(m => (at: DateTime.ParseExact(m.Groups["t"].Value, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), text: m.Groups["x"].Value)).ToList();
        var acts = lines.SelectMany(l => Kinds.Select(k => (l.at, k.kind, m: Regex.Match(l.text, k.pattern))).Where(x => x.m.Success).Take(1)).Select(x => (x.at, x.kind, act: x.m.Groups["a"].Value)).OrderBy(x => x.at).ToList();
        // 他看得见的时候：来了、没走、没在全屏
        var seen = new List<(DateTime from, DateTime to)>(); DateTime? since = null;
        foreach (var d in _day)
        {
            if (d.What is "来" or "窗口") since ??= d.At;
            if (d.What is "走" or "全屏" && since is DateTime s) { seen.Add((s, d.At)); since = null; }
        }
        if (since is DateTime left) seen.Add((left, _day[^1].At));
        double hours = seen.Sum(x => (x.to - x.from).TotalHours);
        bool Seen(DateTime t) => seen.Any(x => t >= x.from && t <= x.to);
        List<(DateTime at, string name, GraphInfo.GraphType type)> shows; lock (_shows) shows = _shows.ToList();
        var own = Directory.GetDirectories(Path.Combine(Env("SMALL"), "动作包"), "*", SearchOption.AllDirectories).Select(d => Path.GetFileName(d).ToLowerInvariant()).ToHashSet();
        var gaps = acts.Zip(acts.Skip(1), (a, b) => (b.at - a.at).TotalMinutes).Where(g => g < 180).OrderBy(g => g).ToList();
        string Top(IEnumerable<string> names, int n) => string.Join("、", names.GroupBy(x => x).OrderByDescending(g => g.Count()).Take(n).Select(g => $"{g.Key} {g.Count()}"));
        int Lines(string word) => lines.Count(l => l.text.Contains(word));
        var b = new System.Text.StringBuilder();
        b.AppendLine($"## {Path.GetFileNameWithoutExtension(Env("DAY"))}（{_day[0].At:MM-dd HH:mm} 到 {_day[^1].At:MM-dd HH:mm}，快 {_fast} 倍，真跑了 {real:0.#} 分钟）");
        b.AppendLine($"- 他看得见她：{hours:0.#} 小时；跟她说话 {_day.Count(d => d.What == "说")} 句，摸、拎、喂 {_day.Count(d => d.What is "摸头" or "摸身体" or "拎" or "喂")} 次");
        b.AppendLine($"- 做动作：{acts.Count} 次，他看得见的时候 {acts.Count(a => Seen(a.at))} 次，平均每小时 {acts.Count(a => Seen(a.at)) / Math.Max(0.1, hours):0.#} 次；一共 {acts.Select(a => a.act).Distinct().Count()} 种");
        foreach (var g in Kinds.Select(k => (k.kind, all: acts.Where(a => a.kind == k.kind).Select(a => a.act).ToList()))) b.AppendLine($"  - {g.kind}：{g.all.Count} 次" + (g.all.Count > 0 ? $"（{Top(g.all, 12)}）" : ""));
        if (gaps.Count > 0) b.AppendLine($"- 两次动作之间：最短 {gaps[0]:0.#} 分钟，一半在 {gaps[gaps.Count / 2]:0.#} 分钟以内，最长 {gaps[^1]:0} 分钟");
        b.AppendLine("- 每小时几次：" + string.Join("  ", acts.GroupBy(a => new DateTime(a.at.Year, a.at.Month, a.at.Day, a.at.Hour, 0, 0)).OrderBy(g => g.Key).Select(g => $"{g.Key:HH}点 {g.Count()}")));
        b.AppendLine($"- 屏幕上真的换过的动画：动作包里的 {shows.Count(s => own.Contains(s.name.ToLowerInvariant()))} 次（{Top(shows.Where(s => own.Contains(s.name.ToLowerInvariant())).Select(s => s.name), 15)}）；VPet 自带的闲时动作 {shows.Count(s => s.type == GraphInfo.GraphType.Idel && !own.Contains(s.name.ToLowerInvariant()))} 次（{Top(shows.Where(s => s.type == GraphInfo.GraphType.Idel && !own.Contains(s.name.ToLowerInvariant())).Select(s => s.name), 15)}）；走动、坐下 {shows.Count(s => s.type is GraphInfo.GraphType.Move or GraphInfo.GraphType.StateONE)} 次");
        b.AppendLine($"- 她自己开口 {Lines("主动搭话：她说了")} 次，嘀咕 {Lines("自言自语：")} 次，出委托 {Lines("小委托：出题")} 次，自己找活 {Lines("自理：自己去")} 次");
        var moods = lines.Select(l => (l.at, m: Regex.Match(l.text, @"^开口欲：.*；心气 (\d+)"))).Where(x => x.m.Success).Select(x => (x.at, value: int.Parse(x.m.Groups[1].Value))).ToList();
        if (moods.Count > 0) b.AppendLine($"- 心气：最低 {moods.Min(m => m.value)}，中间 {moods.OrderBy(m => m.value).ElementAt(moods.Count / 2).value}，最高 {moods.Max(m => m.value)}（" + string.Join("，", moods.Where((_, i) => i % Math.Max(1, moods.Count / 16) == 0).Select(m => $"{m.at:HH:mm} {m.value}")) + "）");
        var bad = lines.Where(l => Regex.IsMatch(l.text, "出错|异常|没画出来|没播成|没接上")).Take(5).ToList();
        if (_unstuck > 0) b.AppendLine($"- 收工时动画没停下来、帮它回到站着：{_unstuck} 次（只有加速才常见）");
        b.AppendLine("- 日志里的报错：" + (bad.Count == 0 ? "没有" : string.Join("｜", bad.Select(l => l.text))));
        return b.ToString();
    }
}
