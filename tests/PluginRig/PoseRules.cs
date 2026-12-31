using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;
using PetMain = VPet_Simulator.Core.Main;

/// <summary>
/// 姿势台架的「规矩」：设置「动作」页上的每一条，都照真的触发走几遍——摸她、送礼、喂她、放歌、睡下、闲着、他说了什么、出了什么事——看她做的是不是这一条里写的那几样。
///   规矩1 摸头  规矩2 摸身体  规矩0 心气低时摸她  规矩3 礼物、喂食  规矩9 跳舞、睡前
///   规矩4、8 闲着时  规矩7 干活歇一下、心气低时闲着  规矩5 听他说话  规矩6 有事时
/// 「规矩」用小色块，快；「真规矩」拿真的动作包（PACK）加 VPet 自带的动画，时间长短都是真的。
/// </summary>
internal static partial class Program
{
    private static bool RulesPart => Part?.Contains("规矩") == true;
    private static int RulesShare => Part[^1] - '0';

    /// <summary>真规矩：VPet 自带的动画里用得上的几类。图很多，拼好的大图留在外面的文件夹里，下回不用再拼。</summary>
    private static readonly string[] CoreParts = { "Default", "Touch_Head", "Touch_Body", "Gift", "Eat", "Drink", "Music", "Sleep", "IDEL", "Switch", @"State\StateONE", "Say", "Think", "Pinch" };
    private static string CoreArt => Path.Combine(Environment.GetEnvironmentVariable("VPET") ?? "C:/Alot/Steam/steamapps/common/VPet", "mod", "0000_core", "pet", "vup").Replace('/', '\\');

    private static IEnumerable<object> Actions() => ((IEnumerable)T("LolisChat.Core.MoodActions").GetField("All", BindingFlags.Public | BindingFlags.Static).GetValue(null)).Cast<object>();
    private static string GraphOf(string tag) => ((string[])Get(Actions().First(a => (string)Get(a, "Tag") == tag), "Graphs"))[0];

    /// <summary>每个动作都做一份小色块；吃东西、拆礼物的带「手里的东西什么时候收起来」。</summary>
    private static void RuleClips(string pet)
    {
        string[] sad = { "pout", "hug", "surprised", "clap", "shrug", "speechless", "peek", "meow", "aside", "yawning", "letdown", "switch_hunger", "switch_thirsty", "meowlook", "squat", "puff", "tennis" };
        foreach (var a in Actions())
        {
            string g = ((string[])Get(a, "Graphs"))[0];
            if (g is "music" or "think" or "talkwhisper") continue;
            string root = (bool)Get(a, "Packed") ? Path.Combine(Pack, "pet", "vup") : pet, folder = g.StartsWith("switch_") ? @"Switch\" + g[7..] : ((bool)Get(a, "Packed") ? @"Common\" : @"IDEL\") + g;
            foreach (string mode in (bool)Get(a, "LowOnly") ? new[] { "PoorCondition" } : sad.Contains(g) ? new[] { "Nomal", "Happy", "PoorCondition" } : new[] { "Nomal", "Happy" }) Clip(root, Path.Combine(folder, mode), 6, 100);
        }
        foreach (string food in new[] { "gift", "eat", "drink" })
            foreach (string mode in new[] { "Nomal", "Happy" })
            {
                foreach (string lay in new[] { "back_lay", "front_lay" }) Clip(pet, Path.Combine(food, mode, lay), 12, 100);
                File.WriteAllText(Path.Combine(pet, food, mode, "info.lps"), string.Join("\n", new[] { "back_lay", "front_lay" }.Select(l => $"PNGAnimation#{food}_{l}:|path#{l}:|mode#{mode}:|graph#Common:|"))
                    + $"\nFoodAnimation#{food}:|mode#{mode}:|a0#200:|a1#500,197,175,87:|a2#500:|front_lay#{food}_front_lay:|back_lay#{food}_back_lay:|\n");
            }
        foreach (string part in new[] { "A", "B", "C" }) Clip(pet, $@"Touch_Body\{part}_Nomal");
        foreach (string mode in new[] { "Nomal", "Happy" }) { for (int i = 1; i <= 2; i++) Clip(pet, $@"Music\B\{mode}_{i}", 6, 100); Clip(pet, $@"Music\Single\{mode}", 5, 100); Clip(pet, $@"Music\C\{mode}"); }
    }

    private static async Task Rules(object mod, Func<Task> stand, Action<bool, string, string> ok)
    {
        object speech = Get(mod, "Speech"), body = Get(Get(Get(mod, "Settings"), "Body"), "Value"), morale = Get(mod, "Morale"), low = Get(Get(mod, "ProactiveConfig"), "Morale");
        var fake = FakeWindow.Of(((MainPlugin)mod).MW);
        var book = ((IEnumerable)T("LolisChat.Features.Companion.ActBook").GetField("All").GetValue(null)).Cast<object>().ToList();
        var native = new Dictionary<string, string> { ["摸头"] = "touch_head", ["收到礼物"] = "gift", ["喂她"] = "eat" };
        string[] Acts(string group, string name) => ((string[])Get(book.First(o => (string)Get(o, "Group") == group && (string)Get(o, "Name") == name), "Acts"));
        HashSet<string> Allowed(string group, string name) => Acts(group, name).SelectMany(t => t == "原生" ? new[] { native.TryGetValue(name, out var n) ? n : name == "摸身体" ? "touch_body" : "原生" } : new[] { GraphOf(t), GraphOf(t) + "reach", GraphOf(t) + "stay" }).ToHashSet(StringComparer.OrdinalIgnoreCase);
        void Look(IGameSave.ModeType mode) => _main.Core.Save.Mode = mode;
        void Value(double v) => Set(morale, "Value", v);
        bool Home() => _main.DisplayType.Type == GraphInfo.GraphType.Default;
        // 做完站好了。刚站好还得再等等看：起手被她原来那段顶掉的，隔一小会儿会再播一次（ActStart），那也算这一下里的
        async Task<bool> Settled(double seconds)
        {
            for (int i = 0; i < 3; i++) { if (!await Soon(Home, seconds)) return false; await Task.Delay(400); if (await Ui(Home)) return true; }
            return false;
        }
        void Forget()
        {
            GetField(speech, "_recentActions").GetType().GetMethod("Clear").Invoke(GetField(speech, "_recentActions"), null);
            object own = ((IEnumerable)GetField(mod, "_started")).Cast<object>().First(m => m.GetType().Name == "BodyLanguageModule");
            ((IDictionary)GetField(own, "_did")).Clear();
        }
        // 从这会儿起，头一段不是站着的动画叫什么
        async Task<string> Starts(double seconds = 3) { string name = null; await Soon(() => (name = Home() ? null : _main.DisplayType.Type == GraphInfo.GraphType.Touch_Body ? "touch_body" : _main.DisplayType.Name) != null, seconds); return name ?? "（没动）"; }
        string Tally(IEnumerable<string> names) => string.Join("、", names.GroupBy(n => n).OrderByDescending(g => g.Count()).Select(g => g.Key + (g.Count() > 1 ? "×" + g.Count() : "")));
        Set(body, "IdleActions", false);

        // ---- 摸她 ----
        async Task Pats(string rule, bool head, int times, string when)
        {
            int felt = 0; Action count = () => Interlocked.Increment(ref felt);
            if (head) _main.Event_TouchHead += count; else _main.Event_TouchBody += count;
            var did = new List<string>(); bool settles = true;
            var may = Allowed("碰她", rule);
            await stand();
            for (int i = 0; i < times; i++)
            {
                await Task.Run(() => (head ? _main.DisplayTouchHead : _main.DisplayTouchBody)());
                string name = await Starts(); did.Add(name);
                if (name.EndsWith("reach")) { await Task.Delay(700); await stand(); } else settles &= await Settled(9);   // 等着他来接的：看一眼就收，刚起手不能收（会再播一次）
                await Task.Delay(120);
            }
            if (head) _main.Event_TouchHead -= count; else _main.Event_TouchBody -= count;
            int could = await Ui(() => Acts("碰她", rule).Count(t => t == "原生" || (bool)Call(speech, "CanStart", t)));
            ok(did.All(may.Contains) && did.Distinct().Count() >= Math.Min(could, Math.Min(4, times - 2)) && settles && felt == times, $"{rule}，{when}：{Tally(did)}", $"做了 {Tally(did)}；做得出 {could} 样；VPet 算了 {felt}/{times} 下；都自己站好 {settles}；{Played()}");
        }

        async Task Stroke()
        {
            int felt = 0; Action count = () => Interlocked.Increment(ref felt);
            _main.Event_TouchHead += count; await stand();
            var clock = Stopwatch.StartNew(); int waves = 0;
            while (clock.Elapsed.TotalSeconds < 6) { await Task.Run(() => _main.DisplayTouchHead()); waves++; await Task.Delay(250); }
            _main.Event_TouchHead -= count;
            await Soon(Home, 9);
            var runs = Played().Split(' ').Select(p => p.TrimEnd('+').Split('.')[0]).Where(p => p != "Default").Aggregate(new List<string>(), (l, p) => { if (l.LastOrDefault() != p) l.Add(p); return l; });
            ok(runs.All(Allowed("碰她", "摸头").Contains) && felt == runs.Count && felt < waves, $"一直摸着头不松手：一个做完再接下一个，{string.Join("、", runs)}", $"{waves} 下，算了 {felt} 次，{Played()}");
        }

        // 正放着 VPet 那一段时接着摸：一直转下去，不半路换成我们的
        async Task Keeps()
        {
            bool InStock() => _main.DisplayType.Type == GraphInfo.GraphType.Touch_Body;
            object usual = GetOrNull(body, "Rules"), o = book.First(b => (string)Get(b, "Name") == "摸身体");
            Set(body, "Rules", Call(Activator.CreateInstance(T("LolisChat.Features.Companion.ActRules"), new object[] { null }), "With", o, true, new[] { "原生" }, null));
            await stand(); await Task.Run(() => _main.DisplayTouchBody()); await Soon(InStock);
            Set(body, "Rules", usual);   // 改回来：接着摸时，要换就会换成我们的
            lock (_played) _played.Clear(); bool stay = InStock();
            for (int i = 0; i < 12; i++) { await Task.Run(() => _main.DisplayTouchBody()); await Task.Delay(150); stay &= InStock(); }
            ok(stay, "正放着 VPet 的摸身体，接着摸：不半路换掉", Played());
            ok(await Soon(Home, 12), "…停手就收尾站好", Played());
        }

        // ---- 她手里拿着东西的 ----
        // VPet 主窗口里的写法：她正吃着就不放第二遍；放完、或者被提前收尾，都来叫一次
        int ended = 0;
        void Hand(string graph) => _main.Display(graph, (ImageSource)null, (Action)(() => { Interlocked.Increment(ref ended); _main.DisplayToNomal(); }));
        Food Thing(Food.FoodType type) => new Food { Name = "虚构的东西", Type = type };
        async Task Gifts(int times, string when)
        {
            var show = T("LolisChat.Plugin.FoodShow");
            int seen = await Ui(() => (int)show.GetMethod("Seen").Invoke(null, new object[] { (FoodAnimation)_main.Core.Graph.FindGraph("gift", GraphInfo.AnimatType.Single, _main.Core.Save.Mode) }));
            var did = new List<string>(); bool right = true; string odd = "";
            for (int i = 0; i < times; i++)
            {
                await stand(); ended = 0; var gift = Thing(Food.FoodType.Gift);
                if (i % 2 == 0) { fake.TookItem(gift, 1, "betterbuy"); await Ui(() => Hand("gift")); } else { await Ui(() => Hand("gift")); fake.TookItem(gift, 1, "betterbuy"); }
                var clock = Stopwatch.StartNew(); await Soon(() => _main.DisplayType.Name == "gift");
                await Soon(() => _main.DisplayType.Name != "gift", 9); double at = clock.Elapsed.TotalMilliseconds;
                string name = Home() ? "gift" : _main.DisplayType.Name; did.Add(name);
                bool fine = at > seen - 120 && ended == 1 && (name == "gift" || at < seen + 700);
                if (!fine) odd += $"{name} 在 {at:0} 毫秒换的，收尾 {ended} 次；";
                right &= fine;
                if (name.EndsWith("reach")) { await Task.Delay(700); await stand(); } else await Settled(9);
            }
            ok(right && did.All(Allowed("碰她", "收到礼物").Contains) && did.Distinct().Count() >= 3, $"收到礼物，{when}：看清了（{seen / 1000.0:0.0} 秒）才换，{Tally(did)}", odd + Tally(did) + "；" + Played());
        }
        async Task Meals()
        {
            foreach (var (graph, type) in new[] { ("eat", Food.FoodType.Meal), ("drink", Food.FoodType.Drink), ("eat", Food.FoodType.Snack) })
            {
                int whole = await Ui(() => ((FoodAnimation)_main.Core.Graph.FindGraph(graph, GraphInfo.AnimatType.Single, _main.Core.Save.Mode)).Animations.Sum(a => a.Time));
                int felt = 0; Action count = () => Interlocked.Increment(ref felt); _main.Event_TouchHead += count;
                await stand(); ended = 0; fake.TookItem(Thing(type), 1, "betterbuy"); await Ui(() => Hand(graph));
                var clock = Stopwatch.StartNew(); await Task.Delay(300);
                await Task.Run(() => _main.DisplayTouchHead()); await Task.Run(() => Call(mod, "Say", "唔，好吃。")); await Command(mod, "有事时 干完活");
                await Soon(() => _main.DisplayType.Name != graph, 9); double took = clock.Elapsed.TotalMilliseconds; _main.Event_TouchHead -= count;
                ok(Math.Abs(took - whole) < 500 && ended == 1 && felt == 1, $"{(type == Food.FoodType.Drink ? "喝" : type == Food.FoodType.Snack ? "吃零食" : "吃饭")}：从头看到尾（{whole / 1000.0:0.0} 秒），中途摸她、说话、有事都不打断", $"放了 {took:0} 毫秒，收尾 {ended} 次，摸到 {felt} 下；{Played()}");
                await Ui(() => _main.MsgBar.ForceClose()); await stand(); lock (_played) _played.Clear(); await Task.Delay(1500);
                ok(!Played().Split(' ').Any(p => p.Length > 0 && !p.StartsWith("Default")), "…吃完站着，不多做什么", Played());
            }
            var again = T("LolisChat.Plugin.FoodShow").GetMethod("Again", BindingFlags.NonPublic | BindingFlags.Static);
            var args = new object[] { ((MainPlugin)mod).MW, false };
            await stand(); await Ui(() => again.Invoke(null, args)); bool healed = (bool)args[1];
            await Ui(() => Hand("eat")); args[1] = false; await Ui(() => again.Invoke(null, args));
            ok(healed && !(bool)args[1], "上一口被打断过：下一口照样有动画；正吃着时不重来", $"{healed}、{args[1]}");
            await Soon(Home, 9);
        }

        // ---- 跟着音乐跳：全是 VPet 的，我们不往它的舞步里加，她自己起意的也不打断 ----
        async Task Dance()
        {
            Look(IGameSave.ModeType.Nomal); await stand();
            var steps = await Ui(() => _main.Core.Graph.GraphsList["music"].Values.SelectMany(l => l).ToList());
            await Task.Run(() => _main.Display("music", GraphInfo.AnimatType.B_Loop, _main.DisplayBLoopingForce));
            bool dancing = await Soon(() => _main.DisplayType.Name == "music"), rested = await Ui(() => (bool)Call(speech, "TryAct", "点头", false, true, false));
            ok(steps.Count > 0 && steps.All(g => g.GetType().Assembly == typeof(PNGAnimation).Assembly && g.GraphInfo.Name == "music") && dancing && !rested && _main.DisplayType.Name == "music", $"跳舞：{steps.Count} 段都是 VPet 的，她自己起意的动作不来打断", Played());
            await stand();
        }

        // ---- 睡觉前 ----
        async Task Bed()
        {
            bool Asleep() => _main.State == PetMain.WorkingState.Sleep && _main.DisplayType is { Type: GraphInfo.GraphType.Sleep, Animat: GraphInfo.AnimatType.B_Loop };
            async Task Up() { await Ui(() => { _main.State = PetMain.WorkingState.Nomal; _main.DisplayToNomal(); }); await stand(); }
            string[] sleepy = { GraphOf("打哈欠") };
            Task<bool> Sleepy() => Soon(() => sleepy.Contains(_main.DisplayType.Name), 1);
            var seen = new HashSet<string>(); string wrong = "";
            Look(IGameSave.ModeType.Nomal);
            for (int i = 0; i < 3; i++)
            {
                await stand(); await Task.Delay(300); await stand();   // 刚叫起来，躺着那段的下一轮可能正好又冒出来
                await Ui(() => _main.DisplaySleep(true));
                bool first = await Sleepy() && _main.State == PetMain.WorkingState.Sleep; string did = _main.DisplayType.Name; seen.Add(did);
                if (!first || !await Soon(Asleep, 9) || !System.Text.RegularExpressions.Regex.IsMatch(Played(), did + @"\S* sleep\.A\S* sleep\.B")) wrong += _main.State + "；" + Played() + "。";
                await Up();
            }
            ok(wrong == "" && seen.SetEquals(sleepy), "叫她睡觉：先打个哈欠再躺下，这几秒已经算睡着", string.Join("、", seen) + "；" + wrong);
            await Ui(() => _main.DisplaySleep(true)); await Sleepy(); int felt = 0; Action count = () => felt++; _main.Event_TouchHead += count;
            await Task.Run(() => _main.DisplayTouchHead()); _main.Event_TouchHead -= count;
            ok(felt == 1 && await Soon(Asleep, 9) && !Played().Contains("touch") && !Played().Contains("Default"), "犯着困时摸她：算一下，照样躺下", Played());
            await Up(); await Ui(() => _main.DisplaySleep(true)); await Sleepy(); await Ui(() => _main.DisplayToNomal());
            ok(await Soon(Asleep, 4), "做到一半被打断（拎起来又放下）：直接接着睡，不再做", Played());
            lock (_played) _played.Clear(); await Ui(() => _main.DisplayToNomal()); await Task.Delay(800);
            ok(!sleepy.Any(Played().Contains) && _main.State == PetMain.WorkingState.Sleep, "睡着后 VPet 让她接着睡：不起来做", Played());
            // 睡着时摸她：睁一下眼接着睡，不起身；一直摸着也只睁一回，关掉这一条就不睁
            int peeks() => System.Text.RegularExpressions.Regex.Matches(Played(), "sleeppeek").Count;
            async Task<bool> Pat() { lock (_played) _played.Clear(); await Task.Run(() => _main.DisplayTouchHead()); return await Soon(() => peeks() > 0, 1); }
            await Soon(Asleep, 4); felt = 0; _main.Event_TouchHead += count;
            bool peeked = await Pat(); bool back = await Soon(Asleep, 6); string after = Played();
            _main.Event_TouchHead -= count;
            ok(peeked && back && felt == 1 && !after.Contains("Default") && !after.Contains("touch"), "睡着时摸她：睁一下眼、接着睡，没起身，照样算摸到", after);
            ok(!await Pat() && _main.State == PetMain.WorkingState.Sleep, "…接着摸：不再睁", Played());
            Forward(90); await Soon(Asleep, 3);
            ok(await Pat() && await Soon(Asleep, 6), "…过一分多钟再摸，又睁一下", Played());
            Forward(90); Set(body, "Off", new List<string> { "睡着睁眼" }); await Ui(() => Call(Get(mod, "Speech"), "RefreshActions"));
            ok(!await Pat(), "…动作库里关了「睡着睁眼」：不睁", Played());
            Set(body, "Off", new List<string>()); await Ui(() => Call(Get(mod, "Speech"), "RefreshActions"));
            await Up(); Set(body, "IdleActions", false); await stand();
            Set(body, "IdleActions", false); await Ui(() => _main.DisplaySleep(true));
            ok(await Soon(Asleep, 4) && !sleepy.Any(Played().Contains), "关了「闲着时」：直接躺下", Played());
            await Up(); Set(body, "IdleActions", true);
        }

        // 真的动画，一格格盯着屏幕上那张图：犯着困就躺下，中间没有睁眼站好的那几格，也没有空一下
        async Task NoGap(IGameSave.ModeType mode, params int[] tails)
        {
            bool asleep() => _main.State == PetMain.WorkingState.Sleep && _main.DisplayType is { Type: GraphInfo.GraphType.Sleep, Animat: GraphInfo.AnimatType.B_Loop };
            async Task up() { await Ui(() => { _main.State = PetMain.WorkingState.Nomal; _main.DisplayToNomal(); }); await stand(); }
            string[] sleepy = { GraphOf("打哈欠") };
            Set(body, "IdleActions", true); Set(body, "IdleMinutes", 120.0);
            foreach (bool night in new[] { false, true })
            {
                var done = new HashSet<string>();
                for (int i = 0; i < 10 && done.Count < sleepy.Length; i++)
                {
                    Look(mode); await stand();
                    if (night) { var now = (DateTime)Get(mod, "Now"); Forward((now.Date.AddDays(now.Hour >= 22 ? 1 : 0).AddHours(22).AddMinutes(59).AddSeconds(58) - now).TotalSeconds); }
                    else await Ui(() => _main.DisplaySleep(true));
                    if (!await Soon(() => sleepy.Contains(_main.DisplayType.Name), night ? 12 : 1)) { ok(false, $"{mode}：到点先说一句、犯困", Played()); break; }
                    string did = _main.DisplayType.Name; var strip = new List<string>(); int frames = 0;
                    for (var clock = Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < 10 && !asleep(); await Task.Delay(12))
                    {
                        string at = await Ui(() =>
                        {
                            var grid = _main.PetGrid.Visibility == System.Windows.Visibility.Visible ? _main.PetGrid : _main.PetGrid2;
                            if (grid.Tag is not PNGAnimation png || (grid.Child as System.Windows.Controls.Image)?.Source is not System.Windows.Media.Imaging.CroppedBitmap one) return grid.Tag is IGraph other ? other.GraphInfo.Name + "?" : "空";
                            if (png.GraphInfo.Name == did) frames = png.Animations.Count;
                            return png.GraphInfo.Name + one.SourceRect.X / one.SourceRect.Width;
                        });
                        if (strip.Count == 0 || strip[^1] != at) strip.Add(at);
                    }
                    if (!done.Add(did)) { await up(); continue; }
                    int start = strip.FindIndex(x => x.StartsWith(did)), stop = start < 0 ? 0 : int.Parse(strip.FindLast(x => x.StartsWith(did))[did.Length..]), keep = frames - tails[Array.IndexOf(sleepy, did)];
                    ok(asleep() && start >= 0 && stop < keep && stop >= keep - 3 && strip.Skip(start).All(x => x.StartsWith(did) || x.StartsWith("sleep")), $"{mode} {(night ? "晚上到点" : "叫她睡")}，{did}：播到第 {stop + 1} 格就躺下（一共 {frames} 格，后面是站好的），中间没有站着的", string.Join(" ", strip));
                    await up();
                }
            }
        }

        // ---- 闲着时 ----
        async Task Idle(string rules, double value, int hour, string style = "persona", double food = 0.9, double drink = 0.9, string scene = null, int times = 6, bool work = false)
        {
            var now = (DateTime)Get(mod, "Now"); Forward((now.Date.AddDays(1).AddHours(hour).AddMinutes(20) - now).TotalSeconds);
            Value(value); Set(low, "LowStyle", style);
            _main.Core.Save.StrengthFood = _main.Core.Save.StrengthMax * food; _main.Core.Save.StrengthDrink = _main.Core.Save.StrengthMax * drink;
            T("LolisChat.Plugin.SceneModule").GetField("LastScene", Any).SetValue(null, scene);
            // 她那边隔一会儿才看一次外面：等看见了再来
            object Seen(string what) => GetOrNull(Get(Get(Get(mod, "Kernel"), "World"), "Current"), what);
            Task<bool> Caught(bool busy) => Soon(() => Math.Abs((double)Seen("Food") - food) < 0.05 && Math.Abs((double)Seen("Drink") - drink) < 0.05 && (string)Seen("Scene") == scene && Seen("Activity").ToString() == (busy ? "Studying" : "Idle"), 10);
            await stand(); await Caught(false);
            var may = rules.Split(' ').SelectMany(r => Acts("闲着", r.Replace('/', '，'))).ToHashSet(); may.Add("原生");
            foreach (string r in rules.Split(' ')) if (GetOrNull(book.First(o => (string)Get(o, "Group") == "闲着" && (string)Get(o, "Name") == r.Replace('/', '，')), "Own") is string own) may.Add(own);   // 这一条的「VPet 原版」说的是它自带的哪一个
            var did = new List<string>(); string odd = "";
            for (int i = 0; i < times; i++)
            {
                await stand(); Forget(); Value(value); T("LolisChat.Plugin.SceneModule").GetField("LastScene", Any).SetValue(null, scene);
                if (work) { await Ui(() => { _main.NowWork = new GraphHelper.Work { Type = GraphHelper.Work.WorkType.Study, Name = "虚构活", Graph = "study", Time = 60 }; _main.State = PetMain.WorkingState.Work; _main.Display("study", GraphInfo.AnimatType.B_Loop, _main.DisplayBLoopingForce); }); await Caught(true); await Task.Delay(100); }
                lock (_played) _played.Clear();
                string said = await Command(mod, "身体语言 现在");
                // 时间一下子跳过去一天，她会先为别的事动一动（他好久才回来、嘀咕一句）：等她忙完再叫一次
                if (said.Contains("做不了")) { await Task.Delay(1500); await Soon(() => Home() || _main.DisplayType.Type == GraphInfo.GraphType.Work, 9); lock (_played) _played.Clear(); said = await Command(mod, "身体语言 现在"); }
                string pick = System.Text.RegularExpressions.Regex.Match(said, "会挑：([^，]+)").Groups[1].Value; did.Add(pick);
                if (!may.Contains(pick) || !said.EndsWith("，做了") || pick != "原生" && !await Soon(() => Played().Contains(GraphOf(pick)), 1.5)) odd += $"{said} → {Played()}；";
                await Soon(() => Home() || _main.DisplayType.Type is GraphInfo.GraphType.Work or GraphInfo.GraphType.StateONE, 9);   // 等她做完：刚起手就叫她站好，会被当成没播上、再播一次
            }
            if (work) await Ui(() => { _main.NowWork = null; _main.State = PetMain.WorkingState.Nomal; });
            ok(odd == "", $"{rules.Replace(" ", "＋")}：{Tally(did)}", odd);
        }

        switch (RulesShare)
        {
            case 1:
                Value(60); await Pats("摸头", true, 8, "平常");
                Look(IGameSave.ModeType.Happy); Value(90); await Pats("摸头", true, 8, "开心");
                Look(IGameSave.ModeType.Nomal); await Stroke();
                break;
            case 2:
                Value(60); await Pats("摸身体", false, 10, "平常"); await Keeps();
                break;
            case 0:
                foreach (var (style, rule) in new[] { ("clingy", "心气低时摸她，撒娇"), ("angry", "心气低时摸她，生气"), ("sad", "心气低时摸她，失落") })
                {
                    Set(low, "LowStyle", style); Value(40); Look(IGameSave.ModeType.Nomal); await Pats(rule, true, 4, "样子还平常");
                    Heartbroken(mod, true); Look(IGameSave.ModeType.PoorCondition); Value(20); await Pats(rule, false, 5, "样子也低落了");
                    Heartbroken(mod, false); Look(IGameSave.ModeType.Nomal);
                }
                break;
            case 3:
                Value(60); await Gifts(5, "平常"); await Meals();
                break;
            case 9:
                Value(60);
                await Dance();
                Set(body, "IdleActions", true); await Bed();
                break;
            case 'A' - '0': await NoGap(IGameSave.ModeType.Happy, 2); break;
            case 'B' - '0': await NoGap(IGameSave.ModeType.Nomal, 2); break;
            case 'C' - '0': Heartbroken(mod, true); await NoGap(IGameSave.ModeType.PoorCondition, 2); break;
            case 4:
                Set(body, "IdleActions", true); Set(body, "IdleMinutes", 120.0); Set(body, "WorkBreakMinutes", 240.0);
                await Idle("很开心 下午", 90, 15); await Idle("开心 早上", 70, 8); await Idle("平常 中午", 55, 12); await Idle("平常 晚上", 55, 20);
                break;
            case 8:
                Set(body, "IdleActions", true); Set(body, "IdleMinutes", 120.0);
                Set(Get(Get(Get(mod, "Settings"), "Night"), "Value"), "Enabled", false);   // 「深夜」演的是她还醒着：不关掉，时钟一拨到 23 点她就先去睡了
                await Idle("深夜 平常 晚上", 55, 23); await Idle("平常 你在忙 下午", 55, 15, scene: "写代码"); await Idle("饿了", 70, 15, food: 0.1, times: 3); await Idle("渴了", 70, 15, drink: 0.1, times: 3);
                break;
            case 7:
                Set(body, "IdleActions", true); Set(body, "IdleMinutes", 120.0); Set(body, "WorkBreakMinutes", 240.0);
                await Idle("干活歇一下", 70, 15, work: true); await Idle("晚上干活歇一下", 70, 22, work: true, times: 4);
                Heartbroken(mod, true); Look(IGameSave.ModeType.PoorCondition);
                await Idle("心气低/撒娇", 40, 15, "clingy", times: 4); await Idle("心气低/生气", 40, 15, "angry", times: 4); await Idle("心气低/毒舌", 40, 15, "sharp", times: 4); await Idle("心气低/失落", 40, 15, "sad"); await Idle("心气很低/失落", 20, 15, "sad");
                Heartbroken(mod, false); Look(IGameSave.ModeType.Nomal);
                break;
            case 5:
                foreach (object o in book.Where(o => (string)Get(o, "Group") == "说话"))
                {
                    string name = (string)Get(o, "Name"), like = ((string)Get(o, "When")).Trim('「', '」').Split('、')[0]; var may = Allowed("说话", name);
                    await Ui(() => _main.MsgBar.ForceClose()); await stand(); Forget(); _onAsk = () => Thread.Sleep(600); _script.Enqueue("嗯。");
                    var say = Task.Run(() => SayAs(mod, like)); string first = await Starts(); await say;
                    ok(may.Contains(first), $"他说「{like}」（{name}）：{first}", Played());
                    await Settled(9);
                }
                break;
            case 6:
                foreach (object o in book.Where(o => (string)Get(o, "Group") == "有事"))
                {
                    string name = (string)Get(o, "Name"); var may = Allowed("有事", name); var did = new List<string>(); string odd = "";
                    bool sad = name is "委托过期";
                    if (sad) { Heartbroken(mod, true); Look(IGameSave.ModeType.PoorCondition); }
                    for (int i = 0; i < 2; i++)
                    {
                        await stand(); string said = await Command(mod, "有事时 " + name); string first = await Starts(1.5); did.Add(first);
                        if (!may.Contains(first)) odd += said + " → " + Played() + "；";
                        await Settled(9);
                    }
                    if (sad) { Heartbroken(mod, false); Look(IGameSave.ModeType.Nomal); }
                    ok(odd == "", $"{name}：{Tally(did)}", odd);
                }
                break;
        }
    }
}
