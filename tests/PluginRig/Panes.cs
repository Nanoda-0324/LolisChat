using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LinePutScript;
using VPet_Simulator.Windows.Interface;

/// <summary>
/// 主面板的侧栏、相册：真插件、真界面，窗口开在屏幕外面；相册包是现做的，照片和找包用 VPet 自己的。
///   PluginRig panes &lt;dll 文件夹&gt; &lt;工作文件夹&gt;
/// </summary>
internal static partial class Program
{
    private static void Click(UIElement e) => e.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });

    /// <summary>写着 text 的那块（能点的 Border / DockPanel）。</summary>
    private static UIElement Pressable(DependencyObject root, string text)
    {
        DependencyObject at = Inside(root).OfType<TextBlock>().First(t => t.Text.StartsWith(text, StringComparison.Ordinal));
        while (at != null && !(at is FrameworkElement { Cursor: not null } f && f.Cursor == Cursors.Hand)) at = LogicalTreeHelper.GetParent(at);
        return (UIElement)at;
    }

    private static void Png(Stream to, Color color)
    {
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen()) dc.DrawRectangle(new SolidColorBrush(color), null, new Rect(0, 0, 300, 500));
        var bmp = new RenderTargetBitmap(300, 500, 96, 96, PixelFormats.Pbgra32); bmp.Render(v);
        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
        var ms = new MemoryStream(); enc.Save(ms); ms.WriteTo(to);
    }

    private static async Task Panes(object mod)
    {
        void Ok(bool ok, string what, string got = null) { Console.WriteLine((ok ? "通过" : "不对") + "  " + what + (ok || got == null ? "" : "\n    实际：" + got)); if (!ok) _wrong++; }
        var mw = ((MainPlugin)mod).MW;
        string state = (string)Call(Get(Get(mod, "Kernel"), "Layout"), "State", "panel.json");
        Task Open(string tab) => Ui(() => T("LolisChat.Plugin.MainPanel").GetMethod("Open", Any).Invoke(null, new[] { mod, tab }));
        Window Panel() => Application.Current.Windows.OfType<Window>().Last(w => w.Title.StartsWith("LolisChat · ") && w.IsVisible);
        FrameworkElement View(string tab) => (FrameworkElement)Call(Panel(), "ViewOf", tab);
        Task<string> Text(string tab) => Ui(() => { Panel().UpdateLayout(); return string.Join("\n", Inside(View(tab)).OfType<TextBlock>().Select(t => t.Text)); });
        DependencyObject Rail() => (DependencyObject)GetField(Panel(), "_railBox");
        string RailText() => string.Join("、", Inside(Rail()).OfType<TextBlock>().Select(t => t.Text).Where(t => t.Length > 1));

        // 上一步已经排到界面线程，窗口先关了，排队的回调随后才到。
        await Open("聊天");
        var typing = await Ui(() =>
        {
            var chat = View("聊天");
            var timer = (System.Windows.Threading.DispatcherTimer)GetField(chat, "_typingTimer");
            Call(chat, "Typing", "思考中");
            Ok(timer.IsEnabled, "打开聊天时输入提示会动");
            ((Action<int>)GetField(chat, "_onStep"))(1);
            Panel().Close();
            return timer;
        });
        await Ui(() => { Ok(!typing.IsEnabled, "关窗后排队的输入提示不会重启计时器"); typing.Stop(); });

        // ---- 侧栏 ----
        await Open("聊天");
        string all = await Ui(RailText);
        Ok(all.Contains("相册") && all.Contains("工作台") && all.Contains("设置"), "侧栏：图标加名字", all);
        double wide = await Ui(() => ((FrameworkElement)Rail()).Width);
        await Ui(() => Click(Inside(Rail()).OfType<Border>().First(b => b.ToolTip as string == "收起侧栏")));
        Ok(await Ui(() => RailText() == "" && ((FrameworkElement)Rail()).Width < wide / 2 && Inside(Rail()).OfType<Border>().Any(b => b.ToolTip as string == "工作台")), "收起：只剩图标，停上去有名字", await Ui(RailText));
        await Ui(() => Click(Inside(Rail()).OfType<Border>().First(b => b.ToolTip as string == "回忆册")));
        Ok(await Ui(() => Panel().Title == "LolisChat · 回忆册"), "收着也能换栏");
        await Ui(() => Panel().Close());
        await Open(null);
        Ok(await Ui(() => RailText() == "" && Panel().Title == "LolisChat · 回忆册") && File.ReadAllText(state).Contains("\"folded\": true", StringComparison.OrdinalIgnoreCase), "关了再开：还收着，停在上次那栏", File.ReadAllText(state));
        await Ui(() => Click(Inside(Rail()).OfType<Border>().First(b => b.ToolTip as string == "展开侧栏")));
        Ok(await Ui(() => RailText() == all), "展开：回来了");

        // ---- 聊天顶上：「开口欲」那一行平时收着 ----
        await Open("聊天");
        Task<bool> Row() => Ui(() => { Panel().UpdateLayout(); return Inside(View("聊天")).OfType<TextBlock>().Any(t => t.IsVisible && t.Text.StartsWith("开口欲")); });
        Border Arrow(string tip) => Inside(View("聊天")).OfType<Border>().First(b => b.IsVisible && b.ToolTip is string s && s.StartsWith(tip));
        Ok(!await Row(), "「开口欲」那一行：平时收着");
        object Todo(string title, string side) => Activator.CreateInstance(T("LolisChat.Features.Bond.TodayRow"), Enum.Parse(T("LolisChat.Features.Bond.TodayMark"), "Open"), title, side, "", "", "", 0.0, "");
        Array Rows(object[] rows) { var all = Array.CreateInstance(T("LolisChat.Features.Bond.TodayRow"), rows.Length); rows.CopyTo(all, 0); return all; }
        // 心气条：到顶、到底，小珠都整枚露在条里面
        var ends = new List<string>();
        foreach (double level in new[] { 100.0, 50, 0 })
        {
            ends.Add(await Ui(() =>
            {
                var head = Inside(View("聊天")).OfType<Border>().First(p => p.GetType().Name == "ChatHead");
                var face = Activator.CreateInstance(T("LolisChat.Plugin.ChatFace"), level, "档位", null, Rows(new[] { Todo("虚构的一件", "剩余 1 分钟") }), null, "开口欲 1");
                Call(head, "Show", face, true); Panel().UpdateLayout();
                var knob = (Image)GetField(head, "_knob"); var bar = (Grid)knob.Parent;
                var at = knob.TransformToAncestor(bar).TransformBounds(new Rect(knob.RenderSize));
                return at.Left >= 0 && at.Right <= bar.ActualWidth && head.ActualHeight <= 32 ? "" : $"{level}：{at.Left:0}～{at.Right:0} / {bar.ActualWidth}，高 {head.ActualHeight:0}";
            }));
        }
        Ok(ends.All(e => e == ""), "心气条：满了、空了，头上那枚都露全；一行不超过 32 高", string.Join("；", ends));
        string words = await Text("聊天");
        Ok(!words.Contains("Enter") && !words.Contains("回忆册"), "聊天页：没有「Enter 发送」的提示，也没有「回忆册」按钮", words);
        await Ui(() => Click(Arrow("开口欲")));
        Ok(await Row(), "点小箭头：摆出来");
        await Ui(() => Panel().Close()); await Open("聊天");
        Ok(await Row() && File.ReadAllText(state).Contains("\"numbers\": true", StringComparison.OrdinalIgnoreCase), "关了再开：还摆着", File.ReadAllText(state));
        await Ui(() => Click(Arrow("收起来")));
        Ok(!await Row(), "再点一下：收起来");

        await Todays(mod, Panel, () => View("聊天"));

        // ---- 工作台：项目栏能收起 ----
        await Open("工作台");
        FrameworkElement Side() => (FrameworkElement)GetField(View("工作台"), "_side");
        Border Tip(string tip) => Inside(View("工作台")).OfType<Border>().FirstOrDefault(b => b.IsVisible && b.ToolTip as string == tip);
        double room = await Ui(() => { Panel().UpdateLayout(); return ((FrameworkElement)GetField(View("工作台"), "_scroll")).ActualWidth; });
        Ok(await Ui(() => Side().IsVisible && Tip("展开项目栏") == null), "工作台：项目栏平时摆着");
        await Ui(() => Click(Tip("收起项目栏")));
        double now = await Ui(() => { Panel().UpdateLayout(); return ((FrameworkElement)GetField(View("工作台"), "_scroll")).ActualWidth; });
        string left = await Ui(() => string.Join("", Inside(Tip("展开项目栏")).OfType<TextBlock>().Select(t => t.Text)));
        Ok(await Ui(() => !Side().IsVisible) && now > room + 150 && left.Contains((string)Get(Get(mod, "Projects"), "Current")), "收起：地方让给对话，顶上还写着现在是哪个项目", $"{room:0} → {now:0} {left}");
        await Ui(() => Panel().Close()); await Open("工作台");
        Ok(await Ui(() => { Panel().UpdateLayout(); return !Side().IsVisible && Tip("展开项目栏") != null; }) && File.ReadAllText(state).Contains("\"projectsFolded\": true", StringComparison.OrdinalIgnoreCase), "关了再开：还收着", File.ReadAllText(state));
        await Snap(Panel, "工作台_收起");
        await Ui(() => Click(Tip("展开项目栏")));
        Ok(await Ui(() => { Panel().UpdateLayout(); return Side().IsVisible && Tip("展开项目栏") == null; }), "点小箭头：回来了");
        await Snap(Panel, "工作台_摊开");

        // ---- 她的作品：放在数据目录里，设置里有地方打开 ----
        string Works() => (string)Call(mod, "WorksFolder");
        string set = Works();   // 演练的设置里填了文件夹
        var given = new[] { "Paint", "Outputs" }.Select(n => Get(Get(mod, "Settings"), n)).ToArray();
        var filled = given.Select(s => (string)Get(Get(s, "Value"), "OutputDir")).ToArray();
        foreach (var section in given) Set(Get(section, "Value"), "OutputDir", "");
        string data = (string)mod.GetType().GetField("DataDir", Any).GetValue(null);
        Ok(!set.EndsWith("作品") && Works() == Path.Combine(data, "作品"), "她的作品：没填文件夹就在数据目录的「作品」里，填了开填的那个", set + " / " + Works());
        for (int i = 0; i < given.Length; i++) Set(Get(given[i], "Value"), "OutputDir", filled[i]);

        // ---- 相册：照片 ----
        await Open("相册");
        Ok((await Text("相册")).Contains("还没有解锁的照片"), "一张都没解锁：说一声");
        string pack = Path.Combine(Folder("相册"), "虚构包.zlps");
        await Ui(() =>
        {
            using var zip = ZipFile.Open(pack, ZipArchiveMode.Create);
            for (int i = 0; i < 30; i++) using (var w = zip.CreateEntry($"子/{i}.png").Open()) Png(w, Color.FromRgb((byte)(i * 8), 120, 90));
            using (var w = new StreamWriter(zip.CreateEntry("子/坏的.png").Open())) w.Write("不是图");
        });
        var files = new Resources(); files.AddSource("虚构包.zlps", pack);
        Photo P(string name, string file, DateTime? at)
        {
            var p = new Photo(new Line($"photo:|zip#虚构包:|path#子/{file}:|type#Illustration:|name#{name}:|desc#说明{name}:|"));
            if (at is DateTime t) p.PlayerInfo = new Photo.Info(new Sub(name)) { UnlockTime = t };
            return p;
        }
        var photos = Enumerable.Range(0, 27).Select(i => P("今天" + i, i + ".png", Fixed.Date.AddMinutes(i)))
            .Concat(new[] { P("昨天的", "27.png", Fixed.Date.AddDays(-1).AddHours(9)), P("坏的", "坏的.png", Fixed.Date.AddDays(-1).AddHours(8)), P("上个月的", "28.png", Fixed.AddMonths(-1)), P("没解锁的", "29.png", null) }).ToList();
        var noTime = P("没记日子的", "29.png", null); noTime.PlayerInfo = new Photo.Info(new Sub("没记日子的"));
        photos.Add(noTime);
        FakeWindow.Of(mw).Give("FileSources", files); FakeWindow.Of(mw).Give("Photos", photos);
        await Open("聊天"); await Open("相册");
        string text = await Text("相册");
        Ok(text.Contains("照片 31") && text.Contains("解锁了 31 / 32 张") && text.Contains("· 今天\n") && text.Contains("· 昨天\n") && text.Contains("更早解锁的"), "照片按哪天解锁的分堆，没记日子的在最后", text);
        int Tiles() => Inside(View("相册")).OfType<Border>().Count(b => (b.ToolTip as string)?.Contains("说明") == true);
        Border Photo_(string name) => Inside(View("相册")).OfType<Border>().First(b => (b.ToolTip as string)?.StartsWith(name) == true);
        Ok(await Ui(Tiles) == 24 && await Ui(() => Key("再看 3 张 ▸", View("相册"))) != null, "只展开最近一堆，先摆 24 张", (await Ui(Tiles)).ToString());
        await Ui(() => Press("再看 3 张 ▸", View("相册")));
        Ok(await Ui(Tiles) == 27, "点「再看」：全摆出来");
        Ok(await Soon(() => Photo_("今天0").Background is ImageBrush && Photo_("今天26").Background is ImageBrush), "小图在后台解出来了");
        await Ui(() => Click(Pressable(View("相册"), PhotoHead(-1))));
        Ok(await Ui(Tiles) == 29 && await Soon(() => Photo_("昨天的").Background is ImageBrush && Photo_("坏的").Child is TextBlock { Text: "（图片无法打开）" }), "点开昨天那堆；坏图写「打不开」，不影响别的");
        await Ui(() => Click(Pressable(View("相册"), PhotoHead(0))));
        Ok(await Ui(Tiles) == 2, "收起今天那堆");
        await Open("聊天"); await Open("相册");
        Ok(await Ui(Tiles) == 2, "切走再回来：收着的还收着，开着的还开着");
        FakeWindow.Of(mw).Searched = null;
        await Ui(() => Click(Photo_("昨天的")));
        Ok(FakeWindow.Of(mw).Searched == "昨天的", "点一张：去原版图库里找它", FakeWindow.Of(mw).Searched);
        await Ui(() => Press("去原版图库", View("相册")));
        Ok(FakeWindow.Of(mw).Searched == "（整个图库）", "「去原版图库」：不带名字");
        await Ui(() => Click(Pressable(View("相册"), "11 月")));
        Ok(!(await Text("相册")).Contains("· 今天") && await Ui(Tiles) == 1, "按月挑：只剩那个月的", await Text("相册"));

        // ---- 相册：她的画 ----
        string dir = Folder("画"), old = Path.Combine(dir, "画_20261103_1010.png"), fresh = Path.Combine(dir, "画_20261220_1530.png"), doodle = Path.Combine(dir, "涂鸦_20261219_0900.png");
        await Ui(() => { foreach (string f in new[] { old, fresh, doodle }) using (var w = File.Create(f)) Png(w, Colors.Plum); });
        File.WriteAllText(Path.ChangeExtension(old, ".txt"), "秋天的窗"); File.WriteAllText(Path.ChangeExtension(fresh, ".txt"), "雪地里的猫"); File.WriteAllText(Path.ChangeExtension(doodle, ".txt"), "小鱼干");
        await Open("回忆册");
        string album = await Text("回忆册");
        Ok(album.Contains("她的画 3 张，收在相册里") && !album.Contains("雪地里的猫") && !album.Contains("11 月"), "回忆册里只留一行；只有画的月份不列", album);
        await Ui(() => Press("去相册看 ›", View("回忆册")));
        Ok(await Ui(() => Panel().Title == "LolisChat · 相册"), "点了去相册");
        await Ui(() => Press("她的画 3", View("相册"), any: true));
        text = await Text("相册");
        Ok(text.Contains("雪地里的猫") && text.Contains("秋天的窗") && text.Contains("12 月\n") && text.Contains("♡"), "她的画按月分，点得到 ♥", text);
        Ok(text.Contains("画作 2 张，涂鸦 1 张") && text.Contains("12-19 09:00 · 涂鸦") && !text.Contains("12-20 15:30 · 涂鸦"), "涂鸦标得出来，画作不标", text);
        await Ui(() => Click(Inside(View("相册")).OfType<TextBlock>().First(t => t.Text == "♡")));
        Ok((await Text("相册")).Contains("♥"), "点 ♥：点上了");
        string hearts = (string)Call(Get(Get(mod, "Kernel"), "Layout"), "State", "hearts.json");
        string savedHearts = File.ReadAllText(hearts);
        using (File.Open(hearts, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await Ui(() => Click(Inside(View("相册")).OfType<TextBlock>().First(t => t.Text == "♥")));
            Ok((await Text("相册")).Contains("♥") && File.ReadAllText(hearts) == savedHearts, "取消红心写失败，界面和存档都保留");
        }
        if ((await Text("相册")).Contains("♥"))
        {
            await Ui(() => Click(Inside(View("相册")).OfType<TextBlock>().First(t => t.Text == "♥")));
            Ok(!(await Text("相册")).Contains("♥") && File.ReadAllText(hearts) != savedHearts, "解除占用后可以重试取消红心");
        }

        // ---- 聊天里的画：一张大的，点了去相册那一张 ----
        await Task.Run(() => Call(mod, "Note", "paint", "画作完成", fresh));
        await Open("聊天");
        Border Shown() => Inside(View("聊天")).OfType<Border>().FirstOrDefault(b => b.ToolTip is string t && t.StartsWith("画作完成"));
        Ok(await Soon(() => { Panel().UpdateLayout(); return Shown() is { } card && Math.Max(card.ActualWidth, card.ActualHeight) > 280 && card.Child is Border { Background: ImageBrush }; }) && !(await Text("聊天")).Contains("画作完成"), "聊天里的画：直接一张大图，不写字", await Ui(() => Shown()?.ActualWidth.ToString()));
        await Ui(() => Click(Shown()));
        Ok(await Ui(() => Panel().Title == "LolisChat · 相册") && (await Text("相册")).Contains("雪地里的猫") && await Ui(() => Inside(View("相册")).OfType<Border>().Count(b => b.ActualWidth == 168 && b.BorderThickness.Left == 3)) == 1, "点它：去相册「她的画」，圈出那一张");
        await Ui(() => Panel().Close());

        if (Environment.GetEnvironmentVariable("LOLIS_RIG_SHOTS") is string shots && shots.Length > 0)
            await await Ui(() => (Task)T("LolisChat.Plugin.MainPanel").GetMethod("RenderSamples", Any).Invoke(null, new object[] { mod, Path.GetFullPath(shots) }));
        string log = ReadShared((string)T("LolisChat.Plugin.LolisChatPlugin").GetMethod("DataFile", Any).Invoke(null, new object[] { "log.txt" }));
        Ok(!log.Contains("搭不出来") && !log.Contains("刷新出错") && !log.Contains("收尾出错"), "日志里没有报错");
        Console.WriteLine(_wrong == 0 ? "全部通过" : $"有 {_wrong} 条不对");
        if (_wrong > 0) throw new InvalidOperationException("主面板有不对的");
    }

    private static string PhotoHead(int days) => Fixed.Date.AddDays(days).ToString("MM-dd");
}
