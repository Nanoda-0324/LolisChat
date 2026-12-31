using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;

/// <summary>
/// 小铺：真插件、真的 VPet 主控件、真的主面板。账算得对不对在 CoreTest 里测，这里看记没记上、点了换没换、穿没穿上、过节送没送到、坏了补不补得回来。
///   PluginRig shop &lt;dll 文件夹&gt; &lt;工作文件夹&gt;
///   PART=小铺 | 退回、没了（同一个工作文件夹再开一次：开之前先把星糖的存档改回换之前、删掉）| 过节 | 内容包（examples/HelloPack 和两个写坏的）
/// </summary>
internal static partial class Program
{
    private static readonly List<IModInfo> _shopMods = new List<IModInfo>();
    private static string ShopFile => Path.Combine(_root, "data", "state", "stars.json");

    /// <summary>开着的 mod：只有文件夹有用。</summary>
    public class ModAt : Quiet
    {
        private DirectoryInfo _dir;
        public static IModInfo Of(string dir) { var m = Create<IModInfo, ModAt>(); ((ModAt)(object)m)._dir = new DirectoryInfo(dir); return m; }
        protected override object Invoke(MethodInfo m, object[] args) => m.Name == "get_Path" ? _dir : m.Name == "get_Name" ? _dir.Name : base.Invoke(m, args);
    }

    private static void ReadyShop(IMainWindow host)
    {
        FakeWindow.Of(host).Give("OnModInfo", (Func<object>)(() => _shopMods.ToArray()));
        if (Part != "内容包") return;
        string repo = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(repo, "examples", "HelloPack"))) repo = Path.GetDirectoryName(repo) ?? throw new DirectoryNotFoundException("没找到 examples/HelloPack");
        _shopMods.Add(ModAt.Of(Path.Combine(repo, "examples", "HelloPack")));
        void Broken(string name, string json) { string d = Directory.CreateDirectory(Path.Combine(_root, "mods", name, "lolischat")).FullName; File.WriteAllText(Path.Combine(d, "pack.json"), json); _shopMods.Add(ModAt.Of(Path.GetDirectoryName(d))); }
        Broken("写坏了", "{ \"id\": \"broken\"\n  \"looks\": [] }");
        Broken("半好半坏", "{ \"id\": \"half\", \"name\": \"半好半坏\", \"looks\": [ { \"id\": \"no\", \"kind\": \"pat\", \"name\": \"没图\", \"art\": [{ \"file\": \"a.svg\" }] }, { \"id\": \"hi\", \"kind\": \"routine\", \"name\": \"连着做\", \"acts\": [\"点头\", \"鼓掌\"] }, { \"id\": \"dark\", \"kind\": \"chat\", \"name\": \"深夜\", \"fill\": \"#202030\", \"edge\": \"#101018\" } ] }");
        Directory.CreateDirectory(Path.Combine(_root, "mods", "别的mod")); _shopMods.Add(ModAt.Of(Path.Combine(_root, "mods", "别的mod")));
    }

    /// <summary>重启之前动一动存档：退回换之前的那版（它自己留着的备份也一起），或者整个没了。</summary>
    private static void SpoilShop()
    {
        if (Part == "退回") foreach (string f in new[] { ShopFile, ShopFile + ".bak" }) File.Copy(Path.Combine(_root, "换之前.json"), f, true);
        if (Part == "没了") foreach (string f in new[] { ShopFile, ShopFile + ".bak" }) File.Delete(f);
    }

    private static void SetShop(object mod, bool on)
    {
        object section = Get(Get(mod, "Settings"), "Quests");
        var change = Delegate.CreateDelegate(typeof(Action<>).MakeGenericType(Get(section, "Value").GetType()), typeof(Program).GetMethod(on ? nameof(ShopOn) : nameof(ShopOff), Any));
        Call(section, "Update", change);
    }
    private static void ShopOn(object quests) => Set(quests, "Shop", true);
    private static void ShopOff(object quests) => Set(quests, "Shop", false);

    private static async Task Shopping(object mod)
    {
        void Ok(bool ok, string what, string got = null) { Console.WriteLine((ok ? "通过" : "不对") + "  " + what + (ok || got == null ? "" : "\n    实际：" + got)); if (!ok) _wrong++; }
        object kernel = Get(mod, "Kernel"), quests = Get(mod, "Quests"), looks = Get(mod, "Looks"), stars = Get(mod, "Stars");
        string Log(string word) => string.Join("\n", ReadShared(Path.Combine(_root, "data", "logs", "log.txt")).Split('\n').Where(l => l.Contains(word)));
        int Have() => (int)Get(stars, "Balance");
        bool Mine(string id) => ((HashSet<string>)Get(stars, "Owned")).Contains(id);
        List<string> Journal() => ((System.Collections.IEnumerable)Call(Get(kernel, "Journal"), "Recent", 500, new[] { "bond.shop" })).Cast<object>().Select(e => (string)Get(e, "Text")).ToList();
        void Happen(string kind, string text, params string[] kv)
        {
            var d = new Dictionary<string, string>();
            for (int i = 0; i < kv.Length; i += 2) d[kv[i]] = kv[i + 1];
            Call(Get(kernel, "Journal"), "Add", kind, text, d, null);
        }
        void Did(string id, string type = "care") => Happen("bond.quest.done", "做完了 " + id, "quest", type, "questId", id);
        void Stick(int upTo)
        {
            var type = T("LolisChat.Features.Bond.Sticker"); var book = (System.Collections.IList)Get(Get(quests, "State"), "Stickers");
            while (book.Count < upTo) { object s = Activator.CreateInstance(type); Set(s, "Title", "虚构的委托"); Set(s, "Comment", "编的一句评语"); Set(s, "QuestId", "x" + book.Count); Set(s, "At", Fixed); book.Add(s); }
            Call(quests, "SaveLocked");
        }
        async Task Pass(int seconds = 31) { Forward(seconds); await Task.Delay(1300); }
        Task<bool> Settled(int have) => Soon(() => Have() == have, 6);
        Border Body() => ((MessageBar)_main.MsgBar).FindName("BorderMain") as Border;
        Color Back() => ((SolidColorBrush)Body().Background).Color;
        Window Panel() => Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.GetType().Name == "MainPanel" && w.IsVisible);
        void Open(string tab) => T("LolisChat.Plugin.MainPanel").GetMethod("Open", Any).Invoke(null, new[] { mod, tab });
        FrameworkElement Tab(string tab) => (FrameworkElement)T("LolisChat.Plugin.MainPanel").GetMethod("Opened", Any).Invoke(null, new object[] { tab });
        Task<string> Page(string tab) => Ui(() => { Open(tab); Panel().UpdateLayout(); return string.Join("｜", Inside(Panel()).OfType<FrameworkElement>().Select(e => e is TextBlock t ? t.Text.Trim() : e is Button { Content: string s } ? s : "").Where(t => t.Length > 0)); });
        // 小铺翻到哪一块：1 商店 2 已拥有 3 图鉴
        async Task<string> Turn(int n) { await Page("小铺"); await Ui(() => Call(Tab("小铺"), "Turn", n)); return await Page("小铺"); }
        // 主面板这会儿的底：把整个窗口画出来，取页面左边空处的一点（透不出来的话就是那一栏自己刷了底）
        Task<Color> Paint() => Ui(() =>
        {
            var e = (FrameworkElement)Panel().Content; e.UpdateLayout();
            var bmp = new RenderTargetBitmap((int)e.ActualWidth, (int)e.ActualHeight, 96, 96, PixelFormats.Pbgra32); bmp.Render(e);
            var px = new byte[4]; bmp.CopyPixels(new Int32Rect((int)((FrameworkElement)GetField(Panel(), "_railBox")).ActualWidth + 5, bmp.PixelHeight / 2, 1, 1), px, 4, 0);
            return Color.FromRgb(px[2], px[1], px[0]);
        });
        Task<Color> Rail() => Ui(() => ((SolidColorBrush)((Border)GetField(Panel(), "_railBox")).Background).Color);
        static bool Worn(string page, string name) => Regex.IsMatch(page, name + "｜[^｜]*｜使用中");   // 名字、一句话、使用中
        Color Hex(string c) => (Color)ColorConverter.ConvertFromString(c);
        // 架上写着这个名字的那一格
        Border Tile(string name) => Inside(Tab("小铺")).OfType<Border>().LastOrDefault(b => b.Child is StackPanel p && p.Children.OfType<TextBlock>().Any(t => t.Text == name) && p.Children.OfType<DockPanel>().Any());
        Task Push(string name, int nth) => Ui(() => Inside(Tile(name)).OfType<Button>().ElementAt(nth).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)));
        Task<string> Price(string name) => Ui(() => Tile(name) is { } t ? ((StackPanel)t.Child).Children.OfType<DockPanel>().Single().Children[0] is Button b ? (string)b.Content : ((TextBlock)((StackPanel)t.Child).Children.OfType<DockPanel>().Single().Children[0]).Text : "没有这一格");   // 价钱先放进去，「试用」在后；换不起的只是一行字
        async Task Buy(string name) { await Push(name, 0); await Push(name, 0); await Task.Delay(300); }
        Window Card() => Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsVisible && w.Content is FrameworkElement b && Inside(b).OfType<TextBlock>().Any(t => t.Text.Contains("专属，给你留着了")));
        string Face() => Card() is { } c ? string.Join("｜", Inside(c).OfType<TextBlock>().Select(t => t.Text).Where(t => t.Length > 0)) : "没有卡片";
        string Pet() { var s = ((MainPlugin)mod).MW.Core.Save; return $"{s.Money} {s.Exp} {s.Likability}"; }
        Task Stand() => Ui(() => { _main.MsgBar.ForceClose(); _main.State = VPet_Simulator.Core.Main.WorkingState.Nomal; _main.DisplayToNomal(); });
        async Task Shot(Func<FrameworkElement> what, string name)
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
        FrameworkElement Whole(string tab) => (FrameworkElement)Get(Tab(tab), "PageContent");
        var sea = (Color)ColorConverter.ConvertFromString("#EDF7FB");

        Set(Get(Get(Get(mod, "Settings"), "Body"), "Value"), "IdleActions", false);
        Set(Get(mod, "ProactiveConfig"), "Enabled", false);
        await Stand();
        string pet = Pet();
        switch (Part)
        {
            case "退回": case "没了": await Reopened(); break;
            case "过节": await Christmas(); break;
            case "内容包": await Guests(); break;
            case "主题": await Themes(mod); break;
            case "出图": case "各页": case "动效": await Portraits(); break;
            default: await Trading(); break;
        }
        Ok(Pet() == pet, "VPet 的钱、经验、好感一点没动", pet + " → " + Pet());
        string errors = Log("出错") + Log("异常") + Log("失败") + Log("没存上");
        Ok(errors.Length == 0, "日志里没有报错", errors);
        await Ui(() => Panel()?.Close());
        Console.WriteLine(_wrong == 0 ? "全部通过" : $"有 {_wrong} 条不对");
        if (_wrong > 0) throw new InvalidOperationException("小铺有不对的");

        // ---------------- 开张、得、换 ----------------

        async Task Trading()
        {
            Color was = await Ui(Back);
            Stick(12); await Pass(45); await Pass();
            Ok(await Settled(48) && Journal().SequenceEqual(new[] { "小铺开张" }) && File.Exists(ShopFile), "开张：12 枚贴纸折 48 颗，事件簿记一条", Have() + " " + string.Join("、", Journal()));
            Did("a"); Did("b"); Did("c"); Did("d"); Did("a"); Did("e", "daily"); Happen("bond.wish", "看一场雪", "reward.level", "0.95");
            Ok(await Settled(48 + 12 + 10 + 100), "四个小委托只算三个，同一个不算两回，今日委托 10，难得的心愿 100", Have() + "\n" + await Command(mod, "星糖"));
            int asked = Count();

            string page = await Page("小铺");
            await Shot(() => (FrameworkElement)Panel().Content, "小铺"); await Shot(() => Whole("小铺"), "小铺_商店");
            Ok(new[] { "170", "海盐", "方格纸", "抹茶", "海边", "100 颗", "60 颗", "120 颗", "还没到", "已拥有 3" }.All(page.Contains) && !page.Contains("爱心配星星") && Regex.Matches(page, "还没到").Count == 1, "商店：几颗、架上的，已经有的不在这儿；还没到的只写「还没到」", page);
            string own = await Turn(2); await Shot(() => Whole("小铺"), "小铺_已拥有");
            Ok(own.Contains("爱心配星星") && own.Contains("奶油") && !Regex.IsMatch(own, "还差|海盐|还没到|颗星糖"), "已拥有：只有到手的", own);
            string guide = await Turn(3); await Shot(() => Whole("小铺"), "小铺_图鉴");
            Ok(new[] { "攒到 10 枚贴纸获得", "猫窝", "15 枚贴纸，还差 3", "海盐", "100 颗" }.All(guide.Contains) && Regex.IsMatch(guide, @"图鉴 3/\d+") && Regex.Matches(guide, "还没到").Count == 2, "图鉴：全部样子，写着怎么来的、怎么得；还没到的只有一格「还没到」", guide);
            await Turn(1);
            Ok(!Regex.IsMatch(page + own + guide + await Command(mod, "星糖") + await Command(mod, "装扮") + await Command(mod, "装扮 试 没有这个") + await Command(mod, "内容包") + Log("星糖"), "雪夜|圣诞|铃铛|雪屋|小烟花|烟火|元旦|红绿格|金边|灯火") && await Command(mod, "装扮 试 雪夜") == await Command(mod, "装扮 试 没有这个"), "还没到的节日是什么，哪儿都不说：界面、调试命令、日志");

            await Push("海盐", 0); string sure = await Price("海盐"); await Task.Delay(4300);
            Ok(sure == "确定兑换？" && await Price("海盐") == "100 颗" && Have() == 170, "点一下先问；四秒不点变回去，没扣", sure + " → " + await Price("海盐"));
            await Push("信笺", 1);
            Ok(await Soon(() => Back() == (Color)ColorConverter.ConvertFromString("#FFFCF5"), 3) && !Mine("letter"), "「试用」：气泡先穿上看看", (await Ui(Back)).ToString());
            await Push("音符", 1);
            Ok((string)GetOrNull(mod, "PatLook") == "note" && await Ui(Back) == was, "再试别的：前一件脱下来", (string)GetOrNull(mod, "PatLook"));
            await Push("海边", 1);
            Ok(GetOrNull(mod, "PatLook") == null && await Paint() == Hex("#F7FBFC") && await Rail() == Hex("#E9F3F7"), "试主面板皮肤：整个面板当场换", $"{await Paint()} {await Rail()}");
            Color back = default; for (int i = 0; i < 24 && (back = await Rail()) != Hex("#EEF0F4"); i++) await Task.Delay(500);
            Ok(back == Hex("#EEF0F4") && await Paint() == Hex("#F8F9FA"), "十秒后自己变回去", $"{await Paint()} {back}");
            File.Copy(ShopFile, Path.Combine(_root, "换之前.json"), true);

            await Buy("海盐");
            Ok(Mine("sea") && Have() == 70 && await Soon(() => Back() == sea, 3) && Journal().Last().Contains("海盐"), "换到手：扣 100，当场穿上，事件簿记一条", $"{Have()} {await Ui(Back)} {string.Join("、", Journal())}");
            page = await Page("小铺"); own = await Turn(2); guide = await Turn(3); await Turn(1);
            Ok(await Price("海盐") == "没有这一格" && page.Contains("100 颗，还差 30") && Worn(own, "海盐") && guide.Contains("12-22 用 100 颗星糖兑换"), "架上没有它了，在「已拥有」里写着使用中，图鉴里写着哪天换的；不够的写还差几颗", page + "\n" + own + "\n" + guide);
            Ok(Have() == 70 && !Mine("letter") && await Ui(() => Inside(Tile("信笺")).OfType<Button>().All(b => (string)b.Content == "试用")), "不够：没有价钱可点，还能试用");
            Ok((await Ui(() => Call(stars, "Buy", "letter"))).ToString() == "Short" && (await Ui(() => Call(stars, "Buy", "sea"))).ToString() == "Have" && (await Ui(() => Call(stars, "Buy", "cream"))).ToString() == "NotNow" && (await Ui(() => Call(stars, "Buy", "xmas-pat"))).ToString() == "NotNow" && Have() == 70, "绕过界面也换不到：不够的、有了的、攒贴纸的、没到的节日");
            await Buy("方格纸"); Happen("bond.wish", "再看一场雪", "reward.level", "0.95"); await Settled(110); await Task.Delay(300); await Buy("抹茶");
            Ok(Mine("grid") && Mine("matcha") && Have() == 10, "贴纸样式、对话框也换得到", Have().ToString());

            Task<Color> Strip() => Ui(() => ((SolidColorBrush)Panuon.WPF.UI.MenuHelper.GetTopLevelItemsBackground((Menu)_main.ToolBar.FindName("ToolBarMenu"))).Color);
            Color bare = await Strip();
            // 她头顶的输入框，VPet 也装在那个 ToolBar 里
            var typing = (FrameworkElement)Get(mod, "TalkBox");
            await Ui(() => _main.ToolBar.MainGrid.Children.Add(typing));
            string Tints() => string.Join("、", "PrimaryLighter PrimaryLight Primary DARKPrimary DARKPrimaryDark DARKPrimaryDarker DARKPrimaryLight DARKPrimaryText SecondaryLight SecondaryLighter".Split(' ').Select(n => n + " " + (typing.TryFindResource(n) as SolidColorBrush)?.Color));
            string typed = await Ui(Tints);
            await Pass(); Happen("bond.wish", "看一场流星雨", "reward.level", "0.95"); await Pass(); Happen("bond.wish", "看一次日出", "reward.level", "0.95"); await Settled(210); await Page("小铺"); await Buy("海边");
            Ok(Mine("p-sea") && Have() == 90 && await Rail() == Hex("#E9F3F7"), "主面板皮肤也换得到，当场穿上", $"{Have()} {await Rail()}");
            var seen = new List<string>();
            foreach (string tab in new[] { "小铺", "聊天", "回忆册", "相册", "日历", "工作台", "设置" })
            {
                await Page(tab); await Task.Delay(150);
                if (await Paint() is var c && c != Hex("#F7FBFC")) seen.Add($"{tab} {c}");
                await Shot(() => (FrameworkElement)Panel().Content, "皮肤_" + tab);
            }
            Ok(seen.Count == 0, "每一栏都透得出皮肤的底", string.Join("、", seen));
            Ok(await Ui(() => GetField(Panel(), "_mark") is FrameworkElement { IsHitTestVisible: false, IsVisible: true, ActualWidth: 44 }), "侧栏底下一枚图案，不挡鼠标");
            // 她脚下那排菜单：跟着主面板的皮肤，换回去是 VPet 自己的颜色
            Color Menu(string name) => ((SolidColorBrush)((Menu)_main.ToolBar.FindName("ToolBarMenu")).FindResource(name)).Color;
            Color hers = await Ui(() => Menu("DARKPrimary"));
            Ok(await Strip() == Hex("#E9F3F7"), "她脚下那排按钮：和侧栏一个底色", (await Strip()).ToString());
            Ok(await Ui(Tints) == typed, "她头顶的输入框：只认对话框样式，主面板的皮肤碰不到它", typed + "\n" + await Ui(Tints));
            await Ui(() => { _main.ToolBar.Show(); _main.ToolBar.BdrPanel.Visibility = Visibility.Visible; }); await Task.Delay(300);
            double high = await Ui(() => _main.ToolBar.MainGrid.ActualHeight);
            await Shot(() => _main.ToolBar, "菜单_穿着");
            await Ui(() => Panel().Close()); await Page("回忆册");
            Ok(await Rail() == Hex("#E9F3F7"), "关了再开：还是这一身");
            await Ui(() => Call(looks, "Wear", Enum.Parse(T("LolisChat.Features.Bond.LookKind"), "Panel"), null)); await Ui(() => { });
            Ok(await Rail() == Hex("#EEF0F4") && await Paint() == Hex("#F8F9FA") && await Ui(() => GetField(Panel(), "_mark") == null), "换回原来的：底色、图案都还回去", $"{await Rail()} {await Paint()}");
            Ok(await Ui(() => Menu("DARKPrimary")) is var plain && plain != hers && await Ui(() => _main.ToolBar.MainGrid.ActualHeight) == high && await Ui(() => !new FrameworkElement[] { _main.ToolBar, _main.ToolBar.BdrPanel, (Menu)_main.ToolBar.FindName("ToolBarMenu") }.Any(p => p.Resources.Keys.Cast<object>().Contains("DARKPrimary"))) && await Strip() == bare, "她脚下的菜单：颜色跟着换、跟着还，大小不变", $"{hers} {plain} {await Strip()} {high} {await Ui(() => _main.ToolBar.MainGrid.ActualHeight)}");
            await Shot(() => _main.ToolBar, "菜单_原来的");
            await Ui(() => { _main.ToolBar.BdrPanel.Visibility = Visibility.Collapsed; _main.ToolBar.Visibility = Visibility.Collapsed; });
            await Ui(() => Call(looks, "Wear", Enum.Parse(T("LolisChat.Features.Bond.LookKind"), "Panel"), "p-sea"));

            page = await Page("回忆册");
            await Shot(() => Whole("回忆册"), "回忆册_方格纸");
            Ok(!page.Contains("爱心配星星") && await Ui(() => Inside(Tab("回忆册")).OfType<Border>().Count(b => b.Width == 188 && b.Child is Border { Background: DrawingBrush })) == 12, "回忆册：贴纸都换成方格纸，装扮不在这儿了", page.Substring(0, Math.Min(300, page.Length)));
            await Page("聊天");
            var talk = (FrameworkElement)Get(mod, "TalkBox");
            var typed2 = (TextBox)GetField(talk, "tbTalk");
            int Trims() => _main.Dispatcher.Invoke(() => ((Grid)GetField(talk, "MainGrid")).Children.OfType<FrameworkElement>().Count(c => c.GetType().Name == "TalkTrim"));
            double tall = await Ui(() => { talk.UpdateLayout(); return ((Border)((UserControl)talk).Content).ActualHeight; });
            Ok(await Ui(() => talk.Resources["PrimaryLighter"] is SolidColorBrush b && b.Color == (Color)ColorConverter.ConvertFromString("#F8FBF0")) && await Ui(() => new[] { "#C3D7A2", "#B8CE92" }.All(e => Inside(Tab("聊天")).OfType<Border>().Any(b => b.BorderBrush is SolidColorBrush x && x.Color == (Color)ColorConverter.ConvertFromString(e) && b.Background is DrawingBrush))) && Trims() == 2, "对话框：头顶输入框和聊天里两边的话框都换了，带花纹");
            await Shot(() => (FrameworkElement)Panel().Content, "聊天_抹茶");
            await Ui(() => Call(looks, "Wear", Enum.Parse(T("LolisChat.Features.Bond.LookKind"), "Chat"), null)); await Ui(() => { });
            Ok(await Ui(() => talk.Resources.Count == 0 || !talk.Resources.Contains("PrimaryLighter")) && Trims() == 0 && await Ui(() => typed2.ReadLocalValue(Control.BackgroundProperty) == DependencyProperty.UnsetValue && typed2.ReadLocalValue(Control.BorderBrushProperty) == DependencyProperty.UnsetValue)
                && await Ui(() => { talk.UpdateLayout(); return ((Border)((UserControl)talk).Content).ActualHeight; }) == tall, "换回原来的：盖着的颜色、花纹全拿掉，大小一点没变");
            Ok(Count() == asked, "从头到尾没有请求：她不知道有这回事", (Count() - asked).ToString());

            // 关掉、再打开
            async Task Power(bool on) { SetShop(mod, on); await Ui(() => { }); await Task.Delay(300); }
            await Power(false);
            Did("off1", "daily"); await Pass();
            page = await Page("小铺");
            Ok(Have() == 90 && page.Contains("装扮") && Worn(page, "海盐") && !page.Contains("可兑换") && !page.Contains("小铺"), "关掉：没有那一栏，不记账；换到的还穿着，装扮回到回忆册", page.Substring(0, Math.Min(400, page.Length)));
            // 装扮在回忆册里时：换一种纸，这一页上的贴纸当场换
            Task<bool> Squared() => Ui(() => { Panel().UpdateLayout(); return Inside(Tab("回忆册")).OfType<Border>().Any(b => b.ActualWidth > 150 && b.Child is Border { Background: DrawingBrush }); });   // 「装扮」里的小样窄，不算
            async Task Paper(string id) { await Ui(() => Call(looks, "Wear", Enum.Parse(T("LolisChat.Features.Bond.LookKind"), "Paper"), id)); await Ui(() => { }); }
            await Page("回忆册"); await Paper(null); bool white = !await Squared(); await Paper("grid"); bool grid = await Squared(); await Paper(null);
            Ok(white && grid && !await Squared(), "回忆册开着时换贴纸样式：纸当场换", $"{white} {grid}");
            await Power(true); await Pass(); Did("on1", "daily");
            Ok(await Settled(100) && (await Page("小铺")).Contains("可兑换"), "再打开：关着时做的不补，之后的照算", Have().ToString());
        }

        // ---------------- 重启 ----------------

        async Task Reopened()
        {
            To("2026-12-22 17:00"); await Pass(45); await Pass();
            Ok(await Settled(100) && Mine("sea") && Mine("grid") && Mine("matcha") && Mine("p-sea"), Part + "：照事件簿补回来，糖数一样，换到的都在", Have() + "\n" + await Command(mod, "星糖"));
            await Page("小铺"); Ok(await Rail() == Hex("#E9F3F7"), "主面板还是「海边」那一身", (await Rail()).ToString());
            Ok(await Soon(() => Back() == sea, 5) && Journal().Count(j => j == "小铺开张") == 1, "气泡还是海盐，没有重新开张", string.Join("、", Journal()));
            await Pass(); await Pass();
            Ok(Have() == 100, "再对几遍也不多给", Have().ToString());
        }

        // ---------------- 过节 ----------------

        async Task Christmas()
        {
            Stick(3); To("2026-12-24 22:00"); await Pass(45); await Pass();
            Ok(await Settled(12) && !Mine("xmas-bubble"), "前一天晚上：没有");
            await Pass(); await Task.Delay(500);
            await Ui(() => { T("LolisChat.Plugin.CornerCards").GetMethod("Close", Any).Invoke(null, new object[] { "looks:p-confetti" }); });   // 三枚贴纸解锁的那张先收起，不然过节的排在它后面
            int asked = Count();
            To("2026-12-25 02:00"); _full = true; await Pass();
            Ok(new[] { "xmas-bubble", "xmas-pat", "xmas-paper", "xmas-chat", "xmas-panel" }.All(Mine) && !Mine("ny-pat") && Have() == 12 && await Ui(Card) == null, "过了零点：先记到他名下，不要糖；夜里、全屏不弹", Have() + "\n" + await Command(mod, "星糖"));
            To("2026-12-25 09:00"); await Pass();
            Ok(await Ui(Card) == null, "他还在全屏：卡片等着");
            _full = false; await Pass(); await Pass();
            bool shown = await Soon(() => Card() != null, 10);
            string card = await Ui(Face);
            Ok(shown && card.Contains("圣诞节的专属") && card.Contains("雪夜") && card.Contains("红绿格") && card.Contains("雪屋"), "退出全屏：一张卡写着送了什么", card);
            await Shot(() => (FrameworkElement)VisualTreeHelper.GetParent((FrameworkElement)Card().Content), "过节_卡片");
            Ok(await Soon(() => Played().Contains("cheer"), 15), "她高兴一下", Played());
            async Task Paper(string id) { await Ui(() => Call(looks, "Wear", Enum.Parse(T("LolisChat.Features.Bond.LookKind"), "Paper"), id)); await Ui(() => { }); }
            Task<bool> Striped() => Ui(() => { Card().UpdateLayout(); return Inside(Card()).OfType<Border>().Any(b => b.Background is LinearGradientBrush && b.ActualWidth > 300); });
            bool before = await Striped(); await Paper("xmas-paper"); bool dressed = await Striped(); await Shot(() => (FrameworkElement)VisualTreeHelper.GetParent((FrameworkElement)Card().Content), "过节_卡片_红绿格"); await Paper(null);
            Ok(!before && dressed && !await Striped(), "开着的卡片跟着贴纸样式换，换回来也跟着", $"{before} {dressed}");
            Ok(Count() == asked && Journal().Count(j => j.StartsWith("节日赠送")) == 5, "没有请求，事件簿五条", string.Join("、", Journal()));
            await Ui(() => T("LolisChat.Plugin.CornerCards").GetMethod("CloseAll", Any).Invoke(null, null)); await Pass(); await Pass();
            Ok(await Ui(Card) == null, "不弹第二遍");
            string page = await Page("小铺"), own = await Turn(2), guide = await Turn(3);
            Ok(own.Contains("雪夜") && own.Contains("雪屋") && guide.Contains("12-25 圣诞节赠送") && Regex.Matches(page, "还没到").Count == 1 && !Regex.IsMatch(page + own + guide, "元旦|小烟花|烟火"), "小铺：到手的在「已拥有」里，元旦的还是「还没到」", page + "\n" + own + "\n" + guide);
            await Shot(() => Whole("小铺"), "过节_图鉴"); await Turn(2);
            await Ui(() => Call(looks, "Wear", Enum.Parse(T("LolisChat.Features.Bond.LookKind"), "Panel"), "xmas-panel")); await Ui(() => { }); await Shot(() => (FrameworkElement)Panel().Content, "过节_雪屋"); await Turn(1);
            To("2027-01-08 12:00"); await Pass(); page = await Page("小铺");
            Ok(!Mine("ny-pat") && page.Contains("烟火人间") && page.Contains("140 颗") && page.Contains("小烟花") && page.Contains("80 颗") && !page.Contains("还没到"), "元旦那一周没开：过后在「节日专属」里标着价", page);
        }

        // ---------------- 只出图 ----------------

        /// <summary>不对什么，只画出来给人看（shop.sh 出图 各页）：出图 = 聊天页、每一件主面板皮肤、各种角落卡片；各页 = 穿着圣诞那身的每一栏、设置每一页。</summary>
        async Task Portraits()
        {
            if (Environment.GetEnvironmentVariable("LOLIS_RIG_SHOTS") is not { Length: > 0 } dir) { Console.WriteLine("要设 LOLIS_RIG_SHOTS=文件夹"); return; }
            Dress(Application.Current.Resources);   // VPet 自己的控件样式：下拉框、密钥框要和真的一样
            Stick(60); await Pass(45); await Pass(); To("2026-12-25 12:00"); await Pass(); await Pass();
            await Wear("Panel", "xmas-panel");
            string made = Path.Combine(_root, "data", "settings_preview");
            Task Wear(string kind, string id) => Ui(() => Call(looks, "Wear", Enum.Parse(T("LolisChat.Features.Bond.LookKind"), kind), id));
            async Task Cards(string name)
            {
                await await Ui(() => (Task)Call(mod, "RenderCards", made));
                foreach (string f in Directory.GetFiles(made, "corner_*.png")) File.Copy(f, Path.Combine(dir, "卡片_" + name + "_" + Path.GetFileName(f)), true);
            }
            async Task Chat(string name) { await await Ui(() => (Task)T("LolisChat.Plugin.MainPanel").GetMethod("RenderChat", Any).Invoke(null, new object[] { mod, Path.Combine(made, "chat_worn.png"), 0, 0 })); File.Copy(Path.Combine(made, "chat_worn.png"), Path.Combine(dir, "聊天_" + name + ".png"), true); }

            await Wear("Chat", "xmas-chat"); await Wear("Paper", "xmas-paper");
            if (Part == "各页") { await await Ui(() => (Task)T("LolisChat.Plugin.MainPanel").GetMethod("RenderAll", Any).Invoke(null, new object[] { mod, dir, true, true })); return; }
            if (Part == "动效") { await Moving(); return; }
            await Page("聊天"); await Task.Delay(300);
            await Shot(() => (FrameworkElement)Panel().Content, "圣诞_聊天");
            await Ui(() => Inside(Tab("聊天")).OfType<Border>().First(b => b.ToolTip is string t && t.StartsWith("开口欲")).RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent }));
            await Task.Delay(300); await Shot(() => (FrameworkElement)Panel().Content, "圣诞_聊天_展开");
            await Chat("圣诞"); await Cards("圣诞");
            // 每一件皮肤配一家子的对话框，各看一眼：不管有没有，直接穿上；她头顶的输入框也画出来
            var closet = T("LolisChat.Plugin.Wardrobe"); var outfit = T("LolisChat.Plugin.Outfit"); var paper = outfit.GetProperty("Paper", Any).GetValue(null);
            object Dress1(string kind, string id) => closet.GetMethod(kind, Any, null, new[] { typeof(string) }, null).Invoke(null, new object[] { id });
            var typing = (FrameworkElement)Get(mod, "TalkBox");
            await Ui(() => { _main.ToolBar.MainGrid.Children.Add(typing); });
            var state = Get(GetField(looks, "_state"), "Value");
            foreach (var (panel, chat) in new[] { ("p-nest", "cat-chat"), ("p-bloom", "milk"), ("p-wood", "matcha"), ("p-moon", "moon-chat"), ("p-sea", "sea-chat"), ("p-notebook", null), ("p-sunny", "sunny"), ("xmas-panel", "xmas-chat"), ("ny-panel", "ny-chat") })
            {
                await Ui(() => { outfit.GetMethod("Put", Any).Invoke(null, new[] { Dress1("Panel", panel), paper }); Call(state, "Put", Enum.Parse(T("LolisChat.Features.Bond.LookKind"), "Chat"), chat); Call(typing, "Wear", chat == null ? null : Dress1("Chat", chat)); });
                await Chat(panel); await Ui(() => _main.ToolBar.Show()); await Shot(() => _main.ToolBar, "输入框_" + (chat ?? "原来的"));
            }
            if (Part == "出图") await Ui(() => Console.WriteLine(Tree(typing, 0)));

            // 摸头特效：连摸三下，接连画几张（ONLY=摸:paw,摸:candy；摸:空 是原来的小心）
            async Task Patting(string pat)
            {
                object layer = GetField(((System.Collections.IEnumerable)GetField(mod, "_started")).Cast<object>().First(m => m.GetType().Name == "ShowModule"), "_layer");
                Canvas Air() => (Canvas)GetField(layer, "_canvas");
                void Snap(string name)   // 直接拍那一层：借画刷拍会挪到左上角去
                {
                    var bmp = new RenderTargetBitmap((int)Air().ActualWidth, (int)Air().ActualHeight, 96, 96, PixelFormats.Pbgra32); bmp.Render(Air());
                    var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bmp));
                    using var f = File.Create(Path.Combine(dir, name + ".png")); png.Save(f);
                }
                if (pat != "空") { await Command(mod, "装扮 全开"); await Ui(() => Call(looks, "Wear", Enum.Parse(T("LolisChat.Features.Bond.LookKind"), "Pat"), pat)); await Task.Delay(3200); await Ui(() => Air()?.Children.Clear()); }
                for (int i = 0; i < 3; i++)
                {
                    Call(layer, "ClickPet", "摸摸头"); await Task.Delay(260);
                    await Ui(() => Snap($"摸_{pat}_{i}"));
                }
                for (int i = 3; i < 7; i++) { await Task.Delay(260); await Ui(() => Snap($"摸_{pat}_{i}")); }
                await Task.Delay(1500);
                Console.WriteLine("画了 " + pat + "，头在 " + await Ui(() => Call(layer, "Head")));
            }

            // 会动的皮肤，每款接连画几张：ONLY=p-nest,p-sea 只看这几款，FRAMES=几张，GAP=隔多少毫秒
            async Task Moving()
            {
                var worn = Get(GetField(looks, "_state"), "Value"); object keep = T("LolisChat.Plugin.Outfit").GetProperty("Paper", Any).GetValue(null);
                object Of(string id) => T("LolisChat.Plugin.Wardrobe").GetMethod("Panel", Any, null, new[] { typeof(string) }, null).Invoke(null, new object[] { id });
                var pairs = new[] { ("p-confetti", "confetti-chat"), ("p-nest", "cat-chat"), ("p-bloom", "milk"), ("p-wood", "matcha"), ("p-moon", "moon-chat"), ("p-sea", "sea-chat"), ("p-notebook", "note-chat"), ("p-sunny", "sunny"), ("xmas-panel", "xmas-chat"), ("ny-panel", "ny-chat") };
                string only = Env("ONLY", "");
                foreach (string pat in only.Split(',').Where(p => p.StartsWith("摸:")).Select(p => p[2..])) await Patting(pat);
                foreach (var (panel, chat) in pairs.Where(p => only.Length == 0 || only.Split(',').Contains(p.Item1)))
                {
                    await Ui(() => { T("LolisChat.Plugin.Outfit").GetMethod("Put", Any).Invoke(null, new[] { Of(panel), keep }); Call(worn, "Put", Enum.Parse(T("LolisChat.Features.Bond.LookKind"), "Chat"), chat); });
                    await await Ui(() => (Task)T("LolisChat.Plugin.MainPanel").GetMethod("RenderChat", Any).Invoke(null, new object[] { mod, Path.Combine(dir, "动_" + panel + ".png"), int.Parse(Env("FRAMES", "4")), int.Parse(Env("GAP", "700")) }));
                    Console.WriteLine("画了 " + panel);
                }
            }
            string Local(DependencyObject o, DependencyProperty d) { var v = o.ReadLocalValue(d); return d.Name + "=" + v.GetType().Name + ":" + (v.GetType().GetProperty("ResourceKey", Any)?.GetValue(v) ?? v); }
            await Ui(() => { var tb = (TextBox)GetField(typing, "tbTalk"); var bt = (Button)GetField(typing, "btnSend"); var bd = (Border)((UserControl)typing).Content;
                Console.WriteLine("键 " + string.Join(" ", Local(tb, Control.BackgroundProperty), Local(tb, Control.BorderBrushProperty), Local(bt, Control.BackgroundProperty), Local(bt, Control.BorderBrushProperty), Local(bd, Border.BackgroundProperty), Local(bd, Border.BorderBrushProperty), Local(bd, Border.PaddingProperty), Grid.GetColumn(bt), Grid.GetRow((UIElement)GetField(typing, "PublicGrid")))); });
            string Tree(DependencyObject at, int deep) => new string(' ', deep * 2) + at.GetType().Name + (at is FrameworkElement f ? $" {f.Name} {f.ActualWidth:0}x{f.ActualHeight:0} m={f.Margin} {(at is Border bo ? $"r={bo.CornerRadius} b={bo.BorderThickness} bg={bo.Background}" : at is Control c ? $"bg={c.Background} bt={c.BorderThickness}" : "")}" : "") + "\n" + string.Concat(Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(at)).Select(i => Tree(VisualTreeHelper.GetChild(at, i), deep + 1)));
            await Wear("Paper", null); await Cards("原来的");
        }

        // ---------------- 别人的内容包 ----------------

        async Task Guests()
        {
            string list = await Command(mod, "内容包");
            Ok(list.Contains("「秋天的小包」 · 你的名字：5 件装扮、1 个日子（她那天会来祝贺）、1 份资料（聊到时她会查阅）") && Regex.IsMatch(list, "模组「写坏了」：无法读取\\s+第 2 行"), "示例包读得进；写坏的说第几行", list);
            Ok(list.Contains("「没图」没有生效") && list.Contains("「连着做」没有生效") && list.Contains("太深") && !list.Contains("别的mod"), "半好半坏的：坏的一件跳过，不认识的种类不要，太深的调淡；没放内容包的 mod 不提", list);
            string about = await Ui(() => { T("LolisChat.Plugin.MainPanel").GetMethod("OpenSettings", Any).Invoke(null, new object[] { mod, "关于 LolisChat", "版本和诊断" }); return Words(Tab("设置")); });
            Ok(about.Contains("「秋天的小包」 · 你的名字") && about.Contains("模组「写坏了」　无法读取"), "设置「关于」里列着读到的包和毛病", about);
            Stick(60); await Pass(45); await Pass(); await Settled(200);
            string page = await Page("小铺");
            Ok(new[] { "枫叶", "落叶", "橡果", "丰收", "深夜", "落叶笺", "80 颗" }.All(page.Contains) && (await Page("日历")).Contains("赏枫日"), "架上有它们，上个月过去了的那天送的也标着价；日历上多一个日子", page);
            await Page("小铺");
            await Shot(() => Whole("小铺"), "内容包_小铺");
            await Buy("枫叶"); var maple = (Color)ColorConverter.ConvertFromString("#FFF4E8");
            Ok(Mine("hello-pack/maple") && await Soon(() => Back() == maple, 3) && Have() == 100, "换得到，穿得上", (await Ui(Back)).ToString());
            var hits = (System.Collections.ICollection)Call(Get(mod, "Knowledge"), "Search", "红叶是怎么变红的", 5, 0.0);
            Ok(hits.Count > 0, "资料进了知识库");
            var keep = _shopMods.ToList(); _shopMods.Clear(); Color plain;
            list = await Command(mod, "内容包"); await Ui(() => { }); await Task.Delay(300); plain = await Ui(Back);
            page = await Page("小铺");
            Ok(plain != maple && !page.Contains("枫叶") && page.Contains("海盐") && Have() == 100 && !list.Contains("秋天"), "停用那个 mod：东西不见了，换回原来的，花掉的记着", page);
            Ok(((System.Collections.ICollection)Call(Get(mod, "Knowledge"), "Search", "红叶是怎么变红的", 5, 0.0)).Count == 0, "资料也跟着没了");
            _shopMods.AddRange(keep); await Command(mod, "内容包");
            Ok(await Soon(() => Back() == maple, 4) && Worn(await Turn(2), "枫叶"), "再启用：还是他的，自己穿回来");
            // 自带的那份装丢了：照常启动，说清楚缺什么；放回去就好
            string own = Path.Combine(_root, "mod", "lolischat", "pack.json");
            File.Move(own, own + ".没了"); await Command(mod, "内容包"); await Turn(2); page = await Turn(1) + await Turn(2);
            Ok(page.Contains("重新安装 LolisChat") && !page.Contains("海盐") && Worn(page, "枫叶") && Have() == 100, "自带的那份装丢了：说清楚，别的照用，星糖不少", page);
            File.Move(own + ".没了", own); await Command(mod, "内容包");
            Ok((await Turn(1)).Contains("海盐"), "放回去就都回来了");
            To("2027-11-08 10:00"); await Pass();
            Ok(await Soon(() => Mine("hello-pack/leaf-paper"), 5) && Journal().Last().Contains("落叶笺"), "到了包里写的那天：送到了", string.Join("、", Journal()));
        }
    }
}
