using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;

/// <summary>姿势台架的「页」：设置「动作」那一页真的管用。点「试做」她就做、关掉的不再做、改了规矩照改的来、VPet 的 mod 设置里进得来。规矩怎么算在 CoreTest 的 ActRulesTests 里测。</summary>
internal static partial class Program
{
    /// <summary>规矩那几行的 Tag：「碰她/摸头」这样的。</summary>
    private static bool ActBookKey(string tag) => tag.StartsWith("碰她/") || tag.StartsWith("闲着/") || tag.StartsWith("有事/") || tag.StartsWith("说话/");

    private static async Task ActsPage(object mod, Func<Task> stand, Action<bool, string, string> ok)
    {
        object speech = Get(mod, "Speech"), body = Get(Get(mod, "Settings"), "Body");
        object Cfg() => Get(body, "Value");
        string Saved() => File.ReadAllText(Path.Combine(_root, "data", "settings.json"));
        Set(Cfg(), "IdleActions", false);   // 她自己起意的先停着，别和点的混在一起
        await OpenPanel(mod);
        await Ui(() => GoPage("LolisActions"));
        string page = await Ui(() => Words(PageBody));
        ok(page.Contains("已安装 LolisActions") && page.Contains("低落时的动作") && page.Contains("动作库") && await Ui(() => Nav().Contains("LolisActions") == !Inside(_settings).OfType<Button>().Any(b => b.Content is string s && s.StartsWith("‹ 概览"))), "「LolisActions」页打得开，说得出装没装", page);

        List<string> Nav() => ((StackPanel)_settings.GetType().GetField("_nav", Any).GetValue(_settings)).Children.OfType<Border>().Select(Words).Select(w => w.Trim()).ToList();
        void Shelf(string name) => PickSegment(Inside(PageBody).OfType<TextBlock>().First(t => t.Text.StartsWith(name + " ") && char.IsDigit(t.Text[^1])).Text, PageBody);
        ok(await Ui(() => Inside(PageBody).OfType<TextBlock>().Select(t => t.Text).First(t => t is "她的动作" or "碰她时")) == "她的动作" && !page.Contains("听歌时"), "…「她的动作」排头一张；没有「听歌时」，跳舞归 VPet", page);

        FrameworkElement Tile(string tag) => Inside(PageBody).OfType<Border>().First(b => b.Child is DockPanel d && d.Children.OfType<Border>().Any(p => p.Child is TextBlock t && t.Text == tag));
        // 图鉴里的（VPet 自带的、别的 mod 的）是小牌子，没有开关
        Border Plate(string tag) => Inside(PageBody).OfType<Border>().Last(b => b.Child is StackPanel { Children.Count: 1 } p && p.Children[0] is Border { Child: TextBlock t } && t.Text == tag);
        bool Ours(string tag) => Inside(PageBody).OfType<Border>().Any(b => b.Child is DockPanel d && d.Children.OfType<Border>().Any(p => p.Child is TextBlock t && t.Text == tag));
        void Play(string tag) => Click(Inside(Ours(tag) ? Tile(tag) : Plate(tag)).OfType<Border>().First(p => p.Child is TextBlock));
        ToggleButton Key(string tag) => Inside(Tile(tag)).OfType<ToggleButton>().First();
        void Flip(DependencyObject under) { var t = Inside(under).OfType<ToggleButton>().First(); t.IsChecked = t.IsChecked != true; t.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }

        // 设了 LOLIS_RIG_SHOTS 就把页面存一张图，给人看
        async Task Shot(string name, FrameworkElement what = null)
        {
            if (Environment.GetEnvironmentVariable("LOLIS_RIG_SHOTS") is not { Length: > 0 } dir) return;
            await Task.Delay(300);
            await Ui(() => T("LolisChat.Plugin.UiPreview").GetMethod("Save", Any, null, new[] { typeof(FrameworkElement), typeof(string) }, null).Invoke(null, new object[] { what ?? (FrameworkElement)PageBody, Path.Combine(dir, name + ".png") }));
        }

        // ---- 动作库：试做 ----
        foreach (var (tag, graph) in new[] { ("招手", "wavehi"), ("点头", "nod") })
        {
            await stand(); await Ui(() => Play(tag));
            ok(await Soon(() => Played().Contains(graph)) && await Soon(() => Played().EndsWith("Default"), 12), $"动作库点「{tag}」：她马上做，做完站好", Played());
        }
        await stand(); await Ui(() => Play("委屈"));
        ok(await Soon(() => _main.DisplayType.Name == "pout" && _main.DisplayType.ModeType == IGameSave.ModeType.Nomal), "…她好好的时候点「委屈」：放平常那一份", _main.DisplayType.ModeType.ToString());
        await stand(); await Ui(() => Play("低落·委屈"));
        ok(await Soon(() => _main.DisplayType.Name == "pout" && _main.DisplayType.ModeType == IGameSave.ModeType.PoorCondition) && _main.Core.Save.Mode != IGameSave.ModeType.PoorCondition, "…「低落时」那排点「低落·委屈」：放低落那一份，她的心情没动", _main.DisplayType.ModeType.ToString());
        await stand(); await Ui(() => { _main.State = VPet_Simulator.Core.Main.WorkingState.Sleep; Play("招手"); }); await Task.Delay(600);
        ok(!Played().Contains("wavehi"), "她睡着时点试做：不吵醒她", Played());
        await stand();

        // 没有标签的也在库里、也能试；右键看用在哪，点一条就翻过去
        await Ui(() => Shelf("VPet 自带")); await Shot("动作库VPet");
        foreach (var (name, graph) in new[] { ("walk", "walk"), ("发呆", "State") })
        {
            await stand(); await Ui(() => Play(name));
            ok(await Soon(() => Played().Contains(graph)) && await Soon(() => Played().EndsWith("Default"), 15), $"动作库点「{name}」：原地做一遍，做完站好", Played());
        }
        ContextMenu Links(string tag)
        {
            var tile = Ours(tag) ? Tile(tag) : Plate(tag); var menu = (ContextMenu)null;
            EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler((m, _) => menu ??= (ContextMenu)m));
            tile.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Right) { RoutedEvent = UIElement.MouseRightButtonUpEvent });
            return menu;
        }
        string Said(ContextMenu m) => m == null ? "没弹" : string.Join("｜", m.Items.OfType<MenuItem>().Select(i => i.Header));
        await stand();
        var links = await Ui(() => Links("骄傲"));
        ok(await Ui(() => Said(links)) is var said && said.StartsWith("「骄傲」用于") && said.Contains("闲着时 · 很开心") && said.Contains("说话时 · 她自己挑"), "右键「骄傲」：列出用在哪几条", said);
        await Ui(() => { var go = links.Items.OfType<MenuItem>().First(i => (string)i.Header == "闲着时 · 很开心"); links.IsOpen = false; go.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); });
        ok(await Soon(() => Words(Inside(PageBody).OfType<Border>().Last(b => b.Tag as string == "闲着/很开心")).Contains("预设"), 3), "…点一条：翻到那一条，已经点开", await Ui(() => Words(PageBody)));
        await Ui(() => Click(Inside(PageBody).OfType<StackPanel>().First(p => p.Children.Count == 2 && p.Children[0] is DockPanel d && Inside(d).OfType<TextBlock>().Any(t => t.Text == "闲着时")).Children[0]));   // 收回去
        await Ui(() => Shelf("平常"));
        ok(await Ui(() => Said(Links("听你说"))) is var pose && pose.Contains("姿势 · 听你打字"), "右键「听你说」：固定用在一处的，也说得出在哪", pose);
        await Ui(() => Shelf("VPet 自带"));
        ok(await Ui(() => !Ours("蹲下") && !Inside(Plate("蹲下")).OfType<ToggleButton>().Any() && Words(PageBody) is var atlas && atlas.Contains("闲时小动作") && atlas.Contains("抽中就从里面随机做一个")), "VPet 自带的：只当图鉴，分了类、写着什么时候放，没有开关", await Ui(() => Words(PageBody)));
        await Ui(() => Shelf("平常"));
        var bare = await Ui(() => Inside(PageBody).OfType<Border>().Where(b => b.Child is DockPanel d && d.Children.OfType<Border>().Any(p => p.Child is TextBlock) && b.Width is 127 or 139 && !Inside(b).OfType<ToggleButton>().Any()).Select(Words).ToList());
        ok(bare.Count == 0, "我们的每个动作都有开关", string.Join("、", bare));

        // ---- 低落那一份：单独关，总开关一关全关 ----
        IGameSave.ModeType Mood(IGameSave.ModeType m) => _main.Core.Save.Mode = m;
        async Task<string> Pout(IGameSave.ModeType m) { await stand(); return await Ui(() => { Mood(m); try { return (bool)Call(speech, "CanAct", "委屈") ? "做" : "不做"; } finally { Mood(IGameSave.ModeType.Nomal); } }); }
        object low = Get(Get(mod, "ProactiveConfig"), "Morale");
        await Ui(() => Shelf("低落时")); await Shot("低落那排");
        await Ui(() => Flip(Tile("低落·委屈")));
        ok(await Pout(IGameSave.ModeType.PoorCondition) == "不做" && await Pout(IGameSave.ModeType.Nomal) == "做", "关掉「低落·委屈」：低落时不做，平常照做", Saved().Length.ToString());
        await Ui(() => { Flip(Tile("低落·委屈")); Flip(Tile("委屈")); });
        ok(await Pout(IGameSave.ModeType.PoorCondition) == "做" && await Pout(IGameSave.ModeType.Nomal) == "不做", "反过来关掉「委屈」：平常不做，低落时照做", "");
        await Ui(() => { Flip(Tile("委屈")); Flip(Tile("低落·委屈")); });
        void Master(bool on) => Call(_settings, "Write", "companion", "低落时的动作", new Dictionary<string, System.Text.Json.Nodes.JsonNode> { ["morale.lowActions"] = on });
        List<string> LowTiles() => Inside(PageBody).OfType<Border>().Where(b => b.Child is DockPanel && b.Width == 139).Select(b => { var k = Inside(b).OfType<ToggleButton>().First(); return Words(b).Trim() + (k.IsChecked == true ? "开" : "关") + (k.IsEnabled ? "" : "锁"); }).ToList();
        var was = await Ui(LowTiles);
        await Ui(() => Master(false)); await Soon(() => LowTiles().All(t => t.EndsWith("关锁")), 3);
        var shut = await Ui(LowTiles); await Shot("总开关关着");
        ok(shut.Count == was.Count && shut.Count > 1 && shut.All(t => t.EndsWith("关锁")) && await Pout(IGameSave.ModeType.PoorCondition) == "不做" && await Pout(IGameSave.ModeType.Nomal) == "做", "「低落时的动作」总开关一关：低落那排全显示关着、拨不动，一个都不做", string.Join("、", shut));
        await Ui(() => Master(true)); await Soon(() => LowTiles().SequenceEqual(was), 3);
        ok((await Ui(LowTiles)).SequenceEqual(was) && was.Any(t => t.EndsWith("关")) && was.Any(t => t.EndsWith("开")), "…再打开：回到原来各自的样子", string.Join("、", await Ui(LowTiles)));
        await Ui(() => Flip(Tile("低落·委屈")));
        await Ui(() => Shelf("平常"));

        // ---- 关掉一个 ----
        await Ui(() => Flip(Tile("招手")));
        ok(Saved().Contains("\"off\"") && await Ui(() => !(bool)Call(speech, "ActNow", "招手")) && !Played().Contains("wavehi"), "关掉「招手」：存进设置，什么时候都不做了", Played());
        await Shot("关了一个");
        await stand(); await Ui(() => Play("招手"));
        ok(await Soon(() => Played().Contains("wavehi")) && await Ui(() => Key("招手").IsChecked == false), "…关着也能试做，试做后仍关着", Played());
        await stand(); await Ui(() => Flip(Tile("喝茶")));
        HashSet<string> Idles() => _main.Core.Graph.GraphsName[GraphInfo.GraphType.Idel];
        ok(await Ui(() => !Idles().Contains("tea") && Idles().Count > 0), "关掉「喝茶」：VPet 自己闲着时也挑不到它", await Ui(() => string.Join("、", Idles())));
        await Ui(() => Press("已关闭 2 个，全部开启", PageBody));
        ok(await Ui(() => Idles().Contains("tea") && (bool)Call(speech, "ActNow", "招手")), "…「都打开」：又做了，VPet 也挑得到了", Played());

        // ---- 规矩 ----
        await stand();
        const string Done = "有事/干完活";
        Border Line(string key) => Inside(PageBody).OfType<Border>().Last(b => b.Tag as string == key);
        // 动作牌子上的一半：写着名字的，或者那个 ×
        Border Chip(string key, string tag, string part) => Inside(Line(key)).OfType<StackPanel>().Where(p => p.Children.Count == 2 && p.Children[0] is Border { Child: TextBlock t } && t.Text == tag).SelectMany(p => p.Children.OfType<Border>()).First(b => ((TextBlock)b.Child).Text == part);
        // 「加一个…」：点开、打字、挑头一个
        Popup Picker(string key)
        {
            var chip = Inside(Line(key)).OfType<Border>().First(b => b.Tag is Popup);
            Click(Inside(chip).OfType<Border>().First());
            return (Popup)chip.Tag;
        }
        List<string> Offered(Popup p) => Inside(p.Child).OfType<Border>().Where(b => b.Tag is string && b.Child is DockPanel).Select(b => (string)b.Tag).ToList();
        void Seek(Popup p, string text) => Inside(p.Child).OfType<TextBox>().First().Text = text;
        void Add(string key, string tag) { var p = Picker(key); Seek(p, tag); Click(Inside(p.Child).OfType<Border>().First(b => b.Tag as string == tag)); }
        await Ui(() => Press("试做", Line(Done)));
        ok(await Soon(() => Played().Contains("proud")) && await Soon(() => Played().EndsWith("Default"), 12), "「干完活」试做：做单子上的头一样", Played());
        await stand();
        await Ui(() => Click(Inside(Line(Done)).OfType<Grid>().First()));   // 点开这一条
        ok(await Ui(() => Words(Line(Done))) is var opened && opened.Contains("预设") && opened.Contains("得意") && !opened.Contains("打哈欠"), "点开「干完活」：有预设可挑，这个形象做不出来的动作不列", opened);
        await stand(); await Ui(() => Click(Chip(Done, "骄傲", "骄傲")));
        ok(await Soon(() => Played().Contains("proud")), "…点动作的名字：做给你看", Played());
        await Soon(() => Played().EndsWith("Default"), 12); await stand();
        var finder = await Ui(() => Picker(Done));
        var offered = await Ui(() => Offered(finder));
        await Ui(() => Seek(finder, "nod"));
        ok(offered.Count > 5 && offered.Contains("听你说") && offered.Contains("蹲下") && !offered.Any(t => t is "发呆" or "低落·委屈") && !offered.Contains("骄傲") && !offered.Contains("睡觉") && await Ui(() => Offered(finder)) is ["点头"], "「加一个…」：我们的都在，VPet 自带的只列并过来的那几个，已有的不列，打字就只剩对得上的", offered.Count + "：" + string.Join("、", offered) + "｜" + await Ui(() => string.Join("、", Offered(finder))));
        await Shot("加一个", await Ui(() => { Seek(finder, "手"); return (FrameworkElement)finder.Child; }));
        await Ui(() => finder.IsOpen = false); await Ui(() => Add(Done, "点头")); await Ui(() => Click(Chip(Done, "骄傲", "×")));
        await Shot("改一条");
        ok(await Ui(() => Words(Line(Done)).Contains("点头") && !Words(Line(Done)).Contains("骄傲")) && Saved().Contains(Done), "…加上点头、拿掉骄傲，存进设置", await Ui(() => Words(Line(Done))));
        string told = await Command(mod, "有事时 干完活");
        ok(told.Contains("做了「点头」") && await Soon(() => Played().Contains("nod")), "…真的干完活时，照改过的做", told + "；" + Played());
        await stand(); await Ui(() => Flip(Line(Done)));
        told = await Command(mod, "有事时 干完活");
        ok(!told.Contains("做了") && !Played().Contains("nod"), "…关掉这一条：干完活不动", told + "；" + Played());
        await Ui(() => Press("重置", Line(Done)));
        ok(await Ui(() => Words(Line(Done)).Contains("骄傲") && !Words(Line(Done)).Contains("点头\n")) && !Saved().Contains(Done), "这一条「重置」：回到原来那几样、开着，设置里也不留", await Ui(() => Words(Line(Done))));

        // 预设：点一下整套换掉，再摸她就照新的来
        const string Pat = "碰她/摸头";
        Task Patted() => Task.Run(() => _main.DisplayTouchHead());
        await Ui(() => Click(Inside(Line(Pat)).OfType<Grid>().First())); await Ui(() => PickSegment("VPet 原版", Line(Pat)));
        await stand(); await Patted();
        ok(await Soon(() => Played().Contains("touch_head"), 2) && Saved().Contains(Pat), "「摸头」换成「VPet 原版」：摸她放的是 VPet 那一段", Played());
        await Soon(() => Played().EndsWith("Default"), 12);
        await Ui(() => Click(Inside(Line("碰她/喂她")).OfType<Grid>().First())); await Ui(() => Add("碰她/喂她", "点头"));
        StackPanel Card(string title) => Inside(PageBody).OfType<StackPanel>().First(p => p.Children.Count == 2 && p.Children[0] is DockPanel d && Inside(d).OfType<TextBlock>().Any(t => t.Text == title));
        await Ui(() => Press("恢复默认", Card("碰她时")));
        ok(!Saved().Contains(Pat) && !Saved().Contains("碰她/喂她"), "「碰她时」这张卡的「恢复默认」：改过的两条都回去", "");
        await stand(); await Patted();
        ok(await Soon(() => Played().Contains("giggle"), 2) && !Played().Contains("touch"), "…再摸她：做我们的", Played());
        await Soon(() => Played().EndsWith("Default"), 12);

        // 「心气低时的样子」：选哪种就列哪种
        await Ui(() => { Call(_settings, "ForPreview", false, false); GoPage("陪伴"); GoPage("LolisActions"); });
        bool Rows() => Inside(PageBody).OfType<Border>().Any(b => b.Tag is string t && ActBookKey(t));
        bool Open(string title) => Card(title).Children[1].Visibility == Visibility.Visible;
        string[] folded = { "碰她时", "闲着时", "听你说话时", "有事时", "说话时", "姿势" };
        ok(await Ui(() => folded.All(f => !Open(f)) && !Rows()), "平时每张卡收成一行，里面的不搭", await Ui(() => string.Join("、", folded.Where(Open))));
        await Shot("都收着");
        await Ui(() => Click(Card("姿势").Children[0])); bool once = await Ui(() => Open("姿势")); await Ui(() => Click(Card("姿势").Children[0]));
        ok(once && !await Ui(() => Open("姿势")), "「姿势」点一下展开，再点收起", once.ToString());
        await Ui(() => Click(Card("碰她时").Children[0])); await Ui(() => { GoPage("陪伴"); GoPage("LolisActions"); });
        ok(await Ui(() => Open("碰她时") && Rows()), "…展开着的，换页回来还展开着", await Ui(() => $"{Open("碰她时")}、{Rows()}"));
        await Shot("开着碰她时");
        string Lows() => string.Join("、", Inside(PageBody).OfType<Border>().Select(b => b.Tag as string).Where(t => t?.Contains("心气低") == true));
        var seen = new List<string>();
        foreach (string style in new[] { "clingy", "angry", "sad" })
        {
            await Ui(() => Call(_settings, "Write", "companion", "样子", new Dictionary<string, System.Text.Json.Nodes.JsonNode> { ["morale.lowStyle"] = style }));
            await Task.Delay(100); seen.Add(await Ui(Lows));
        }
        ok(seen.SequenceEqual(new[] { "碰她/心气低时摸她，撒娇", "碰她/心气低时摸她，生气", "碰她/心气低时摸她，失落" }), "「心气低时的样子」选哪种，下面就列哪种的规矩", string.Join("｜", seen));
        await Ui(() => Click(Card("碰她时").Children[0]));

        // ---- 下拉框：展开多高跟着选项走 ----
        await Ui(() => GoPage("陪伴"));
        ComboBox pick = await Ui(() => Inside(PageBody).OfType<ComboBox>().First(c => c.Items.Count >= 4));
        await Ui(() => { pick.ApplyTemplate(); pick.BringIntoView(); pick.IsDropDownOpen = true; });
        var drop = await Ui(() => (Popup)pick.Template.FindName("PART_Popup", pick));
        ok(await Soon(() => drop.IsOpen && ((FrameworkElement)drop.Child).ActualHeight is > 60 and var tall && tall < pick.Items.Count * 40 + 40), "下拉框展开：几项就多高，底下不留一大片空白", await Ui(() => $"{pick.Items.Count} 项，{((FrameworkElement)drop.Child).ActualHeight:0} 高"));
        await Shot("下拉框", await Ui(() => (FrameworkElement)drop.Child));
        await Ui(() => { pick.IsDropDownOpen = false; _panel.Close(); });

        // ---- 左边那一列：开着动作 mod 才有它这一栏 ----
        await OpenPanel(mod);
        await Ui(() => GoPage("概览"));
        bool before = await Ui(() => Nav().Contains("LolisActions"));
        var seen2 = T("LolisChat.Kernel.World.ModSeen"); var mods = Array.CreateInstance(seen2, 1); mods.SetValue(Activator.CreateInstance(seen2, seen2.GetConstructors()[0].GetParameters().Select((p, i) => i == 0 ? "LolisActions" : p.HasDefaultValue ? p.DefaultValue : Activator.CreateInstance(p.ParameterType)).ToArray()), 0);
        object kernel = Get(mod, "Kernel"), had = Get(kernel, "Partners");
        var slot = kernel.GetType().GetField("<Partners>k__BackingField", Any);
        slot.SetValue(kernel, T("LolisChat.Kernel.World.PartnerSet").GetMethod("Detect", Any) is var detect ? detect.Invoke(null, detect.GetParameters().Select((p, i) => i == 0 ? mods : null).ToArray()) : null);
        await Ui(() => GoPage("LolisActions"));
        ok(!before && await Ui(() => Nav() is var n && n.IndexOf("LolisActions") == n.Count - 2 && !Inside(_settings).OfType<Button>().Any(b => b.Content is string s && s.StartsWith("‹"))), "左边多一栏「LolisActions」（在「关于」上面），没开这个 mod 就没有", before + "；" + await Ui(() => string.Join("、", Nav())));
        await Shot("左边一栏", await Ui(() => _settings));
        slot.SetValue(kernel, had);
        await Ui(() => _panel.Close());

        // ---- 从 VPet 的 mod 设置进来 ----
        string dll = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "LolisActions.dll"));
        if (!File.Exists(dll)) dll = Environment.GetEnvironmentVariable("ACTIONS_DLL") ?? "C:/Alot/src/LolisChat/addons/LolisActions/bin/Release/LolisActions.dll";
        var host = ((MainPlugin)mod).MW;
        await Ui(() =>
        {
            var type = Assembly.LoadFrom(dll).GetTypes().Single(t => typeof(MainPlugin).IsAssignableFrom(t));
            var plugin = (MainPlugin)Activator.CreateInstance(type, host);
            if (plugin.PluginName != "LolisActions") throw new InvalidOperationException("名字和 mod 不一样，VPet 认不出：" + plugin.PluginName);
            plugin.Setting();
        });
        var panel = T("LolisChat.Plugin.MainPanel");
        Window Opened() => (Window)panel.GetField("_open", Any).GetValue(null);
        ok(await Soon(() => Opened() != null && (string)Get(Call(Opened(), "ViewOf", "设置"), "CurrentPage") == "LolisActions"), "VPet 的 mod 设置里点 LolisActions 的「设置」：打开的就是「LolisActions」页", await Ui(() => Opened() == null ? "没开" : "开着"));
        await Ui(() => { GC.KeepAlive(Opened()); Opened()?.Close(); });
    }
}
