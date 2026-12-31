using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using HarmonyLib;

/// <summary>
/// 连着发几条：真插件、真聊天页，接口是假的。看发出去几次请求、她说几句、聊天页上还是不是一条一条的。
/// 等多久、几时收回的规矩在 CoreTest 的 TalkQueueTests 里测，这里看输入框、聊天页、实况、气泡有没有接上。
///   PluginRig chat &lt;dll 文件夹&gt; &lt;工作文件夹&gt;
/// </summary>
internal static partial class Program
{
    private static bool OnChatSay(string text) { lock (_said) _said.Add(text); return false; }

    private static void HookChat()
    {
        _alsoSet = Hushed;
        var h = new Harmony("lolischat.rig.chat");
        foreach (var m in T("LolisChat.Plugin.PetSpeech").GetMethods(Any).Where(m => m.Name == "Say" && m.GetParameters().FirstOrDefault()?.ParameterType == typeof(string)))
            h.Patch(m, new HarmonyMethod(typeof(Program).GetMethod(nameof(OnChatSay), Any)));
    }

    private static async Task Chatting(object mod)
    {
        void Ok(bool ok, string what, string got = null) { Console.WriteLine((ok ? "通过" : "不对") + "  " + what + (ok || got == null ? "" : "\n    实际：" + got)); if (!ok) _wrong++; }
        object box = Get(mod, "TalkBox"), agent = Get(mod, "Agent");
        bool Busy() => (bool)Get(agent, "Busy");
        void Say(string text) => Call(box, "Responded", text);
        string Asked(int i) { lock (Bodies) return (string)JsonNode.Parse(Bodies[i])["messages"].AsArray().Last(m => (string)m["role"] == "user")["content"]; }
        int Said() { lock (_said) return _said.Count; }
        async Task Answered(int asked, int said) { await Until(() => Count() >= asked && Said() >= said && !Busy()); await Task.Delay(200); }

        await Ui(() => T("LolisChat.Plugin.MainPanel").GetMethod("Open", Any).Invoke(null, new[] { mod, "聊天" }));
        var panel = await Ui(() => Application.Current.Windows.OfType<Window>().Last(w => w.Title.StartsWith("LolisChat · ") && w.IsVisible));
        var view = await Ui(() => (FrameworkElement)Call(panel, "ViewOf", "聊天"));
        var typed = await Ui(() => (TextBox)GetField(view, "_input"));
        Task Send(string text) => Ui(() => { typed.Text = text; Call(view, "Send"); });
        async Task<List<string>> Shown(int last)
        {
            await Ui(() => Call(view, "Refresh"));
            return await Ui(() => ((System.Collections.IEnumerable)GetField(view, "_shown")).Cast<object>().Where(l => !(bool)GetField(l, "IsNote")).Select(l => ((bool)GetField(l, "IsUser") ? "他：" : "她：") + GetField(l, "Text")).TakeLast(last).ToList());
        }

        // 默认关：和以前一样，来一条马上问
        int asked = Count(), said = Said();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await Send("在吗"); await Until(() => Count() > asked); double took = clock.Elapsed.TotalSeconds;
        await Answered(asked + 1, said + 1);
        Ok(took < 1.5, "没打开「连发合并」：马上问，不等", $"{took:0.0} 秒");

        // 在设置页上打开
        await OpenPanel(mod);
        Border Card() => (Border)Climb(Inside(PageBody).OfType<TextBlock>().First(t => t.Text == "连发合并"));
        static FrameworkElement Climb(DependencyObject at) { while (at is not Border { ActualWidth: > 300 } && System.Windows.Media.VisualTreeHelper.GetParent(at) is { } up) at = up; return (FrameworkElement)at; }
        ToggleButton Main() => Inside(Card()).OfType<ToggleButton>().First();
        void Flip() { var t = Main(); t.IsChecked = t.IsChecked != true; t.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
        await Ui(() => { GoPage("陪伴"); _panel.UpdateLayout(); });
        await Task.Delay(300);
        Ok(await Ui(() => Main().IsChecked == false), "设置「陪伴」有一张「连发合并」，默认关着");
        await Snap(Card, "连发合并_关");
        await Ui(Flip); await Task.Delay(500);
        await Ui(() => _panel.UpdateLayout());
        await Snap(Card, "连发合并_开"); await Snap(() => (FrameworkElement)_panel.Content, "陪伴页");
        object cfg() => Get(Get(Get(mod, "Settings"), "Merge"), "Value");
        Ok((bool)Get(cfg(), "Enabled"), "点一下就打开");

        // 连发三条
        (asked, said) = (Count(), Said());
        await Send("我回来了"); await Task.Delay(400);
        Ok(Busy() && Count() == asked, "发出一条：先等一等，别处看着她在忙");
        await Send("今天好累"); await Task.Delay(400); await Send("想吃面");
        var during = await Shown(3);
        Ok(during.SequenceEqual(new[] { "他：我回来了", "他：今天好累", "他：想吃面" }), "等的时候聊天页上三条都在", string.Join("｜", during));
        await Answered(asked + 1, said + 1);
        Ok(Count() == asked + 1 && Asked(asked).EndsWith("］\n我回来了\n今天好累\n想吃面") && Said() == said + 1, "三条只问一次、只回一句", $"{Count() - asked} 次，{Said() - said} 句");
        var after = await Shown(4);
        Ok(after.Take(3).SequenceEqual(during) && after[3].StartsWith("她："), "回完以后聊天页上还是三条", string.Join("｜", after));

        // 她还在想，又来一条
        (asked, said) = (Count(), Said());
        List<string> middle = null;
        _onAsk = () => { Say("还要加个蛋"); middle = Shown(2).GetAwaiter().GetResult(); Thread.Sleep(600); };
        await Send("给我来一碗");
        await Answered(asked + 2, said + 1);
        Ok(Count() == asked + 2 && Asked(asked + 1).EndsWith("］\n给我来一碗\n还要加个蛋") && Said() == said + 1, "她还在想时又来一条：合起来重新问，只说一句", $"{Count() - asked} 次，{Said() - said} 句");
        Ok(middle?.SequenceEqual(new[] { "他：给我来一碗", "他：还要加个蛋" }) == true, "收回的当口聊天页不少一条、不多一条", string.Join("｜", middle ?? new List<string>()));
        after = await Shown(3);
        Ok(after[0] == "他：给我来一碗" && after[1] == "他：还要加个蛋" && after[2].StartsWith("她："), "收回的那次聊天记录里看不出来", string.Join("｜", after));
        string history = File.ReadAllText((string)T("LolisChat.Plugin.LolisChatPlugin").GetMethod("DataFile", Any).Invoke(null, new object[] { "history.json" }));
        Ok(JsonNode.Parse(history).AsArray().Count(m => ((string)m["Content"])?.Contains("给我来一碗") == true) == 1, "存盘的历史里也只有一条");

        // 头顶的输入框里接着打字
        var above = await Ui(() => (TextBox)Fields(box.GetType()).First(f => f.Name == "tbTalk").GetValue(box));
        (asked, said) = (Count(), Said());
        Say("我跟你说"); await Task.Delay(300);
        await Ui(() => above.Text = "其实"); await Task.Delay(3200);
        Ok(Count() == asked && Busy(), "他在头顶的输入框里接着打字：等他", $"{Count() - asked} 次");
        await Ui(() => above.Text = ""); Say("我有点想你");
        await Answered(asked + 1, said + 1);
        Ok(Count() == asked + 1 && Asked(asked).EndsWith("我跟你说\n我有点想你"), "打完发出来：和前一条一起问");
        (asked, said) = (Count(), Said());
        await Send("晚安"); await Task.Delay(300); await Ui(() => typed.Text = "还有"); await Task.Delay(3200);
        Ok(Count() == asked, "聊天页的输入框里打字也一样等", $"{Count() - asked} 次");
        await Ui(() => typed.Text = ""); await Answered(asked + 1, said + 1);
        Ok(Count() == asked + 1 && Said() == said + 1 && !Busy(), "删光了：不再等，照常回；回完不占着");

        // 又关掉
        (asked, said) = (Count(), Said());
        await Ui(() => { GoPage("陪伴"); _panel.UpdateLayout(); Flip(); }); await Task.Delay(500);
        clock.Restart(); await Send("好啦"); await Until(() => Count() > asked);
        Ok(!(bool)Get(cfg(), "Enabled") && clock.Elapsed.TotalSeconds < 1.5, "又关掉：马上问", $"{clock.Elapsed.TotalSeconds:0.0} 秒");
        await Answered(asked + 1, said + 1);
        await Ui(() => { _panel.Close(); panel.Close(); });
        lock (_said) Console.WriteLine($"  她一共说了 {_said.Count} 句，问了 {Count()} 次");
    }
}
