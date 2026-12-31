using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using HarmonyLib;

/// <summary>
/// 工作台逐项确认：她从聊天带来的活，写文件、跑命令前真的弹出确认窗口，点哪个就怎么做；叫停时窗口跟着关；「以后照平常」和新的一段以后不再问。
/// 真插件、真工作台、真确认窗口，开在屏幕外面，不抢焦点；她每一步调什么工具是写好的。规矩本身在 CoreTest 里测，这里看几层有没有接对。
///   PluginRig work &lt;dll 文件夹&gt; &lt;工作文件夹&gt;
/// </summary>
internal static partial class Program
{
    private const string AskTitle = "LolisChat · 需要你确认", BenchTitle = "LolisChat · 工作台";

    private static void HookWork()
    {
        var h = new Harmony("lolischat.rig.work");
        h.Patch(typeof(Window).GetMethod("Show"), new HarmonyMethod(typeof(Program).GetMethod(nameof(OffScreen), Any)));
        h.Patch(typeof(Window).GetMethod("Activate"), new HarmonyMethod(typeof(Program).GetMethod(nameof(Skip), Any)));
    }

    private static void OffScreen(Window __instance)
    {
        __instance.WindowStartupLocation = WindowStartupLocation.Manual;
        __instance.Left = __instance.Top = -6000;
        __instance.Topmost = __instance.ShowActivated = __instance.ShowInTaskbar = false;
    }

    private static Window Win(string title) => Application.Current.Windows.OfType<Window>().LastOrDefault(w => w.Title == title && w.IsVisible);

    /// <summary>主面板里的「工作台」那一栏。</summary>
    private static object Bench() => Call(Win(BenchTitle), "ViewOf", "工作台");

    private static async Task Work(object mod)
    {
        void Ok(bool ok, string what, string got = null) { Console.WriteLine((ok ? "通过" : "不对") + "  " + what + (ok || got == null ? "" : "\n    实际：" + got)); if (!ok) _wrong++; }
        string dir = Folder("工作目录");
        string At(string f) => Path.Combine(dir, f);
        object agent = Get(mod, "WorkAgent");
        Task<bool> Asking() => Ui(() => Win(AskTitle) != null);
        async Task<bool> Soon(Func<Task<bool>> ok) { for (int i = 0; i < 200; i++) { if (await ok()) return true; await Task.Delay(50); } return false; }
        Task Idle() => Until(() => !(bool)Get(agent, "Busy"));
        // 确认窗口上写着什么、有哪几个按钮
        async Task<(string text, string buttons)> Read()
        {
            if (!await Soon(Asking)) return ("（没弹出来）", "");
            return await Ui(() =>
            {
                var w = Win(AskTitle);
                return (string.Join("\n", Inside(w).Select(x => x is TextBlock t ? t.Text : x is TextBox b ? b.Text : null).Where(x => !string.IsNullOrEmpty(x))), string.Join("｜", Inside(w).OfType<Button>().Select(b => ((string)b.Content).Split('（')[0])));
            });
        }
        async Task Answer(string button)
        {
            await Ui(() => Inside(Win(AskTitle)).OfType<Button>().First(b => ((string)b.Content).StartsWith(button)).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)));
            await Task.Delay(200);
        }
        Task Send(string text = null) => Ui(() => { var w = Win(BenchTitle); if (text != null) ((TextBox)GetField(Bench(), "_input")).Text = text; Press("发送", w); });
        Task<string> LineNow() => Ui(() => { var t = (TextBlock)GetField(Bench(), "_consent"); return t.Visibility != Visibility.Visible ? "" : string.Concat(t.Inlines.Select(i => i is Run r ? r.Text : i is Hyperlink l ? "[" + string.Concat(l.Inlines.OfType<Run>().Select(x => x.Text)) + "]" : "")); });
        Task ClickLine() => Ui(() => ((TextBlock)GetField(Bench(), "_consent")).Inlines.OfType<Hyperlink>().First().RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent)));
        void Script(params string[] steps) { foreach (string s in steps) _script.Enqueue(s); }
        string Write(string f, string text) => $$"""write_file {"path":"{{f}}","content":"{{text}}"}""";
        string Cmd(string c) => $$"""run_command {"command":"{{c}}","description":"试一下"}""";

        if (Environment.GetEnvironmentVariable("PICS") is string pics)   // 只要图：几种确认窗口的样子
        {
            await Ui(() => T("LolisChat.Plugin.WorkConsentWindow").GetMethod("RenderPreview", Any).Invoke(null, new object[] { pics }));
            await Task.Delay(4000);
            return;
        }
        await Command(mod, "小助手 开");
        var ends = new List<string>();   // 每一轮收尾、别的模块听到消息的那一刻：是哪种收尾、工作台还算不算在忙
        object events = Get(mod, "WorkEvents");
        var info = System.Linq.Expressions.Expression.Parameter(T("LolisChat.Core.TurnInfo"));
        Action<object> heard = t => { lock (ends) ends.Add(Get(t, "End") + ((bool)Get(mod, "WorkBusy") ? " 忙着" : " 闲了")); };
        events.GetType().GetEvent("TurnCompleted").AddEventHandler(events, System.Linq.Expressions.Expression.Lambda(typeof(Action<>).MakeGenericType(info.Type), System.Linq.Expressions.Expression.Invoke(System.Linq.Expressions.Expression.Constant(heard), info), info).Compile());

        // ---- 从聊天带来 ----
        Script("""open_workbench {"task":"整理虚构文件"}""", "工作台打开了，按发送就开始。");
        await SayAs(mod, "帮我把那几个虚构文件整理一下");
        Ok(await Ui(() => ((TextBox)GetField(Bench(), "_input")).Text) == "整理虚构文件" && await LineNow() is "这个任务是从聊天带来的，写文件、执行命令、使用外部工具前会先问你　[按普通任务处理]", "她从聊天带来：任务填好，输入框上面说清楚会先问", await LineNow());

        Script(Write("一.txt", "甲"), Write("二.txt", "乙"), Write("三.txt", "丙"), Cmd("echo 平常的"), Cmd("rd /s /q 一.txt"), "干完了。");
        await Send();
        var (text, buttons) = await Read();
        Ok(text.Contains("她想新建文件") && text.Contains(At("一.txt")) && text.Contains("+ 甲") && buttons == "这一轮不再问｜不允许｜允许这一次" && !File.Exists(At("一.txt")), "写文件前先问：给出完整路径和内容，点之前没有写", text + "\n" + buttons);
        await Answer("允许这一次");
        (text, _) = await Read();
        Ok(File.Exists(At("一.txt")) && text.Contains(At("二.txt")), "点「允许这一次」：写了；下一个再问", text);
        await Answer("不允许");
        (text, _) = await Read();
        Ok(!File.Exists(At("二.txt")) && text.Contains(At("三.txt")), "点「不允许」：没写；她接着干下一步", text);
        await Answer("这一轮不再问");
        (text, buttons) = await Read();
        Ok(File.Exists(At("三.txt")) && text.Contains("她想执行命令") && text.Contains("危险：") && text.Contains("rd /s /q 一.txt") && buttons == "不允许｜允许这一次", "点「这一轮不再问」：平常的命令直接跑，危险的照样弹，没有第三个按钮", text + "\n" + buttons);
        Ok((await LineNow()).StartsWith("这一轮已经允许"), "…上面那行跟着变", await LineNow());
        await Ui(() => Press("停止", Win(BenchTitle)));
        Ok(await Soon(async () => !await Asking()), "问着的时候按「停下」：确认窗口跟着关");
        await Idle();
        Ok(File.Exists(At("一.txt")), "…命令没跑");
        lock (ends) Ok(string.Join("、", ends) == "Stopped 忙着", "收尾的消息说得出是叫停的；这时工作台还算在忙，别处切不走项目", string.Join("、", ends));
        _script.Clear();

        // ---- 接着说一句，还是这件活 ----
        Script(Write("四.txt", "丁"), "写好了。");
        await Send("继续");
        (text, _) = await Read();
        Ok(text.Contains(At("四.txt")), "接着说「继续」：还是从聊天带来的，重新问", text);
        await ClickLine();
        await Answer("允许这一次"); await Idle();
        Ok(File.Exists(At("四.txt")) && await LineNow() == "", "点「以后照平常」：那行收起来");
        Script(Write("五.txt", "戊"), Cmd("echo 自己的"), Cmd("del /s /q *.txt"), "好了。");
        await Send("再写一个");
        (text, _) = await Read();
        Ok(File.Exists(At("五.txt")) && text.Contains("del /s /q *.txt"), "照平常：写文件、平常的命令不问，危险的问", text);
        await Ui(() => Win(AskTitle).Close()); await Idle();
        Ok(File.Exists(At("五.txt")), "直接关掉确认窗口：按不允许");

        // ---- 草稿、关窗口 ----
        Script("""open_workbench {"task":"第二件虚构的活"}""", "打开了。");
        await SayAs(mod, "再帮我弄一件虚构的活");
        Ok(await LineNow() != "", "又带来一件：重新先问");
        await Ui(() => { ((TextBox)GetField(Bench(), "_input")).Text = ""; });
        await Task.Delay(100);
        Ok(await LineNow() == "", "把带来的字全删掉：照平常");
        Script(Write("六.txt", "己"), "好了。");
        await Send("自己写的一件"); await Idle();
        Ok(File.Exists(At("六.txt")), "…自己另写一件：不问");
        Script("""open_workbench {"task":"第三件虚构的活"}""", "打开了。");
        await SayAs(mod, "还有一件虚构的活");
        Script(Write("七.txt", "庚"), "好了。");
        await Send();
        await Soon(Asking);
        await Ui(() => Win(BenchTitle).Close());
        Ok(await Asking() && !File.Exists(At("七.txt")), "干着的时候关掉主面板：确认窗口还在，等他点");
        await Answer("允许这一次"); await Idle();
        Ok(File.Exists(At("七.txt")), "…允许了照样写");
        Script("""open_workbench {"task":"第四件虚构的活"}""", "打开了。");
        await SayAs(mod, "最后一件虚构的活");
        await Ui(() => { ((TextBox)GetField(Bench(), "_input")).Text = "第四件虚构，改过几个字"; Win(BenchTitle).Close(); });
        Ok((bool)Workbench.GetProperty("HasDraft", Any).GetValue(null), "带来的活改了几个字、没发就关掉面板：草稿还算数，别处不会切走项目");
        await Ui(() => Workbench.GetMethod("Open", Any).Invoke(null, new object[] { mod, null }));
        Ok(await Ui(() => ((TextBox)GetField(Bench(), "_input")).Text) == "第四件虚构，改过几个字" && await LineNow() != "", "…再打开：字还在，还是先问", await LineNow());
        await Ui(() => { ((TextBox)GetField(Bench(), "_input")).Text = ""; });

        // ---- 告诉她你的称呼：开了两边都有，关掉两边都没有 ----
        ((VPet_Simulator.Windows.Interface.MainPlugin)mod).MW.Core.Save.HostName = "虚构昵称";
        await Ui(() => Workbench.GetMethod("Open", Any).Invoke(null, new object[] { mod, null }));
        async Task<(string chat, string bench)> Both(bool tell)
        {
            Set(Get(Get(Get(mod, "Settings"), "Address"), "Value"), "TellHost", tell);
            await SayAs(mod, "在吗");
            string chat; lock (Bodies) chat = Bodies[^1];
            await Send("看一眼"); await Idle();
            lock (Bodies) return (chat, Bodies[^1]);
        }
        string Head(string body) => (string)System.Text.Json.Nodes.JsonNode.Parse(body)["messages"][0]["content"];
        var never = await Both(false); var told = await Both(true); var off = await Both(false);
        Ok(!never.chat.Contains("虚构昵称") && !never.bench.Contains("虚构昵称"), "没打开「告诉她你的称呼」：聊天、工作台的请求里都没有");
        Ok(Head(told.chat).Contains("虚构昵称") && Head(told.bench).Contains("虚构昵称"), "打开：下一条就有");
        Ok(!off.chat.Contains("虚构昵称") && !off.bench.Contains("虚构昵称") && Head(off.chat) == Head(never.chat) && Head(off.bench) == Head(never.bench), "关掉：下一条整条里都没有了，和没打开过一样");
        string log = ReadShared(Path.Combine(_root, "data", "logs", "log.txt"));
        Ok(log.Contains("工作台：新建文件要先问他（这件活是从聊天带来的）") && log.Contains("他允许了，这一轮不再问"), "日志里查得到问了什么、他怎么答的");
        Ok(_script.Count == 0, "剧本都走完了");
        Console.WriteLine(_wrong == 0 ? "全部通过" : $"有 {_wrong} 条不对");
        if (_wrong > 0) throw new InvalidOperationException("工作台有不对的");
    }
}
