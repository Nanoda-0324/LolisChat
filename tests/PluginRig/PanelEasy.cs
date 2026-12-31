using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

/// <summary>设置页台架的另一半：降低门槛的那几样——去哪拿密钥、接不上时怎么说、一键换玩法、新手引导里的两步。</summary>
internal static partial class Program
{
    /// <summary>点一根分段选择里写着 label 的那一格。</summary>
    private static void PickSegment(string label, DependencyObject under) => Inside(under).OfType<Border>().First(b => b.Child is TextBlock t && t.Text == label && b.Cursor == Cursors.Hand)
        .RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });

    private static string Words(DependencyObject under) => string.Join("\n", Inside(under).OfType<TextBlock>().Where(t => t.Visibility == Visibility.Visible).Select(t => t.Text));

    private static async Task PanelEasy(object mod, Action<bool, string> ok, Func<string, string> file)
    {
        // ---- 玩法：设置「概览 · 快捷」 ----
        string Paint() => (string)Get(Get(Get(Get(mod, "Settings"), "Paint"), "Value"), "Source");
        ok(Paint() == "none", "她的画：没选过就是「不产出」");
        await Ui(() => Call(Get(Get(mod, "Settings"), "Store"), "PatchSection", "paint", new Dictionary<string, JsonNode> { ["source"] = "api" }));
        await Ui(() => GoPage("概览"));
        string before = file("settings.json");
        await Ui(() => PickSegment("省钱", PageBody));
        Out(await Ui(() => Words(PageBody)), "概览");
        ok(await Ui(() => Words(PageBody).Contains("黏人程度：平常 → 有点独立") && Words(PageBody).Contains("她的画：模型画 → 不产出")) && file("settings.json") == before, "点「省钱」：先列出要改哪几项，还没写");
        await Ui(() => Press("取消", PageBody));
        ok(await Ui(() => !Words(PageBody).Contains("会修改这")) && file("settings.json") == before, "取消：收起来，什么都没动");
        await Ui(() => PickSegment("省钱", PageBody));
        await Ui(() => Press("确认", PageBody));
        await Task.Delay(400);
        ok(file("settings.json").Contains("Thrifty") && await Ui(() => !Words(PageBody).Contains("会修改这") && Words(PageBody).Contains("减少主动搭话")), "确认：写进去，亮的是「省钱」");
        await Ui(() => PickSegment("热闹", PageBody));
        ok(await Ui(() => Words(PageBody).Contains("以下会产生费用的功能现在是关闭的") && !Words(PageBody).Contains("她的画：不产出 →")), "再点「热闹」：说清楚画画、研究还关着，不替他开");
        await Ui(() => Call(_settings, "UndoLast"));
        await Task.Delay(400);
        ok(!file("settings.json").Contains("Thrifty") && await Ui(() => Words(PageBody).Contains("间隔一段时间主动搭话")), "撤销：一步退回，亮回「陪伴」");

        // ---- 模型档案：去哪拿密钥、接不上怎么说 ----
        ComboBox Vendors() => Beside<ComboBox>("服务商");
        string Vendor_() => (Vendors().SelectedItem as ComboBoxItem)?.Content as string;
        bool Shown(string label) => Inside(PageBody).OfType<TextBlock>().First(t => t.Text == label).IsVisible;
        string[] tucked = { "名称", "价格/百万token", "闲时折扣" };
        Button More() => Inside(PageBody).OfType<Button>().First(b => (b.Content as string)?.StartsWith("更多") == true);
        async Task Shot(string name)
        {
            string shots = Environment.GetEnvironmentVariable("LOLIS_RIG_SHOTS");
            if (string.IsNullOrEmpty(shots)) return;
            await Task.Delay(500);
            await Ui(() => T("LolisChat.Plugin.UiPreview").GetMethods(Any).First(m => m.Name == "Save" && m.GetParameters()[0].ParameterType == typeof(FrameworkElement)).Invoke(null, new object[] { PageBody, System.IO.Path.Combine(shots, name + ".png") }));
        }
        await Ui(() => GoPage("连接与花费"));
        ok(await Ui(() => Shown("服务商") && Shown("API 密钥") && Shown("模型") && !tucked.Any(Shown)), "平时只摆服务商、密钥、模型，别的收在「更多」里");
        ok(await Ui(() => Vendor_() == "自定义" && Shown("接口地址")), "地址不是表里的哪一家：下拉写着自定义，地址框摆出来");
        await Shot("模型_自己填");
        await Ui(() => More().RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)));
        ok(await Ui(() => tucked.All(Shown)), "点「更多」：都摆出来");
        await Shot("模型_更多");
        await Ui(() => More().RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)));
        ok(await Ui(() => !tucked.Any(Shown)), "…再点收回去");
        await Ui(() => { Beside<TextBox>("价格/百万token").Text = "一块钱"; Press("保存并使用"); });
        ok(await Ui(() => Words(PageBody).Contains("价格须填写数字") && Shown("价格/百万token")), "收着的那几样填错了：自己展开，找得到要改哪儿");
        await Ui(() => { GoPage("陪伴"); Press("不要了"); GoPage("连接与花费"); });
        // 思考开关怎么写：他看不到这一项，测的时候自己认，认出来就存下、她马上照着发
        JsonNode InUse() { var all = JsonNode.Parse(file("models.json")); return all["items"].AsArray().First(i => (string)i["name"] == (string)all["current"]); }
        ok(await Ui(() => !Words(PageBody).Contains("thinking") && !Words(PageBody).Contains("档位参数")), "「更多」里没有看不懂的参数");
        void TestChat() => Press("连通测试", Key("保存并使用").Parent);
        int pinged = 0;
        _rejects = b => { pinged++; return b["thinking"] != null || b["reasoning_effort"] != null; };
        await Ui(() => { Beside<TextBox>("接口地址").Text = $"http://127.0.0.1:{_port}/v1"; Beside<PasswordBox>("API 密钥").Password = "sk-x"; Press("保存并使用"); Press("保存并使用"); TestChat(); });
        for (int i = 0; i < 40 && !await Ui(() => Words(PageBody).Contains("测试通过：")); i++) await Task.Delay(250);
        Out(await Ui(() => Words(PageBody)), "认思考开关");
        ok(await Ui(() => Words(PageBody).Contains("已保存并启用") && Words(PageBody).Contains("测试通过：")) && (bool)InUse()["thinkingParam"] == false && (string)InUse()["effortStyle"] == ThinkingEnable, "接口不认原来的写法：换一种就通了，顺手存进这份档案（" + InUse()["thinkingParam"] + " " + InUse()["effortStyle"] + "）");
        ok((string)Get(Get(mod, "Config"), "EffortStyle") == ThinkingEnable && !(bool)Get(Get(mod, "Config"), "ThinkingParam"), "…在用的那份：下一句就照新的发");
        ok(pinged is > 0 and <= 4, $"…连点三下只测一遍，不重复发（发了 {pinged} 句）");
        _rejects = null;
        int renamed = 0;
        _rejects = b => { renamed++; System.Threading.Thread.Sleep(300); return b["enable_thinking"] != null; };
        await Ui(() =>
        {
            Beside<TextBox>("名称").Text = "改名测试";
            Beside<ComboBox>("模型").Text = "mock-renamed";
            TestChat(); Press("保存并使用");
        });
        for (int i = 0; i < 30 && !await Ui(() => Words(PageBody).Contains("测试通过：") && !Words(PageBody).Contains("正在测试…")); i++) await Task.Delay(100);
        ok(renamed == 2 && (string)InUse()["effortStyle"] != ThinkingEnable && await Ui(() => Words(PageBody).Contains("测试通过：")), "测试途中改名保存仍接得住结果，且识别值落盘");
        _rejects = null;
        // 老是写不完：原因和办法写在对话线路顶上，概览的线路那行也写；写完过一次的不写
        var watch = Get(mod, "Answers");
        var lib = mod.GetType().Assembly;
        void Cut(string end)
        {
            var r = Activator.CreateInstance(lib.GetType("LolisChat.Core.ChatResult"));
            r.GetType().GetField("FinishReason").SetValue(r, end);
            Call(watch, "Note", Get(mod, "Config"), r);
        }
        await Ui(() => { Cut("length"); Cut("length"); GoPage("陪伴"); GoPage("连接与花费"); });
        ok(await Ui(() => !Words(PageBody).Contains("没写完回答")), "没写完两次：先不说");
        await Ui(() => { Cut("length"); GoPage("陪伴"); GoPage("连接与花费"); });
        ok(await Ui(() => Words(PageBody).Contains("模型今天 3 次没写完回答：字数都用在思考上")), "连着三次没写完：对话线路上写着原因和办法");
        await Shot("模型_没写完");
        await Ui(() => GoPage("概览"));
        ok(await Ui(() => Words(PageBody).Contains("没写完回答")), "…概览的线路那行也写着");
        await Ui(() => GoPage("连接与花费"));
        // 已经有密钥的那份：换一家就在这一份上改，不另建；没填新密钥存不下，原来的密钥也不跟着发给新的一家
        await Ui(() => Beside<TextBox>("名称").Text = "书桌常用");
        string before_ = file("models.json");
        await Ui(() => Vendors().SelectedItem = Vendors().Items.OfType<ComboBoxItem>().First(i => (i.Content as string).StartsWith("Kimi")));
        await Task.Delay(300);
        ok(file("models.json") == before_ && await Ui(() => Vendor_() == "Kimi" && !Shown("接口地址") && Words(PageBody).Contains("已更换服务商，请填写其 API 密钥")), "换一家：不另建档案，点保存以前什么都没动，提醒填这家的密钥");
        ok(await Ui(() => Beside<TextBox>("名称").Text == "书桌常用"), "换服务商保留尚未保存的自定名称");
        await Shot("模型_换一家");
        await Ui(() => { Beside<ComboBox>("模型").Text = "kimi-test"; Press("保存并使用"); });
        ok(file("models.json") == before_ && await Ui(() => Words(PageBody).Contains("已更换服务商，请填写其 API 密钥")), "…没填就存：存不下，原来那把密钥没被盖掉");
        await Ui(() => Press("抓取模型", Beside<ComboBox>("模型").Parent));
        ok(await Ui(() => Words(PageBody).Contains("请先填写接口地址和密钥")), "…没填就抓模型：不拿原来那把去试");
        await Ui(() => Vendors().SelectedItem = Vendors().Items.OfType<ComboBoxItem>().Last());
        ok(await Ui(() => Vendor_() == "自定义" && Shown("接口地址") && Beside<TextBox>("接口地址").Text == $"http://127.0.0.1:{_port}/v1") && !await Ui(() => Words(PageBody).Contains("已更换服务商")), "选回原来那一家：恢复成存着的样子");
        await Ui(() => GoPage("陪伴"));
        if (await Ui(() => Asking)) await Ui(() => Press("不要了"));

        await Ui(() => { GoPage("连接与花费"); Beside<TextBox>("接口地址").Text = "https://api.deepseek.com/v1"; });
        ok(await Ui(() => Words(PageBody).Contains("需先充值") && Vendor_() == "DeepSeek 官方" && Inside(PageBody).OfType<Button>().Any(b => b.Content as string == "获取密钥" && b.IsVisible)), "填的地址认得出是哪家：写着要不要钱，有「获取密钥」");
        ok(await Ui(() => Shown("接口地址")), "…正打着字的地址框不收走");
        await Ui(() => Beside<TextBox>("接口地址").Text = "http://127.0.0.1:1/v1");
        ok(await Ui(() => !Inside(PageBody).OfType<Button>().Any(b => b.Content as string == "获取密钥" && b.IsVisible)), "不认识的地址：不显示");
        await Ui(() => { Beside<PasswordBox>("API 密钥").Password = "sk-x"; Press("抓取模型", Beside<ComboBox>("模型").Parent); });
        for (int i = 0; i < 40 && await Ui(() => Words(PageBody).Contains("正在获取模型列表")); i++) await Task.Delay(250);
        ok(await Ui(() => Words(PageBody).Contains("未能获取模型列表：无法连接网络") && Words(PageBody).Contains("收到的是：") && !Words(PageBody).Contains("去接模型")), "连不上：说人话，原话在下面，不提这里没有的按钮");
        await Ui(() => GoPage("陪伴"));
        if (await Ui(() => Asking)) await Ui(() => Press("不要了"));

        await Ui(() => GoPage("连接与花费"));
        string validModel = file("models.json");
        await Ui(() => { Beside<ComboBox>("模型").Text = ""; GoPage("陪伴"); });
        ok(await Ui(() => Asking && Question.Contains("尚未选择模型")) && file("models.json") == validModel, "离开时不能用空模型覆盖正在使用的线路");
        if (await Ui(() => Asking)) await Ui(() => Press("不要了"));

        await Ui(() => GoPage("连接与花费"));
        int gone = 0;
        _rejects = b => { System.Threading.Interlocked.Increment(ref gone); System.Threading.Thread.Sleep(500); return true; };   // 电脑忙的时候换页要一两百毫秒：回得太快，还没离开就轮到第二种写法了
        await Ui(() => { Beside<ComboBox>("模型").Text = "mock"; Beside<TextBox>("接口地址").Text = $"http://127.0.0.1:{_port}/v1"; TestChat(); });
        for (int i = 0; i < 40 && gone == 0; i++) await Task.Delay(20);
        await Ui(() => GoPage("陪伴"));
        await Task.Delay(1500);
        ok(gone == 1, "离开连接页后不再继续试别的写法，实际发出 " + gone + " 次");
        _rejects = null;

        // ---- 新手引导 ----
        var type = T("LolisChat.Plugin.WelcomeWindow");
        var w = await Ui(() => { var x = (Window)Activator.CreateInstance(type, Any, null, new[] { mod, true }, null); x.Show(); return x; });
        int Step() => (int)GetField(w, "_step");
        string profile = file("models.json");
        await Ui(() => { Call(w, "Go", 1); Inside(w).OfType<ComboBox>().First(c => c.IsEditable).Text = ""; Call(w, "Go", 2); });
        ok(await Ui(() => Step() == 1 && Words(w).Contains("尚未选择模型")) && file("models.json") == profile, "引导：有密钥、模型空着，点「下一步」停在这步，说差什么，也不存");
        await Ui(() => { Inside(w).OfType<ComboBox>().First(c => c.IsEditable).Text = "mock"; Call(w, "Go", 2); });
        ok(await Ui(() => Step()) == 2, "…填上就过得去");
        FrameworkElement PaintRow() => Inside(w).OfType<DockPanel>().First(d => Words(d).Split('\n').Contains("预设仓库") && Words(d).Contains("她的画"));
        await Ui(() => { Call(w, "Go", 3); PickSegment("省钱", w); Press("确认", w); });
        await Task.Delay(400);
        ok(await Ui(() => Paint() == "none" && Inside(w).OfType<Button>().Any(b => b.Content as string == "撤销：玩法 → 省钱" && b.Visibility == Visibility.Visible)), "引导里换「省钱」：下面的开关跟着变，同一处能撤销");
        await Ui(() => Press("撤销：玩法 → 省钱", w));
        await Task.Delay(400);
        ok(await Ui(() => Paint() == "api" && !Inside(w).OfType<Button>().Any(b => (b.Content as string)?.StartsWith("撤销：") == true && b.Visibility == Visibility.Visible)), "…撤销：开关回来，撤销收起");
        await Ui(() => PickSegment("预设仓库", PaintRow()));
        await Task.Delay(400);
        ok(await Ui(Paint) == "own" && file("settings.json").Contains("\"own\""), "引导里三选一：点「预设仓库」就写进去");
        await Ui(() => w.Close());
    }

    /// <summary>不对的时候方便看：设 LOLIS_RIG_WORDS=1 把界面上的字印出来。</summary>
    private static void Out(string words, string what)
    {
        if (Environment.GetEnvironmentVariable("LOLIS_RIG_WORDS") == "1") Console.WriteLine($"---- {what} ----\n{words}\n----");
    }
}
