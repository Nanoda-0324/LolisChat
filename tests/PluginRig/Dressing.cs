using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VPet_Simulator.Core;
using PetMain = VPet_Simulator.Core.Main;

/// <summary>
/// 装扮：真插件、真的 VPet 主控件。贴纸攒到了报一次、点了才换、VPet 的气泡真的变色又原样还回去。哪件第几枚在 CoreTest 里测。
///   PluginRig looks &lt;dll 文件夹&gt; &lt;工作文件夹&gt;       PART=攒（同一个工作文件夹再开一次 = 重启）
///   设 LOLIS_RIG_SHOTS=文件夹：顺手把几种气泡、解锁的卡片、「装扮」那张卡存成 PNG（全是编的）
/// </summary>
internal static partial class Program
{
    private static string LooksScript(string asked) => asked.Contains("换来了新东西") ? "[闪亮]有新样子了，挑一个嘛。" : null;

    private static async Task Dressing(object mod, bool again)
    {
        void Ok(bool ok, string what, string got = null) { Console.WriteLine((ok ? "通过" : "不对") + "  " + what + (ok || got == null ? "" : "\n    实际：" + got)); if (!ok) _wrong++; }
        object kernel = Get(mod, "Kernel"), quests = Get(mod, "Quests"), looks = Get(mod, "Looks");
        string Log(string word) => string.Join("\n", ReadShared(Path.Combine(_root, "data", "logs", "log.txt")).Split('\n').Where(l => l.Contains(word)));
        string Saved() => File.Exists((string)Call(Get(kernel, "Layout"), "State", "looks.json")) ? File.ReadAllText((string)Call(Get(kernel, "Layout"), "State", "looks.json")) : "没有";
        int Journal() => ((System.Collections.IEnumerable)Call(Get(kernel, "Journal"), "Recent", 500, new[] { "bond.unlock" })).Cast<object>().Count();
        System.Collections.IList Book() => (System.Collections.IList)Get(Get(quests, "State"), "Stickers");
        void Stick(int upTo)
        {
            var type = T("LolisChat.Features.Bond.Sticker");
            while (Book().Count < upTo) { object s = Activator.CreateInstance(type); Set(s, "Title", "虚构"); Set(s, "QuestId", "x" + Book().Count); Set(s, "At", Fixed); Book().Add(s); }
            Call(quests, "SaveLocked");
        }
        async Task Pass(int seconds = 31) { Forward(seconds); await Task.Delay(1300); }
        Border Body() => ((MessageBar)_main.MsgBar).FindName("BorderMain") as Border;
        Window Card() => Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsVisible && w.Content is FrameworkElement b && Inside(b).OfType<TextBlock>().Any(t => t.Text.Contains("枚贴纸，解锁了")));
        string Face() => Card() is { } c ? string.Join("｜", Inside(c).OfType<TextBlock>().Select(t => t.Text).Where(t => t.Length > 0)) : "没有";
        void Shut() => T("LolisChat.Plugin.CornerCards").GetMethod("CloseAll", Any).Invoke(null, null);
        Task Stand() => Ui(() => { _main.MsgBar.ForceClose(); _main.State = PetMain.WorkingState.Nomal; _main.DisplayToNomal(); });
        async Task Clean() { await Stand(); await Soon(() => _main.DisplayType.Type == GraphInfo.GraphType.Default, 15); ForgetActs(mod); await Task.Delay(200); lock (_played) _played.Clear(); }
        async Task Shot(Func<FrameworkElement> what, string name)
        {
            if (Environment.GetEnvironmentVariable("LOLIS_RIG_SHOTS") is not { Length: > 0 } dir) return;
            Directory.CreateDirectory(dir);
            await Ui(() =>
            {
                var e = what(); e.UpdateLayout();
                var bmp = new RenderTargetBitmap((int)(e.ActualWidth * 2), (int)(e.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
                var at = new DrawingVisual();   // 它在父级里有偏移：借画刷画，不然画到图外面去
                using (var c = at.RenderOpen()) c.DrawRectangle(new VisualBrush(e) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(e.RenderSize));
                bmp.Render(at);
                var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bmp));
                using var f = File.Create(Path.Combine(dir, name + ".png")); png.Save(f);
            });
        }
        Color Back() => ((SolidColorBrush)Body().Background).Color;
        var cream = Color.FromRgb(0xFF, 0xF9, 0xEA);

        Set(Get(Get(Get(mod, "Settings"), "Body"), "Value"), "IdleActions", false);
        await Clean();
        if (again) await Reopened();
        else await Gathering();
        string errors = Log("出错") + Log("异常") + Log("失败");
        Ok(errors.Length == 0, "日志里没有报错", errors);
        Console.WriteLine(_wrong == 0 ? "全部通过" : $"有 {_wrong} 条不对");
        if (_wrong > 0) throw new InvalidOperationException("装扮有不对的");

        // ---------------- 攒到了 ----------------

        async Task Gathering()
        {
            Color was = await Ui(Back);
            await Pass(55); await Pass();
            Ok(await Ui(Card) == null && Count() == 0 && (await Command(mod, "装扮")).Contains("再 1 枚是主面板皮肤「碎彩纸」"), "一枚都没有：不弹卡、不问模型", await Command(mod, "装扮"));
            _full = true; Stick(12); await Pass(); await Pass();
            Ok(Saved() == "没有" || !Saved().Contains("cream"), "他在全屏：先不报", Saved());
            _full = false; await Pass();
            Ok(await Soon(() => Card() != null, 12) && await Ui(() => Face().Contains("爱心配星星") && Face().Contains("气泡「奶油」") && Face().Contains("碎彩纸") && !Face().Contains("猫窝")), "装上时就有 12 枚：一张卡写三样", await Ui(Face));
            Ok(await Soon(() => { lock (_opens) return _opens.Any(o => o.Contains("有新样子了")); }, 15) && Count() == 1, "她说一句，一次请求", $"{Count()} 次");
            Ok(Saved().Contains("heartstar") && Saved().Contains("cream") && Journal() == 1 && await Ui(Back) == was, "记下报过了，事件簿一条；没点就不换", Saved());
            await Pass(); await Pass();
            Ok(Journal() == 1 && Count() == 1, "不报第二遍");
            await Shot(() => (FrameworkElement)Card().Content, "装扮_解锁卡片");
            Window Main() => Application.Current.Windows.OfType<Window>().Last(w => w.Title.StartsWith("LolisChat · ") && w.IsVisible);
            await Ui(() => T("LolisChat.Plugin.MainPanel").GetMethod("Open", Any).Invoke(null, new object[] { mod, "聊天" }));
            Ok(await Soon(() => Inside(Main()).OfType<Button>().Count(b => b.Content as string == "去小铺看看 ›") == 1, 5), "聊天里她那句下面有一个「去小铺看看 ›」");
            await Shot(() => (FrameworkElement)Main().Content, "聊天_攒贴纸");
            await Ui(() => Main().Close());

            await Ui(() => Inside(Card()).OfType<Button>().Where(b => b.Content as string == "换上").Last().RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)));
            Ok(await Soon(() => Back() == cream) && Saved().Contains("\"cream\"") && await Ui(() => Inside(Card()).OfType<Button>().Any(b => b.Content as string == "已换上")), "点「换上」：VPet 的气泡变成奶油色", (await Ui(Back)).ToString());
            Ok(await Ui(() => Inside(Body()).OfType<Image>().Count(i => !i.IsHitTestVisible)) == 1, "角上一枚小图案，不挡鼠标");
            const string Line = "换了个新样子，好不好看呀？你倒是说句话嘛。";
            async Task Speak() { await Ui(() => { _main.MsgBar.Show("萝莉小测", Line); ((MessageBar)_main.MsgBar).Opacity = 1; }); await Soon(() => ((MessageBar)_main.MsgBar).TText.Text == Line, 12); }
            await Speak();
            double dressed = await Ui(() => { Body().UpdateLayout(); return Body().ActualHeight; });
            Rect spot = await Ui(() => { var i = Inside(Body()).OfType<Image>().First(x => !x.IsHitTestVisible); return i.TransformToAncestor(Body()).TransformBounds(new Rect(i.RenderSize)); });
            double wide = await Ui(() => Body().ActualWidth);
            Ok(spot.Top < 20 && spot.Right > wide - 24 && spot.Right <= wide, "图案贴在右上角", $"{spot}，气泡宽 {wide:0}");
            await Command(mod, "装扮 还原");
            string[] names = { "奶油", "樱粉", "薄荷", "夜空" };
            foreach (string n in names)
            {
                await Command(mod, "装扮 试 " + n);
                await Speak(); await Shot(Body, "气泡_" + n);
                Ok(await Ui(() => Inside(Body()).OfType<Image>().Count(i => !i.IsHitTestVisible)) == 1, n + "：换来换去角上还是一枚");
            }
            await Command(mod, "装扮 还原"); await Task.Delay(200);
            Ok(await Ui(Back) == cream && !Saved().Contains("night"), "「试」不存，还原后是他选着的那个");
            // 换着我们的样子时，VPet 换了主题：换回原来的，用的是新主题的颜色
            await Ui(() => { ((FrameworkElement)_main.MsgBar.This).Resources["Primary"] = new SolidColorBrush(Colors.Khaki); });
            Ok(await Ui(Back) == cream, "VPet 换了主题：还是我们的颜色");
            await Ui(() => Call(looks, "Wear", Enum.Parse(T("LolisChat.Features.Bond.LookKind"), "Bubble"), null)); await Task.Delay(200);
            Ok(await Ui(Back) == Colors.Khaki && await Ui(() => Inside(Body()).OfType<Image>().Count()) == 0 && !Saved().Contains("\"bubble\": \"cream\""), "换回原来的：是现在主题的颜色，图案拿掉", (await Ui(Back)) + Saved());
            await Speak();
            Ok(Math.Abs(await Ui(() => { Body().UpdateLayout(); return Body().ActualHeight; }) - dressed) < 1, "换不换样子，气泡一样高", $"{dressed:0}");
            await Ui(() => Call(looks, "Wear", Enum.Parse(T("LolisChat.Features.Bond.LookKind"), "Bubble"), "cream"));

            // 别的 mod 中途把 VPet 的气泡换成了自己的一个：半分钟里穿上新的，旧的还原
            var old = (MessageBar)_main.MsgBar;
            await Ui(() => { _main.UIGrid.Children.Remove(old); var fresh = new MessageBar(_main); _main.MsgBar = fresh; _main.UIGrid.Children.Add(fresh); }); await Pass();
            Ok(await Soon(() => Back() == cream) && await Ui(() => ((SolidColorBrush)((Border)old.FindName("BorderMain")).Background).Color) == Colors.Khaki, "气泡整个被换掉：新的穿上，旧的脱下来");

            // 摸头冒的图案
            Canvas Air() => (Canvas)GetField(GetField(((System.Collections.IEnumerable)GetField(mod, "_started")).Cast<object>().First(m => m.GetType().Name == "ShowModule"), "_layer"), "_canvas");
            await Ui(() => Air()?.Children.Clear());
            ((Action<int>)Get(mod, "Celebrate"))(8);
            Ok(await Soon(() => Air()?.Children.OfType<TextBlock>().Any(t => t.Text == "♥") == true, 4) && await Ui(() => !Air().Children.OfType<Image>().Any()), "没选：冒的还是原来的爱心");
            await Ui(() => Call(looks, "Wear", Enum.Parse(T("LolisChat.Features.Bond.LookKind"), "Pat"), "heartstar"));
            Ok(await Soon(() => Air().Children.OfType<Image>().Any(), 4), "选了：当场冒几个新图案");
            await Task.Delay(3600); await Ui(() => Air().Children.Clear()); Call(GetField(((System.Collections.IEnumerable)GetField(mod, "_started")).Cast<object>().First(m => m.GetType().Name == "ShowModule"), "_layer"), "ClickPet", "摸摸头"); await Task.Delay(400);
            var sizes = await Ui(() => Air().Children.OfType<Image>().Select(i => i.Width).ToList());
            Ok(sizes.Count == 3 && sizes.Distinct().Count() == 3 && sizes.All(w => w is > 14 and < 60), "摸一下冒三颗，有大有小", string.Join(" ", sizes.Select(w => $"{w:0}")));
            var words = await Ui(() => Inside(Air()).OfType<TextBlock>().Where(t => t.Text.Contains("摸摸头")).Select(t => t.Text + " " + ((SolidColorBrush)t.Foreground).Color).ToList());
            Ok(words.Count == 1 && words[0].StartsWith("摸摸头") && words[0].EndsWith("#FFD9577A") && await Ui(() => Inside(Air()).OfType<Image>().Count()) == 4, "「摸摸头」那行跟着特效：前头换成它的图案，字换成它的颜色", string.Join("｜", words));
            Ok(!(bool)await Ui(() => Call(looks, "Wear", Enum.Parse(T("LolisChat.Features.Bond.LookKind"), "Pat"), "snow")), "没解锁的换不上");
            // 喷出来的那件：没换到手，借来试
            await Command(mod, "装扮 全开"); await Task.Delay(2200); await Ui(() => Air().Children.Clear());
            await Ui(() => Call(looks, "Wear", Enum.Parse(T("LolisChat.Features.Bond.LookKind"), "Pat"), "confetti-pat")); await Task.Delay(4200); await Ui(() => Air().Children.Clear());
            object layer = GetField(((System.Collections.IEnumerable)GetField(mod, "_started")).Cast<object>().First(m => m.GetType().Name == "ShowModule"), "_layer");
            Call(layer, "ClickPet", "摸摸头"); await Task.Delay(120);
            List<(double x, double y)> Bits() => Air().Children.OfType<Image>().Select(i => { var p = i.TranslatePoint(new Point(i.ActualWidth / 2, i.ActualHeight / 2), Air()); return (p.X, p.Y); }).ToList();
            var first = await Ui(Bits); await Task.Delay(330); var high = await Ui(Bits); await Task.Delay(700); var later = await Ui(Bits);
            double Mean(List<(double x, double y)> at) => at.Average(p => p.y); double Wide(List<(double x, double y)> at) => at.Max(p => p.x) - at.Min(p => p.x);
            Ok(first.Count == 10 && high.Count == 10 && later.Count == 10 && Mean(high) < Mean(first) - 20 && Mean(later) > Mean(high) + 30 && Wide(later) > Wide(first) + 30, "碎彩纸：摸一下从头两边喷出十片，先冲上去、散开，再落下来", $"{Mean(first):0} → {Mean(high):0} → {Mean(later):0}，宽 {Wide(first):0} → {Wide(later):0}");
            for (int i = 0; i < 25; i++) Call(layer, "ClickPet", "摸摸头");
            await Task.Delay(300); int most = await Ui(() => Air().Children.OfType<Image>().Count());
            Ok(most is > 60 and <= 90, "摸得再快，天上也有个数", $"{most}");
            await Task.Delay(2500); Ok(await Ui(() => !Air().Children.OfType<Image>().Any()), "落完就没了");
            await Command(mod, "装扮 收回");

            // 回忆册
            string album = await Ui(() =>
            {
                var rows = (System.Collections.IEnumerable)Call(looks, "Rows");
                var card = (FrameworkElement)T("LolisChat.Plugin.LooksCard").GetMethod("Build", Any).Invoke(null, new object[] { rows, null });
                var w = new Window { Content = card, Width = 820, SizeToContent = SizeToContent.Height, Left = -4000, Top = -4000, ShowInTaskbar = false, ShowActivated = false, Title = "装扮样子" };
                w.Show(); w.UpdateLayout();
                return string.Join("｜", Inside(card).OfType<FrameworkElement>().Select(e => e is TextBlock t ? t.Text.Trim() : e is Button { Content: string s } ? s : "").Where(t => t.Length > 0));
            });
            bool Says(string name, string state) => System.Text.RegularExpressions.Regex.IsMatch(album, name + "｜[^｜]*｜" + state);
            Ok(Says("奶油", "使用中") && Says("爱心配星星", "使用中") && Says("猫窝", "还差 3 枚贴纸") && Says("月夜", "还差 48 枚贴纸"), "回忆册「装扮」：使用中的、还差几枚", album);
            await Shot(() => (FrameworkElement)Application.Current.Windows.OfType<Window>().First(w => w.Title == "装扮样子").Content, "装扮_回忆册");
        }

        // ---------------- 重启 ----------------

        async Task Reopened()
        {
            Ok(await Soon(() => Back() == cream), "重启：气泡还是他选着的", (await Ui(Back)).ToString());
            await Pass(55); await Pass();
            Ok(await Ui(Card) == null && Count() == 0, "报过的不再报");
            Stick(15); await Clean(); await Pass();
            Ok(await Soon(() => Card() != null && Face().Contains("主面板皮肤「猫窝」"), 12), "到 15 枚：主面板多一款皮肤", await Ui(Face));
            // 他让她安静：先不报，免得卡片排在内存里、重启就没了
            await Ui(Shut); Stick(20); await Command(mod, "安静 30"); await Pass(); await Pass();
            Ok(!Saved().Contains("flower") && await Ui(Card) == null, "他让她安静：先不报", Saved());
            await Command(mod, "安静 恢复"); await Pass(); await Pass();
            Ok(Saved().Contains("flower"), "安静完再报", Saved());
            // 30 枚那次同时有个小约定：那边说，这边只弹卡
            await Ui(Shut); await Clean(); Stick(30); Call(quests, "QueueUnlock", 30); int asked = Count(); await Pass(); await Pass();
            Ok(Saved().Contains("p-bloom") && Count() == asked && await Ui(Card) != null, "同时有小约定：不连着说两回", $"{Count() - asked} 次请求，卡片：{await Ui(Face)}\n{Saved()}");
            Set(quests.GetType() == null ? null : Get(quests, "State"), "Stickers", Activator.CreateInstance(typeof(List<>).MakeGenericType(T("LolisChat.Features.Bond.Sticker"))));
            Ok((await Command(mod, "装扮")).Contains("✓ 15 枚"), "委托簿丢了重来：解锁过的不收回", await Command(mod, "装扮"));
        }
    }
}
