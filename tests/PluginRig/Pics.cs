using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LinePutScript;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;

/// <summary>
/// 聊天里的表情图：真插件、真气泡、真聊天页，照片图库是现做的（路径照官方的写，好对上说明表）。
///   PluginRig pics &lt;dll 文件夹&gt; &lt;工作文件夹&gt;        设 LOLIS_RIG_SHOTS=文件夹、VPET=VPet 文件夹：用官方的图出两张样子
/// </summary>
internal static partial class Program
{
    private static async Task Pics(object mod)
    {
        void Ok(bool ok, string what, string got = null) { Console.WriteLine((ok ? "通过" : "不对") + "  " + what + (ok || got == null ? "" : "\n    实际：" + got)); if (!ok) _wrong++; }
        var host = FakeWindow.Of(((MainPlugin)mod).MW);
        object cfg = Get(Get(Get(mod, "Settings"), "Bubble"), "Value");
        Set(cfg, "ChatPicChance", 100.0);
        string Bubble() => _main.MsgBar is MessageBar { IsVisible: true } b ? b.TText.Text : "";
        Border Shown(string name) => _main.MsgBar is MessageBar { IsVisible: true } b ? Inside(b).OfType<Border>().FirstOrDefault(i => i.ToolTip as string == name && i.Background is ImageBrush) : null;
        string Asked() { lock (Bodies) return (string)JsonNode.Parse(Bodies.Last(x => JsonNode.Parse(x)["tools"] != null))["messages"].AsArray().Last(m => (string)m["role"] == "user")["content"]; }
        string Sent() { lock (Bodies) return JsonNode.Parse(Bodies.Last(x => JsonNode.Parse(x)["tools"] != null))["messages"].AsArray().Last(m => (string)m["role"] == "assistant")["content"].ToString(); }
        async Task<string> Turn(string his, string reply) { lock (_script) _script.Enqueue(reply); await SayAs(mod, his); return Asked(); }
        string Pic() => (string)GetOrNull(((System.Collections.IEnumerable)Get(Get(mod, "History"), "Messages")).Cast<object>().Last(), "Pic");

        // ---- 一张都没解锁 ----
        string state = await Turn("在吗", "[自若]在呢。");
        Ok(!state.Contains("发图"), "一张都没解锁：不提发图", state);
        state = await Turn("发个表情包看看", "[自若]没有嘛。");
        Ok(state.Contains("没有能发的") && !state.Contains("[发图"), "他要，可是没有：告诉她实话", state);

        // ---- 解锁了几张 ----
        string pack = Path.Combine(Folder("图库"), "expression.zlps"), other = Path.Combine(Folder("图库"), "别的包.zlps"), vpet = Environment.GetEnvironmentVariable("VPET");
        await Ui(() =>
        {
            if (!string.IsNullOrEmpty(vpet)) File.Copy(Path.Combine(vpet, "mod", "0000_core", "file", "expression.zlps"), pack);
            else using (var zip = ZipFile.Open(pack, ZipArchiveMode.Create))
                foreach (string f in new[] { "NO.1/01.png", "NO.1/02.png", "NO.1/05.png", "NO.1/13.png", "NO.3/01.png" }) using (var w = zip.CreateEntry(f).Open()) Png(w, Colors.Plum);
            using (var zip = ZipFile.Open(other, ZipArchiveMode.Create)) using (var w = zip.CreateEntry("1.png").Open()) Png(w, Colors.SkyBlue);
        });
        var files = new Resources(); files.AddSource("expression.zlps", pack); files.AddSource("别的包.zlps", other);
        Photo P(string zip, string path, string name, string tags, bool open = true) => new Photo(new Line($"photo:|zip#{zip}:|path#{path}:|type#Thumbnail:|name#{name}:|tags#{tags}:|desc#说明:|")) { PlayerInfo = open ? new Photo.Info(new Sub(name)) { UnlockTime = Fixed } : null };
        host.Give("FileSources", files);
        host.Give("Photos", new[]
        {
            P("expression", "NO.1/01.png", "官方的应援", "表情包,开心"), P("expression", "NO.1/02.png", "官方的哭哭", "表情包,悲伤"), P("expression", "NO.1/13.png", "官方的十三", "表情包,动作"),
            P("expression", "NO.3/01.png", "官方的等饭", "表情包,吃喝"), P("expression", "NO.1/05.png", "官方的吃瓜", "表情包,吃喝", open: false), P("别的包", "1.png", "虚构开心", "表情包,开心"),
        }.ToList());
        state = await Turn("今天好累", "[自若]歇会儿。");
        Ok(!state.Contains("发图"), "他没开着聊天页：不主动给她挑", state);
        state = await Turn("发个表情包", "[自若]去主面板看。");
        Ok(state.Contains("[发图：名字]") && state.Contains("聊天页里看得到"), "在桌面上开口要：照给，让她说一声去哪儿看", state);
        await Ui(() => T("LolisChat.Plugin.MainPanel").GetMethod("Open", Any).Invoke(null, new[] { mod, "聊天" }));
        state = await Turn("明天要考试，给我加油", "[闪亮]好耶，冲呀！[发图：应援]");
        Ok(state.Contains("[发图：名字]") && !state.Contains("看得到") && state.Contains("应援（") && state.Contains("哭哭（") && state.Contains("虚构开心（开心）"), "给她几张挑：表里的、别的 mod 加的都有", state);
        Ok(!state.Contains("吃瓜") && !state.Contains("十三") && !state.Contains("老登"), "没解锁的、说明表里不要的，不给", state);
        Ok(await Soon(() => Bubble() == "好耶，冲呀！" && Shown("应援") == null, 20), "气泡里：话说完整了，没有记号，也不摆图", await Ui(Bubble));
        Ok(Pic() == "应援", "记进了聊天记录", Pic());

        state = await Turn("嘿嘿", "[自若]笑什么。[发图：哭哭]");
        Ok(!state.Contains("｜这次可以顺手") && Sent() == "[闪亮]好耶，冲呀！[发图：应援]", "刚发过：这句不给她挑；上一句带着图的样子拼回去", Sent());
        Ok(await Soon(() => Bubble() == "笑什么。", 20) && await Ui(() => Shown("哭哭") == null && Shown("应援") == null) && Pic() == null, "没给她挑却照着写的：去掉记号，不发图", await Ui(Bubble));
        state = await Turn("再来张表情", "[委屈]给你。[发图：哭哭]");
        Ok(state.Contains("他想看你发表情图") && Pic() == "哭哭" && await Ui(() => Shown("哭哭") == null), "他开口要：刚发过也给", state);

        // ---- 多久发一张，能调 ----
        Set(cfg, "ChatPicGap", 0);
        state = await Turn("哈哈", "[自若]嗯。");
        Ok(state.Contains("｜这次可以顺手"), "「发过一张后，至少隔几句再发」调成 0：刚发过，这句照样给她挑", state);
        Set(cfg, "ChatPicChance", 0.0); state = await Turn("哈哈哈", "[自若]嗯。");
        Ok(!state.Contains("发图"), "机会调成 0：不给她挑", state);
        Set(cfg, "ChatPicChance", 100.0); Set(cfg, "ChatPicGap", 2);

        // ---- 聊天页 ----
        Window Panel() => Application.Current.Windows.OfType<Window>().Last(w => w.Title.StartsWith("LolisChat · ") && w.IsVisible);
        FrameworkElement View() => (FrameworkElement)Call(Panel(), "ViewOf", "聊天");
        Border[] Frames() => Inside(View()).OfType<Border>().Where(b => b.ToolTip is "应援" or "哭哭").ToArray();
        Ok(await Soon(() => { Panel().UpdateLayout(); return Frames().Length == 2 && Frames().All(f => f.Background is ImageBrush && f.ActualHeight > 100); }), "聊天页：两张图都在话下面");
        Ok(await Ui(() => !Inside(View()).OfType<TextBlock>().Any(t => t.Text.Contains("发图"))), "聊天页：看不到记号");
        await Snap("表情图_聊天", View);

        // ---- 他也能发：输入栏的表情 ----
        object faces = await Ui(() => GetField(View(), "_faces"));
        FrameworkElement Card() => (FrameworkElement)Get(faces, "Card");
        Border[] Tiles() => Inside(Card()).OfType<Border>().Where(b => b.Width == 76).ToArray();
        await Ui(() => { ((Window)Panel()).Activate(); Call(faces, "Open"); });
        Ok(await Soon(() => Tiles().Length == 4 && Tiles().All(t => t.Background is ImageBrush)), "输入栏的表情：解锁了、能用的四张，和她的是同一套", await Ui(() => string.Join("、", Tiles().Select(t => t.ToolTip))));
        await Snap("表情图_表情栏", Card);
        await Ui(() => Call(View(), "Hidden")); Ok(!await Ui(() => ((System.Windows.Controls.Primitives.Popup)GetField(faces, "_popup")).IsOpen), "切到别的栏：表情栏跟着收起"); await Ui(() => Call(faces, "Open"));
        double calm = (double)Get(Get(mod, "Morale"), "Value");
        lock (_script) _script.Enqueue("[自若]哭什么啦。[发图：虚构开心]");
        int asked; lock (Bodies) asked = Bodies.Count;
        await Ui(() => Tiles().First(t => (string)t.ToolTip == "哭哭").RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent }));
        Ok(await Soon(() => Bubble() == "哭什么啦。" && Pic() == "虚构开心", 20), "点一张就发出去；她接话，也能回一张", await Ui(Bubble));
        lock (Bodies) Ok(Bodies.Count > asked, "发了请求"); state = Asked();
        Ok(state.Contains("［表情图：哭哭（") && state.Contains("他发来的是一张表情图") && state.Contains("[发图：名字]") && !state.Contains("他想看你发"), "她知道是图、图上什么样，这轮有图可回", state);
        Ok(await Soon(() => Inside(View()).OfType<Border>().Count(b => b.ToolTip is "哭哭" && b.HorizontalAlignment == HorizontalAlignment.Right && b.Background is ImageBrush) == 1)
            && await Ui(() => !Inside(View()).OfType<TextBlock>().Any(t => t.Text.Contains("表情图"))), "聊天页：他那张靠右摆着，没有记号");
        Ok(Math.Abs((double)Get(Get(mod, "Morale"), "Value") - calm) < 10, "图名不拿去判断凶没凶她");
        await Snap("表情图_他发的", View);
        await Ui(() => Call(faces, "Open"));
        Ok(await Ui(() => Tiles().Length == 5 && (string)Tiles()[0].ToolTip == "哭哭"), "再打开：刚发过的摆在最前", await Ui(() => string.Join("、", Tiles().Select(t => t.ToolTip))));
        // 右键收藏：摆到最前头，刚发过的退后；再右键能置顶、取消
        string[] Heads() => Inside(Card()).OfType<TextBlock>().Select(t => t.Text).ToArray();
        async Task<string> Right(string pic, string choose)
        {
            await Ui(() => Tiles().First(t => (string)t.ToolTip == pic).RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Right) { RoutedEvent = UIElement.MouseRightButtonUpEvent })); await Task.Delay(200);
            string all = await Ui(() => { var menu = (ContextMenu)Get(faces, "Asking"); string items = string.Join("、", menu.Items.Cast<MenuItem>().Select(m => m.Header)); var hit = menu.Items.Cast<MenuItem>().First(m => (string)m.Header == choose); menu.IsOpen = false; hit.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); return items; });
            await Task.Delay(200); return all;
        }
        Ok(await Ui(() => Heads().Contains("全部（右键可以收藏）")), "还没收藏过：提一句右键", await Ui(() => string.Join("｜", Heads())));
        string offered = await Right("应援", "收藏"); string second = await Ui(() => (string)Tiles().Last().ToolTip); if (second == "应援") second = await Ui(() => (string)Tiles()[^2].ToolTip);
        Ok(offered == "收藏" && await Ui(() => Heads()[0] == "收藏" && (string)Tiles()[0].ToolTip == "应援" && Heads().Contains("全部") && ((System.Windows.Controls.Primitives.Popup)GetField(faces, "_popup")).IsOpen), "右键收藏：摆在最前头，表情栏还开着", offered + " " + await Ui(() => string.Join("｜", Heads())));
        await Right(second, "收藏"); Ok(await Ui(() => (string)Tiles()[0].ToolTip == second && (string)Tiles()[1].ToolTip == "应援"), "后收藏的在前");
        offered = await Right("应援", "移到最前"); Ok(offered == "移到最前、取消收藏" && await Ui(() => (string)Tiles()[0].ToolTip == "应援" && (string)Tiles()[1].ToolTip == second), "右键收藏过的：能重新置顶", offered);
        Ok(await Soon(() => Tiles().All(t => t.Background is ImageBrush)), "收藏那几格也有图"); await Snap("表情图_收藏", Card);
        await Right(second, "取消收藏"); string saved = File.ReadAllText(Path.Combine(_root, "data", "state", "picfaves.json"));
        Ok(await Ui(() => (string)Tiles()[1].ToolTip != second) && saved.Contains("NO.1/01.png") && saved.Split(".png").Length == 2, "取消了就拿下来；收藏存着", saved);
        await Ui(() => ((System.Windows.Controls.Primitives.Popup)GetField(faces, "_popup")).IsOpen = false);

        // ---- 小纸条：聊天页中间一张纸 ----
        Call(Get(mod, "Agent"), "AppendTurn", T("LolisChat.Features.Bond.QuestPrompts").GetMethod("NoteStub", Any).Invoke(null, new object[] { "第一次一起听歌" }), "［实况 12-26］", "虚构的主人：\n今天那两首歌，我后来又哼了一下午。\n晚霞的颜色也是边哼边调的，所以橘色多了一点。\n——她", "quest", null);
        await Ui(() => Call(View(), "Refresh"));
        Grid Paper() => Inside(View()).OfType<Grid>().FirstOrDefault(g => g.ToolTip is string tip && tip.EndsWith("点击打开回忆册"));
        Ok(await Ui(() => Paper() is { HorizontalAlignment: HorizontalAlignment.Center } note && Inside(note).OfType<TextBlock>().Any(t => t.Text == "——她" && t.TextAlignment == TextAlignment.Right) && !Inside(View()).OfType<Border>().Any(b => b.HorizontalAlignment == HorizontalAlignment.Left && Inside(b).OfType<TextBlock>().Any(t => t.Text.Contains("哼了一下午")) && b.MaxWidth < 9000)), "小纸条：中间一张纸，落款在右下，不套话框");
        await Snap("小纸条_聊天", View);

        // ---- 关掉、图没了 ----
        Set(cfg, "ChatPics", false);
        state = await Turn("发个表情包", "[自若]不发啦。");
        Ok(!state.Contains("表情图"), "设置里关掉：不提了", state);
        Set(cfg, "ChatPics", true);
        host.Give("Photos", new System.Collections.Generic.List<Photo>());
        ((System.Collections.IDictionary)GetField(Get(mod, "Pics"), "_decoded")).Clear();
        await Ui(() => Call(View(), "Refresh"));
        Ok(await Soon(() => Inside(View()).OfType<TextBlock>().Any(t => t.Text == "［表情图：应援］")), "聊天页里原来那张：写一行小字");
        // ---- 设置里找得到 ----
        await OpenPanel(mod);
        await Ui(() => GoPage("表现"));
        string look = await Ui(() => Words((FrameworkElement)PageBody));
        Ok(look.Contains("发表情的频率") && look.Contains("适中") && look.Contains("你要求时直接发"), "设置「表现」有一张「发表情」：频率五档，摆在明面上", look);
        await Snap("设置_发表情", () => (FrameworkElement)PageBody);
        await DeskStickers(mod, Ok, Turn, Snap);
        string log = ReadShared(Path.Combine(_root, "data", "logs", "log.txt"));
        Ok(!log.Contains("气泡显示失败") && !log.Contains("说明表没读成"), "日志里没有报错");
        Console.WriteLine(_wrong == 0 ? "全部通过" : $"有 {_wrong} 条不对");
        if (_wrong > 0) throw new InvalidOperationException("表情图不对");

        async Task Snap(string name, Func<FrameworkElement> what)
        {
            if (Environment.GetEnvironmentVariable("LOLIS_RIG_SHOTS") is not { Length: > 0 } dir) return;
            await Task.Delay(600);
            await Ui(() =>
            {
                var e = what();
                var v = new DrawingVisual();
                var box = new Rect(0, 0, e.ActualWidth, e.ActualHeight);
                using (var dc = v.RenderOpen()) { dc.DrawRectangle(Brushes.White, null, box); dc.DrawRectangle(new VisualBrush(e) { Stretch = Stretch.None }, null, box); }
                var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(box.Width * 1.5), (int)(box.Height * 1.5), 144, 144, PixelFormats.Pbgra32); bmp.Render(v);
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                Directory.CreateDirectory(dir);
                using var f = File.Create(Path.Combine(dir, name + ".png")); enc.Save(f);
            });
        }
    }
}
