using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HarmonyLib;
using LinePutScript;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;
using Going = VPet_Simulator.Core.Main.WorkingState;

/// <summary>
/// 日历：真插件、真的 VPet 主控件，钟拨到过节那天。规矩（哪天、哪一步）在 CoreTest 里测，这里看话说没说出来、卡片和主面板对不对、夜里睡没睡。
///   PluginRig festive &lt;dll 文件夹&gt; &lt;工作文件夹&gt;       PART=圣诞（祝贺、面板顶上那条、日历一栏）| 跨年（一直陪着）| 晚回来（零点过了几分钟才等到他）| 走开（零点没赶上，白天补）
///   设 LOLIS_RIG_SHOTS=文件夹：顺手把倒数的卡片、日历一栏、过节那条存成 PNG（全是编的）
/// </summary>
internal static partial class Program
{
    private static int _yearAsks;

    private static string FestiveScript(string asked) => asked.Contains("年终回顾给他看") ? _yearAsks++ == 0 ? "……" : "热热闹闹的一年\n有你在，真好。" : asked.Contains("十二月的回顾给他看") ? "慢慢的十二月\n下个月也要在一起。" : asked.Contains("决定今晚先不睡") ? "[比心]今晚不睡啦，陪你跨年。" : asked.Contains("月 1 日零点整") ? "[比心]新年快乐，主人。"
        : asked.Contains("离零点跨年还有五分钟") ? "[比心]快到了，别走开。" : asked.Contains("零点刚过去") ? "[比心]你来啦，新年快乐。" : asked.Contains("昨晚零点没赶上") ? "[比心]新年快乐，昨晚没等到你。" : asked.Contains("今天是圣诞节") ? "[比心]圣诞快乐，礼物在最上面。" : null;

    private static void To(string at) => _skew = DateTime.Parse(at, CultureInfo.InvariantCulture) - Fixed - _run.Elapsed;

    private static async Task Festive(object mod)
    {
        void Ok(bool ok, string what, string got = null) { Console.WriteLine((ok ? "通过" : "不对") + "  " + what + (ok || got == null ? "" : "\n    实际：" + got)); if (!ok) _wrong++; }
        object kernel = Get(mod, "Kernel"), drive = Get(mod, "SpeakDrive");
        var fake = FakeWindow.Of(((MainPlugin)mod).MW);
        string Log(string word) => string.Join("\n", ReadShared(Path.Combine(_root, "data", "logs", "log.txt")).Split('\n').Where(l => l.Contains(word)));
        Window Card() => Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.Title == "LolisChat 跨年" && w.IsVisible);
        string Face() => Application.Current.Dispatcher.Invoke(() => Card() is { } c ? string.Join("｜", Inside(c).OfType<TextBlock>().Where(t => t.Visibility == Visibility.Visible).Select(t => t.Text)) : "没有卡片");
        int Said(string line) { lock (_opens) return _opens.Count(o => o.Contains(line)); }
        string All() { lock (_opens) return string.Join("｜", _opens); }
        List<string> Journal(string kind) => ((System.Collections.IEnumerable)Call(Get(kernel, "Journal"), "Recent", 500, new[] { kind })).Cast<object>().Select(e => (string)Get(e, "Text")).ToList();
        async Task Go(string at) { Call(drive, "Restore", 0.0, DateTime.MinValue); To(at); await Task.Delay(1500); }
        string Asks() { lock (Bodies) return string.Join("\n", Bodies.Select(b => (string)System.Text.Json.Nodes.JsonNode.Parse(b)["messages"].AsArray().Last()["content"]).Select(s => "…" + s.Substring(Math.Max(0, s.Length - 160)))); }
        Task Still() => Soon(() => _main.DisplayType.Type == GraphInfo.GraphType.Default, 15);
        async Task Shot(Func<FrameworkElement> what, string name)
        {
            if (Environment.GetEnvironmentVariable("LOLIS_RIG_SHOTS") is not { Length: > 0 } dir) return;
            Directory.CreateDirectory(dir);
            await Ui(() =>
            {
                var e = what();
                e.UpdateLayout();
                var bmp = new RenderTargetBitmap((int)(e.ActualWidth * 2), (int)(e.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
                bmp.Render(e);
                var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bmp));
                using var f = File.Create(Path.Combine(dir, name + ".png")); png.Save(f);
            });
        }

        Set(Get(Get(Get(mod, "Settings"), "Body"), "Value"), "IdleActions", false);
        Set(Get(mod, "ProactiveConfig"), "Enabled", false);
        Set(Get(Get(Get(mod, "Settings"), "Days"), "Value"), "Greet", true);
        foreach (string r in new[] { "Yearly", "Monthly" }) Set(Get(Get(Get(mod, "Settings"), "Recap"), "Value"), r, false);   // 回顾也在这两天
        await Still();
        if (Part == "圣诞") await Christmas();
        else if (Part == "回顾") await Recaps();
        else await NewYearsEve(stays: Part == "跨年");
        string errors = Log("出错") + Log("异常") + Log("失败") + Log("没画出来");
        Ok(errors.Length == 0, "日志里没有报错", errors);
        Console.WriteLine(_wrong == 0 ? "全部通过" : $"有 {_wrong} 条不对");
        if (_wrong > 0) throw new InvalidOperationException("日历有不对的");

        // ---------------- 回顾 ----------------

        async Task Recaps()
        {
            object days = Get(Get(Get(mod, "Settings"), "Days"), "Value");
            foreach (string d in new[] { "Greet", "NewYear" }) Set(days, d, false);
            foreach (string r in new[] { "Yearly", "Monthly" }) Set(Get(Get(Get(mod, "Settings"), "Recap"), "Value"), r, true);
            string[] Files() => Directory.GetFiles(_root, "回顾_*.md", SearchOption.AllDirectories).Select(Path.GetFileName).OrderBy(n => n).ToArray();
            string Read(string name) => File.ReadAllText(Directory.GetFiles(_root, name, SearchOption.AllDirectories).Single());
            for (int d = 10; d < 14; d++) { await Go($"2026-12-{d} 15:00:00"); Call(Get(kernel, "Journal"), "Add", "bond.quest.done", "虚构的委托", null, null); }
            await Go("2026-12-31 23:40:00"); await Go("2027-01-01 00:20:00");
            Ok(Count() == 0 && Files().Length == 0, "跨年前后：不写回顾", Asks());
            await Go("2027-01-01 08:10:00");
            Ok(await Soon(() => Log("先不写").Length > 0, 10) && Files().Length == 0 && Count() == 1, "头一回她没出声：不算写过，也不留一份光有数字的", Log("回顾") + "\n" + Asks());
            await Go("2027-01-01 08:40:00");
            Ok(Count() == 1, "一小时内不再问", Asks());
            await Go("2027-01-01 09:20:00");
            Ok(await Soon(() => Files().Contains("回顾_2026.md"), 10) && Read("回顾_2026.md").StartsWith("# 热热闹闹的一年") && Read("回顾_2026.md").Contains("有你在"), "过一小时再问：年终的写好了", Log("回顾"));
            Ok(await Soon(() => Journal("life.recap").Any(t => t.Contains("热热闹闹的一年")), 5), "事件簿记一条");
            await Go("2027-01-01 09:30:00");
            Ok(await Soon(() => Files().Contains("回顾_2026-12.md"), 10) && Read("回顾_2026-12.md").Contains("下个月也要在一起"), "接着写十二月的", Log("回顾"));
            await Go("2027-01-01 10:30:00"); await Go("2027-01-02 10:30:00");
            string state = File.ReadAllText(Path.Combine(_root, "data", "state", "recap.json"));
            Ok(Count() == 3 && Files().Length == 2 && !state.Contains("热热闹闹"), "写过的不再写；存成文件了，状态里不留底", Count() + state);
        }

        // ---------------- 圣诞 ----------------

        async Task Christmas()
        {
            string pack = Path.Combine(Folder("相册"), "虚构包.zlps");
            await Ui(() => { using var zip = ZipFile.Open(pack, ZipArchiveMode.Create); for (int i = 0; i < 9; i++) using (var w = zip.CreateEntry($"子/{i}.png").Open()) Png(w, Color.FromRgb((byte)(120 + i * 12), 150, 140)); });
            var files = new Resources(); files.AddSource("虚构包.zlps", pack);
            Photo P(int i, string holiday, bool open) => new Photo(new Line($"photo:|zip#虚构包:|path#子/{i}.png:|type#Illustration:|name#圣诞{i}:|desc#说明:|"))
            { PlayerInfo = open ? new Photo.Info(new Sub("圣诞" + i)) { UnlockTime = new DateTime(2026, 12, 25, 0, 5, 0) } : null };
            var photos = Enumerable.Range(0, 7).Select(i => P(i, "Christmas", true)).Append(P(7, "Christmas", false)).Append(P(8, "Spring_Festival", true)).ToList();
            foreach (var p in photos) p.UnlockAble = new Photo.UnlockCondition(new Line("unlock:|")) { Holiday = p.Name == "圣诞8" ? Photo.UnlockCondition.HolidayType.Spring_Festival : Photo.UnlockCondition.HolidayType.Christmas };
            fake.Give("FileSources", files); fake.Give("Photos", photos);

            await Go("2026-12-25 07:30:00"); await Go("2026-12-25 07:40:00");
            Ok(Count() == 0, "早上 8 点以前：不说，也不问模型", Count() + " 次请求");
            _full = true;
            await Go("2026-12-25 08:30:00"); await Go("2026-12-25 08:31:00");
            Ok(Count() == 0 && Said("圣诞快乐") == 0, "他在全屏：先不说", All());
            _full = false;
            Task Open(string tab) => Ui(() => T("LolisChat.Plugin.MainPanel").GetMethod("Open", Any).Invoke(null, new[] { mod, tab }));
            Window Panel() => Application.Current.Windows.OfType<Window>().Last(w => w.Title.StartsWith("LolisChat · ") && w.IsVisible);
            string Banner() => Panel() is var p && ((ContentControl)GetField(p, "_festive")).Content is DependencyObject c ? string.Join("｜", Inside(c).OfType<TextBlock>().Select(t => t.Text)) : "没有";
            await Open("聊天");
            Ok(await Ui(Banner) == "圣诞节", "还没祝贺：面板顶上先摆照片", await Ui(Banner));
            await Go("2026-12-25 08:33:00");
            bool said = await Soon(() => Said("圣诞快乐") == 1, 25);
            Ok(said && Count() == 1, "回到电脑前：来祝贺一句，一次请求", $"{All()}，{Count()} 次请求\n" + Log("特殊日子"));
            Ok(await Soon(() => Banner() == "圣诞节｜圣诞快乐，礼物在最上面。", 15), "话跟着摆到面板顶上", await Ui(Banner));
            int Tiles() => Inside((DependencyObject)((ContentControl)GetField(Panel(), "_festive")).Content).OfType<Border>().Count(b => (b.ToolTip as string)?.Contains("说明") == true);
            Ok(await Ui(Tiles) == 6, "最多六张，都是已经解锁的圣诞照片", (await Ui(Tiles)).ToString());
            await Go("2026-12-25 12:00:00"); await Go("2026-12-25 12:01:00"); await Go("2026-12-25 20:00:00");
            Ok(Said("圣诞快乐") == 1 && Count() == 1 && Journal("her.initiative").Concat(Journal("talk.initiative")).Any(j => j.StartsWith("圣诞节 · ")), "一天只说一次，记进事件簿", All() + "｜" + string.Join("、", Journal("talk.initiative")));

            // 日历一栏
            await Open("日历");
            string page = await Ui(() => { Panel().UpdateLayout(); return string.Join("\n", Inside((DependencyObject)Call(Panel(), "ViewOf", "日历")).OfType<TextBlock>().Select(t => t.Text)); });
            Ok(page.Contains("2026 年 12 月") && page.Contains("今天\n圣诞节") && page.Contains("元旦") && page.Contains("还有 7 天"), "日历：今天、这个月、接下来一年", page);
            Ok(new[] { "零点", "跨年", "倒数", "祝贺", "红包", "守岁" }.All(x => !page.Replace("跨年夜", "").Contains(x)), "…不透露她那天会做什么", page);
            await Shot(() => (FrameworkElement)Panel().Content, "过节_日历一栏");
            await Ui(() => Press("下个月 ›", (DependencyObject)Call(Panel(), "ViewOf", "日历")));
            Ok(await Ui(() => Inside((DependencyObject)Call(Panel(), "ViewOf", "日历")).OfType<TextBlock>().Any(t => t.Text == "2027 年 1 月")), "翻到下个月");
            await Ui(() => Press("回到本月", (DependencyObject)Call(Panel(), "ViewOf", "日历")));
            await Ui(() => Click(Pressable((DependencyObject)Call(Panel(), "ViewOf", "日历"), "19")));
            Ok(await Ui(() => Panel().Title) == "LolisChat · 她的一天", "点过去的一天：去看她那天做了什么", await Ui(() => Panel().Title));
            await Ui(() => Click(Inside((DependencyObject)((ContentControl)GetField(Panel(), "_festive")).Content).OfType<Border>().First(b => (b.ToolTip as string)?.Contains("说明") == true)));
            Ok(fake.Searched?.StartsWith("圣诞") == true, "点一张照片：去原版图库里找它", fake.Searched);
            await Ui(() => Press("✕", (DependencyObject)((ContentControl)GetField(Panel(), "_festive")).Content));
            Ok(await Soon(() => Banner() == "没有"), "点 ×：今天不再摆", await Ui(Banner));
            await Ui(() => Panel().Close());
            await Open("聊天");
            Ok(await Ui(Banner) == "没有", "关了再开：还是不摆");
            await Go("2026-12-28 10:00:00"); await Go("2026-12-28 10:01:00");
            Ok(Count() == 1 && (await Command(mod, "过节")).Contains("今天没有要祝贺的日子"), "平常日子：什么都不做", await Command(mod, "过节"));

            // 先看看倒数
            string tried = await Command(mod, "跨年 试");
            bool ten = await Soon(() => Face().Contains("一起跨年"), 5);
            Ok(ten && tried.Contains("十秒"), "「先看看」：身边出倒数的卡片", tried + Face());
            await Shot(() => (FrameworkElement)Card().Content, "跨年_十秒");
            Ok(await Soon(() => Face().Contains("新年快乐"), 14) && Count() == 1, "数完：新年快乐，不花钱", await Ui(Face));
            await Shot(() => (FrameworkElement)Card().Content, "跨年_到点");
            Ok(await Soon(() => Card() == null, 12), "自己收起");
        }

        // ---------------- 跨年 ----------------

        async Task NewYearsEve(bool stays)
        {
            await Go("2026-12-31 18:30:00");
            Ok(Count() == 0 && (await Command(mod, "跨年")).Contains("还没到"), "傍晚：还没到", await Command(mod, "跨年") + "\n" + Asks());
            await Go("2026-12-31 19:01:00");
            Ok(await Soon(() => Said("今晚不睡啦") == 1, 25) && await Soon(() => Log("零点那句写好了").Length > 0, 10) && Count() == 2, "19 点：说一声今晚不睡，零点那句先写好", All() + "｜" + Count() + " 次请求\n" + Log("跨年"));
            for (int h = 23; h < 24; h++) foreach (string m in new[] { "01:00", "10:00", "31:00" }) await Go($"2026-12-31 {h}:{m}");
            await Task.Delay(2500);
            Ok(_main.State != Going.Sleep && !Log("夜间睡眠").Contains("去睡"), "23 点过了：没去睡", _main.State + Log("夜间睡眠"));
            if (stays)
            {
                _idle = 1200;   // 二十分钟没碰键鼠：在看晚会，不算走开
                await Go("2026-12-31 23:55:05");
                Ok(await Soon(() => Face().Contains("还有 4 分"), 8), "23:55：倒数的卡片出来了", await Ui(Face));
                Ok(await Soon(() => Said("快到了，别走开") == 1, 20), "叫他一声", All());
                await Shot(() => (FrameworkElement)Card().Content, "跨年_还有几分");
                await Still(); await Task.Delay(3000);
                await Go("2026-12-31 23:58:00");
                Ok(Said("新年快乐") == 0, "没到零点：不抢着说", All());
                // 半路关掉开关：卡片收起、不再占着零点的位置；开回来接着等
                object days = Get(Get(Get(mod, "Settings"), "Days"), "Value");
                Ok(await Soon(() => GetField(Get(kernel, "Voice"), "_hold") != null, 5), "零点前两三分钟：别的话先排着");
                Set(days, "NewYear", false);
                Ok(await Soon(() => Card() == null && GetField(Get(kernel, "Voice"), "_hold") == null, 6), "这时把开关关了：卡片收起，别的话不再等", await Ui(Face) + Log("跨年"));
                Set(days, "NewYear", true);
                Ok(await Soon(() => Card() != null && GetField(Get(kernel, "Voice"), "_hold") != null, 8), "开回来：接着倒数", await Ui(Face) + Log("跨年"));
                await Go("2026-12-31 23:59:52");
                Ok(await Soon(() => Face().Contains("一起跨年｜") && System.Text.RegularExpressions.Regex.IsMatch(Face(), @"｜[1-9]($|｜)"), 9), "最后十秒是大数字", await Ui(Face));
                Ok(Said("新年快乐") == 0 && await Soon(() => Said("新年快乐，主人。") == 1, 25), "零点：新年快乐", All() + Log("跨年"));
                Ok((await Ui(Face)).Contains("新年快乐") && (await Ui(Face)).Contains("2027"), "卡片也变了", await Ui(Face));
                Ok(await Soon(() => Log("「元旦」祝贺过了").Length > 0, 15) && Count() == 3, "记下来；一整晚三次请求", Count() + "\n" + Asks());
                await Go("2027-01-01 00:03:00");
                Ok(await Soon(() => Card() == null, 8), "过一会儿卡片自己收起", await Ui(Face));
                await Go("2027-01-01 01:10:00");
                await Task.Delay(1500);
                Ok(_main.State != Going.Sleep, "他还在：她陪着", _main.State.ToString());
                _idle = 3000;
                await Go("2027-01-01 01:25:00"); await Go("2027-01-01 01:56:00"); await Go("2027-01-01 02:12:00");
                Ok(await Soon(() => _main.State == Going.Sleep, 25), "他走开半小时：她去睡了", _main.State + "\n" + await Command(mod, "跨年") + "\n" + Log("跨年") + "\n" + Log("夜间睡眠"));
                _idle = 0;
                await Go("2027-01-01 08:30:00"); await Go("2027-01-01 09:30:00"); await Task.Delay(1500);
                Ok(Said("昨晚没等到你") == 0 && Count() == 3, "零点说过了：白天不再祝贺一遍", All());
                return;
            }
            // 23:40 走开，零点不在
            _idle = 3000;
            if (Part == "晚回来")
            {
                await Go("2026-12-31 23:56:00"); await Go("2026-12-31 23:59:30"); await Go("2027-01-01 00:07:00"); await Task.Delay(1500);
                int none = All().Contains("新年快乐") ? 1 : 0;
                _idle = 0; await Go("2027-01-01 00:08:00");
                Ok(none == 0 && await Soon(() => Said("你来啦，新年快乐。") == 1, 30) && Said("新年快乐，主人。") == 0, "零点过了八分钟才等到他：现写一句，不说「零点整」", All() + Log("跨年"));
                Ok(await Soon(() => Log("「元旦」祝贺过了").Length > 0, 15), "记下来");
                await Go("2027-01-01 08:30:00"); await Go("2027-01-01 09:30:00"); await Task.Delay(1500);
                Ok(Said("昨晚没等到你") == 0, "白天不再祝贺一遍", All());
                return;
            }
            await Go("2026-12-31 23:56:00"); await Go("2026-12-31 23:59:30"); await Go("2027-01-01 00:05:00"); await Go("2027-01-01 00:31:00");
            Ok(Said("新年快乐") == 0 && await Ui(() => Card() == null), "他不在：不对着空屋子说，也不出卡片", All());
            Ok(Log("今晚到这").Length > 0 && await Soon(() => _main.State == Going.Sleep, 25), "零点半：她去睡了", _main.State + "\n" + Log("跨年") + "\n" + Log("夜间睡眠"));
            await Go("2027-01-01 08:00:20"); await Task.Delay(1500);
            _idle = 0;
            await Go("2027-01-01 08:30:00"); await Go("2027-01-01 08:31:00");
            Ok(await Soon(() => Said("昨晚没等到你") == 1, 40), "早上见到他：补上，说清昨晚没赶上", All() + "\n" + Log("特殊日子") + Log("夜间睡眠") + _main.State);
            await Go("2027-01-02 09:00:00"); await Go("2027-01-02 09:01:00");
            Ok(Said("昨晚没等到你") == 1, "第二天不再说", All());
        }
    }
}
