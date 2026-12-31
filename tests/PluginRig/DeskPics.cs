using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VPet_Simulator.Core;

/// <summary>桌面上的表情，接在 pics 后面跑：图库里一张都没有，只用自己放进文件夹的几张。</summary>
internal static partial class Program
{
    private static volatile bool _mineOnUi, _mineRead;
    private static void MineScanned()
    {
        if (Application.Current.Dispatcher.CheckAccess()) _mineOnUi = true;
        _mineRead = true;
    }

    private static async Task DeskStickers(object mod, Action<bool, string, string> ok, Func<string, string, Task<string>> turn, Func<string, Func<FrameworkElement>, Task> snap)
    {
        object desk = Get(mod, "DeskPics"), pop = Get(desk, "Pop"), section = Get(Get(Get(mod, "Settings"), "Bubble"), "Section");
        void Change(string key, JsonNode to) => Call(section, "Write", new Dictionary<string, JsonNode> { [key] = to });
        Window Win() => (Window)GetField(pop, "_win");
        bool Open() => (bool)Get(pop, "IsOpen");
        string Name() => Open() ? (string)((FrameworkElement)Get(pop, "Stage")).ToolTip : null;
        Border Picture() => (Border)GetField(pop, "_picture");
        string mine = Path.Combine(_root, "data", "workspace", "表情");

        await Ui(() => { foreach (var w in Application.Current.Windows.OfType<Window>().Where(w => w != _panel && w.Title.StartsWith("LolisChat · ") && w.IsVisible).ToList()) w.Close(); });
        ok(Win() == null, "桌面表情默认关着：前面聊了这么多句，桌面上一张都没冒", null);

        // ---- 自己放几张图 ----
        await Ui(() =>
        {
            void Save(string file, BitmapEncoder enc, params (Color color, Rect at)[] frames)
            {
                foreach (var (color, at) in frames)
                {
                    var v = new DrawingVisual(); using (var dc = v.RenderOpen()) dc.DrawRectangle(new SolidColorBrush(color), null, at);
                    var bmp = new RenderTargetBitmap(400, 400, 96, 96, PixelFormats.Pbgra32); bmp.Render(v); enc.Frames.Add(BitmapFrame.Create(bmp));
                }
                string to = Path.Combine(mine, file); Directory.CreateDirectory(Path.GetDirectoryName(to)); using var f = File.Create(to); enc.Save(f);
            }
            var all = new Rect(0, 0, 400, 400);
            Save("开心/虚构满幅.png", new PngBitmapEncoder(), (Colors.SkyBlue, all));
            Save("开心/虚构抠图.png", new PngBitmapEncoder(), (Colors.Plum, new Rect(150, 100, 100, 200)));
            Save("开心/虚构动图.gif", new GifBitmapEncoder(), (Colors.Red, all), (Colors.Blue, all));
        });

        await Ui(() => { Change("deskPics", true); Change("deskPics", false); });
        await Task.Delay(900);
        ok(!await Ui(Open), "开了立即关，启用时的自动预览不再弹出", await Ui(Name));
        await Ui(() => Call(pop, "Gone"));

        // ---- 打开：当场来一张 ----
        Change("deskPics", true);
        ok(await Soon(Open), "刚打开开关：当场冒一张，不用重启，图库空着也能用自己的图", await Ui(Name));
        await Task.Delay(700);
        ok(await Ui(() =>
        {
            var place = T("LolisChat.Plugin.PetPlace"); var pet = (Window)GetField(pop, "_pet");
            var head = (Rect)place.GetMethod("OnScreen", Any).Invoke(null, new object[] { pet, place.GetMethod("Head", Any).Invoke(null, new[] { mod }) });
            var at = Picture().TranslatePoint(new Point(), Win());
            var pic = new Rect(Win().Left + at.X, Win().Top + at.Y, Picture().Width, Picture().Height);
            return !pic.IntersectsWith(head) && !Win().ShowActivated && !Win().ShowInTaskbar && Win().Owner == pet;
        }), "不压着她的头，不抢焦点，不进任务栏，跟她同一层", null);
        await snap("桌面表情_满幅", () => (FrameworkElement)Get(pop, "Stage"));

        async Task<string> Show(string name) { await (Task<string>)Call(Get(Get(mod, "Kernel"), "Console"), "RunAsync", "桌面表情 " + name); await Soon(() => Name() == name); await Task.Delay(300); return await Ui(Name); }
        ok(await Show("虚构抠图") == "虚构抠图" && await Ui(() => Math.Abs(Picture().Width / Picture().Height - 0.5) < 0.08), "抠好的图：四周的空边裁掉", await Ui(() => $"{Picture().Width}×{Picture().Height}"));
        await Show("虚构动图");
        var seen = new HashSet<ImageSource>(); for (int i = 0; i < 40; i++) { await Ui(() => seen.Add(((ImageBrush)Picture().Background).ImageSource)); await Task.Delay(20); }
        ok(seen.Count == 2, "GIF 在桌面上会动", seen.Count.ToString());

        // ---- 她走到屏幕左边：图换到右边 ----
        var (left, wide) = await Ui(() => { var pet = Application.Current.MainWindow; var was = pet.Left; pet.Left = SystemParameters.WorkArea.Left - pet.ActualWidth * 0.2; return (was, pet.ActualWidth); });
        await Task.Delay(300);
        ok(await Ui(() => Win().Left > Application.Current.MainWindow.Left + wide * 0.5 && Win().Left + Win().Width < SystemParameters.WorkArea.Right), "她走到屏幕左边：图跟着换到她右边，不出屏", await Ui(() => $"她 {Application.Current.MainWindow.Left:0}，图 {Win().Left:0}"));
        await Show("虚构满幅"); await snap("桌面表情_右边", () => (FrameworkElement)Get(pop, "Stage"));
        await Ui(() => Application.Current.MainWindow.Left = left);

        // ---- 菜单、输入框开着：让开 ----
        await Ui(() => _main.ToolBar.Show());
        bool aside = await Soon(() => { Rect at = new Rect(Picture().TranslatePoint(new Point(), Win()), new Size(Picture().Width, Picture().Height)); var pet = Application.Current.MainWindow; return Win().Left + at.Right <= pet.Left || Win().Left + at.Left >= pet.Left + pet.ActualWidth; }, 3);
        ok(aside, "菜单和输入框开着：图让到她窗口外面，不盖住输入框", await Ui(() => $"她 {Application.Current.MainWindow.Left:0}，图 {Win().Left:0} 宽 {Win().Width:0}"));
        await Ui(() => _main.ToolBar.Visibility = Visibility.Collapsed);

        // ---- 点一下收、全屏收、关掉收 ----
        await Ui(() => ((FrameworkElement)Get(pop, "Stage")).RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent }));
        ok(await Soon(() => !Win().IsVisible && Picture().Background == null, 3), "点一下就收，图也放掉", null);
        await Show("虚构满幅"); _full = true;
        ok(await Soon(() => !Win().IsVisible, 3), "他切到全屏：马上收", null);
        await (Task<string>)Call(Get(Get(mod, "Kernel"), "Console"), "RunAsync", "桌面表情 虚构满幅"); await Task.Delay(500);
        string no = await (Task<string>)Call(desk, "Try"); ok(!await Ui(Open) && no?.Contains("你正在全屏") == true, "全屏时不冒，他亲手点的说得出原因", no); _full = false;

        // ---- 跟着话冒 ----
        Change("chatPicChance", 100); Change("chatPicGap", 0);
        string state = await turn("今天真开心", "[闪亮]我也是！[发图：虚构满幅]");
        ok(state.Contains("[发图：名字]") && state.Contains("虚构满幅（自己加的图，开心时用）") && !state.Contains("聊天页里看得到"), "没开着聊天页也给她挑，自己加的图在里头", state);
        ok(await Soon(() => Name() == "虚构满幅" && _main.MsgBar is MessageBar { IsVisible: true } b && b.TText.Text == "我也是！", 20), "图跟着气泡一起冒在桌面上，气泡里没有记号", await Ui(Name));
        await Ui(() => Call(pop, "Gone"));
        await Ui(() => T("LolisChat.Plugin.MainPanel").GetMethod("Open", Any).Invoke(null, new[] { mod, "聊天" }));
        await turn("再来", "[闪亮]来啦。[发图：虚构抠图]"); await Soon(() => _main.MsgBar is MessageBar { IsVisible: true } b && b.TText.Text == "来啦。", 20); await Task.Delay(600);
        ok(!await Ui(Open), "开着聊天页：图在聊天页里，桌面上不重复", await Ui(Name));
        await Ui(() => { foreach (var w in Application.Current.Windows.OfType<Window>().Where(w => w != _panel && w.Title.StartsWith("LolisChat · ") && w.IsVisible).ToList()) w.Close(); });

        // ---- 再来一张、病着 ----
        int sent; lock (Bodies) sent = Bodies.Count;
        state = await turn("再来一张", "[闪亮]给你。[发图：虚构动图]");
        lock (Bodies) ok(Bodies.Count == sent + 1, "给她挑图不另发请求：一句话还是一次", (Bodies.Count - sent).ToString());
        ok(state.Contains("他想看你发表情图") && await Soon(() => Name() == "虚构动图", 20), "刚发过图，他说「再来一张」：当他还要，桌面上换成新的那张", state);
        await Ui(() => Call(pop, "Gone"));
        async Task Body(IGameSave.ModeType mode) { await Ui(() => _main.Core.Save.Mode = mode); await Soon(() => { Call(Get(Get(mod, "Kernel"), "World"), "Refresh", DateTime.Now); return (string)Get(Get(Get(Get(mod, "Kernel"), "World"), "Current"), "Mode") == mode.ToString(); }, 5); }
        var well = await Ui(() => _main.Core.Save.Mode);
        await Body(IGameSave.ModeType.Ill); state = await turn("哈哈哈", "[自若]嗯。");
        ok(Call(Get(mod, "Pics"), "Mood").ToString() == "Unwell" && !state.Contains("[发图：名字]"), "她病着：手上只有欢快的图，就不给她挑", Call(Get(mod, "Pics"), "Mood") + state);
        await Body(IGameSave.ModeType.Happy); state = await turn("哈哈哈", "[自若]嗯。");
        ok(Call(Get(mod, "Pics"), "Mood").ToString() == "Bright" && state.Contains("[发图：名字]"), "她状态开心：照给", Call(Get(mod, "Pics"), "Mood") + state);
        await Body(well);
        string rows = ReadShared(Path.Combine(_root, "data", "logs", "log.txt"));
        ok(rows.Contains("张挑（他要的") && rows.Contains("张挑（对得上他的话，配 tease happy") && !rows.Contains("张挑（哈哈哈"), "日志写着给了几张、因为什么，不写他的原话", string.Join("｜", rows.Split('\n').Where(l => l.Contains("张挑（"))));

        // 小号卡片的短边可能放不下两个圆角和尾巴，左右摆扁图、上方摆长图都要画得出来。
        await Ui(() =>
        {
            var side = T("LolisChat.Features.Expression.BubblePlace+Side");
            foreach (string where in new[] { "Left", "Right", "Above" })
            {
                bool above = where == "Above";
                var image = new WriteableBitmap(above ? 50 : 300, above ? 300 : 50, 96, 96, PixelFormats.Bgra32, null);
                var art = Activator.CreateInstance(T("LolisChat.Plugin.PicArt"), new BitmapSource[] { image }, new[] { TimeSpan.Zero });
                Call(pop, "Dress", art, "虚构窄图", 72d);
                string what = "小号窄图的尾巴能画出来：" + where;
                try
                {
                    var tip = (Point)Call(pop, "Outline", 0d, 0d, Enum.Parse(side, where), 0d);
                    ok(above ? tip.X > 0 && tip.X < 46 : tip.Y > 0 && tip.Y < 46, what, tip.ToString());
                }
                catch (System.Reflection.TargetInvocationException ex) { ok(false, what, ex.InnerException?.Message); }
            }
            Call(pop, "Gone");
        });

        // ---- 怪图片：坏的、特别窄长的、特别大的、改了后缀的 ----
        string odd = Path.Combine(mine, "难过"); Directory.CreateDirectory(odd);
        File.WriteAllText(Path.Combine(odd, "虚构坏图.png"), "不是图片"); File.WriteAllBytes(Path.Combine(odd, "虚构半截.gif"), File.ReadAllBytes(Path.Combine(mine, "开心/虚构动图.gif")).Take(900).ToArray());
        await Task.Run(() =>
        {
            void Plain(string file, int w, int h) { int row = (w + 7) / 8; var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.BlackWhite, null, new byte[row * h], row))); using var f = File.Create(Path.Combine(odd, file)); enc.Save(f); }
            Plain("虚构窄长.png", 12, 9000); Plain("虚构巨幅.png", 12000, 12000);
        });
        var clock = System.Diagnostics.Stopwatch.StartNew(); long before = GC.GetTotalAllocatedBytes(); var got = new List<string>();
        foreach (string name in new[] { "虚构窄长", "虚构巨幅", "虚构坏图", "虚构半截" })
        {
            var small = await (Task<BitmapSource>)Call(Get(mod, "Pics"), "Load", name);
            string shown = await Show(name) == name ? await Ui(() => $"{Picture().Width:0}×{Picture().Height:0}") : "没冒";
            got.Add($"{name}：聊天 {(small == null ? "没有" : small.PixelWidth + "×" + small.PixelHeight)}，桌面 {shown}"); await Ui(() => Call(pop, "Gone"));
            if (name is "虚构窄长" or "虚构巨幅") ok(small != null && small.PixelHeight <= 220 * 4 && small.PixelWidth <= 220 && shown != "没冒", name + "：解得出，也不会解得没边", got[^1]);
            else ok(shown == "没冒" || small != null, name + "：不冒，别的照常", got[^1]);
        }
        Console.WriteLine("    怪图片一共用了 " + clock.ElapsedMilliseconds + " 毫秒：" + string.Join("；", got));
        Directory.Delete(odd, true);
        ok(await Show("虚构满幅") == "虚构满幅", "坏图之后，好图照样冒", await Ui(Name)); await Ui(() => Call(pop, "Gone"));

        // ---- 隔一阵自己冒 ----
        object World() { var w = Call(Call(Get(Get(mod, "Kernel"), "World"), "Refresh", DateTime.Now), "<Clone>$"); Set(w, "QuietHours", false); SetField(Get(Get(mod, "Kernel"), "World"), "_current", w); return w; }   // 台架里整天都算安静时段：这儿当作不是
        async Task Beat() { SetField(desk, "_next", (DateTime?)DateTime.Now.AddHours(-1)); await (Task)Call(desk, "Tick", World()); }
        string Hold() => (string)T("LolisChat.Features.Expression.DeskPics").GetMethod("Hold", Any).Invoke(null, new[] { World() });
        await Beat(); ok(!await Ui(Open), "刚说过话：到点了也先不冒", null);
        await Ui(() => _main.MsgBar.ForceClose()); _skew += TimeSpan.FromMinutes(5);
        ok(await Soon(() => Hold() == null, 5), "过一会儿没在说话了", Hold());
        await Beat(); ok(await Soon(Open), "到点了：自己冒一张，不问模型", null);
        int asked; lock (Bodies) asked = Bodies.Count; await Ui(() => Call(pop, "Gone")); await Beat(); await Task.Delay(300);
        lock (Bodies) ok(Bodies.Count == asked, "自己冒的不发请求", null);

        // ---- 取图要花一点时间：这工夫里变了 ----
        Task Clear() => Ui(() => { _main.MsgBar.ForceClose(); _main.ToolBar.Visibility = Visibility.Collapsed; Call(pop, "Gone"); });   // 钟拨过，她可能自己又说了一句
        await Clear();
        Task coming = await Ui(() =>
        {
            Task load = Beat();
            var late = World();
            Set(late, "QuietHours", true);
            return load;
        });
        await coming;
        ok(!await Ui(Open) && (DateTime?)GetField(desk, "_next") < DateTime.Now, "取图时进入安静时段，先不冒且仍留一张", await Ui(Name));
        await Clear(); coming = Beat(); await Ui(() => _main.ToolBar.Show()); await coming; await Task.Delay(300);
        ok(!await Ui(Open) && (DateTime?)GetField(desk, "_next") < DateTime.Now, "取图的工夫他打开了菜单：先不冒，这张还欠着", GetField(desk, "_next")?.ToString());
        await Clear(); coming = Beat(); await Ui(() => Change("deskPics", false)); await coming; await Task.Delay(300);
        ok(!await Ui(Open), "取图的工夫他关了开关：不冒", await Ui(Name));
        Change("deskPics", true); await Soon(Open); await Clear();
        SetField(desk, "_next", (DateTime?)DateTime.Now.AddDays(3)); await (Task)Call(desk, "Tick", World());
        ok(await Soon(Open, 3) && (DateTime?)GetField(desk, "_next") < DateTime.Now.AddHours(1), "电脑的钟往回拨了三天：不会三天都不冒", $"{GetField(desk, "_next")}，占着 {await Ui(() => Call(desk, "Taken"))}");

        // ---- 设置页 ----
        var probe = new HarmonyLib.Harmony("lolischat.rig.mine");
        var scan = T("LolisChat.Plugin.ChatPicModule").GetProperty("MineCount", Any).GetGetMethod(true);
        probe.Patch(scan, new HarmonyLib.HarmonyMethod(typeof(Program).GetMethod(nameof(MineScanned), Any)));
        await Ui(() => GoPage("表现"));
        bool counted = await Soon(() => _mineRead && Words((FrameworkElement)PageBody).Contains("已添加 3 张图片"));
        probe.Unpatch(scan, HarmonyLib.HarmonyPatchType.Prefix, probe.Id);
        ok(counted && !_mineOnUi, "设置页在后台数自加表情，不在界面线程遍历目录", null);
        string look = await Ui(() => Words((FrameworkElement)PageBody));
        ok(look.Contains("桌面表情") && look.Contains("图片大小") && look.Contains("出现频率") && look.Contains("已添加 3 张图片"), "设置「表现」有一张「桌面表情」；自己加的图数得出几张", look);
        foreach (string card in new[] { "发表情", "桌面表情" }) await snap("设置卡_" + card, () => Up(Inside(PageBody).OfType<TextBlock>().First(t => t.Text == card)));
        static FrameworkElement Up(DependencyObject at) { while (at is not Border { ActualWidth: > 300 } && VisualTreeHelper.GetParent(at) is { } up) at = up; return (FrameworkElement)at; }
        await Ui(() => Call(pop, "Gone")); await Ui(() => _main.State = VPet_Simulator.Core.Main.WorkingState.Sleep); await Ui(World);
        ok(await Soon(() => { World(); return Call(Get(mod, "Pics"), "Mood").ToString() == "Asleep"; }, 5), "她睡着了", World().ToString());
        await Beat(); ok(!await Ui(Open), "睡着时不自己冒", null);
        string why = await (Task<string>)Call(desk, "Try"); ok(why == null && await Ui(Open), "睡着时他亲手点「预览一张」：照样冒", why);
        await Ui(() => Call(pop, "Gone")); Directory.Move(mine, mine + "_先挪开"); why = await (Task<string>)Call(desk, "Try"); Directory.Move(mine + "_先挪开", mine);
        ok(why?.Contains("暂无可用图片") == true && !await Ui(Open), "一张图都没有：说得出原因", why); _main.State = VPet_Simulator.Core.Main.WorkingState.Nomal;
        await Show("虚构满幅"); Change("deskPics", false);
        ok(await Soon(() => !Win().IsVisible, 3), "关掉开关：马上收", null);
        await Beat(); await Task.Delay(300); ok(!await Ui(Open), "关着就不冒", null);

        // ---- 右键菜单 ----
        await Ui(() => ((VPet_Simulator.Windows.Interface.MainPlugin)mod).LoadDIY());
        Task Click() => Ui(() => _main.ToolBar.MenuDIY.Items.OfType<MenuItem>().First(m => m.Header as string == "小功能").Items.OfType<MenuItem>().First(m => m.Header as string == "发个表情").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)));
        bool Card() => (bool)T("LolisChat.Plugin.CornerCards").GetMethod("Has", Any).Invoke(null, new object[] { "deskpic" });
        await Click(); ok(await Soon(Open), "菜单「发个表情」：开关关着也马上来一张", null); ok(!await Ui(Card), "发出来了就不弹卡", null);
        await Ui(() => Call(pop, "Gone")); Directory.Move(mine, mine + "_先挪开"); await Click();
        ok(await Soon(Card, 5) && !await Ui(Open), "一张图都没有：弹一张卡说原因", null); Directory.Move(mine + "_先挪开", mine);
        await Ui(() => T("LolisChat.Plugin.CornerCards").GetMethod("CloseAll", Any).Invoke(null, null));
    }
}
