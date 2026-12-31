using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using HarmonyLib;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;

/// <summary>
/// 第一次用的人照着「从零到第一句话」（docs/从零到第一句话.md）走一遍：空的数据目录，引导自己打开，挑服务商、填密钥、测一下、存下，
/// 走完五步，看她打的招呼是不是真的出现在气泡里，再跟她说一句。教程改了步骤，这里跟着改。
///   PluginRig first &lt;dll 文件夹&gt; &lt;工作文件夹&gt;        设 LOLIS_RIG_SHOTS=文件夹：顺手把引导五步存成 PNG（给教程配图，全是默认值，没有他的东西）
/// </summary>
internal static partial class Program
{
    private const string Vendor = "智谱";

    /// <summary>空的数据目录：只把出网、存画的地方拨到台架里，模型什么都没配。</summary>
    private static void SeedNothing(int port)
    {
        object layout = T("LolisChat.Plugin.LolisChatPlugin").GetField("Layout", Any).GetValue(null);
        Call(layout, "InitFresh", Fixed);
        Call(layout, "ForgetVersion");
        var settings = new JsonObject
        {
            ["network"] = new JsonObject { ["mode"] = "custom", ["address"] = $"http://127.0.0.1:{port}" },
            ["paint"] = new JsonObject { ["outputDir"] = Folder("画") },
            ["research"] = new JsonObject { ["outputDir"] = Folder("笔记") },
            ["senses"] = new JsonObject { ["music"] = false, ["machine"] = false },
        };
        Hushed(settings);
        string file = (string)Get(layout, "SettingsFile");
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        File.WriteAllText(file, settings.ToJsonString());
        // 引导是她自己打开的，会居中、抢焦点：台架里开的窗口一律放到屏幕外面
        var h = new Harmony("lolischat.rig.offscreen");
        h.Patch(typeof(System.Windows.Window).GetMethod("Show"), new HarmonyMethod(typeof(Program).GetMethod(nameof(Offscreen), Any)));
        h.Patch(typeof(System.Windows.Window).GetMethod("Activate"), new HarmonyMethod(typeof(Program).GetMethod(nameof(Skip), Any)));
        _port = port;
    }

    private static int _port;

    /// <summary>VPet 自己的控件样式：引导的配图要和真的一样（没有它，密钥框是看不见的）。</summary>
    private static void Dress(ResourceDictionary into)
    {
        foreach (string x in new[] { "VPet-Simulator.Core;component/display/basestyle.xaml", "VPet-Simulator.Core;component/display/theme.xaml", "VPet-Simulator.Windows.Interface;component/resourcestyle.xaml" })
            into.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/" + x) });
    }

    private static void Offscreen(Window __instance)
    {
        __instance.WindowStartupLocation = WindowStartupLocation.Manual;
        __instance.Left = __instance.Top = -6000;
        __instance.ShowActivated = __instance.ShowInTaskbar = false;
    }

    /// <summary>别的聊天 mod。</summary>
    private sealed class OtherTalk : ITalkAPI
    {
        public UIElement This { get; } = new Grid();
        public string APIName => "虚构的聊天";
        public void Setting() { }
    }

    private static async Task First(object mod)
    {
        int wrong = 0;
        void Ok(bool ok, string what, string got = null) { Console.WriteLine((ok ? "通过" : "不对") + "  " + what + (ok || got == null ? "" : "\n    实际：" + got)); if (!ok) wrong++; }
        var wizard = T("LolisChat.Plugin.WelcomeWindow");
        Window Guide() => (Window)wizard.GetField("_open", Any).GetValue(null);
        string shots = Environment.GetEnvironmentVariable("LOLIS_RIG_SHOTS");
        async Task Shot(string name)
        {
            if (string.IsNullOrEmpty(shots)) return;
            await Task.Delay(700);
            await Ui(() => T("LolisChat.Plugin.UiPreview").GetMethods(Any).First(m => m.Name == "Save" && m.GetParameters()[0].ParameterType == typeof(Window)).Invoke(null, new object[] { Guide(), Path.Combine(shots, name + ".png") }));
        }
        string Page() => Words(Guide());
        int Step() => (int)GetField(Guide(), "_step");
        Task Next() => Ui(() => Press("下一步", Guide()));

        Ok(await Soon(() => Guide() is { IsVisible: true }, 20), "第一次打开、还没接模型：引导自己开");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Ok(await Ui(() => Step() == 0 && Page().Contains("认识")), "从「认识她」开始");
        await Shot("guide-1");
        await Next();

        // ---- 先不接模型，一路点到底 ----
        Ok(await Ui(() => Page().Contains("不接模型也能用")), "接上模型那页写着不接模型也能用", await Ui(Page));
        for (int i = 0; i < 3; i++) await Next();
        Ok(await Ui(() => Step() == 4 && Page().Contains("还没有接入模型，先这样使用也可以")), "没接模型也走得到最后一页", await Ui(Page));
        await Shot("guide-5-no-model");
        await Ui(() => Press("开始吧", Guide()));
        Ok(await Soon(() => Guide() == null, 5) && File.Exists(Path.Combine(_root, "data", "state", "welcome.json")), "点「开始吧」就走完了，不报错、不再自己弹出来");
        await Ui(() => wizard.GetMethod("Open", Any).Invoke(null, new object[] { mod, 1 }));

        // ---- 接上模型 ----
        ComboBox Presets() => Inside(Guide()).OfType<ComboBox>().First(c => c.Items.OfType<ComboBoxItem>().Any(i => (i.Content as string)?.StartsWith(Vendor) == true));
        void Pick() { var box = Presets(); box.SelectedIndex = box.Items.Count - 1; box.SelectedItem = box.Items.OfType<ComboBoxItem>().First(i => (i.Content as string)?.StartsWith(Vendor) == true); }
        ComboBox Model() => Inside(Guide()).OfType<ComboBox>().First(c => c.IsEditable);
        await Ui(Pick);
        Ok(await Soon(() => Page().Contains("已预填 glm-4.7-flash") && Inside(Guide()).OfType<Button>().Any(b => b.Content as string == "获取密钥" && b.IsVisible)), $"挑「{Vendor}」：写着怎么收费，有「获取密钥」");
        Ok(await Ui(() => Model().Text) == "glm-4.7-flash", "模型名已经填好", await Ui(() => Model().Text));
        Ok(await Ui(() => (Presets().SelectedItem as ComboBoxItem)?.Content as string is string on && on.StartsWith(Vendor)), $"下拉里显示的就是「{Vendor}」");
        TextBlock Label(string text) => Inside(Guide()).OfType<TextBlock>().First(t => t.Text == text);
        Ok(await Ui(() => Label("API 密钥").IsVisible && Label("模型").IsVisible && !new[] { "档案", "接口地址", "名称", "价格/百万token", "闲时折扣" }.Any(x => Label(x).IsVisible)), "只摆着服务商、密钥、模型，别的收在「更多」里");
        Ok(await Ui(() => Inside(Guide()).OfType<Button>().Any(b => (b.Content as string)?.StartsWith("最近的免费 API（") == true && b.IsVisible) && Page().Contains("仅当日验证有效，模型 ")), "下面摆着最近的免费 API，注明仅当日验证有效、哪个模型");
        await Shot("guide-2");
        // 真的地址台架不许出网：换成本机的假接口再挑一次，后面的就和真的一样
        var preset = ((System.Collections.IEnumerable)T("LolisChat.Core.ModelPresets").GetProperty("All", Any)?.GetValue(null) ?? (System.Collections.IEnumerable)T("LolisChat.Core.ModelPresets").GetField("All", Any).GetValue(null)).Cast<object>().First(p => (string)Get(p, "Name") == Vendor);
        preset.GetType().GetProperty("BaseUrl").SetValue(preset, $"http://127.0.0.1:{_port}/api/paas/v4");
        _models = new[] { "glm-4.7", "glm-4.7-flash", "glm-5" };
        await Ui(Pick);
        await Ui(() => Inside(Guide()).OfType<PasswordBox>().First().Password = "test-only");
        Ok(await Soon(() => Page().Contains("3 个模型"), 10) && await Ui(() => Model().Text) == "glm-4.7-flash", "填好密钥：自己抓模型列表，预填的那个没被换掉", await Ui(Page));
        await Ui(() => Press("保存并使用", Guide()));
        Ok(await Soon(() => Page().Contains("已保存并启用") && Page().Contains("测试通过："), 10), "只点「保存并使用」：存下，自己接着试一句，通了", await Ui(Page));
        await Ui(() => Press("连通测试", Guide()));
        Ok(await Soon(() => !Page().Contains("已保存") && Page().Contains("测试通过："), 10), "想再测就点「连通测试」", await Ui(Page));
        int asked; lock (Bodies) asked = Bodies.Count;
        await Ui(() => Press("保存并使用", Guide()));
        Ok(await Soon(() => Page().Contains("✓ 当前使用"), 3), "存下，她就用这份，上面那行自己跟着变", await Ui(Page));
        await Task.Delay(1200);
        Ok(await Ui(() => Page().Contains("已保存并启用")), "「已保存」留得住，没被随后抓到的模型列表冲掉", await Ui(Page));
        lock (Bodies) Ok(Bodies.Count == asked, "刚测通过的再存一次：不重复试，不多花");
        await Next();

        // 原版的选项对话（或者关着）也行；别的聊天 mod 摆着时她不出声；换成我们的认得出来
        var seen = await Ui(() => _main.ToolBar.MainGrid.Children);
        var other = await Ui(() => new OtherTalk());
        bool InCharge() => (bool)Get(Get(Get(Get(mod, "Kernel"), "World"), "Current"), "InCharge");
        Ok(await Ui(() => Step() == 2 && Page().Contains("当前是 VPet 原版的对话")), "在哪跟她聊：认得出是原版对话，说就这样也行", await Ui(Page));
        Ok(await Soon(InCharge, 8), "用着原版对话：她的日子照过");
        await Shot("guide-3-original");
        await Ui(() => { ((MainPlugin)mod).MW.TalkAPI.Add(other); seen.Add(other.This); Press("再看一眼", Guide()); });
        Ok(await Ui(() => Page().Contains("其他聊天模组接管")), "换成别的聊天 mod：说得出是谁在管", await Ui(Page));
        Ok(await Soon(() => !InCharge(), 8), "…她先不出声");
        await Ui(() => { seen.Remove(other.This); seen.Add((UIElement)Get(mod, "TalkBox")); Press("再看一眼", Guide()); });
        Ok(await Ui(() => Page().Contains("现在是 LolisChat 的输入框")), "换成 LolisChat 的输入框", await Ui(Page));
        Ok(await Soon(InCharge, 8), "…她接着过日子");
        await Shot("guide-3");
        await Next();
        Ok(await Ui(() => Step()) == 3, "她自己的生活");
        await Shot("guide-4");
        await Next();
        Ok(await Ui(() => Step()) == 4, "去哪找她");
        await Shot("guide-5");
        await Ui(() => Press("看快速上手", Guide()));
        var panel = T("LolisChat.Plugin.MainPanel");
        Window Panel() => (Window)panel.GetField("_open", Any).GetValue(null);
        Ok(await Soon(() => Panel() != null && Words(Panel()).Contains("快速上手") && Words(Panel()).Contains("两种对话模式"), 8), "「看快速上手」：打开设置「关于 LolisChat」，摆着玩法", await Ui(() => Panel() == null ? "没开" : Words(Panel())));
        await Ui(() => Panel().Close());

        // ---- 第一句话 ----
        const string hello = "好呀，听你的。";   // 假接口对不带工具的请求固定这么回（Program.Reply）
        string Bubble() => _main.MsgBar is MessageBar { IsVisible: true } b ? b.TText.Text : "";
        await Ui(() => Press("开始吧", Guide()));
        Ok(await Soon(() => Bubble() == hello, 40), "她打的招呼真的出现在气泡里，说完整了", await Ui(Bubble));
        Console.WriteLine($"      从引导打开到招呼说完 {clock.Elapsed.TotalSeconds:0} 秒（不算注册、拿密钥）");
        Ok(await Ui(() => Guide() == null), "引导收起来了");
        _script.Enqueue("嗯，我在听。");
        await SayAs(mod, "你好");
        Ok(await Soon(() => Bubble().StartsWith("嗯，我在听"), 20), "跟她说「你好」，她回话", await Ui(Bubble));

        // ---- 原版的选项对话里挑一句 ----
        int talked = 0;
        var events = Get(mod, "Events");
        events.GetType().GetEvent("UserSpoke").AddEventHandler(events, (Action<string>)(t => { if (t == "") talked++; }));
        await Ui(() => ((MainPlugin)mod).MW.ActivityLogs.Add(new ActivityLog("hostsay", "虚构：今天过得怎么样")));
        var notes = ((System.Collections.IEnumerable)Call(Get(Get(mod, "Kernel"), "Journal"), "Recent", 500, new[] { "note.sys", "note.you", "note.her" })).Cast<object>().Select(e => (string)Get(e, "Kind") + " " + Get(e, "Text")).ToList();
        Ok(talked == 1 && notes.Contains("note.you 虚构：今天过得怎么样"), "在原版对话里挑一句：算理她了，记成他说的话", talked + " 次；" + string.Join("｜", notes));
        Ok(!notes.Any(n => n.Contains("旧记录")), "…读存档放回来的旧记录不算");
        List<string> Said() => ((System.Collections.IEnumerable)Call(Get(Get(mod, "Kernel"), "Journal"), "Recent", 500, new[] { "note.sys", "note.you", "note.her" })).Cast<object>().Select(e => (string)Get(e, "Kind") + " " + Get(e, "Text")).ToList();
        await Ui(() => _main.SayRnd("虚构：还不错喵", true));
        Ok(await Soon(() => Said().Contains("note.her 虚构：还不错喵"), 10), "…VPet 接着替她说的那句：记成她回的话", string.Join("｜", Said()));
        await Task.Delay(1500);
        await Ui(() => _main.SayRnd("虚构：升级了", true));
        Ok(await Soon(() => Said().Contains("note.sys VPet · 虚构：升级了"), 10), "…再后面 VPet 自己冒的：照旧是小字", string.Join("｜", Said()));
        if (!string.IsNullOrEmpty(shots))   // 刚装好的设置页
            await await Ui(() => (Task)T("LolisChat.Plugin.MainPanel").GetMethod("RenderAll", Any).Invoke(null, new object[] { mod, Path.GetFullPath(shots), false, true }));
        string log = ReadShared(Path.Combine(_root, "data", "logs", "log.txt"));
        Ok(!log.Contains("引导：招呼没打成") && !log.Contains("气泡显示失败"), "日志里没有报错");
        Console.WriteLine(wrong == 0 ? "全部通过" : $"有 {wrong} 条不对");
        if (wrong > 0) throw new InvalidOperationException("第一次用走不通");
    }
}
