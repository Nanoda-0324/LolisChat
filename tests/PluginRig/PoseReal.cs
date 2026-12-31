using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;

/// <summary>
/// 姿势台架的「真包」：不用假动画，拿一份真的动作包（环境变量 PACK）给真的 VPet 主控件读，让她低落着把包里每一套低落的放一遍。
/// 真机上要等她真低落才看得到，这里打好包就能看：放的是不是低落那一份、演完站不站得好、伸手接不接得上、牌子上的字落在哪。
/// 每一套截几格拼成一条，存在工作文件夹的 真包 里，给人看。
/// </summary>
internal static partial class Program
{
    private static string RealPack => Part?.StartsWith("真") == true ? Path.GetFullPath(Environment.GetEnvironmentVariable("PACK") ?? throw new ArgumentException("真包要另给 PACK=动作包文件夹")) : null;   // VPet 照路径里的字认类别，只认反斜杠：正斜杠的会把 steamapps/common 当成 Common

    /// <summary>pose.sh 把真包拆成几份同时跑：真包1、真包2 各放一半整段的动作，真包3 放伸手、听、举牌子、关开关、被哄好；真包4～7 是开心、平常各放一遍。只写「真包」是全都放。</summary>
    private static bool Mine(int share) => Part == "真包" || Part == "真包" + share;

    /// <summary>开心、平常：每一套放的都是那一份、按写好的时间演完、站好。伸手的那几套在「伸手」里演过了。</summary>
    private static async Task RealFine(object mod, Func<Task> stand, Action<bool, string, string> ok)
    {
        string common = Path.Combine(Pack, "pet", "vup"), shots = Folder("真包");
        foreach (var (mood, share) in new[] { (IGameSave.ModeType.Happy, 4), (IGameSave.ModeType.Nomal, 6) })
        {
            var drawn = Directory.GetDirectories(common, mood.ToString(), SearchOption.AllDirectories).Where(d => Directory.GetFiles(d, "*.png").Length > 1).ToDictionary(d => Path.GetFileName(Path.GetDirectoryName(d)));
            var tags = ((IEnumerable)T("LolisChat.Core.MoodActions").GetField("All", BindingFlags.Public | BindingFlags.Static).GetValue(null)).Cast<object>().Where(a => !(bool)Get(a, "LowOnly"))
                .SelectMany(a => ((string[])Get(a, "Graphs")).Take(1).Select(g => (graph: g, tag: (string)Get(a, "Tag")))).Where(x => drawn.ContainsKey(x.graph) && !drawn.ContainsKey(x.graph + "reach") && !Directory.Exists(Path.Combine(common, "Common", x.graph + "reach"))).ToArray();
            await Ui(() => _main.Core.Save.Mode = mood); await stand();
            foreach (var (graph, tag) in tags.Where((_, i) => Mine(share + i % 2)))
            {
                double seconds = Directory.GetFiles(drawn[graph], "*.png").Sum(Milliseconds) / 1000.0;
                var film = new Film(Path.Combine(shots, $"{graph}_{mood}.png"));
                bool did = await Ui(() => (bool)Call(Get(mod, "Speech"), "ActNow", tag)) && await Soon(() => _main.DisplayType.Name == graph, 3), right = did && _main.DisplayType.ModeType == mood;
                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (_main.DisplayType.Name == graph && clock.Elapsed.TotalSeconds < seconds + 6) { await film.Shoot(); await Task.Delay(400); }
                double took = clock.Elapsed.TotalSeconds;
                ok(right && await Home(3) && Math.Abs(took - seconds) < 1.5, $"{(mood == IGameSave.ModeType.Happy ? "开心" : "平常")} {tag}（{graph}）：{seconds:0.0} 秒，演完站好", $"做了 {did}，是这一份 {right}，放了 {took:0.0} 秒；{Played()}");
                film.Save(); await stand();
            }
        }
        Console.WriteLine("截图：" + shots);
        Task<bool> Home(double s) => Soon(() => _main.DisplayType.Type == GraphInfo.GraphType.Default, s);
    }

    private static async Task RealLow(object mod, Func<Task> stand, Func<string, Task> type, Action<bool, string, string> ok)
    {
        const IGameSave.ModeType Low = IGameSave.ModeType.PoorCondition;
        object speech = Get(mod, "Speech");
        string shots = Folder("真包");
        // 只有一张图的是占位的站姿，不算画过
        var drawn = Directory.GetDirectories(Path.Combine(Pack, "pet", "vup"), "PoorCondition", SearchOption.AllDirectories)
            .Where(d => Directory.GetFiles(d, "*.png", SearchOption.AllDirectories).Length > 1).ToDictionary(d => Path.GetFileName(Path.GetDirectoryName(d)));
        var tags = ((IEnumerable)T("LolisChat.Core.MoodActions").GetField("All", BindingFlags.Public | BindingFlags.Static).GetValue(null)).Cast<object>()
            .SelectMany(a => ((string[])Get(a, "Graphs")).Select(g => (graph: g, tag: (string)Get(a, "Tag")))).Where(x => drawn.ContainsKey(x.graph)).ToArray();
        bool In(string name, GraphInfo.AnimatType part) => _main.DisplayType.Name == name && _main.DisplayType.Animat == part;
        Task<bool> Home(double seconds) => Soon(() => _main.DisplayType.Type == GraphInfo.GraphType.Default, seconds);

        await stand(); await Ui(() => _main.Core.Save.Mode = Low); Heartbroken(mod, true); await stand();
        foreach (var (graph, tag) in tags.Where(x => !drawn.ContainsKey(x.graph + "reach") && !drawn.ContainsKey(x.graph + "stay")).Where((_, i) => Mine(1 + i % 2)))
        {
            double seconds = Directory.GetFiles(drawn[graph], "*.png").Sum(Milliseconds) / 1000.0;
            var film = new Film(Path.Combine(shots, graph + ".png"));
            bool did = await Ui(() => (bool)Call(speech, "ActNow", tag)) && await Soon(() => _main.DisplayType.Name == graph, 3);
            bool low = did && _main.DisplayType.ModeType == Low;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (_main.DisplayType.Name == graph && clock.Elapsed.TotalSeconds < seconds + 6) { await film.Shoot(); await Task.Delay(400); }
            double took = clock.Elapsed.TotalSeconds;
            ok(low && await Home(3) && Math.Abs(took - seconds) < 1.5, $"{tag}（{graph}）：放低落那一份，{seconds:0.0} 秒，演完站好", $"做了 {did}，低落那份 {low}，放了 {took:0.0} 秒；{Played()}");
            film.Save(); await stand();
        }

        if (!Mine(3)) { Console.WriteLine("截图：" + shots); return; }
        foreach (var (graph, tag) in tags.Where(x => drawn.ContainsKey(x.graph + "reach")))
        {
            string reach = graph + "reach", got = graph + "got"; var film = new Film(Path.Combine(shots, graph + ".png"));
            await Ui(() => Call(speech, "ActNow", tag));
            bool up = await Soon(() => In(reach, GraphInfo.AnimatType.B_Loop)) && _main.DisplayType.ModeType == Low; await film.Shoot();
            await Click(); bool took = await Soon(() => In(got, GraphInfo.AnimatType.Single), 3) && _main.DisplayType.ModeType == Low;
            while (_main.DisplayType.Name == got) { await film.Shoot(); await Task.Delay(400); }
            ok(up && took && await Home(3), $"{tag}（{graph}）：低落着伸手等，点一下接上，演完站好", Played());
            film.Save(); await stand();
        }

        foreach (var (graph, tag) in tags.Where(x => drawn.ContainsKey(x.graph + "stay")))
        {
            string there = graph + "stay"; var film = new Film(Path.Combine(shots, graph + ".png"));
            await Ui(() => Call(speech, "ActNow", tag)); await Soon(() => _main.DisplayType.Name == there, 3); await film.Shoot();
            bool down = await Soon(() => In(there, GraphInfo.AnimatType.B_Loop)) && _main.DisplayType.ModeType == Low;
            for (int i = 0; i < 24; i++) { await film.Shoot(); await Task.Delay(500); }
            bool still = In(there, GraphInfo.AnimatType.B_Loop);
            await Ui(() => Call(Get(mod, "Pose"), "Rise", new object[] { null }));
            while (_main.DisplayType.Name == there) { await film.Shoot(); await Task.Delay(200); }
            ok(down && still && await Home(3), $"{tag}（{graph}）：低落着蹲下去，一直待着，叫起来就站好", Played());
            film.Save(); await stand();
        }

        if (drawn.ContainsKey("listen"))
        {
            var film = new Film(Path.Combine(shots, "listen.png"));
            await type("低落时打字"); bool up = await Soon(() => In("listen", GraphInfo.AnimatType.B_Loop)) && _main.DisplayType.ModeType == Low;
            for (int i = 0; i < 12; i++) { await film.Shoot(); await Task.Delay(500); }
            ok(up, "他在打字：低落着听", Played()); film.Save(); await stand();
        }
        if (drawn.ContainsKey("showcard"))
        {
            var film = new Film(Path.Combine(shots, "showcard.png"));
            await Task.Run(() => Call(mod, "SayWithCard", "写了篇笔记，你自己看。", "关于猫为什么喜欢纸箱", "开头", null, null));
            bool up = await Soon(() => In("showcard", GraphInfo.AnimatType.B_Loop)) && _main.DisplayType.ModeType == Low;
            for (int i = 0; i < 8; i++) { await Task.Delay(400); await film.Shoot(); }
            ok(up, "举牌子：低落着举", Played()); film.Save(); await stand();
        }

        // 关掉「低落时的动作」：VPet 闲着时自己会挑中的那几个，一个都不许播低落那份
        string[] idle = drawn.Where(d => d.Value.Contains(@"\IDEL\")).Select(d => d.Key).ToArray();
        async Task<string[]> Shown()
        {
            var seen = new List<string>();
            foreach (string name in idle)
            {
                await stand(); await Ui(() => _main.Display(name, GraphInfo.AnimatType.Single, (Action)_main.DisplayToNomal));
                if (await Soon(() => _main.DisplayType.Name == name, 0.4)) seen.Add(name);
            }
            return seen.ToArray();
        }
        await LowActions(mod, false); var none = await Shown();
        await LowActions(mod, true); var all = await Shown();
        ok(idle.Length > 0 && none.Length == 0 && all.Length == idle.Length, $"关掉「低落时的动作」：VPet 闲着时也不播（{string.Join("、", idle)}），打开又回来", $"关着时播了 {string.Join("、", none)}；开着时播了 {string.Join("、", all)}");
        await stand();

        // 被哄好：演的是缓过来的样子
        if (Directory.Exists(Path.Combine(Pack, "pet", "vup", "Common", "cheerup")))
        {
            object morale = Get(mod, "Morale"); var save = (GameSave_VPet)_main.Core.Save; var film = new Film(Path.Combine(shots, "cheerup.png"));
            save.Mode = Low; await stand();
            foreach (string how in new[] { "摸摸头", "抱抱", "击掌" }) Call(morale, "Petted", Get(mod, "Now"), Get(Get(mod, "ProactiveConfig"), "Morale"), how);
            await Ui(() => { save.Mode = save.CalMode(); });
            bool came = await Soon(() => _main.DisplayType.Name == "cheerup", 6);
            while (_main.DisplayType.Name == "cheerup") { await film.Shoot(); await Task.Delay(400); }
            ok(came && await Home(3) && save.Mode == IGameSave.ModeType.Nomal, "被哄好：演完变回平常的样子", save.Mode + "；" + Played()); film.Save();
        }
        Console.WriteLine("截图：" + shots);
    }

    /// <summary>「名字_第几张_毫秒.png」里的毫秒。</summary>
    private static int Milliseconds(string file) => int.Parse(Path.GetFileNameWithoutExtension(file).Split('_')[^1]);

    /// <summary>把她身上（连同牌子）拍下来，横着拼成一条。</summary>
    private sealed class Film
    {
        private const int Side = 220;
        private readonly string _file;
        private readonly List<BitmapSource> _shots = new List<BitmapSource>();
        public Film(string file) => _file = file;

        public Task Shoot() => Ui(() =>
        {
            var body = (FrameworkElement)_main.PetGrid.Parent;
            var scene = new DrawingVisual();
            using (var ink = scene.RenderOpen())
            {
                ink.DrawRectangle(new SolidColorBrush(Color.FromRgb(150, 205, 160)), null, new Rect(0, 0, Side, Side));
                ink.DrawRectangle(new VisualBrush(body) { Stretch = Stretch.Uniform }, null, new Rect(0, 0, Side, Side));
            }
            var picture = new RenderTargetBitmap(Side, Side, 96, 96, PixelFormats.Pbgra32); picture.Render(scene); picture.Freeze(); _shots.Add(picture);
        });

        public void Save()
        {
            if (_shots.Count == 0) return;
            var strip = new WriteableBitmap(Side * _shots.Count, Side, 96, 96, PixelFormats.Pbgra32, null); var one = new byte[Side * Side * 4];
            for (int i = 0; i < _shots.Count; i++) { _shots[i].CopyPixels(one, Side * 4, 0); strip.WritePixels(new Int32Rect(i * Side, 0, Side, Side), one, Side * 4, 0); }
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(strip)); using var f = File.Create(_file); png.Save(f);
        }
    }
}
