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

/// <summary>日程套餐台架里的两段：写好的提醒到点说出来（日程说）；在主面板「日历」里真的点一遍，以前排的搬进来（日程排）。话全是编的。</summary>
internal static partial class Program
{
    /// <summary>12-25 以前的写法：设置里一张平的单子。</summary>
    private static void OldRows(JsonObject s)
    {
        Hushed(s);
        s["timetable"] = new JsonObject { ["rows"] = new JsonArray(new JsonObject { ["at"] = "20:00", ["do"] = "随手画画", ["days"] = "every", ["since"] = "2026-12-22T09:00:00" }) };
    }

    private static async Task Reminding(object mod, object care, Action<bool, string, string> ok, Func<string, string> log)
    {
        HookCards();
        Set(care, "Enabled", false);
        await OwnPlays();
        _writes = asked => asked.Contains("他在日程里写好") ? "[招手]主人，虚构的饭点到啦。" : null;
        async Task<string> Plan(string line) => await Command(mod, "日程 " + line);
        string In(int minutes) => ((DateTime)Get(mod, "Now")).AddMinutes(minutes).ToString("HH:mm");
        string Heard(string line) => $"「{line}」说了 {Opens(line)} 次，{Count()} 次请求\n{log("日程")}\n{log("到点提醒")}";
        List<string> History() => ((System.Collections.IEnumerable)Get(Get(mod, "History"), "Messages")).Cast<object>().Select(m => (string)Get(m, "Content")).ToList();
        var corner = T("LolisChat.Plugin.CornerCards").GetField("_window", Any);
        Task<string> Corner() => Ui(() => corner.GetValue(null) is Window { IsVisible: true } w ? string.Join("｜", Inside(w).OfType<TextBlock>().Select(t => t.Text)) : "");
        async Task Hush() { await Ui(() => _main.MsgBar.ForceClose()); await Task.Delay(600); }
        // 过一分多钟，等心跳转两圈
        async Task Pass(double seconds = 65) { Forward(seconds); await Task.Delay(7000); }

        // 照原话说，不花钱
        await Plan("说 " + In(1) + " 虚构提醒：喝口水");
        Forward(65);
        ok(await Till(() => Opens("虚构提醒：喝口水") == 1, 15) && Count() == 0, "到点：照他写的原话说，一次请求都没有", Heard("虚构提醒：喝口水"));
        ok(await Till(() => History().Any(h => h.Contains("［系统·日程｜") && h.Contains("喝口水")), 15) && (await Plan("")).Contains("已提醒"), "…记成提醒过了，也留在对话里", await Plan("") + string.Join("｜", History().TakeLast(3)));
        await Pass(5); await Hush();
        ok(Opens("虚构提醒：喝口水") == 1, "…只说一次", Heard("虚构提醒：喝口水"));
        await Plan("说 " + In(30) + " 虚构提醒：伸个腰");
        await SayAs(mod, "在吗");
        string asked; lock (Bodies) asked = string.Join("\n", JsonNode.Parse(Bodies[^1])["messages"].AsArray().Select(m => (string)m["content"]));
        ok(asked.Contains("今天到点你要提醒他的：") && asked.Contains("伸个腰") && !asked.Contains("今天给你排好的"), "她知道一会儿要提醒他什么", Tail(asked));
        await Hush();

        // 换成她自己的话：花一次请求
        int Hers() { lock (Bodies) return Bodies.Count(b => (string)JsonNode.Parse(b)["messages"].AsArray().Last()["content"] is { } last && last.Contains("他在日程里写好")); }
        await Plan("让她说 " + In(2) + " 虚构提醒：吃饭");
        Forward(75); await Task.Delay(6500); Forward(60);
        ok(await Till(() => Opens("主人，虚构的饭点到啦。") == 1, 20) && Opens("虚构提醒：吃饭") == 0 && Hers() == 1, "勾了「她自己的话」：她换个说法，一次请求", Heard("主人，虚构的饭点到啦。"));
        await Hush();

        // 到点前删了：不说
        await Plan("说 " + In(1) + " 虚构提醒：删掉的");
        int at = (await Plan("")).Split('\n').ToList().FindIndex(l => l.Contains("删掉的")) + 1;
        await Plan("删 " + at);
        await Pass();
        ok(Opens("虚构提醒：删掉的") == 0, "到点前删了：不说", Heard("虚构提醒：删掉的"));

        // VPet 自己的日程表开着：提醒照说
        await Ui(() => _plan.IsOn = true);
        await Plan("说 " + In(1) + " 虚构提醒：照样说");
        Forward(65);
        ok(await Till(() => Opens("虚构提醒：照样说") == 1, 15), "VPet 的日程表开着：提醒照说", Heard("虚构提醒：照样说"));
        await Ui(() => _plan.IsOn = false);
        await Hush();

        // 他在全屏：退出来以后一张卡片；还没看见就删了的，卡片也不出
        _full = true;
        await Plan("说 " + In(1) + " 虚构提醒：看卡片");
        await Pass(); await Pass(20);
        ok(await Corner() == "", "他在全屏：不弹", await Corner());
        _full = false;
        ok(await Soon(() => corner.GetValue(null) is Window { IsVisible: true } w && Inside(w).OfType<TextBlock>().Any(t => t.Text == "虚构提醒：看卡片"), 20), "退出全屏：一张卡片补上", await Corner() + Heard("虚构提醒：看卡片"));
        await Ui(() => T("LolisChat.Plugin.CornerCards").GetMethod("CloseAll", Any).Invoke(null, null));
        _full = true;
        await Plan("说 " + In(1) + " 虚构提醒：不用了");
        await Pass(); await Pass(20);
        at = (await Plan("")).Split('\n').ToList().FindIndex(l => l.Contains("不用了")) + 1;
        await Plan("删 " + at);
        _full = false;
        await Task.Delay(7000);
        ok(!(await Corner()).Contains("不用了"), "还没看见就删了：卡片也不出", await Corner());
        string back = await Plan("撤销");
        ok(back.Contains("不用了"), "撤销删的：又列出来", back);
        await Pass(); await Hush();

        // 日程关着：不说，写清为什么
        object cfg = Get(Get(Get(mod, "Settings"), "Timetable"), "Value");
        Set(cfg, "Enabled", false);
        await Plan("说 " + In(1) + " 虚构提醒：关着的");
        await Pass(); await Pass(100);
        ok(Opens("虚构提醒：关着的") == 0 && (await Plan("")).Contains("错过了：当时日程已关闭"), "「按日程行动」关着：不说，写清为什么", await Plan("") + Heard("虚构提醒：关着的"));
        Set(cfg, "Enabled", true);
        await Pass(10);
        ok(Opens("虚构提醒：关着的") == 0, "…再打开：过了的不补", Heard("虚构提醒：关着的"));
    }

    private static async Task Arranging(object mod, object care, Action<bool, string, string> ok, Func<string, string> log)
    {
        Set(care, "Enabled", false);
        foreach (var w in await OwnPlays()) w.Graph = "study";
        string file = (string)Call(Get(Get(mod, "Kernel"), "Layout"), "State", "timetable.json");
        JsonNode Saved() => JsonNode.Parse(ReadShared(file));
        string Days(int plan) => string.Join(" ", Saved()["Days"].AsArray().Where(d => (int)d["Plan"] == plan).Select(d => ((string)d["Date"]).Substring(5)));

        // 以前排的一条：搬成一套，套满一个月
        var kept = JsonNode.Parse(ReadShared((string)Get(T("LolisChat.Plugin.LolisChatPlugin").GetField("Layout", Any).GetValue(null), "SettingsFile")));
        ok((string)Saved()["Plans"][0]["Name"] == "每天" && Saved()["Days"].AsArray().Count == 32 && (kept["timetable"]?["rows"] is not JsonArray { Count: > 0 }), "以前排的：搬成「每天」一套，套满一个月，旧的清掉", Saved()["Days"].AsArray().Count + kept["timetable"]?.ToJsonString());

        await Ui(() => T("LolisChat.Plugin.MainPanel").GetMethod("Open", Any).Invoke(null, new[] { mod, "日历" }));
        Window Panel() => Application.Current.Windows.OfType<Window>().Last(w => w.Title.StartsWith("LolisChat · ") && w.IsVisible);
        FrameworkElement View() => (FrameworkElement)Call(Panel(), "ViewOf", "日历");
        FrameworkElement Of(string type) => Inside(View()).OfType<FrameworkElement>().Last(e => e.GetType().Name == type);
        FrameworkElement Month() => Of("CalendarMonth");
        FrameworkElement Day() => Of("TimetableDayCard");
        FrameworkElement Plans() => Of("TimetablePlansCard");
        FrameworkElement Editor(FrameworkElement under) => Inside(under).OfType<FrameworkElement>().Last(e => e.GetType().Name == "TimetableEditor");
        string Text(DependencyObject under) => string.Join("\n", Inside(under).OfType<TextBlock>().Where(t => t.Visibility == Visibility.Visible).Select(t => t.Inlines.Count > 1 ? string.Concat(t.Inlines.OfType<System.Windows.Documents.Run>().Select(r => r.Text)) : t.Text));
        TextBox Box(DependencyObject under, int n) => Inside(under).OfType<TextBox>().ElementAt(n);
        async Task Settle() { await Task.Delay(250); await Ui(() => Panel().UpdateLayout()); }
        async Task Do(Action a) { await Ui(a); await Settle(); }
        void Choose(DependencyObject under, string start) { var c = Inside(under).OfType<ComboBox>().First(); c.SelectedItem = c.Items.OfType<ComboBoxItem>().First(i => ((string)i.Content).StartsWith(start)); }
        async Task Shot(string name)
        {
            if (Environment.GetEnvironmentVariable("LOLIS_RIG_SHOTS") is not { Length: > 0 } dir) return;
            Directory.CreateDirectory(dir);
            await Ui(() =>
            {
                var e = (FrameworkElement)Get(View(), "PageContent");
                e.UpdateLayout();
                var bmp = new RenderTargetBitmap((int)(e.ActualWidth * 1.5), (int)(e.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
                var back = new DrawingVisual();
                using (var dc = back.RenderOpen()) { dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xF4, 0xF5, 0xF7)), null, new Rect(0, 0, e.ActualWidth, e.ActualHeight)); dc.DrawRectangle(new VisualBrush(e) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, e.ActualWidth, e.ActualHeight)); }
                bmp.Render(back);
                var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bmp));
                using var f = File.Create(Path.Combine(dir, name + ".png")); png.Save(f);
            });
        }

        await Settle();
        string day = await Ui(() => Text(Day()));
        ok(day.Contains("12-22 周二（今天）") && day.Contains("20:00 – 20:30") && day.Contains("随手画画　还没到"), "日历：今天的时刻表，几点到几点、走到哪", day);
        ok((await Ui(() => Text(Month()))).Contains("日程排到 01-22，最远能排到 01-22"), "…写着排到哪天、最远能排到哪天", await Ui(() => Text(Month())));

        // 新建一套：起名、加活、加提醒
        await Do(() => Press("新建一套", Plans()));
        await Do(() => { var name = Box(Inside(Plans()).OfType<FrameworkElement>().Last(e => e.GetType().Name == "TimetablePlanBlock"), 0); name.Text = "虚构平日"; name.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent)); });
        await Do(() => { var e = Editor(Plans()); Box(e, 0).Text = "9：00"; Choose(e, "虚构书法"); Press("添加", e); });
        ok(await Ui(() => Box(Editor(Plans()), 0).Text) == "09:30", "加一件活：下一条的钟点跳到它做完", await Ui(() => Box(Editor(Plans()), 0).Text));
        await Do(() => { var e = Editor(Plans()); PickSegment("提醒我", e); Box(e, 0).Text = "12:30"; Box(e, 1).Text = "虚构：吃饭"; Press("添加", e); });
        await Do(() => { var e = Editor(Plans()); Box(e, 0).Text = "25:00"; Box(e, 1).Text = "虚构"; Press("添加", e); });
        ok((await Ui(() => Text(Editor(Plans())))).Contains("请把时间写成 15:00 这样") && await Ui(() => Box(Editor(Plans()), 1).Text) == "虚构", "写错钟点：说清楚，填的还在", await Ui(() => Text(Editor(Plans()))));
        await Do(() => { var e = Editor(Plans()); PickSegment("让她做", e); Box(e, 0).Text = "23:30"; Choose(e, "随手画画"); Press("添加", e); });
        ok((await Ui(() => Text(Editor(Plans())))).Contains("这天的日程已经排满") && await Ui(() => Box(Editor(Plans()), 0).Text) == "23:30", "过了零点：不跳到凌晨去", await Ui(() => Text(Editor(Plans()))));
        string plan = await Ui(() => Text(Plans()));
        ok(plan.Contains("虚构平日　3 条 · 还没有使用") && plan.Contains("提醒你「虚构：吃饭」") && plan.Contains("没签学习套餐，到时间后会先问你"), "存着的：几条、用在几天；没套餐的只说一次", plan);

        // 套用到下周工作日：排了别的，先问
        await Do(() => Press("套用到", Plans()));
        await Do(() => Press("下周工作日（5 天）", Plans()));
        ok((await Ui(() => Text(Plans()))).Contains("下周工作日里有 5 天已有其他安排") && Days(2) == "", "要换掉别的：先问一声", await Ui(() => Text(Plans())));
        await Do(() => Press("替换", Plans()));
        ok(Days(2) == "12-28 12-29 12-30 12-31 01-01" && (await Ui(() => Text(Month()))).Contains("刚才：「虚构平日」套用到了 5 天，替换了 5 天原来的安排"), "换掉：那五天用它，写着做了什么", Days(2) + await Ui(() => Text(Month())));

        // 自己点日子：先画着，点好了才算
        await Do(() => Press("自己选日期", Plans()));
        await Do(() => Click(Pressable(Month(), "26"))); await Do(() => Click(Pressable(Month(), "28"))); await Do(() => Click(Pressable(Month(), "27"))); await Do(() => Click(Pressable(Month(), "27")));
        ok((await Ui(() => Text(Month()))).Contains("选了 1 天，去掉 1 天") && Days(2).StartsWith("12-28"), "自己选日期：先画着，还没改", await Ui(() => Text(Month())) + Days(2));
        await Shot("日程_点日子");
        await Do(() => Press("确定", Month()));
        ok(Days(2) == "12-26 12-29 12-30 12-31 01-01", "点「确定」：一次改完", Days(2));
        await Do(() => Press("撤销", Month())); await Do(() => Press("撤销", Month()));
        ok(Days(2) == "" && Days(1).Split(' ').Length == 32, "撤销两下：都退回去了", Days(2) + "｜" + Days(1));
        await Do(() => Press("套用到", Plans())); await Do(() => Press("下周工作日（5 天）", Plans())); await Do(() => Press("替换", Plans()));

        // 那一天：这天不做、恢复、只改这天、只在这天加；正在填的不会被刷新冲掉
        await Do(() => Click(Pressable(Month(), "28")));
        ok((await Ui(() => Text(Day()))).Contains("12-28 周一") && (await Ui(() => Text(Day()))).Contains("虚构书法"), "点 28 号：看那天的时刻表", await Ui(() => Text(Day())));
        await Do(() => Press("这天不做", Day()));
        ok((await Ui(() => Text(Day()))).Contains("随手画画　这天不做") && Saved()["Plans"][1]["Items"].AsArray().Count == 3, "「这天不做」：那套不动", await Ui(() => Text(Day())));
        await Do(() => Press("恢复", Day()));
        await Do(() => Press("只改这天", Day()));
        await Do(() => { var e = Editor(Day()); Box(e, 0).Text = "22:00"; Press("保存", e); });
        day = await Ui(() => Text(Day()));
        ok(day.Contains("22:00 – 22:30\n随手画画　只在这天") && Saved()["Plans"][1]["Items"].AsArray().Any(i => (string)i["At"] == "23:30"), "「只改这天」：换了钟点，那套还是 23:30", day);
        await Do(() => { var e = Editor(Day()); PickSegment("提醒我", e); Box(e, 1).Text = "填了一半"; });
        await Do(() => Click(Pressable(Month(), "22")));
        await Do(() => ((MulticastDelegate)GetField(Get(mod, "Timetable"), "Walked")).DynamicInvoke());
        ok(await Ui(() => Box(Editor(Day()), 1).Text) == "填了一半", "到点了、换一天看：正在填的都还在", await Ui(() => Box(Editor(Day()), 1).Text));
        await Do(() => Choose(Day(), "不排"));
        ok(!Days(1).StartsWith("12-22") && (await Ui(() => Text(Day()))).Contains("这天没有安排"), "右上角选「不排」", Days(1) + await Ui(() => Text(Day())));
        await Shot("日程_整页");

        // 删一套
        await Do(() => Press("删", ((Panel)Inside(Plans()).OfType<FrameworkElement>().First(e => e.GetType().Name == "TimetablePlanBlock")).Children[0]));
        ok(Saved()["Plans"].AsArray().Count == 1 && Days(1) == "" && (await Ui(() => Text(Plans()))).Contains("刚才：删除了「每天」"), "删一套：用着它的日子空着，能撤销", Saved()["Plans"].AsArray().Count + Days(1));
        ok(log("日程").Contains("搬进存档"), "日志里写着搬过来了", log("日程"));
    }
}
