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
///   PluginRig festive &lt;dll 文件夹&gt; &lt;工作文件夹&gt;       PART=圣诞（祝贺、面板顶上那条、日历一栏）| 跨年（一直陪着）| 晚回来（零点过了几分钟才等到他）| 走开（零点没赶上，白天补）| 烟花 （什么时候放、什么时候不放）| 收起卡片（用她自己的气泡喊；倒数的卡片他收起了）| 零点动作（VPet 升级那段的真图，踩没踩在零点上）| 零点不做（关了动作、心情差、病着、干着活）
///                                                          没模型、没写成（小纸条用现成的）| 没开机、没开机没模型（元旦白天补）
///   设 LOLIS_RIG_SHOTS=文件夹：顺手把倒数的卡片、日历一栏、过节那条存成 PNG（全是编的）
/// </summary>
internal static partial class Program
{
    private static int _yearAsks;

    private static string GiftScript(string asked) => Part is not ("到手" or "补说" or "改口" or "不提" or "关铺" or "补说入睡") ? null
        : asked.Contains("叫他去挑一个换上看看") ? "[闪亮]专属装扮到手啦，快去挑。"
        : !asked.Contains("今天是圣诞节") ? null : Part == "改口" ? "……" : asked.Contains("专属的装扮") ? "[比心]圣诞快乐，还给你留了一身新装扮。" : "[比心]圣诞快乐。";

    private static string FestiveScript(string asked) => GiftScript(asked) is { } gift ? gift : asked.Contains("年终回顾给他看") ? _yearAsks++ == 0 ? "……" : "热热闹闹的一年\n有你在，真好。" : asked.Contains("十二月的回顾给他看") ? "慢慢的十二月\n下个月也要在一起。" : asked.Contains("决定今晚先不睡") ? "[比心]今晚不睡啦，陪你跨年。" : asked.Contains("写一张新年小纸条") ? "[害羞]虚构的祝福写在这里。\n第二行也是编的。\n——虚构落款"
        : asked.Contains("离零点跨年还有五分钟") ? "[比心]快到了，别走开。" : asked.Contains("零点刚过去") ? "[比心]你来啦，新年快乐。" : asked.Contains("昨晚零点没赶上") ? "[比心]新年快乐，昨晚没等到你。" : asked.Contains("昨晚零点你们没碰上") ? "[比心]新年快乐，昨晚没碰上你。" : asked.Contains("今天是圣诞节") ? "[比心]圣诞快乐，礼物在最上面。" : null;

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
        // 给过他的小纸条（心愿簿里存着的）；角上弹着的那张
        List<(string Reason, string Text)> Papers() => ((System.Collections.IEnumerable)GetField(Call(Get(mod, "Quests"), "Snapshot", DateTime.Now), "Item2")).Cast<object>().Select(n => ((string)Get(n, "Reason"), (string)Get(n, "Text"))).ToList();
        string Corner() => Application.Current.Dispatcher.Invoke(() => string.Join("｜", (T("LolisChat.Plugin.CornerCards").GetField("_window", Any).GetValue(null) as Window) is { Content: DependencyObject face } ? Inside(face).OfType<TextBlock>().Select(t => t.Text) : new[] { "没有卡片" }));
        // 台架里小委托平时是关的（免得它自己来要东西）：看小纸条的时候开一下
        void Paper(bool on) => Set(Get(Get(Get(mod, "Settings"), "Quests"), "Value"), "Enabled", on);
        // 她喊的那几声，按先后
        string Cries() { lock (_opens) return string.Join(" ", _opens.Where(o => System.Text.RegularExpressions.Regex.IsMatch(o, "^([0-9]+!+|新年快乐!!)$"))); }
        // VPet 的气泡是不是平常的样子（喊的时候收窄、字放大、名字藏起来）
        string Bar() => Application.Current.Dispatcher.Invoke(() => { var bar = (MessageBar)_main.MsgBar; return $"{((Border)bar.FindName("BorderMain")).HorizontalAlignment} {bar.TText.FontSize:0} {bar.TText.TextWrapping} {bar.ShowTimer.Interval} {((UIElement)bar.FindName("LName")).Visibility}"; });
        void Corners() => Application.Current.Dispatcher.Invoke(() => T("LolisChat.Plugin.CornerCards").GetMethod("CloseAll", Any).Invoke(null, null));   // 过节解锁的那几张先收起，不然小纸条排在后面
        const string AllCries = "10! 9! 8! 7! 6! 5! 4! 3!! 2!! 1!!! 新年快乐!!";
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
        else if (Part is "到手" or "补说" or "改口" or "不提" or "关铺" or "补说入睡") await Gifts();
        else if (Part == "卡片排队")
        {
            var module = Get(mod, "NewYear");
            var config = Get(Get(Get(mod, "Settings"), "Days"), "Value");
            var days = Get(GetField(Get(mod, "Days"), "_state"), "Value");
            var night = Activator.CreateInstance(T("LolisChat.Features.Calendar.NewYearNight"));
            Set(night, "Year", 2027); Set(night, "Began", true);
            Set(days, "Night", night);
            await Ui(() =>
            {
                To("2026-12-31 23:56:30");
                bool OpenNow()
                {
                    Call(module, "Count", 2027);
                    var card = GetField(module, "_card");
                    if (card == null || !(bool)Get(card, "Open")) return false;
                    Call(card, "Close");
                    return true;
                }
                Set(config, "NewYear", false);
                Ok(!OpenNow(), "排队后关了开关，轮到时不再开卡片");
                Set(config, "NewYear", true);
                var before = _main.State;
                _main.State = Going.Sleep;
                Ok(!OpenNow(), "排队后睡下，轮到时不再开卡片");
                _main.State = before;
                To("2026-12-31 23:45:00");
                Ok(!OpenNow(), "排队后拨回时段外，不提前开卡片");
                To("2027-01-01 00:00:01");
                Ok(!OpenNow(), "排队跨过截止点，不补开卡片");
                To("2026-12-31 23:56:30");
                Ok(OpenNow(), "恢复在有效时段，可以再开");
                Set(night, "CardClosed", true);
                Ok(!OpenNow(), "收起记录仍然有效");
            });
        }
        else if (Part is "烟花" or "收起卡片") await Sparks();
        else if (Part is "零点动作" or "零点不做") await Leaping();
        else if (Part is "没模型" or "没写成") await NoLine();
        else if (Part is "没开机" or "没开机没模型") await Missed();
        else if (Part == "中途接管")
        {
            Set(Get(mod, "Config"), "ApiKey", "");
            await Go("2026-12-31 23:55:05");
            Ok(await Soon(() => Card() != null, 10), "卡片先出现");
            await Go("2026-12-31 23:59:46");
            Ok(await Soon(() => Said("10!") == 1, 7), "已经开始倒数");
            var other = await Ui(() => new OtherTalk());
            var seen = await Ui(() => _main.ToolBar.MainGrid.Children);
            bool InCharge() => (bool)Get(Get(Get(kernel, "World"), "Current"), "InCharge");
            await Ui(() => { ((MainPlugin)mod).MW.TalkAPI.Add(other); seen.Add(other.This); });
            Ok(await Soon(() => !InCharge(), 6), "已切到别的聊天 mod");
            string before = Cries();
            await Go("2027-01-01 00:00:01");
            Ok(!InCharge() && Cries() == before && Lit() == 0, "中途接管后不再出声和放特效", before + " -> " + Cries());
            await Ui(() => seen.Remove(other.This));
            Ok(await Soon(InCharge) && await Soon(() => Said("新年快乐!!") == 1 && Lit() == 1), "还在时段内，接回来补一次");
        }
        else if (Part == "试看收尾")
        {
            object year = Get(mod, "NewYear");
            bool Pending() => (bool)T("LolisChat.Plugin.CornerCards").GetMethod("Has", Any).Invoke(null, new object[] { "note:try" });
            await Ui(() => Call(year, "ShowTryNote"));
            Ok(await Soon(Pending, 8), "正常试看会出现");
            Corners();
            await Ui(() => { Call(year, "ShowTryNote"); Call(year, "Dispose"); });
            Ok(!await Soon(Pending, 8), "卸载后不再弹出或排队");
        }
        else if (Part == "委托回拨")
        {
            var during = new DateTime(2027, 1, 1, 0, 2, 0);
            var state = Get(GetField(Get(mod, "Days"), "_state"), "Value");
            var night = Activator.CreateInstance(T("LolisChat.Features.Calendar.NewYearNight"));
            Set(night, "Year", 2027); Set(night, "Over", true); Set(state, "Night", night);
            bool Waiting() => (bool)Call(mod, "QuestsWait", during);
            var config = Get(Get(Get(mod, "Settings"), "Days"), "Value");
            Set(config, "NewYear", true);
            Ok(Waiting(), "时钟回拨后先跑委托，尚未刷新当晚状态也应暂停");
            Set(config, "NewYear", false);
            Ok(!Waiting(), "开关关着不暂停");
            Set(config, "NewYear", true);
            var pc = Get(mod, "ProactiveConfig");
            Set(pc, "Talk", Enum.Parse(Get(pc, "Talk").GetType(), "Asked"));
            Ok(!Waiting(), "被动应答不暂停");
        }
        else if (Part == "委托末拍")
        {
            Paper(true);
            object book = Get(mod, "Quests");
            object keeper = ((System.Collections.IEnumerable)GetField(mod, "_started")).Cast<object>().Single(m => m.GetType().Name == "QuestModule");
            To("2026-12-31 23:59:20");
            var start = new DateTime(2026, 12, 31, 23, 58, 45);
            object w = Activator.CreateInstance(T("LolisChat.Kernel.World.WorldSnapshot"));
            Set(w, "Song", "虚构的歌"); Set(w, "Speaking", true);
            object IssueEnd(string name)
            {
                var q = Activator.CreateInstance(T("LolisChat.Features.Bond.Quest"));
                Set(q, "Kind", Enum.Parse(T("LolisChat.Features.Bond.QuestKind"), name));
                Set(q, "Target", 10); Set(q, "Announced", true);
                Set(q, "IssuedAt", start.AddMinutes(-25)); Set(q, "Deadline", start.Date.AddDays(1).AddTicks(-1));
                Call(book, "Issue", q);
                return q;
            }
            object music = IssueEnd("Music");
            Set(music, "Progress", 9.5); Set(music, "Daily", true);
            SetField(keeper, "_lastTick", start);
            Call(keeper, "Tick", w);
            Ok((bool)Get(music, "Done"), "最后一拍达标的听歌仍算完成");
            object chat = IssueEnd("Chat");
            Set(chat, "Progress", 9.0);
            Call(keeper, "Talked");
            Ok((bool)Get(chat, "Done") && Journal("bond.quest.done").Count == 0, "有效完成照记，奖励等到暂停结束");
            To("2027-01-01 00:06:12");
            Call(keeper, "Tick", w); Call(keeper, "Tick", w);
            Ok(Journal("bond.quest.done").Count == 2 && Journal("bond.quest.expired").Count == 0, "重排两拍每项只发一次奖励");
        }
        else if (Part == "委托约定")
        {
            Paper(true);
            Set(Get(Get(Get(mod, "Settings"), "Night"), "Value"), "Enabled", false);
            object book = Get(mod, "Quests");
            object keeper = ((System.Collections.IEnumerable)GetField(mod, "_started")).Cast<object>().Single(m => m.GetType().Name == "QuestModule");
            Set(Get(Get(Get(mod, "Settings"), "Quests"), "Value"), "Unlocks", true);
            var settings = Get(Get(Get(mod, "Settings"), "Days"), "Value");
            Set(settings, "NewYear", false);
            int attempts = 0;
            _writes = ask =>
            {
                if (!ask.Contains("你们一起攒的贴纸")) return FestiveScript(ask);
                attempts++;
                if (attempts == 1) { Set(settings, "NewYear", true); To("2026-12-31 23:59:12"); }
                return "小石头\n试验约定送到了。";
            };
            await Go("2026-12-31 23:58:30");
            Call(book, "QueueUnlock", 10);
            Call(keeper, "OfferUnlock", 10, "nickname");
            Ok(await Soon(() => attempts == 1 && (int)GetField(keeper, "_speaking") == 0, 65), "约定在暂停期间返回", Log("小委托"));
            int Items() => ((System.Collections.IEnumerable)Call(book, "UnlockList")).Cast<object>().Count();
            Ok(Items() == 0 && Call(book, "PeekUnlock") != null && Said("试验约定送到了") == 0, "回包进入暂停，保留待办且不抢先解锁");
            To("2027-01-01 00:06:12");
            Call(keeper, "Tick", Activator.CreateInstance(T("LolisChat.Kernel.World.WorldSnapshot")));
            Ok(await Soon(() => Items() == 1 && Said("试验约定送到了") == 1, 65) && attempts == 1 && Call(book, "PeekUnlock") == null,
                "暂停结束只解锁、宣布一次", Log("小委托"));
        }
        else if (Part == "委托报喜")
        {
            Paper(true);
            Set(Get(Get(Get(mod, "Settings"), "Night"), "Value"), "Enabled", false);
            object book = Get(mod, "Quests");
            object keeper = ((System.Collections.IEnumerable)GetField(mod, "_started")).Cast<object>().Single(m => m.GetType().Name == "QuestModule");
            var settings = Get(Get(Get(mod, "Settings"), "Days"), "Value");
            Set(settings, "NewYear", false);
            await Go("2026-12-31 23:58:30");
            var q = Activator.CreateInstance(T("LolisChat.Features.Bond.Quest"));
            Set(q, "Kind", Enum.Parse(T("LolisChat.Features.Bond.QuestKind"), "Pat"));
            Set(q, "Announced", true);
            Set(q, "IssuedAt", new DateTime(2026, 12, 31, 23, 45, 0));
            Set(q, "DoneAt", new DateTime(2026, 12, 31, 23, 58, 0));
            Call(book, "Issue", q);
            int attempts = 0;
            _writes = ask =>
            {
                if (!ask.Contains("他刚刚照做了")) return FestiveScript(ask);
                attempts++;
                if (attempts > 1) return "迟到的报喜。";
                Set(settings, "NewYear", true); To("2026-12-31 23:59:12");
                return "……";
            };
            Call(keeper, "OfferLine", q, true);
            Ok(await Soon(() => attempts == 1 && (int)GetField(keeper, "_speaking") == 0, 65), "报喜在暂停期间返回");
            Ok(!(bool)Get(q, "Reported"),
                "暂停中才回来的沉默不提前划掉报喜", Log("小委托："));
            To("2027-01-01 00:06:12");
            Call(keeper, "Tick", Activator.CreateInstance(T("LolisChat.Kernel.World.WorldSnapshot")));
            Ok(await Soon(() => (bool)Get(q, "Reported") && Said("迟到的报喜") == 1, 65) && attempts == 2,
                "暂停结束下一拍补报一次", Log("小委托："));
        }
        else await NewYearsEve(stays: Part == "跨年");
        string errors = Part == "没写成" ? "" : Log("出错") + Log("异常") + Log("失败") + Log("没画出来");
        Ok(errors.Length == 0, "日志里没有报错", errors);
        Console.WriteLine(_wrong == 0 ? "全部通过" : $"有 {_wrong} 条不对");
        if (_wrong > 0) throw new InvalidOperationException("日历有不对的");

        // ---------------- 节日专属到手，她提一句 ----------------

        async Task Gifts()
        {
            if (Part == "不提") Set(Get(Get(Get(mod, "Settings"), "Days"), "Value"), "Greet", false);
            string Stars() => File.Exists(Path.Combine(_root, "data", "state", "stars.json")) ? File.ReadAllText(Path.Combine(_root, "data", "state", "stars.json")) : "";
            bool Cleared() => System.Text.Json.Nodes.JsonNode.Parse(Stars())?["Unsaid"] is System.Text.Json.Nodes.JsonArray { Count: 0 };
            async Task Later(params string[] times) { foreach (string t in times) await Go("2026-12-" + t); }
            string Told(int i) { lock (Bodies) return (string)System.Text.Json.Nodes.JsonNode.Parse(Bodies[i])["messages"].AsArray().Last()["content"]; }
            await Later("23 21:00:00", "23 21:01:00");
            Ok(Count() == 0 && Stars().Length > 0 && !Stars().Contains("xmas-"), "还没到日子：没到手，她一个字不提", Asks() + "\n" + Stars());
            if (Part == "关铺")
            {
                var shop = Get(Get(Get(mod, "Settings"), "Quests"), "Value");
                _onAsk = () => Set(shop, "Shop", false);
                await Later("25 09:00:00");
                bool asked = await Soon(() => Count() == 1 && !(bool)Get(shop, "Shop"), 8);
                await Task.Delay(3000);
                Ok(asked && Said("装扮") == 0, "合并请求返回前关闭小铺，不说已失效的装扮句");
                await Later("25 10:30:00", "25 10:30:40");
                await Task.Delay(2000);
                Ok(Said("装扮") == 0, "小铺关闭时不重放缓存的装扮句");
                return;
            }
            if (Part == "补说入睡")
            {
                string State() => Get(Get(Get(kernel, "World"), "Current"), "Activity").ToString();
                _onAsk = () =>
                {
                    _main.Dispatcher.Invoke(() => _main.State = Going.Sleep);
                    System.Threading.SpinWait.SpinUntil(() => State() == "Sleeping", 5000);
                };
                await Later("27 10:00:00", "27 10:00:40");
                bool asleep = await Soon(() => Count() == 1 && State() == "Sleeping", 8);
                await Task.Delay(3000);
                Ok(asleep && Said("装扮") == 0, "单独补说等模型时睡下，不再开口");
                return;
            }
            string want = Part is "到手" ? "圣诞快乐，还给你留了一身新装扮。" : "专属装扮到手啦，快去挑。";
            if (Part == "到手")
            {
                await Later("25 09:00:00");
                var type = T("LolisChat.Features.Bond.LookItem");
                var look = Activator.CreateInstance(type, "sample", 0, Enum.ToObject(T("LolisChat.Features.Bond.LookKind"), 0), "虚构", "试验");
                var group = Array.CreateInstance(type, 1); group.SetValue(look, 0);
                string Days(params string[] ids) { Set(look, "Days", ids); return (string)Call(Get(mod, "Stars"), "DaysOf", group, true); }
                string first = Days("xmas");
                Ok(first.Length > 0 && Days("xmas", "newyear") == first, "一件关联两个日子：不提前提及后一个");
            }
            else if (Part == "补说") await Later("27 10:00:00", "27 10:00:40");
            else if (Part == "改口") await Later("25 09:00:00", "25 09:00:40", "25 09:31:30", "25 09:32:10", "25 10:03:00", "25 10:03:40", "25 10:35:00", "25 10:35:40");
            else await Later("25 09:00:00", "25 09:00:40", "25 09:01:20", "25 12:00:00");
            if (Part == "不提")
            {
                Ok(await Soon(() => Corner().Contains("专属，给你留着了"), 10) && Count() == 0 && Cleared(), "关了过节祝贺：照样弹卡，她不出声、不问模型，也不留着以后说", Corner() + "\n" + Asks());
                return;
            }
            int asks = Part == "改口" ? 4 : 1;
            Ok(await Soon(() => Said(want) == 1, 25) && Count() == asks, Part switch { "到手" => "祝贺和装扮并成一句，一次请求", "补说" => "那天没开，过后开了：单独说一句", _ => "祝贺三回没写成：不再等，单独说一句" }, All() + $"，{Count()} 次请求\n" + Asks());
            Ok(Told(asks - 1).Contains("都不提") && Told(asks - 1).Contains("雪夜") && !Enumerable.Range(0, asks).Any(i => Told(i).Contains("小烟花") || Told(i).Contains("烟火人间")), "给她的话里只有到手的几件，没到的节日一样不带", Asks());
            Ok(await Soon(Cleared, 5), "提过了就划掉", Stars());
            await Later(Part == "补说" ? new[] { "27 10:05:00", "27 10:30:00", "28 10:00:00" } : new[] { "25 11:05:00", "25 11:30:00", "26 10:00:00", "26 10:01:00" });
            Ok(await Soon(() => Corner().Contains("圣诞节的专属"), 10) && Said(want) == 1 && Count() == asks, "卡片照样弹；第二天也不再说第二遍", $"{Corner()}\n{All()}，{Count()} 次请求");
            Corners();

            Window Panel() => Application.Current.Windows.OfType<Window>().Last(w => w.Title.StartsWith("LolisChat · ") && w.IsVisible);
            List<Button> Links() => Inside(Panel()).OfType<Button>().Where(b => b.Content as string == "去小铺看看 ›").ToList();
            await Ui(() => T("LolisChat.Plugin.MainPanel").GetMethod("Open", Any).Invoke(null, new object[] { mod, "聊天" }));
            if (Part == "到手") Ok(await Ui(() => !Inside(Panel()).OfType<TextBlock>().Any(t => t.Text.Contains("· " + want))), "同一句不另记一行小字");
            Ok(await Soon(() => Links().Count == 1, 5), "聊天里她那句下面有一个「去小铺看看 ›」", await Ui(() => string.Join("｜", Inside(Panel()).OfType<TextBlock>().Select(t => t.Text))));
            await Shot(() => (FrameworkElement)Panel().Content, "聊天_" + Part);
            await Ui(() => Links()[0].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)));
            Ok(await Soon(() => Panel().Title == "LolisChat · 小铺", 5) && await Ui(() => Inside(Panel()).OfType<TextBlock>().Any(t => t.Text == "雪夜") && !Inside(Panel()).OfType<TextBlock>().Any(t => t.Text is "可兑换" or "图鉴")), "点了：到小铺的「已拥有」", await Ui(() => Panel().Title + "｜" + string.Join("｜", Inside(Panel()).OfType<TextBlock>().Select(t => t.Text))));
            await Shot(() => (FrameworkElement)Panel().Content, "小铺_" + Part);
            await Ui(() => Panel().Close());
        }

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
            Corners();
            string tried = await Command(mod, "跨年 试");
            bool ten = await Soon(() => Face().Contains("一起跨年"), 5);
            Ok(ten && tried.Contains("十秒"), "「先看看」：身边出倒数的卡片", tried + Face());
            await Shot(() => Card(), "跨年_十秒");
            Ok(await Soon(() => Cries() == AllCries && Face().Contains("新的一年"), 14) && Count() == 1, "她从 10 喊到 1，再喊新年快乐，不花钱", Cries() + "\n" + await Ui(Face));
            await Shot(() => Card(), "跨年_到点");
            Ok(await Soon(() => Corner().Contains("新年零点过后"), 9) && Papers().Count == 0, "过几秒弹一张小纸条看样子，不存", Corner());
            Ok(await Soon(() => Card() == null, 12), "倒数的卡片自己收起");
        }

        // ---------------- 零点的烟花 ----------------

        // 放烟花的那个窗口；没在放就没有
        Window Sky() => Application.Current.Dispatcher.Invoke(() => Application.Current.Windows.Cast<Window>().FirstOrDefault(w => w.Title == "LolisChat 烟花"));
        // 一共放过几场
        int Lit() => Log("烟花：放了一场").Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
        int Timers() => Application.Current.Dispatcher.Invoke(() => GetField(GetField(((System.Collections.IEnumerable)GetField(mod, "_started")).Cast<object>().First(m => m.GetType().Name == "ShowModule"), "_sky"), "_watch") is System.Windows.Threading.DispatcherTimer { IsEnabled: true } ? 1 : 0);

        async Task Sparks()
        {
            object bubble = Get(Get(Get(mod, "Settings"), "Bubble"), "Value");
            string Doing() => Get(Get(Get(kernel, "World"), "Current"), "Activity").ToString();
            bool Trying() => Application.Current.Dispatcher.Invoke(() => (bool)Get(GetField(Get(mod, "NewYear"), "_try"), "Open"));
            // 倒数的预览：十二秒拨快成四秒，看数完那几秒放没放；看完再拨快，让卡片收起
            async Task<bool> Preview(Action atLast = null, Func<Task> meanwhile = null)
            {
                int before = Lit();
                if (!(await Command(mod, "跨年 试")).Contains("十秒")) return false;
                atLast?.Invoke();
                _skew += TimeSpan.FromSeconds(8);
                bool lit = await Soon(() => Sky() != null, 5.4);
                if (lit && meanwhile != null) await meanwhile();
                _full = false; _skew += TimeSpan.FromSeconds(8);
                await Soon(() => Card() == null && !Trying(), 6);
                return lit && Lit() == before + 1;
            }
            if (Part == "收起卡片") { await Folded(); return; }
            // 头一场从头看到尾：跟不跟着她、点不点得穿、卡不卡、散完剩不剩
            var clock = System.Diagnostics.Stopwatch.StartNew();
            bool follows = false, through = false; int frames = 0; double worst = 0, last = 0, lasted = 0;
            void Frame(object s, EventArgs e) { double now = ((System.Windows.Media.RenderingEventArgs)e).RenderingTime.TotalMilliseconds; if (now == last) return; if (last > 0) worst = Math.Max(worst, now - last); last = now; frames++; }
            await Ui(() => { System.Windows.Media.CompositionTarget.Rendering += Frame; }); await Task.Delay(3000); await Ui(() => { System.Windows.Media.CompositionTarget.Rendering -= Frame; });
            double usual = frames / clock.Elapsed.TotalSeconds;
            (frames, worst, last) = (0, 0, 0);
            bool shown = await Preview(meanwhile: async () =>
            {
                var sky = Sky();
                await Ui(() =>
                {
                    var pet = System.Windows.Window.GetWindow(_main);
                    double x = sky.Left, y = sky.Top;
                    pet.Left += 40; pet.Top += 30;
                    follows = Math.Abs(sky.Left - x - 40) < 0.5 && Math.Abs(sky.Top - y - 30) < 0.5;
                    pet.Left -= 40; pet.Top -= 30;
                    through = !sky.IsHitTestVisible && !sky.IsActive && !sky.ShowInTaskbar;
                    System.Windows.Media.CompositionTarget.Rendering += Frame;
                });
                clock.Restart();
                await Soon(() => Sky() == null, 20);
                lasted = clock.Elapsed.TotalSeconds;
                await Ui(() => { System.Windows.Media.CompositionTarget.Rendering -= Frame; });
            });
            Console.WriteLine($"  放的时候每秒 {frames / Math.Max(1, lasted):0} 帧，最慢一帧 {worst:0} 毫秒；平时每秒 {usual:0} 帧");
            Ok(shown && lasted is > 11 and < 18, "预览数完：放一场，十几秒", $"{shown} {lasted:0.0} 秒");
            Ok(follows && through, "跟着她走；点得穿，不抢焦点", $"{follows} {through}");
            Ok(Sky() == null && Timers() == 0, "放完窗口关了，定时器停了，什么都不剩");
            Set(bubble, "FloatText", false); bool lit = await Preview(); Set(bubble, "FloatText", true);
            Ok(!lit && Sky() == null, "关了特效：不放");
            Ok(!await Preview(() => _full = true) && Sky() == null, "他在全屏：不放");
            bool cut = false;
            await Preview(meanwhile: async () => { await Task.Delay(800); _full = true; cut = await Soon(() => Sky() == null, 3); });
            Ok(cut && Timers() == 0, "放到一半他进了全屏：马上收");
            await Ui(() => _main.State = Going.Sleep);
            bool slept = await Soon(() => Doing() == "Sleeping", 8);
            lit = await Preview();
            Ok(slept && !lit && Sky() == null, "她睡着：不放", Doing());
            await Ui(() => _main.State = Going.Nomal);
            Ok(await Soon(() => Doing() != "Sleeping", 8) && await Preview(), "醒着又有了");

            async Task Folded()
            {
                // 换成她自己的气泡：一样喊，弹完留白收回去
                Set(bubble, "OwnBubble", true); lock (_opens) { _opens.Clear(); _opened.Clear(); }
                object show = ((System.Collections.IEnumerable)GetField(mod, "_started")).Cast<object>().First(m => m.GetType().Name == "ShowModule");
                double Spread() => Application.Current.Dispatcher.Invoke(() => GetField(show, "_bubble") is { } b ? ((FrameworkElement)GetField(b, "_root")).Margin.Left : 0);
                double most = 0;
                // 弹完了才放烟花：从倒数起一直量到烟花出来，只看喊新年快乐之后的
                bool lit = false; Task measure = null;
                bool own = await Preview(() => measure = Task.Run(async () => { for (var c = System.Diagnostics.Stopwatch.StartNew(); !lit && c.Elapsed.TotalSeconds < 8; await Task.Delay(20)) if (Said("新年快乐!!") > 0) most = Math.Max(most, Spread()); }), () => { lit = true; return Task.CompletedTask; });
                lit = true; await measure;
                Ok(own && Said("新年快乐!!") == 1 && most > 20 && await Soon(() => Spread() == 8, 3), "用她自己的气泡：一样弹，弹完恢复", $"{most} {Spread()} " + All());
                Set(bubble, "OwnBubble", false);

                // 真的那一晚：倒数的卡片他收起了，只喊零点那声，照样放
                await Go("2026-12-31 23:55:30");
                await Soon(() => Card() != null && Log("小纸条写好了").Length > 0, 20);
                await Ui(() => Press("✕", (DependencyObject)Card().Content));
                // 心跳排到界面上的那两件，轮到时已经不该做了：他收起了卡片；零点那声正喊着、还没画出来
                object night = Get(mod, "NewYear");
                Ok(await Ui(() => { Call(night, "Count", 2027); return Card() == null; }), "收起以后才轮到的那一下，卡片不再冒出来");
                Ok(await Ui(() =>
                {
                    SetField(night, "_blessing", true);
                    Call(night, "StartCrying", new DateTime(2027, 1, 1), 2027);
                    bool again = night.GetType().GetField("_crier", Any).GetValue(night) != null;
                    if (again) Call(night, "StopCrying");
                    SetField(night, "_blessing", false);
                    return !again;
                }), "那声正喊着时才轮到的那一下，不从头再喊");
                await Soon(() => Sky() == null, 20);
                int so = Lit();
                lock (_opens) { _opens.Clear(); _opened.Clear(); }
                await Still(); await Go("2026-12-31 23:59:52");
                await Soon(() => Said("新年快乐!!") == 1 && Sky() != null, 14); await Task.Delay(3000);
                Ok(await Ui(() => Card() == null) && Cries() == "新年快乐!!" && Lit() == so + 1, "倒数的卡片收起了：不数数，零点照样喊、照样放，只放一回", (Lit() - so) + All() + Log("跨年"));
            }
        }

        // ---------------- 零点那个动作 ----------------

        async Task Leaping()
        {
            object bubble = Get(Get(Get(mod, "Settings"), "Bubble"), "Value");
            Set(Get(Get(Get(mod, "Settings"), "Days"), "Value"), "Greet", false);   // 台架里这天是冬至：那句祝贺会和试着倒数的撞上
            // 她身上这会儿是哪段的第几张
            (string name, int at) Pose()
            {
                var grid = _main.PetGrid.Visibility == Visibility.Visible ? _main.PetGrid : _main.PetGrid2;
                return grid.Tag is PNGAnimation png ? (png.GraphInfo.Name, (grid.Child as Image)?.Source is CroppedBitmap one ? one.SourceRect.X / one.SourceRect.Width : -1) : ("", -1);
            }
            // 倒数一回（十二秒拨快成四秒），把零点前后看到的一张张记下来
            async Task<(List<(DateTime when, string name, int at)> strip, DateTime cried, DateTime zero)> Watch(string shot = null, bool still = true)
            {
                await Soon(() => Card() == null, 12); if (still) await Still();
                lock (_opens) { _opens.Clear(); _opened.Clear(); }
                await Command(mod, "跨年 试"); _skew += TimeSpan.FromSeconds(8);
                var strip = new List<(DateTime, string name, int at)>();
                var taken = new HashSet<int>();
                for (var clock = System.Diagnostics.Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < 9; await Task.Delay(8))
                {
                    var p = await Ui(Pose);
                    if (strip.Count > 0 && (strip[^1].name, strip[^1].at) == p) continue;
                    strip.Add((DateTime.Now, p.name, p.at));
                    if (shot != null && p.name == "newyear" && p.at is 0 or 2 or 6 or 14 && taken.Add(p.at)) await Shot(() => (FrameworkElement)System.Windows.Window.GetWindow(_main).Content, $"{shot}_{p.at:00}");
                }
                var zero = DateTime.Now + ((DateTime)GetField(Get(mod, "NewYear"), "_cryTo") - (DateTime)Get(mod, "Now"));
                _skew += TimeSpan.FromSeconds(8);
                DateTime cried; lock (_opens) cried = _opens.IndexOf("新年快乐!!") is >= 0 and var i ? _opened[i] : default;
                return (strip, cried, zero);
            }
            string Tell((List<(DateTime when, string name, int at)> strip, DateTime cried, DateTime zero) s) => $"零点 {s.zero:ss.fff}，喊在 {s.cried:ss.fff}；" + string.Join(" ", s.strip.Select(x => $"{x.when:ss.fff}={x.name}{x.at}"));
            bool Leapt((List<(DateTime when, string name, int at)> strip, DateTime cried, DateTime zero) s) => s.strip.Any(x => x.name == "newyear");

            if (Part == "零点不做") { await Staying(); return; }
            await Watch("零点动作");   // 头一回只截图：截图会卡一下，第二回才量
            var seen = await Watch();
            var act = seen.strip.Where(x => x.name == "newyear").ToList();
            Ok(act.Count == 18 && act.Select(x => x.at).SequenceEqual(Enumerable.Range(0, 18)), "十八张从头到尾，一张不少、不倒回去", Tell(seen));
            double off = act.Count > 2 ? (act[2].when - seen.zero).TotalMilliseconds : 9999, cry = (seen.cried - seen.zero).TotalMilliseconds;
            Console.WriteLine($"  离零点：蹦出去那张 {off:+0;-0;0} 毫秒，喊的那声 {cry:+0;-0;0} 毫秒；整段 {(act.Count > 1 ? (act[^1].when - act[0].when).TotalSeconds : 0):0.00} 秒");
            Ok(Math.Abs(off) < 250 && cry is >= 0 and < 250 && Math.Abs(off - cry) < 125, "蹦出去和喊的那声都踩在零点上，两样差不到一张画", Tell(seen));   // 几段同时跑，机器忙，整个会晚一点
            int after = seen.strip.FindLastIndex(x => x.name == "newyear");
            Ok(after >= 0 && after + 1 < seen.strip.Count && seen.strip.Skip(after + 1).All(x => x.name.StartsWith("default", StringComparison.OrdinalIgnoreCase) || x.name == "") && _main.DisplayType.Type == GraphInfo.GraphType.Default, "做完站回去，不再张嘴", Tell(seen));
            Ok(seen.strip.Take(after).Any(x => x.name.StartsWith("shining", StringComparison.OrdinalIgnoreCase)), "之前数数照旧张着嘴", Tell(seen));

            // 真的那一晚，倒数的卡片他收起了：不数数，零点照样蹦
            await Soon(() => Card() == null, 12);
            await Go("2026-12-31 23:55:30");
            await Soon(() => Card() != null, 20);
            await Ui(() => Press("✕", (DependencyObject)Card().Content));
            lock (_opens) { _opens.Clear(); _opened.Clear(); }
            lock (_played) _played.Clear();
            await Still(); await Go("2026-12-31 23:59:52");
            Ok(await Soon(() => Said("新年快乐!!") == 1, 14) && Cries() == "新年快乐!!" && _played.Contains("newyear") && await Soon(() => Log("蹦起来喊的").Length > 0, 3), "那一晚没数数：零点照样做", string.Join(" ", _played) + Log("跨年"));

            async Task Staying()
            {
                Ok(Leapt(await Watch()), "平常：会做");
                Set(bubble, "Actions", false); var seen = await Watch(); Set(bubble, "Actions", true);
                Ok(!Leapt(seen) && seen.cried != default, "关了动作：不做，照样喊", Tell(seen));
                var mode = _main.Core.Save.Mode;
                foreach (var low in new[] { IGameSave.ModeType.PoorCondition, IGameSave.ModeType.Ill })
                {
                    await Ui(() => _main.Core.Save.Mode = low); seen = await Watch();
                    Ok(!Leapt(seen) && seen.cried != default, $"{low}：不做，照样喊", Tell(seen));
                }
                await Ui(() => _main.Core.Save.Mode = mode);
                await Ui(() => { _main.NowWork = new GraphHelper.Work { Type = GraphHelper.Work.WorkType.Study, Name = "虚构活", Graph = "study", Time = 60 }; _main.State = Going.Work; _main.DisplayToNomal(); }); seen = await Watch(still: false); await Ui(() => { _main.State = Going.Nomal; _main.DisplayToNomal(); });
                Ok(!Leapt(seen) && seen.cried != default, "干着活：不做，照样喊", Tell(seen));
            }
        }

        // ---------------- 没接模型、小纸条一直没写成、零点没开着 ----------------

        // 现成的那几句里说了几句
        List<string> Lines(string set) => ((System.Collections.IEnumerable)T("LolisChat.Features.Calendar.NewYearLines").GetField(set).GetValue(null)).Cast<string>().ToList();
        int Ready(string set) => Lines(set).Sum(Said);
        int AskedFor(string word) { lock (Bodies) return Bodies.Count(b => ((string)System.Text.Json.Nodes.JsonNode.Parse(b)["messages"].AsArray().Last()["content"]).Contains(word)); }

        async Task NoLine()
        {
            string usual = Bar();
            if (Part == "没模型") Set(Get(mod, "Config"), "ApiKey", "");
            else
            {
                _fail = true;
                await Go("2026-12-31 19:01:00"); await Soon(() => AskedFor("新年小纸条") > 0, 10);
                int early = AskedFor("新年小纸条");
                await Go("2026-12-31 23:10:00"); await Soon(() => AskedFor("新年小纸条") > early, 10); await Soon(() => Log("小纸条没写成").Length > 0, 10);   // 请求先到、日志后写：电脑忙时差得出来
                Ok(early > 0 && AskedFor("新年小纸条") > early && Log("小纸条没写成").Length > 0, "模型出错：没写成，过一阵再请她写", $"{early} {AskedFor("新年小纸条")}\n" + Log("跨年"));
            }
            await Go("2026-12-31 23:55:30");
            Ok(await Soon(() => Card() != null, 8), "倒数的卡片照样有", await Ui(Face));
            await Still(); await Go("2026-12-31 23:59:47");
            Ok(await Soon(() => Said("新年快乐!!") == 1, 16) && Cries() == AllCries, "准点喊：不用等模型", All() + "\n" + Log("跨年"));
            Ok(await Soon(() => Lit() == 1, 3), "烟花照放", Lit().ToString());
            await Task.Delay(3500);
            Ok(Papers().Count == 0, "小纸条不和烟花抢");
            // 没模型的看小纸条，没写成的看「小纸条关着」：说出来
            bool paper = Part == "没模型";
            Corners(); Paper(paper);
            if (!paper) { _full = true; await Go("2027-01-01 00:03:05"); await Task.Delay(3000); Ok(Ready("Note") == 0, "小纸条关着，他正全屏：先不说", All()); _full = false; }
            else await Go("2027-01-01 00:03:05");
            if (paper) Ok(await Soon(() => Papers().Count == 1, 8) && Lines("Note").Any(l => Papers()[0].Text.StartsWith(l)) && Papers()[0].Text.Contains("\n——") && await Soon(() => Lines("Note").Any(l => Corner().Contains(l)), 5), "过三分钟给小纸条：现成的里挑一张，带落款", string.Join("｜", Papers()) + Corner() + "\n" + Log("跨年"));
            else Ok(await Soon(() => Ready("Note") == 1, 12) && Papers().Count == 0 && Bar() == usual, "小纸条关着：他退出全屏就说出来，没弄丢，气泡是平常的样子", All() + Bar() + "｜平常 " + usual);
            Paper(false);
            if (Part == "没模型") Ok(Count() == 0, "一个请求都没发", Asks());
            await Go("2027-01-01 08:30:00"); await Go("2027-01-01 09:30:00"); await Task.Delay(1500);
            Ok(Said("新年快乐!!") == 1 && Ready("NextDay") == 0 && Papers().Count + Ready("Note") == 1, "喊过了：白天不再补，祝福只给一回", All());
        }

        async Task Missed()
        {
            bool model = Part == "没开机";
            if (!model) Set(Get(mod, "Config"), "ApiKey", "");
            await Go("2027-01-01 07:30:00"); await Go("2027-01-01 07:31:00");
            Ok(!All().Contains("新年快乐") && Lit() == 0, "一早先不说", All());
            await Go("2027-01-01 09:30:00"); await Go("2027-01-01 09:31:00");
            Ok(await Soon(() => (model ? Said("昨晚没碰上你") : Ready("NextDay")) == 1, 30), "昨晚没开着：元旦见到他补上，换一种说法", All() + "\n" + Log("特殊日子") + Asks());
            Ok(Cries() == "" && Papers().Count == 0 && Lit() == 0 && (model || Count() == 0), "不补喊，不补小纸条，也不补放烟花", All() + Lit());
            await Go("2027-01-01 15:00:00"); await Go("2027-01-02 09:00:00"); await Go("2027-01-02 09:01:00");
            Ok((model ? Said("昨晚没碰上你") : Ready("NextDay")) == 1, "只说一回", All());
        }

        // ---------------- 跨年 ----------------

        async Task NewYearsEve(bool stays)
        {
            string usual = Bar();
            string Now() => (string)Call(Get(mod, "State"), "Line", false, true, true, null);
            bool Quiet() => (bool)Get(Get(Get(kernel, "World"), "Current"), "QuietHours");
            await Go("2026-12-30 23:30:00");
            Ok(Now().Contains("犯困") && Quiet(), "平常的 23 点半：犯困，不主动来说话", Now() + Quiet());
            await Ui(() => _main.State = Going.Nomal);
            await Go("2026-12-31 18:30:00");
            Ok(Count() == 0 && (await Command(mod, "跨年")).Contains("还没到"), "傍晚：还没到", await Command(mod, "跨年") + "\n" + Asks());
            await Go("2026-12-31 19:01:00");
            Ok(await Soon(() => Said("今晚不睡啦") == 1, 25) && await Soon(() => Log("小纸条写好了").Length > 0, 10) && Count() == 2, "19 点：说一声今晚不睡，小纸条先写好", All() + "｜" + Count() + " 次请求\n" + Log("跨年"));
            for (int h = 23; h < 24; h++) foreach (string m in new[] { "01:00", "10:00", "31:00" }) await Go($"2026-12-31 {h}:{m}");
            await Task.Delay(2500);
            Ok(_main.State != Going.Sleep && !Log("夜间睡眠").Contains("去睡"), "23 点过了：没去睡", _main.State + Log("夜间睡眠"));
            Ok(!Now().Contains("困") && !Quiet(), "也不犯困，照样会来说话", Now() + Quiet());
            if (stays)
            {
                _idle = 1200;   // 二十分钟没碰键鼠：在看晚会，不算走开
                await Go("2026-12-31 23:55:05");
                Ok(await Soon(() => Face().Contains("离 2027 年还有｜4:"), 8), "23:55：倒数的卡片出来了", await Ui(Face));
                Ok(await Soon(() => Said("快到了，别走开") == 1, 20), "叫他一声", All());
                await Shot(() => Card(), "跨年_还有几分");
                // 按住拖走：待在那儿，她挪了也不跟
                var (from, to, after) = await Ui(() =>
                {
                    var win = Card(); var at = new Point(500, 400);
                    var cursor = T("LolisChat.Plugin.SideCard").GetField("Cursor", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
                    object real = cursor.GetValue(null);
                    cursor.SetValue(null, (Func<(Point, bool)>)(() => (at, true)));
                    void Mouse(RoutedEvent what, bool move = false) => win.RaiseEvent(move ? new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = what } : new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = what });
                    var a = new Point(win.Left, win.Top);
                    Mouse(UIElement.MouseLeftButtonDownEvent);
                    at = new Point(570, 340); Mouse(UIElement.MouseMoveEvent, true);
                    var b = new Point(win.Left, win.Top);
                    Mouse(UIElement.MouseLeftButtonUpEvent);
                    at = new Point(900, 900); Mouse(UIElement.MouseMoveEvent, true);
                    var pet = Application.Current.MainWindow; pet.Left += 30; pet.Left -= 30;
                    cursor.SetValue(null, real);
                    return (a, b, new Point(win.Left, win.Top));
                });
                Ok(to.X > from.X + 20 && to.Y < from.Y - 20 && after == to, "按住能拖走；松开就停在那儿，她挪了也不跟", $"{from} {to} {after}");
                await Go("2026-12-31 23:58:00");
                Ok(Said("新年快乐") == 0, "没到零点：不抢着说", All());
                // 半路关掉开关：卡片收起、不再占着零点的位置；开回来接着等
                object days = Get(Get(Get(mod, "Settings"), "Days"), "Value");
                Ok(await Soon(() => GetField(Get(kernel, "Voice"), "_hold") != null, 5), "零点前两三分钟：别的话先排着");
                Set(days, "NewYear", false);
                Ok(await Soon(() => Card() == null && GetField(Get(kernel, "Voice"), "_hold") == null, 6), "这时把开关关了：卡片收起，别的话不再等", await Ui(Face) + Log("跨年"));
                Set(days, "NewYear", true);
                Ok(await Soon(() => Card() != null && GetField(Get(kernel, "Voice"), "_hold") != null, 8), "开回来：接着倒数", await Ui(Face) + Log("跨年"));
                // 手上留一件没做完的陪聊，零点到期
                object quests = Get(mod, "Quests"), chat = Activator.CreateInstance(T("LolisChat.Features.Bond.Quest"));
                Set(chat, "Kind", Enum.Parse(T("LolisChat.Features.Bond.QuestKind"), "Chat")); Set(chat, "Target", 3); Set(chat, "Announced", true);
                Set(chat, "IssuedAt", new DateTime(2026, 12, 31, 23, 40, 0)); Set(chat, "Deadline", new DateTime(2026, 12, 31, 23, 59, 59));
                Call(quests, "Issue", chat);
                object keeper = ((System.Collections.IEnumerable)GetField(mod, "_started")).Cast<object>().Single(m => m.GetType().Name == "QuestModule");
                var floats = new List<string>(); object floatsNow = Get(mod, "Float");
                Set(mod, "Float", (Action<string, bool>)((text, _) => floats.Add(text)));
                string Expired() => string.Join("｜", ((System.Collections.IEnumerable)Call(Get(kernel, "Journal"), "Recent", 50, new[] { "bond.quest.expired" })).Cast<object>().Select(e => Get(e, "Text") + " " + string.Join(",", ((IEnumerable<KeyValuePair<string, string>>)Get(e, "Data")).Select(d => d.Key))));
                await Still(); await Go("2026-12-31 23:59:45"); Paper(true);
                await Ui(() => Call(keeper, "Talked"));
                bool counted = floats.SingleOrDefault() == "陪聊 1/3";
                int early = Lit();
                string mouth = "";
                Ok(await Soon(() => Said("5!") == 1, 12) && early == 0 && Said("新年快乐") == 0, "最后十秒：她一秒喊一个数", All());
                await Ui(() => mouth = _main.DisplayType.Type + " " + _main.DisplayType.Name + " " + _main.DisplayType.Animat);
                Ok(mouth.StartsWith("Say") && mouth.EndsWith("B_Loop") && System.Text.RegularExpressions.Regex.IsMatch(Face(), "0:0[1-6]"), "张着嘴；卡片接着走秒，不抢她的话", mouth + Face());
                await Shot(() => Card(), "跨年_最后几秒");
                Ok(Bar().StartsWith("Center") && Bar() != usual, "喊的时候气泡收窄、字放大", Bar());
                Ok(await Soon(() => Said("新年快乐!!") == 1, 12) && Cries() == AllCries, "一声不漏，零点喊新年快乐", Cries() + Log("跨年"));
                double late = (_opened[_opens.FindIndex(o => o == "新年快乐!!")] - DateTime.Now + (Fixed + _skew + _run.Elapsed - new DateTime(2027, 1, 1))).TotalSeconds;
                Ok(late is >= 0 and < 1, "准点喊的", $"晚了 {late:0.00} 秒");
                Ok(await Soon(() => Lit() == 1, 5), "零点放一场烟花", Lit().ToString());
                Ok(await Soon(() => Face().Contains("新的一年") && Face().Contains("2027"), 2), "卡片也变了", await Ui(Face));
                await Shot(() => Card(), "跨年_零点");
                Ok(await Soon(() => Log("「元旦」祝贺过了").Length > 0, 15) && Count() == 3 && Papers().Count == 0, "记下来；一整晚三次请求", Count() + "\n" + Asks());
                Corners(); Paper(true); await Go("2027-01-01 00:03:05");
                Ok(await Soon(() => Papers().Count == 1 && Corner().Contains("虚构的祝福"), 8) && Papers()[0].Text.EndsWith("——虚构落款") && !Papers()[0].Text.Contains("害羞") && AskedFor("新年小纸条") == 1, "过三分钟给他提前写好的那张小纸条，不再花钱", string.Join("｜", Papers()) + Corner() + "\n" + Log("跨年"));
                await Ui(() => Call(keeper, "Talked"));
                Ok(counted && floats.Count == 1, "零点一过再说话：到了点的陪聊不再飘进度", counted + string.Join("｜", floats));
                Set(mod, "Float", floatsNow);
                Ok(Expired() == "" && !Log("小委托：").Contains("过期") && !Log("小委托：").Contains("出题"), "零点那几分钟：没做完的委托先不结，不派新的", Expired() + "\n" + Log("小委托："));
                await Go("2027-01-01 00:06:10");
                Ok(await Soon(() => Expired() != "", 40) && !Expired().Contains("reward.morale") && !Log("有事时的动作").Contains("委托过期"), "过了那几分钟再结：不扣心气，她也不泄气", Expired() + "\n" + Log("小委托：") + Log("有事时的动作"));
                Paper(false);
                await Ui(() => ((MessageBar)_main.MsgBar).ForceClose());
                Ok(await Soon(() => Bar() == usual, 3), "喊完，气泡收了就恢复平常的样子", $"{Bar()}｜平常 {usual}");
                Ok(await Soon(() => Card() == null, 8), "过一会儿卡片自己收起", await Ui(Face));
                await Go("2027-01-01 01:10:00");
                await Task.Delay(1500);
                Ok(_main.State != Going.Sleep, "他还在：她陪着", _main.State.ToString());
                Ok(Now().Contains("陪他熬夜") && Now().Contains("有点困") && !Now().Contains("困倦："), "一点以后有点困，撑着", Now());
                _full = true;
                await Go("2027-01-01 01:20:00"); await Go("2027-01-01 01:55:00"); await Task.Delay(1500);
                Ok(_main.State != Going.Sleep && !Log("跨年").Contains("今晚到这"), "他全屏玩了半个多小时：她还陪着", _main.State + Log("跨年"));
                _full = false; _idle = 3000;
                await Go("2027-01-01 02:10:00"); await Go("2027-01-01 02:41:00"); await Go("2027-01-01 02:57:00");
                Ok(await Soon(() => _main.State == Going.Sleep, 25), "他走开半小时：她去睡了", _main.State + "\n" + await Command(mod, "跨年") + "\n" + Log("跨年") + "\n" + Log("夜间睡眠"));
                _idle = 0;
                await Go("2027-01-01 08:30:00"); await Go("2027-01-01 09:30:00"); await Task.Delay(1500);
                Ok(Said("昨晚没等到你") == 0 && AskedFor("今天是元旦。") == 0, "零点说过了：白天不再祝贺一遍", All() + "\n" + Asks());
                Ok(Lit() == 1 && Sky() == null && Papers().Count(p => p.Text.Contains("虚构的祝福")) == 1, "烟花只放一回，小纸条只给一张", Lit() + string.Join("｜", Papers()));
                return;
            }
            // 23:40 走开，零点不在
            _idle = 3000;
            if (Part == "晚回来")
            {
                await Go("2026-12-31 23:56:00"); await Go("2026-12-31 23:59:30"); await Go("2027-01-01 00:07:00"); await Task.Delay(1500);
                int none = All().Contains("新年快乐") ? 1 : 0;
                _idle = 0; await Go("2027-01-01 00:08:00");
                Ok(none == 0 && await Soon(() => Said("你来啦，新年快乐。") == 1, 30) && Cries() == "", "零点过了八分钟才等到他：现写一句，不补喊", All() + Log("跨年"));
                Ok(await Soon(() => Log("「元旦」祝贺过了").Length > 0, 15) && Lit() == 0, "记下来；烟花是零点那一下的，这时不放", Lit().ToString());
                await Go("2027-01-01 08:30:00"); await Go("2027-01-01 09:30:00"); await Task.Delay(1500);
                Ok(Said("昨晚没等到你") == 0 && !Papers().Any(p => p.Text.Contains("虚构的祝福")), "白天不再祝贺一遍；倒数完才有的那张小纸条不给", All());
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
