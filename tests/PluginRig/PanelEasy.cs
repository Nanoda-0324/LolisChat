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
        await Ui(() => Press("算了", PageBody));
        ok(await Ui(() => !Words(PageBody).Contains("要改这")) && file("settings.json") == before, "算了：收起来，什么都没动");
        await Ui(() => PickSegment("省钱", PageBody));
        await Ui(() => Press("就这样", PageBody));
        await Task.Delay(400);
        ok(file("settings.json").Contains("Thrifty") && await Ui(() => !Words(PageBody).Contains("要改这") && Words(PageBody).Contains("少找你一点")), "就这样：写进去，亮的是「省钱」");
        await Ui(() => PickSegment("热闹", PageBody));
        ok(await Ui(() => Words(PageBody).Contains("会花钱的这几样现在关着") && !Words(PageBody).Contains("她的画：不产出 →")), "再点「热闹」：说清楚画画、研究还关着，不替他开");
        await Ui(() => Call(_settings, "UndoLast"));
        await Task.Delay(400);
        ok(!file("settings.json").Contains("Thrifty") && await Ui(() => Words(PageBody).Contains("隔一阵来找你")), "撤销：一步退回，亮回「陪伴」");

        // ---- 模型档案：去哪拿密钥、接不上怎么说 ----
        await Ui(() => { GoPage("连接与花费"); Beside<TextBox>("接口地址").Text = "https://api.deepseek.com/v1"; });
        ok(await Ui(() => Words(PageBody).Contains("DeepSeek 官方：要先充值再用") && Inside(PageBody).OfType<Button>().Any(b => b.Content as string == "去拿密钥" && b.IsVisible)), "填的地址认得出是哪家：写着要不要钱，有「去拿密钥」");
        await Ui(() => Beside<TextBox>("接口地址").Text = "http://127.0.0.1:1/v1");
        ok(await Ui(() => !Inside(PageBody).OfType<Button>().Any(b => b.Content as string == "去拿密钥" && b.IsVisible)), "不认识的地址：不显示");
        await Ui(() => { Beside<PasswordBox>("API 密钥").Password = "sk-x"; Press("抓取模型"); });
        for (int i = 0; i < 40 && await Ui(() => Words(PageBody).Contains("正在抓模型列表")); i++) await Task.Delay(250);
        ok(await Ui(() => Words(PageBody).Contains("抓不到模型列表：网络连不上") && Words(PageBody).Contains("收到的是：") && !Words(PageBody).Contains("去接模型")), "连不上：说人话，原话在下面，不提这里没有的按钮");
        await Ui(() => GoPage("陪伴"));
        if (await Ui(() => Asking)) await Ui(() => Press("不要了"));

        // ---- 新手引导 ----
        var type = T("LolisChat.Plugin.WelcomeWindow");
        var w = await Ui(() => { var x = (Window)Activator.CreateInstance(type, Any, null, new[] { mod, true }, null); x.Show(); return x; });
        int Step() => (int)GetField(w, "_step");
        string profile = file("models.json");
        await Ui(() => { Call(w, "Go", 1); Inside(w).OfType<ComboBox>().First(c => c.IsEditable).Text = ""; Call(w, "Go", 2); });
        ok(await Ui(() => Step() == 1 && Words(w).Contains("还差一个模型")) && file("models.json") == profile, "引导：有密钥、模型空着，点「下一步」停在这步，说差什么，也不存");
        await Ui(() => { Inside(w).OfType<ComboBox>().First(c => c.IsEditable).Text = "mock"; Call(w, "Go", 2); });
        ok(await Ui(() => Step()) == 2, "…填上就过得去");
        FrameworkElement PaintRow() => Inside(w).OfType<DockPanel>().First(d => Words(d).Split('\n').Contains("预设仓库") && Words(d).Contains("她的画"));
        await Ui(() => { Call(w, "Go", 3); PickSegment("省钱", w); Press("就这样", w); });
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
