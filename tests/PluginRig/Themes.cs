using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VPet_Simulator.Core;

/// <summary>
/// 皮肤带上 VPet 自己的界面、皮肤上会动的那几样、她身边的小卡片穿皮肤。VPet 换主题照它的写法来：把主题文件里每一行写进全局资源。
///   PluginRig shop &lt;dll 文件夹&gt; &lt;工作文件夹&gt;    PART=主题
/// </summary>
internal static partial class Program
{
    private const string PurpleTheme = "purple#混色紫:|image#default:|\nPrimary#FFCE93D8:|\nPrimaryLight#FFE1BEE7:|\nPrimaryLighter#FFF3E5F5:|\nPrimaryDark#FFAB47BC:|\nPrimaryDarker#FF8E24AA:|\nPrimaryText#FF000000:|\n"
        + "Secondary#FFB39DDB:|\nSecondaryLight#FFD1C4E9:|\nSecondaryLighter#FFEDE7F6:|\nSecondaryDark#FF7E57C2:|\nSecondaryDarker#FF5E35B1:|\nSecondaryText#FF000000:|\n"
        + "DARKPrimary#FF7B1FA2:|\nDARKPrimaryLight#FF8E24AA:|\nDARKPrimaryLighter#FFAB47BC:|\nDARKPrimaryDark#FF6A1B9A:|\nDARKPrimaryDarker#FF4A148C:|\nDARKPrimaryText#FFFFFFFF:|\nShadowColor#CE93D8:|\n";

    /// <summary>VPet 的 LoadTheme 做的事。</summary>
    private static void VPetTheme(string file)
    {
        var into = Application.Current.Resources;
        foreach (string line in file.Replace("\r", "").Split('\n').Skip(1).Where(l => l.Contains('#')))
        {
            string name = line.Substring(0, line.IndexOf('#')), hex = line.Substring(line.IndexOf('#') + 1).TrimEnd('|', ':');
            var color = (Color)ColorConverter.ConvertFromString("#" + hex);
            into[name] = name == "ShadowColor" ? color : new SolidColorBrush(color);
        }
        foreach (string name in new[] { "Primary", "Secondary", "DARKPrimary" })
            foreach (var (end, alpha) in new[] { ("Trans", 204), ("Trans4", 44), ("TransA", 170), ("TransE", 238) })
            {
                var c = ((SolidColorBrush)into[name]).Color;
                into[name + end] = new SolidColorBrush(Color.FromArgb((byte)alpha, c.R, c.G, c.B));
            }
    }

    private static async Task Themes(object mod)
    {
        void Ok(bool ok, string what, string got = null) { Console.WriteLine((ok ? "通过" : "不对") + "  " + what + (ok || got == null ? "" : "\n    实际：" + got)); if (!ok) _wrong++; }
        object looks = Get(mod, "Looks"), section = Call(Get(Get(mod, "Kernel"), "Settings"), "Section", T("LolisChat.Features.Bond.LooksConfig"));
        var app = Application.Current.Resources;
        Color Hex(string c) => (Color)ColorConverter.ConvertFromString(c);
        Task<Color> App(string name) => Ui(() => app[name] is Color c ? c : ((SolidColorBrush)app[name]).Color);
        async Task Wear(string kind, string id) { await Ui(() => Call(looks, "Wear", Enum.Parse(T("LolisChat.Features.Bond.LookKind"), kind), id)); await Ui(() => { }); await Task.Delay(120); }
        bool Setting(string name) => (bool)Get(Get(section, "Value"), name);
        async Task Switch(string name, bool on) { SetSection(section, name, on); await Ui(() => { }); await Task.Delay(120); }
        async Task Theme(string file) { await Ui(() => VPetTheme(file)); await Task.Delay(250); }
        Dictionary<string, object> All() => app.Keys.OfType<string>().Where(k => k.StartsWith("Primary") || k.StartsWith("Secondary") || k.StartsWith("DARKPrimary") || k == "ShadowColor").ToDictionary(k => k, k => app[k]);
        bool Same(Dictionary<string, object> a, Dictionary<string, object> b) => a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var v) && (ReferenceEquals(v, p.Value) || v is Color && v.Equals(p.Value)));

        await Ui(() => { Dress(app); });
        string ours = File.ReadAllText(Path.Combine(Env("LOLIS_REPO", ""), "mod", "theme", "lolischat.lps")), blue = PurpleTheme.Replace("purple#混色紫", "default#原版默认").Replace("7B1FA2", "1E88E5").Replace("CE93D8", "81D4FA");
        await Theme(blue);
        var typing = (FrameworkElement)Get(mod, "TalkBox");
        await Ui(() => _main.ToolBar.MainGrid.Children.Add(typing));
        string Tints() => string.Join("、", All().Keys.OrderBy(k => k).Select(k => k + " " + typing.TryFindResource(k)));
        string box = await Ui(Tints);
        var was = await Ui(All);
        ((System.Collections.IList)Get(Get(Get(mod, "Quests"), "State"), "Stickers")).Clear();
        Give(60);

        // ---------------- VPet 界面跟着皮肤 ----------------
        Ok(Setting("SyncVPet") && Same(was, await Ui(All)), "没穿皮肤：VPet 自己的颜色一个不动");
        await Wear("Panel", "p-wood");
        var green = (SolidColorBrush)await Ui(() => T("LolisChat.Plugin.Wardrobe").GetMethod("Panel", Any, null, new[] { typeof(string) }, null).Invoke(null, new object[] { "p-wood" }) is var d ? Get(d, "Accent") : null);
        Ok(await App("DARKPrimary") == green.Color && (await App("PrimaryTrans")).A == 204 && await App("PrimaryLighter") != Hex("#F3E5F5") && await App("ShadowColor") == await App("PrimaryDark") && await App("PrimaryText") == Colors.Black, "穿上皮肤：VPet 的主题色跟着换，透明的几种、阴影也换，字色不动", $"{await App("DARKPrimary")} {green.Color}");
        Ok(await Ui(Tints) == box, "她头顶的输入框还是 VPet 原来的颜色：只归对话框样式管", box + "\n" + await Ui(Tints));
        await Wear("Panel", "p-bloom");
        var pink = await App("DARKPrimary");
        await Wear("Panel", null);
        Ok(pink != green.Color && Same(was, await Ui(All)) && await Ui(Tints) == box && await Ui(() => typing.Resources.Count == 0), "换一件跟着变；脱掉：VPet 的颜色原样还回去，输入框上盖的也拿掉");
        await Wear("Panel", "p-bloom"); await Switch("SyncVPet", false);
        Ok(Same(was, await Ui(All)), "开关关掉：当场还原，皮肤还穿着");
        await Switch("SyncVPet", true);
        Ok(await App("DARKPrimary") == pink, "再打开：当场换上");
        await Theme(PurpleTheme);
        Ok(!Setting("SyncVPet") && await App("DARKPrimary") == Hex("#7B1FA2") && await App("PrimaryLighter") == Hex("#F3E5F5"), "他在 VPet 里另选了主题：以那边为准，开关自己关掉", $"{Setting("SyncVPet")} {await App("DARKPrimary")}");
        await Theme(ours);
        Ok(Setting("SyncVPet") && await App("DARKPrimary") == pink, "选我们那份主题：又跟着皮肤，开关自己打开", $"{Setting("SyncVPet")} {await App("DARKPrimary")} {pink}");
        await Wear("Panel", null);
        Ok(await App("DARKPrimary") == Hex("#5B6B85"), "选着我们那份、没穿皮肤：是 LolisChat 平常那身颜色");
        await Theme(PurpleTheme);
        Ok(Setting("SyncVPet") && await App("DARKPrimary") == Hex("#7B1FA2"), "没穿皮肤时换 VPet 主题：两不相干，开关不动");
        await Theme(blue); was = await Ui(All);

        // ---------------- 会动的那几样 ----------------
        Window Panel() => Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.GetType().Name == "MainPanel" && w.IsVisible);
        object Stage() => Inside(Panel()).Select(e => e.GetValue((DependencyProperty)T("LolisChat.Plugin.LiveStage").GetField("HereProperty", Any).GetValue(null))).FirstOrDefault(x => x != null);
        List<object> Bits() => ((System.Collections.IEnumerable)GetProp(Stage(), "Bits")).Cast<object>().ToList();
        async Task<string> Now() { await Task.Delay(1300); return await Ui(() => $"{string.Join("+", Bits().Select(b => b.GetType().Name.Replace("Bit", "")))} {((bool)GetProp(Stage(), "Moving") ? "动" : "停")}"); }
        async Task Open(string tab) { await Ui(() => T("LolisChat.Plugin.MainPanel").GetMethod("Open", Any).Invoke(null, new object[] { mod, tab })); await Task.Delay(400); }
        async Task Is(string want, string what) { string got = await Now(); Ok(got == want, what, got); }
        await Open("聊天");
        await Is(" 停", "原来的样子：什么都不动");
        // 淡字和光标对齐：VPet 给所有输入框都留了内边距，光标会比淡字靠右，压在第一个字上
        string Off(DependencyObject under)
        {
            var typed = Inside(under).OfType<TextBox>().First(t => t.IsVisible && !t.IsReadOnly);
            var water = ((Grid)typed.Parent).Children.OfType<TextBlock>().First();
            var caret = typed.TranslatePoint(typed.GetRectFromCharacterIndex(0).TopLeft, water);
            return Math.Abs(caret.X) <= 0.6 && Math.Abs(caret.Y) <= 0.6 ? null : $"光标比淡字偏右 {caret.X:0.#}、偏下 {caret.Y:0.#}";
        }
        string off = await Ui(() => Off(Panel()));
        Ok(off == null, "聊天页空着时：光标停在淡字前面，不压着字", off);
        off = await Ui(() =>
        {
            var reply = (FrameworkElement)T("LolisChat.Plugin.PaperCard").GetMethod("Reply", Any).Invoke(null, new[] { Activator.CreateInstance(T("LolisChat.Plugin.CornerCard"), true), null });
            var w = new Window { Content = reply, Width = 300, Height = 100, ShowActivated = false, ShowInTaskbar = false };
            w.Show(); w.UpdateLayout();
            try { return Off(reply); } finally { w.Close(); }
        });
        Ok(off == null, "角落卡片「回她一句」也一样", off);
        string looksFile = Path.Combine(_root, "data", "state", "looks.json");
        async Task<string> Worn() => await Ui(() => (string)Call(looks, "Worn", Enum.Parse(T("LolisChat.Features.Bond.LookKind"), "Panel")));
        await Wear("Panel", "p-sea"); Ok(await Worn() == null, "没换到手的：穿不上", await Worn());
        await Wear("Panel", "p-moon");
        string lent = await Command(mod, "装扮 全开");
        Ok(lent.StartsWith("已全部解锁") && !Regex.IsMatch(await Command(mod, "装扮"), "小烟花|烟火人间"), "全开：都能换上试，还没到的节日不在里面", lent);
        foreach (var (id, bits) in new[] { ("p-confetti", "Fall"), ("p-nest", "Walker"), ("p-bloom", "Fall"), ("p-wood", "Fall"), ("p-moon", "Stars"), ("p-sea", ""), ("p-notebook", "Flyer"), ("p-sunny", "Light") })
        {
            await Wear("Panel", id);
            await Is(bits + " 动", $"{id}：该动的动着");
        }
        Ok(await Worn() == "p-sunny" && File.ReadAllText(looksFile) is var kept && kept.Contains("p-moon") && !kept.Contains("p-sunny"), "借来穿的不存，存着的还是他自己的那件", File.ReadAllText(looksFile));
        await Wear("Panel", null); Ok(await Worn() == null && File.ReadAllText(looksFile).Contains("p-moon"), "全开时换回原来的：也不存", await Worn());
        await Command(mod, "装扮 收回"); await Is("Stars 动", "收回：回到他自己选着的（月夜）");
        Ok(await Worn() == "p-moon", "身上是自己那件", await Worn());
        await Wear("Panel", "p-nest"); await Task.Delay(1300);
        Ok(await Ui(() => new[] { "Back", "Front", "Trim" }.All(n => GetProp(Stage(), n) is UIElement { IsHitTestVisible: false })), "不挡鼠标");
        object Composer() => Inside(Panel()).OfType<FrameworkElement>().FirstOrDefault(e => e.GetType().Name == "Composer" && e.IsVisible);
        double room = await Ui(() => ((FrameworkElement)Composer()).Margin.Top);
        Ok(room >= 32, "小猫走在输入卡片上头：上面给它空出一条", $"{room}");
        await Open("回忆册"); await Open("聊天");
        double X() => (double)GetProp(GetProp(Bits()[0], "Cat"), "X");
        Ok(!double.IsNaN(await Ui(X)), "小猫站上来了");
        UIElement Paw() => ((Panel)GetProp(Stage(), "Hands")).Children.Cast<UIElement>().Single();
        string Does() => GetProp(GetProp(Bits()[0], "Cat"), "Does").ToString();
        int Wisps() => (int)GetProp(Bits()[0], "Wisping");
        void Pet() => Paw().RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
        Ok(await Ui(() => Paw() is FrameworkElement { IsHitTestVisible: true, Visibility: Visibility.Visible, ActualWidth: < 60, ActualHeight: < 50 } p && Math.Abs(p.TranslatePoint(new Point(p.ActualWidth / 2, 0), (UIElement)Composer()).X - X()) < 3), "点得着的只有小猫那一小块，跟着它走");
        if (await Ui(Does) == "Nap") for (int i = 0; i < 3; i++) await Ui(Pet);
        await Ui(Pet); Ok(await Ui(Does) == "Pet" && await Ui(Wisps) >= 3, "点它一下：高兴，冒几颗小心", $"{await Ui(Does)} {await Ui(Wisps)}");
        await Task.Delay(450); await Snap(() => (FrameworkElement)Panel().Content, "小猫_摸一下");
        Ok(await Soon(() => Does() != "Pet" && Wisps() == 0, 6), "过一会儿自己接着待着");
        // 点完马上切走：不能一直挂着屏幕刷新空转
        await Ui(Pet); await Task.Delay(150); bool quick = await Ui(() => (bool)GetProp(Stage(), "Quick"));
        await Open("回忆册"); Ok(quick && !await Ui(() => (bool)GetProp(Stage(), "Quick")) && await Ui(() => Paw().Visibility) == Visibility.Collapsed, "点它时走得快，切到别的栏马上慢下来，那边也点不着它", $"{quick}"); double before = await Ui(X); await Task.Delay(600);
        Ok(await Ui(X) == before, "没有输入卡片的一栏：小猫不在", $"{before}");
        await Open("聊天"); await Command(mod, "装扮 全开"); await Wear("Panel", "p-notebook"); await Task.Delay(1500);
        Ok(await Soon(() => (int)GetProp(Bits()[0], "Aloft") > 0 && (bool)GetProp(Stage(), "Quick"), 6), "纸飞机在飞：跟着屏幕刷新走");
        await Wear("Panel", null); await Task.Delay(1300); Ok(!await Ui(() => (bool)GetProp(Stage(), "Quick")), "脱下来：不再跟着刷新"); await Command(mod, "装扮 收回");
        object Svg(string body) { try { return T("LolisChat.Plugin.SvgArt").GetMethod("Read", Any).Invoke(null, new object[] { "a.svg", System.Text.Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 40 20\">" + body + "</svg>") }); } catch (System.Reflection.TargetInvocationException e) { return e.InnerException.GetType().Name + "：" + e.InnerException.Message; } }
        const string soft = "<defs><radialGradient id=\"a\" cx=\"1e999\"><stop offset=\"0\" stop-color=\"#FFCC00\"/><stop offset=\"100%\" stop-color=\"#FFCC00\" stop-opacity=\"0\"/></radialGradient><linearGradient id=\"b\"><stop stop-color=\"啊\"/></linearGradient></defs>";
        Ok(GetProp(Svg(soft + "<circle cx=\"10\" cy=\"10\" r=\"8\" fill=\"url(#a)\"/>"), "Drawn") is Rect { Width: 16, Height: 16 } && Svg("<rect width=\"4\" height=\"4\" fill=\"url(#a)\"/>") is string lost && lost.StartsWith("FormatException"), "svg 里的渐变认得；没写的、别的花纹说清楚不认");
        Ok(Svg(soft + "<rect width=\"4\" height=\"4\" fill=\"url(#b)\"/>") is string bad && bad.StartsWith("FormatException"), "渐变颜色写错：用到了才报");
        Ok(GetProp(Svg("<rect x=\"40\" width=\"4\" height=\"4\" fill=\"#FFCC00\"/>"), "Drawn") is Rect { Width: 40, Height: 20 }, "只贴着边、等于没画的：按画幅算大小");
        Ok(Svg("<rect x=\"90\" width=\"4\" height=\"4\" fill=\"#FFCC00\"/>") is string far && far.Contains("外面") && Svg("<rect width=\"4\" height=\"0\" fill=\"#FFCC00\"/>") is string flat && flat.Contains("空的") && Svg("<rect width=\"4\" height=\"1e9\" fill=\"#FFCC00\"/>") is string tall && tall.Contains("太大"), "画在外面的、扁成一条线的、大得没边的：说清楚哪儿不对");
        await Wear("Panel", "p-confetti");
        await Open("聊天"); await Is("Fall 动", "碎彩纸在落");
        _full = true; await Soon(() => (bool)Get(Get(Get(Get(mod, "Kernel"), "World"), "Current"), "Fullscreen"), 8);
        await Is("Fall 停", "他在全屏：停在原地");
        _full = false; await Soon(() => !(bool)Get(Get(Get(Get(mod, "Kernel"), "World"), "Current"), "Fullscreen"), 8);
        await Is("Fall 动", "退出全屏：接着落");
        await Switch("Falling", false); await Is(" 停", "设置里关了：不画");
        Ok(await Ui(() => ((FrameworkElement)Composer()).Margin.Top) < room, "上面那一条也收回去");
        await Switch("Falling", true); await Is("Fall 动", "再打开就回来");
        foreach (string id in new[] { "p-confetti", "p-bloom", "p-wood" })
        {
            await Wear("Panel", id); await Task.Delay(1300);
            foreach (string tab in id == "p-confetti" ? new[] { "聊天", "回忆册", "日历", "小铺" } : new[] { "回忆册" })
            {
                await Ui(() => T("LolisChat.Plugin.MainPanel").GetMethod("Open", Any).Invoke(null, new object[] { mod, tab })); await Task.Delay(400);
                await Snap(() => (FrameworkElement)Panel().Content, $"飘落_{id}_{tab}");
            }
        }
        if (Env("LOAD_SECONDS", "") is { Length: > 0 } s) await Cost(int.Parse(s));

        // ---------------- 小游戏的卡片 ----------------
        Window Card() => Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.Title == "LolisChat 小游戏" && w.IsVisible);
        await Wear("Panel", "p-nest");
        await Command(mod, "小游戏 猜拳");
        Ok(await Soon(() => _main.Dispatcher.Invoke(() => Card() != null), 6), "开一局");
        Color Border() => ((SolidColorBrush)((Border)Card().Content).BorderBrush).Color;
        Ok(await Ui(Border) == Hex("#E8DDCF") && await Ui(() => ((Border)Card().Content).Background is DrawingBrush), "和她玩的卡片：穿着主面板那一身，底、边、花边都是");
        await Snap(() => (FrameworkElement)Card().Content, "小游戏_猫窝");
        await Wear("Panel", "p-confetti"); await Task.Delay(1300);
        Ok(await Ui(Border) == Hex("#E4E5EC"), "开着的时候换皮肤：跟着换");
        await Snap(() => (FrameworkElement)Card().Content, "小游戏_碎彩纸");
        await Wear("Panel", null); await Task.Delay(1300);
        await Snap(() => (FrameworkElement)Card().Content, "小游戏_原来的");

        await Wear("Panel", "p-wood");
        await Ui(() => ((IDisposable)looks).Dispose());
        Ok(Same(was, await Ui(All)), "LolisChat 收工：VPet 的颜色还回去");

        void Give(int upTo)
        {
            var type = T("LolisChat.Features.Bond.Sticker"); var book = (System.Collections.IList)Get(Get(Get(mod, "Quests"), "State"), "Stickers");
            while (book.Count < upTo) { object x = Activator.CreateInstance(type); Set(x, "Title", "虚构的委托"); Set(x, "Comment", "编的一句评语"); Set(x, "QuestId", "x" + book.Count); Set(x, "At", Fixed); book.Add(x); }
        }
        // 飘着、不飘各看几秒，整个进程占单核多少
        // 停在聊天那一栏，每款各量一段（LOAD_SECONDS=几秒，ONLY=p-bloom,,p-bloom 只量这几款，空着的是原来的）：原来的、积了一阵子的
        async Task Cost(int seconds)
        {
            await Command(mod, "装扮 全开"); await Open("聊天");
            foreach (string id in Env("ONLY", "") is { Length: > 0 } only ? only.Split(',').Select(x => x.Length == 0 ? null : x) : new[] { null, "p-confetti", "p-nest", "p-bloom", "p-wood", "p-moon", "p-sea", "p-notebook", "p-sunny", null })
            {
                await Wear("Panel", id); await Task.Delay(2500);
                using var me = Process.GetCurrentProcess(); var cpu = me.TotalProcessorTime; var clock = Stopwatch.StartNew();
                await Task.Delay(TimeSpan.FromSeconds(seconds)); me.Refresh();
                Console.WriteLine($"{id ?? "原来的"}：单核 {(me.TotalProcessorTime - cpu).TotalSeconds / clock.Elapsed.TotalSeconds * 100:0.00}%，画图档次 {await Ui(() => RenderCapability.Tier >> 16)}");
            }
            await Command(mod, "装扮 收回");
        }
    }

    private static void SetSection(object section, string name, bool on)
    {
        var type = Get(section, "Value").GetType();
        var set = typeof(Program).GetMethod(nameof(Setter), Any).MakeGenericMethod(type).Invoke(null, new object[] { name, on });
        Call(section, "Update", set);
    }

    private static Action<TConfig> Setter<TConfig>(string name, bool on) => c => Set(c, name, on);

    private static object GetProp(object on, string name) => on.GetType().GetProperty(name, Any).GetValue(on);

    private static async Task Snap(Func<FrameworkElement> what, string name)
    {
        if (Environment.GetEnvironmentVariable("LOLIS_RIG_SHOTS") is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        await Ui(() =>
        {
            var e = what(); e.UpdateLayout();
            var bmp = new RenderTargetBitmap((int)(e.ActualWidth * 1.5), (int)(e.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
            var at = new DrawingVisual();
            using (var c = at.RenderOpen()) c.DrawRectangle(new VisualBrush(e) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(e.RenderSize));
            bmp.Render(at);
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bmp));
            using var f = File.Create(Path.Combine(dir, name + ".png")); png.Save(f);
        });
    }
}
