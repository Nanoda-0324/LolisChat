using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

/// <summary>设置页台架：「分时段设置」那张卡——档案收着和展开、开关、先后、重叠、新建、改名、删除、恢复预设；时段的时刻；细调里每一项和旁边标的常态；概览、作息卡的入口。</summary>
internal static partial class Program
{
    private static async Task PanelHours(object mod, Action<bool, string> ok, Func<string, string> file)
    {
        const string Quiet = "安静时段", Peak = "峰谷时段", Mine = "自定义档案";
        Border Card() => Inside(PageBody).OfType<Border>().First(b => b.Child is StackPanel && Inside(b).OfType<TextBlock>().Any(t => t.Text == "分时段设置"));
        Border[] Rows() => Inside(Card()).OfType<Border>().Where(b => b.Child is StackPanel && Inside(b).OfType<Button>().Any(x => x.ToolTip as string == "上移")).ToArray();
        string NameOf(Border row) => Inside(row).OfType<TextBlock>().First().Text;
        string Order() => string.Join(" ", Rows().Select(NameOf));
        Border Row(string name) => Rows().Single(r => NameOf(r) == name);
        Button Arrow(string name, string way) => Inside(Row(name)).OfType<Button>().First(b => b.ToolTip as string == way);
        ToggleButton Switch(string name) => Inside(Row(name)).OfType<ToggleButton>().First();
        void Push(Button b) => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        void Fold(string name) => ((StackPanel)Row(name).Child).Children.OfType<DockPanel>().First().RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
        bool Unfolded(string name) => ((StackPanel)Row(name).Child).Children[1].Visibility == Visibility.Visible;
        Button Tune(string name) => Inside(Row(name)).OfType<Button>().First(b => (b.Content as string)?.StartsWith("细调") == true);
        TextBox[] Times(string name) => Inside(Row(name)).OfType<TextBox>().Where(t => t.Width == 58).ToArray();
        string Shown(string name) => string.Join(" ", Times(name).Select(t => t.Text));
        TextBox Title(string name) => Inside(Row(name)).OfType<TextBox>().First();
        void Enter(TextBox box, string text)
        {
            box.Text = text;
            box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(box), 0, System.Windows.Input.Key.Enter) { RoutedEvent = UIElement.KeyDownEvent });
        }
        void Click(ToggleButton t) { t.IsChecked = t.IsChecked != true; t.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
        async Task Do(Action act) { await Ui(act); await Task.Delay(350); }
        void Shot(string name)
        {
            if (Environment.GetEnvironmentVariable("LOLIS_RIG_SHOTS") is not { Length: > 0 } dir) return;
            var e = Card(); e.UpdateLayout();
            var bmp = new RenderTargetBitmap((int)(e.ActualWidth * 2), (int)(e.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
            var at = new DrawingVisual();
            using (var c = at.RenderOpen()) { c.DrawRectangle(Brushes.White, null, new Rect(e.RenderSize)); c.DrawRectangle(new VisualBrush(e) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(e.RenderSize)); }
            bmp.Render(at);
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bmp));
            using var f = File.Create(Path.Combine(dir, name + ".png")); png.Save(f);
        }

        object Hours() => Get(Get(mod, "Kernel"), "Hours");
        object Setting(string section) => Get(Get(Get(mod, "Settings"), section), "Value");
        object Saved(string id) => ((System.Collections.IEnumerable)Get(Setting("Hours"), "Profiles")).Cast<object>().First(p => (string)Get(p, "Id") == id);
        // 细调里的一行：名字对得上的那格 Grid 里的开关、格子、常态那句；同名的（几个「最短间隔」）按从上到下第几个
        Grid Line(string of, string name, int at = 0) => Inside(Row(of)).OfType<Grid>().Where(g => g.ColumnDefinitions.Count == 3 && Inside(g).OfType<TextBlock>().Any(t => t.Text == name)).ElementAt(at);
        ToggleButton Knob(string of, string name) => Inside(Line(of, name)).OfType<ToggleButton>().Single();
        TextBox[] Boxes(string of, string name, int at = 0) => Inside(Line(of, name, at)).OfType<TextBox>().ToArray();
        string Usual(string of, string name, int at = 0) => Line(of, name, at).Children.OfType<TextBlock>().Last().Text;

        // 平时：两份档案都收着
        await Do(() => { Call(_settings, "ForPreview", false, false); GoPage("连接与花费"); });   // 平常的样子：该收着的收着
        ok(await Ui(() => Inside(Card()).OfType<ToggleButton>().First().IsChecked == true && Order() == Quiet + " " + Peak && Switch(Quiet).IsChecked == true && Switch(Peak).IsChecked == false), "分时段设置：一开始开着，安静时段开、峰谷时段关");
        ok(await Ui(() => !Inside(Card()).OfType<TextBox>().Any() && !Unfolded(Quiet) && !Unfolded(Peak)), "档案平时收着，看不到时刻和每一项");
        ok(await Ui(() => Words(Row(Quiet)).Contains("每天 23:00 至次日 08:00\n安静模式") && Words(Row(Peak)).Contains("工作日 09:00 至 12:00、14:00 至 18:00\n停用 8 项，调整 1 项")), "…收着也看得到时段和改了什么");
        ok(await Ui(() => Words(Card()).Contains("多个档案的时段重叠时，以排列在前的档案为准") && Words(Card()).Contains("当前：")), "写明重叠时以谁为准、现在是哪一份");
        ok(await Ui(() => !Arrow(Quiet, "上移").IsEnabled && Arrow(Quiet, "下移").IsEnabled && Arrow(Peak, "上移").IsEnabled && !Arrow(Peak, "下移").IsEnabled), "头一份不能再上移，末一份不能再下移");
        await Ui(() => Shot("分时段_收起"));

        // 安静时段
        await Do(() => Fold(Quiet));
        ok(await Ui(() => Unfolded(Quiet) && Shown(Quiet) == "23:00 08:00" && Words(Row(Quiet)).Contains("次日") && !Words(Row(Quiet)).Contains("主动搭话")), "点开：名称和时段，每一项还收在「细调」里");
        var held = await Ui(() => Times(Quiet)[0]);
        await Do(() => Enter(Times(Quiet)[0], "22点半"));
        ok(await Ui(() => Shown(Quiet) == "22:30 08:00" && ReferenceEquals(held, Times(Quiet)[0]) && Words(Row(Quiet)).Contains("每天 22:30 至次日 08:00")) && file("settings.json").Contains("\"22:30\""), "随手写「22点半」：认得，存成 22:30，别的格子不重搭");
        await Do(() => Enter(Times(Quiet)[1], "二十五点"));
        ok(await Ui(() => Times(Quiet)[1].Text == "二十五点") && !file("settings.json").Contains("二十五"), "认不出的：留在格子里标红，不存");
        await Do(() => Enter(Times(Quiet)[1], "22:30"));
        ok(await Ui(() => Words(Row(Quiet)).Contains("该时段未生效")), "起止一样：写明该时段未生效");
        await Do(() => Call(_settings, "UndoLast"));
        ok(await Ui(() => Shown(Quiet) == "22:30 08:00" && !Words(Row(Quiet)).Contains("该时段未生效")), "撤销：退回上一步");
        await Do(() => Push(Tune(Quiet)));
        ok(await Ui(() => Knob(Quiet, "安静模式").IsChecked == true && Usual(Quiet, "安静模式") == "关闭" && Knob(Quiet, "主动搭话") is { IsChecked: false, IsEnabled: false } && Knob(Quiet, "绘画").ToolTip as string != "安静模式下停用" && Knob(Quiet, "自动安排活动").IsChecked == true), "细调：安静模式开着，它管的几项变灰，别的照常");
        await Ui(() => Shot("分时段_安静时段"));
        await Do(() => Click(Knob(Quiet, "安静模式")));
        ok(await Ui(() => Knob(Quiet, "主动搭话") is { IsChecked: true, IsEnabled: true } && !(bool)Get(Saved("quiet"), "Quiet")), "关掉安静模式：那几项又能自己选");
        await Do(() => Press("恢复预设", Row(Quiet)));
        ok(await Ui(() => Shown(Quiet) == "23:00 08:00" && Knob(Quiet, "安静模式").IsChecked == true && !Inside(Row(Quiet)).OfType<Button>().Any(b => b.Content as string == "恢复预设" && b.Visibility == Visibility.Visible)), "恢复预设：时段和每一项都回去，按钮收起");
        await Do(() => Fold(Quiet));

        // 峰谷时段：每一项
        await Do(() => { Click(Switch(Peak)); Fold(Peak); });
        ok(await Ui(() => (bool)Get(Saved("peak"), "Enabled") && Shown(Peak) == "09:00 12:00 14:00 18:00" && Words(Row(Peak)).Contains("默认为 DeepSeek 的高峰计价时段") && !Unfolded(Quiet)), "打开峰谷时段：存上了，摆着 DeepSeek 的高峰时段");
        await Do(() => Push(Tune(Peak)));
        ok(await Ui(() => Knob(Peak, "主动搭话").IsChecked == false && Knob(Peak, "自动安排活动").IsChecked == true && Boxes(Peak, "由模型选择的比例")[0].Text == "0" && !Line(Peak, "最短间隔").IsEnabled && Boxes(Peak, "最短间隔")[0].Text == ""), "花钱的停用，自理照常、不问模型");
        ok(await Ui(() => Usual(Peak, "最短间隔") == "15 分钟" && Usual(Peak, "活动间隔") == "60 至 120 分钟" && Usual(Peak, "由模型选择的比例") == "30%" && Usual(Peak, "记录与回顾") == "开启" && Usual(Peak, "研究") == "关闭" && !Knob(Peak, "研究").IsEnabled), "旁边标着常态的值；常态关着的变灰");
        ok(await Ui(() => new[] { "北京", "歇着", "少一点", "隔久", "她" }.All(x => !Words(Card()).Contains(x))), "字面上没有口语词，也不提北京时间");
        await Do(() => Click(Knob(Peak, "主动搭话")));
        ok(await Ui(() => Line(Peak, "最短间隔").IsEnabled && (bool)Get(Saved("peak"), "Talk")), "打开主动搭话：存上了，间隔可以填了");
        await Do(() => Enter(Boxes(Peak, "最短间隔")[0], "120"));
        await Do(() => Enter(Boxes(Peak, "由模型选择的比例")[0], "10"));
        ok(await Ui(() => (double)Get(Saved("peak"), "TalkGapMinutes") == 120 && Math.Abs((double)Get(Saved("peak"), "ModelPickChance") - 0.1) < 1e-9 && (double)Get(Setting("Proactive"), "ProactiveMinGapMinutes") == 15), "填间隔、填比例：存在这份档案里，常态的不动");
        await Do(() => Enter(Boxes(Peak, "最短间隔")[0], "很久"));
        ok(await Ui(() => Boxes(Peak, "最短间隔")[0].Text == "很久" && (double)Get(Saved("peak"), "TalkGapMinutes") == 120), "填的不是数：标红，不存");
        await Do(() => Enter(Boxes(Peak, "最短间隔")[0], ""));
        await Do(() => Enter(Boxes(Peak, "由模型选择的比例")[0], ""));
        ok(await Ui(() => GetOrNull(Saved("peak"), "TalkGapMinutes") == null && GetOrNull(Saved("peak"), "ModelPickChance") == null && Words(Line(Peak, "最短间隔")).Contains("同常态")), "清空：又和常态一样，格子里写着「同常态」");
        await Do(() => Enter(Boxes(Peak, "活动间隔")[0], "180"));
        ok(await Ui(() => string.Join(" ", Boxes(Peak, "活动间隔").Select(x => x.Text)) == "180 180"), "活动间隔的最短填得比最长还大：最长跟上来");
        await Ui(() => Shot("分时段_峰谷时段"));
        await Do(() => Fold(Peak));

        // 新建、改名
        await Do(() => Press("新建档案", Card()));
        ok(await Ui(() => Order() == $"{Quiet} {Peak} {Mine}" && Unfolded(Mine) && Shown(Mine) == "12:00 14:00" && Switch(Mine).IsChecked == true && Words(Row(Mine)).Contains("与常态相同")), "新建档案：排在最后、直接展开，先和常态一样");
        await Do(() => Enter(Title(Mine), "  "));
        ok(await Ui(() => Title(Mine).Text == Mine), "名称留空：不收，变回原来的");
        await Do(() => Enter(Title(Mine), Peak));
        ok(await Ui(() => Order().EndsWith(Mine)), "和别的档案重名：不收");
        await Do(() => Enter(Title(Mine), " 午休 "));
        ok(await Ui(() => Order().EndsWith(" 午休") && Words(Row("午休")).Contains("每天 12:00 至 14:00")) && file("settings.json").Contains("午休"), "改名：标题跟着变");

        // 重叠与先后
        ok(await Ui(() => !Words(Card()).Contains("重叠部分")), "首尾相接：不算重叠");
        await Do(() => Enter(Times("午休")[0], "11"));
        ok(await Ui(() => Words(Row("午休")).Contains($"重叠部分以「{Peak}」为准") && !Words(Row(Peak)).Contains("重叠部分")), "和前面的撞上：后面那份写明以谁为准");
        await Ui(() => Shot("分时段_重叠"));
        await Do(() => Push(Arrow("午休", "上移")));
        ok(await Ui(() => Order() == $"{Quiet} 午休 {Peak}" && Words(Row(Peak)).Contains("重叠部分以「午休」为准") && !Words(Row("午休")).Contains("重叠部分") && Unfolded("午休")), "上移一位：换它为准，展开的还展开着");
        await Do(() => Push(Arrow("午休", "上移")));
        await Do(() => { Enter(Times("午休")[0], "0"); });
        await Do(() => { Enter(Times("午休")[1], "24:00"); });
        await Do(() => Push(Tune("午休")));
        await Do(() => Enter(Boxes("午休", "活动间隔")[1], "240"));
        ok(await Ui(() => Order() == $"午休 {Quiet} {Peak}" && Words(Card()).Contains("当前：「午休」，持续有效") && (string)Get(GetOrNull(Hours(), "Here"), "Name") == "午休"), "排到最前、每天整天：现在就归它管");
        ok(await Ui(() => (double)Get(Call(Setting("SelfCare"), "During", Get(Hours(), "Here")), "RestMaxMinutes") == 240 && GetOrNull(Hours(), "Hush") == null), "…真的在管：自理用这份的间隔，安静时段让位");
        await Do(() => Press("添加时段", Row("午休")));
        ok(await Ui(() => Times("午休").Length == 4), "再加一段");
        await Do(() => Inside(Row("午休")).OfType<Button>().Last(b => b.Content as string == "删除").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)));
        await Do(() => Inside(Row("午休")).OfType<Button>().Last(b => b.Content as string == "删除").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)));
        ok(await Ui(() => Times("午休").Length == 0 && Words(Row("午休")).Contains("尚未添加时段") && Words(Row("午休")).Contains("未设置时段")), "时段全删光：说清楚这份不生效");
        await Do(() => GoPage("概览"));
        await Do(() => GoPage("连接与花费"));
        ok(await Ui(() => Order() == $"午休 {Quiet} {Peak}" && Unfolded("午休") && !Unfolded(Quiet) && Boxes("午休", "活动间隔")[1].Text == "240"), "换页回来：填的、排的、展开的都在");
        await Do(() => Press("删除档案", Row("午休")));
        ok(await Ui(() => Order() == Quiet + " " + Peak), "删除自建的档案");
        await Do(() => Call(_settings, "UndoLast"));
        ok(await Ui(() => Order() == $"午休 {Quiet} {Peak}"), "…撤销就回来");

        // 别处的入口
        await Do(() => GoPage("概览"));
        ok(await Ui(() => Words(PageBody).Contains("每天 23:00 至次日 08:00，不主动发起互动")), "概览「快捷」：安静时段写着几点到几点");
        ToggleButton Fast() => Inside(PageBody).OfType<Border>().Last(b => Inside(b).OfType<TextBlock>().Any(t => t.Text == Quiet) && Inside(b).OfType<ToggleButton>().Count() == 1) is { } line ? Inside(line).OfType<ToggleButton>().Single() : null;
        await Do(() => Click(Fast()));
        ok(await Ui(() => !(bool)Get(Saved("quiet"), "Enabled") && Fast().IsChecked == false), "…在这里关掉：关的就是那份档案");
        await Do(() => Click(Fast()));
        ok(await Ui(() => (bool)Get(Saved("quiet"), "Enabled")), "…再打开");
        await Do(() => GoPage("陪伴"));
        await Do(() => Press("分时段设置 ›", PageBody));
        ok(await Ui(() => PageNow == "连接与花费"), "「陪伴 · 作息」里点「分时段设置」：到这张卡");

        await Do(() => Press("恢复默认", Card()));
        ok(await Ui(() => Order() == Quiet + " " + Peak && Switch(Peak).IsChecked == false && Switch(Quiet).IsChecked == true && Inside(Card()).OfType<ToggleButton>().First().IsChecked == true), "恢复默认：回到自带的两份");
        await Do(() => Inside(Card()).OfType<ToggleButton>().First().IsChecked = false);
        ok(await Ui(() => GetOrNull(Hours(), "Here") == null && !Words(Card()).Contains("当前：")), "总开关关掉：都照常态");
        await Do(() => Inside(Card()).OfType<ToggleButton>().First().IsChecked = true);

        // 手改写错了：界面上点什么都不把他写的盖掉
        object store = Get(Get(mod, "Settings"), "Store");
        string path = (string)Get(store, "Path"), good = File.ReadAllText(path);
        var root = System.Text.Json.Nodes.JsonNode.Parse(good);
        root["hours"] = System.Text.Json.Nodes.JsonNode.Parse("""{"profiles":[{"id":"mine","name":"虚构档案","spans":"写错了"}]}""");
        string broken = root["hours"].ToJsonString();
        bool Kept() => System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))["hours"].ToJsonString() == broken;
        File.WriteAllText(path, root.ToJsonString());
        await Do(() => { Call(store, "Refresh", true); GoPage("概览"); });
        await Do(() => GoPage("连接与花费"));
        ok(await Ui(() => Words(Card()).Contains("档案内容有误") && Order() == Quiet + " " + Peak), "档案手改写错了：卡片上说明，先用预设的两份");
        await Do(() => Click(Switch(Peak)));
        ok(await Ui(() => Kept() && Switch(Peak).IsChecked == false), "…在卡片里拨开关：不存，开关弹回去");
        await Do(() => GoPage("概览"));
        await Do(() => Click(Fast()));
        ok(await Ui(() => Kept() && Fast().IsChecked == true), "…在概览拨安静时段：一样不存");
        root["hours"] = System.Text.Json.Nodes.JsonNode.Parse("""{"profiles":[{"id":"mine","name":"虚构档案","spans":[{"days":10,"from":"09:00","to":"12:00"}]}]}""");
        File.WriteAllText(path, root.ToJsonString());
        await Do(() => { Call(store, "Refresh", true); GoPage("概览"); });
        await Do(() => GoPage("连接与花费"));
        ok(await Ui(() => { try { return Words(Card()).Contains("虚构档案") && Words(Card()).Contains("未设置时段"); } catch { return false; } }), "星期写成没有的数字：卡片照样显示，那一段不生效");
        File.WriteAllText(path, good);
        await Do(() => { Call(store, "Refresh", true); GoPage("连接与花费"); });
        ok(await Ui(() => !Words(Card()).Contains("档案内容有误")), "…改好以后那句就没了");
        await Do(() => Call(_settings, "ForPreview", false, true));
    }
}
