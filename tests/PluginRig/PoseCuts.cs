using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using VPet_Simulator.Core;

/// <summary>
/// 姿势台架的「真原画」：真的 VPet 动画加真的动作包，把从 VPet 自带的画里挑出来的每一段（OfficialCuts）按它的标签各做一遍：
/// 插进去了没有、放的是不是那一段、放多久、演完站不站得好。每一段截几格拼成一条，给人看。
/// </summary>
internal static partial class Program
{
    private static bool CutsPart => Part?.StartsWith("真原画") == true;
    /// <summary>这一份要连 VPet 自带的动画一起载。</summary>
    private static bool WithCore => (RulesPart || LibraryPart || CutsPart) && RealPack != null;
    private static DirectoryInfo CoreMod => new DirectoryInfo(CoreArt).Parent!.Parent!;
    /// <summary>挑出来的那几段用到、别处用不到的。</summary>
    private static readonly string[] CutParts = { @"WORK\StudyPaint" };

    /// <summary>
    /// 真动画的拼图几份进程共用，头一份拼的时候别的先等着：VPet 只管得住自己进程里的，两个进程同时写一张，写不成的那张会被当成坏图、从表里拿掉，后面就怎么查都少几个动作。
    /// </summary>
    private static FileStream _building;
    private static string Built => Path.Combine(GraphCore.CachePath, LibraryPart ? "拼好了_全部" : "拼好了_常用");

    private static void TakeCache()
    {
        while (_building == null && !File.Exists(Built))
            try { _building = new FileStream(Path.Combine(GraphCore.CachePath, "正在拼"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) { Thread.Sleep(300); }
    }

    /// <summary>连插件自己拼的那几段也拼完了，才让别的进来。中途死掉的，系统会替它放开。</summary>
    private static async Task FreeCache()
    {
        if (_building == null) return;
        string log = Path.Combine(_root, "data", "logs", "log.txt");
        bool done = await Soon(() => ReadShared(log).Contains("官方画面："), 30) && await Soon(() => { lock (_main.Core.Graph.GraphsALL) return _main.Core.Graph.GraphsALL.All(g => g.IsReady || g.IsFail); }, 120);
        if (done) File.WriteAllText(Built, ""); else Console.WriteLine("拼图没拼完，别的那几份各自再拼");
        _building.Dispose(); _building = null;
    }

    /// <summary>设置「LolisActions」的动作库：挑出来的几段单列一排，写着用的哪一段、什么时候放。</summary>
    private static async Task Recut(object mod, Func<Task> stand, int count, string shots, Action<bool, string, string> ok)
    {
        await OpenPanel(mod); await Ui(() => GoPage("LolisActions"));
        IEnumerable<string> Texts() => Inside(PageBody).OfType<TextBlock>().Select(t => t.Text);
        async Task Shelf(string name) { await Ui(() => PickSegment(Texts().First(t => t.StartsWith(name + " ") && char.IsDigit(t[^1])), PageBody)); await Task.Delay(300); }
        // 动作库里的一块块才算，规矩、姿势那几张卡里的小牌子不算
        List<Border> Tiles() => Inside(PageBody).OfType<DockPanel>().SelectMany(d => d.Children.OfType<Border>()).Where(b => b.Cursor == System.Windows.Input.Cursors.Hand && b.Child is TextBlock).ToList();
        bool Lists(string tag) => Inside(PageBody).OfType<Border>().Any(b => b.Child is StackPanel { Children.Count: 1 } p && p.Children[0] is Border { Child: TextBlock t } && t.Text == tag) || Tiles().Any(b => ((TextBlock)b.Child).Text == tag);
        void Click(string tag) => Tiles().First(b => ((TextBlock)b.Child).Text == tag)
            .RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
        _settings.GetType().GetField("_expandAll", Any).SetValue(_settings, false);   // 一次只看一排，和他看到的一样
        await Shelf("VPet 自带"); bool stock = await Ui(() => Tiles().Count == 0 && Lists("被捏脸"));
        await Shelf("平常"); bool usual = await Ui(() => Tiles().All(b => ((TextBlock)b.Child).Text != "骄傲") && Tiles().Any(b => ((TextBlock)b.Child).Text == "坐着聊"));
        await Shelf("原版改编"); var page = await Ui(() => Texts().ToList());
        await Ui(() => Sharp((FrameworkElement)PageBody, Path.Combine(shots, "原版改编.png")));
        ok(page.Contains($"原版改编 {count}") && page.Count(t => t.StartsWith('「') && t.IndexOf('」') is > 0 and < 9) >= count && !page.Contains("现在哪儿都没用上"), $"动作库「原版改编」：{count} 个都在，写着用的哪一段、什么时候放", string.Join("｜", page));
        ok(usual && stock && !page.Contains("挑出来的一段"), "…「平常」「VPet 自带」里不再列一遍，坐着聊两边都有", $"平常 {usual}，自带 {stock}");
        // 当前用途跟随整组开关；只改这一页，检查原来的格子能否立刻刷新。
        bool HasUse(string word) => Texts().Any(t => t.Contains(word));
        void Option(string section, string path, bool on) => Call(_settings, "Write", section, path, new Dictionary<string, System.Text.Json.Nodes.JsonNode> { [path] = on });
        const string sit = "她坐着、躺着发呆时跟你说话";
        ok(await Ui(() => HasUse("碰她时（") && HasUse(sit)), "初始有碰她和坐着聊两种用途", null);
        await Ui(() => Option("body", "reactions", false));
        ok(await Soon(() => !HasUse("碰她时（"), 2), "关掉碰她整组，不再列这组用途", null);
        await Ui(() => Option("body", "reactions", true));
        await Ui(() => Option("expression", "sitTalk", false));
        ok(await Soon(() => !HasUse(sit), 2), "关掉坐着也能聊，原版改编跟着刷新", null);
        await Ui(() => Option("expression", "sitTalk", true));
        ok(await Soon(() => HasUse("碰她时（") && HasUse(sit), 2), "重新打开，两种用途都回来", null);
        void Flip(string tag)
        {
            var key = Inside(PageBody).OfType<DockPanel>().First(d => d.Children.OfType<Border>().Any(b => b.Child is TextBlock t && t.Text == tag)).Children.OfType<System.Windows.Controls.Primitives.ToggleButton>().First();
            key.IsChecked = key.IsChecked != true; key.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        }
        await Ui(() => Flip("骄傲")); bool shut = await Soon(() => Texts().Count(t => t == "关着，不会放") == 1, 3);
        await Ui(() => Flip("骄傲")); ok(shut && await Soon(() => !Texts().Contains("关着，不会放"), 3), "…关掉「骄傲」：写着关着，再打开就还原", string.Join("｜", await Ui(() => Texts().ToList())));
        foreach (var (tag, graph, mood) in new[] { ("坐着聊", "sittalk", IGameSave.ModeType.Happy), ("鼓脸", "puff", IGameSave.ModeType.Nomal) })
        {
            await stand(); await Ui(() => Click(tag));
            ok(await Soon(() => _main.DisplayType.Name == graph && _main.DisplayType.ModeType == mood, 3) && await Soon(() => _main.DisplayType.Type == GraphInfo.GraphType.Default, 15), $"…点「{tag}」：放的是官方那份，做完站好", _main.DisplayType.Name + "/" + _main.DisplayType.ModeType + "；" + Played());
        }
    }

    /// <summary>放大一倍存：给人看字用的。</summary>
    private static void Sharp(FrameworkElement what, string path)
    {
        var bmp = new RenderTargetBitmap((int)(what.ActualWidth + what.Margin.Left + what.Margin.Right) * 2, (int)(what.ActualHeight + what.Margin.Top + what.Margin.Bottom) * 2, 192, 192, System.Windows.Media.PixelFormats.Pbgra32); bmp.Render(what);
        var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bmp)); using var file = File.Create(path); png.Save(file);
    }

    private static async Task Cuts(object mod, Func<Task> stand, Func<string, Task> sit, Action<bool, string, string> ok)
    {
        object speech = Get(mod, "Speech"); string shots = Folder("真原画");
        var type = T("LolisChat.Features.Expression.OfficialCuts");
        var cuts = new[] { "Always", "WithPack" }.SelectMany(f => ((IEnumerable)type.GetField(f).GetValue(null)).Cast<object>())
            .Select(c => (graph: (string)Get(c, "Graph"), mood: Enum.Parse<IGameSave.ModeType>((string)Get(c, "Mood")), step: Enum.Parse<GraphInfo.AnimatType>((string)Get(c, "Step")), ms: ((IEnumerable)Get(c, "Parts")).Cast<object>().Sum(Length))).ToList();
        int share = Part[^1] - '0';
        if (share == 0)
        {
            var list = _main.Core.Graph.GraphsList;
            var lost = cuts.Where(c => !list.TryGetValue(c.graph, out var parts) || !parts.TryGetValue(c.step, out var some) || some.Count(g => g.GraphInfo.ModeType == c.mood) != cuts.Count(x => (x.graph, x.mood, x.step) == (c.graph, c.mood, c.step))).Select(c => $"{c.graph}/{c.mood}/{c.step}").ToList();
            ok(lost.Count == 0 && list["sittalk"].Values.SelectMany(g => g).Any(g => g.GraphInfo.ModeType == IGameSave.ModeType.Nomal), $"挑出来的 {cuts.Count} 段都插进去了，平常时坐着聊的画还在", string.Join("、", lost) + "；" + string.Join("\n", ReadShared(Path.Combine(_root, "data", "logs", "log.txt")).Split((char)10).Where(l => l.Contains("官方画面"))));
            await Ui(() => _main.Core.Save.Mode = IGameSave.ModeType.Happy);
            var film = new Film(Path.Combine(shots, "sittalk_Happy.png"));
            await sit("今天的晚霞特别好看，要是你也在这儿一起看，那就更好了。");
            bool talked = await Soon(() => _main.DisplayType is { Name: "sittalk", Animat: GraphInfo.AnimatType.B_Loop }, 6), right = _main.DisplayType.ModeType == IGameSave.ModeType.Happy;
            for (int i = 0; i < 10; i++) { await film.Shoot(); await Task.Delay(300); }
            bool held = await Soon(() => _main.DisplayType.Name == "sittalkhold", 12) && _main.DisplayType.ModeType == IGameSave.ModeType.Happy; await film.Shoot();
            ok(talked && right && held && await Home(15), "高兴时坐着聊：放高兴的那份，说完停一会儿再起来", Played()); film.Save();

            await stand(); await Ui(() => _main.Core.Save.Mode = IGameSave.ModeType.PoorCondition); Heartbroken(mod, true); await stand();
            film = new Film(Path.Combine(shots, "squatstay.png"));
            await Ui(() => Call(speech, "TryAct", "蹲下", false, true));
            for (int i = 0; i < 16; i++) { await film.Shoot(); await Task.Delay(400); }
            bool stays = _main.DisplayType is { Name: "squatstay", Animat: GraphInfo.AnimatType.B_Loop };
            await Ui(() => Call(Get(mod, "Pose"), "Rise", new object[] { null }));
            while (_main.DisplayType.Name == "squatstay") { await film.Shoot(); await Task.Delay(300); }
            ok(stays && await Home(3), "低落时蹲下：一直蹲着，叫起来就站好", Played()); film.Save();
            Heartbroken(mod, false); await Ui(() => _main.Core.Save.Mode = IGameSave.ModeType.Nomal); await stand();
            await Recut(mod, stand, cuts.Select(c => c.graph).Where(g => g != "sittalkhold").Distinct().Count(), shots, ok);
            Console.WriteLine("截图：" + shots); return;
        }
        var singles = cuts.Where(c => c.step == GraphInfo.AnimatType.Single).GroupBy(c => (c.graph, c.mood)).Where((_, i) => i % 2 == share - 1);
        foreach (var one in singles)
        {
            var (graph, mood) = one.Key;
            object act = Actions().First(a => ((string[])Get(a, "Graphs"))[0] == graph); string tag = (string)Get(act, "Tag");
            await Ui(() => _main.Core.Save.Mode = mood); Heartbroken(mod, mood == IGameSave.ModeType.PoorCondition); await stand(); await Task.Delay(300);
            var film = new Film(Path.Combine(shots, $"{graph}_{mood}.png"));
            bool did = await Ui(() => (bool)Call(speech, "ActNow", tag)) && await Soon(() => _main.DisplayType.Name == graph, 3), right = did && _main.DisplayType.ModeType == mood;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (_main.DisplayType.Name == graph && clock.Elapsed.TotalSeconds < 12) { await film.Shoot(); await Task.Delay(300); }
            double took = clock.Elapsed.TotalSeconds; var may = one.Select(c => c.ms / 1000.0).Distinct().ToList();
            ok(right && may.Any(s => Math.Abs(took - s) < 0.8) && await Home(3), $"{mood} {tag}（{graph}）：{string.Join(" 或 ", may.Select(s => s.ToString("0.0")))} 秒，演完站好", $"做了 {did}，是这一份 {right}，放了 {took:0.0} 秒；{Played()}");
            film.Save();
        }
        Console.WriteLine("截图：" + shots);

        Task<bool> Home(double s) => Soon(() => _main.DisplayType.Type == GraphInfo.GraphType.Default, s);
        int Length(object part)
        {
            var files = Directory.GetFiles(Path.Combine(CoreArt, (string)Get(part, "Folder")), "*.png").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray(); var order = (int[])Get(part, "Order");
            return order.Length == 0 ? files.Sum(Milliseconds) : order.Sum(i => Milliseconds(files[i]));
        }
    }
}
