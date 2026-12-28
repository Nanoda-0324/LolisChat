using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using HarmonyLib;

/// <summary>
/// 右下角的卡片和全屏：真的开卡片窗口（放在屏幕外面），看进全屏藏得快不快、焦点晃一下会不会闪出来。
/// 每 20 毫秒看一眼窗口，中间闪过一下也算。什么时候算退出全屏的细节在 CoreTest 里测。
///   PluginRig cards &lt;dll 文件夹&gt; &lt;工作文件夹&gt;
/// </summary>
internal static partial class Program
{
    /// <summary>屏幕外面也算一块屏：卡片不会弹到他真的屏幕上。</summary>
    private static void HookCards() => new Harmony("lolischat.rig.cards").Patch(T("LolisChat.Plugin.PetPlace").GetMethod("WorkArea", Any), new HarmonyMethod(typeof(Program).GetMethod(nameof(OnRoom), Any)));

    private static async Task Cards(object mod)
    {
        int bad = 0;
        void Ok(bool ok, string what, string got = null) { Console.WriteLine((ok ? "通过" : "不对") + "  " + what + (ok || got == null ? "" : "\n    实际：" + got)); if (!ok) bad++; }
        Type cards = T("LolisChat.Plugin.CornerCards"), one = T("LolisChat.Plugin.CornerCard");
        bool Seen() => cards.GetField("_window", Any).GetValue(null) is Window { IsVisible: true };
        Task Show(string key, bool direct = false, Action<string> reply = null) => Ui(() =>
        {
            object card = Activator.CreateInstance(one, true);
            one.GetField("Key").SetValue(card, key);
            one.GetField("Head").SetValue(card, "虚构的一张");
            one.GetField("Direct").SetValue(card, direct);
            one.GetField("Reply").SetValue(card, reply);
            one.GetField("Body").SetValue(card, (Func<FrameworkElement>)(() => new System.Windows.Controls.TextBlock { Text = "虚构" }));
            cards.GetMethod("Show", Any).Invoke(null, new[] { card });
        });
        Task Close(string key) => Ui(() => cards.GetMethod("Close", Any).Invoke(null, new object[] { key }));
        // 盯一段时间：第一次露面、第一次藏起来各在第几秒；没有过是 null
        async Task<(double? shown, double? hidden)> Watch(double seconds)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            double? shown = null, hidden = null;
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                bool seen = await Ui(Seen);
                if (seen) shown ??= clock.Elapsed.TotalSeconds; else hidden ??= clock.Elapsed.TotalSeconds;
                await Task.Delay(20);
            }
            return (shown, hidden);
        }

        // 回话打了一半，卡片重画了（后面又排了一张、换了贴纸样式、同一种的又来一句）：字还在
        string said = null;
        System.Windows.Controls.TextBox Box() => Inside((Window)cards.GetField("_window", Any).GetValue(null)).OfType<System.Windows.Controls.TextBox>().Single();
        await Show("丙", reply: x => said = x);
        await Ui(() => Box().Text = "写了一半");
        var first = await Ui(Box);
        await Show("丁"); var second = await Ui(Box); string kept = await Ui(() => second.Text);
        await Show("丙", reply: x => said = x); var third = await Ui(Box);
        Ok(first != second && second != third && kept == "写了一半" && await Ui(() => third.Text) == "写了一半", "回话打了一半时卡片重画：字还在", kept);
        await Ui(() => third.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(third), 0, System.Windows.Input.Key.Enter) { RoutedEvent = UIElement.KeyDownEvent }));
        Ok(said == "写了一半", "回车：发出去", said);
        await Close("丁");

        await Show("甲");
        var w = await Watch(1.5);
        Ok(w.shown < 1, "不在全屏：来了就弹", $"{w.shown:0.0} 秒才弹");
        _full = true;
        w = await Watch(1.5);
        Ok(w.hidden < 1.0, "进全屏：马上藏", $"{w.hidden:0.0} 秒才藏");
        _full = false;
        w = await Watch(1.5);
        _full = true;
        var after = await Watch(2);
        Ok(w.shown == null && after.shown == null, "切出去一秒半又回来：一下都没露", $"{w.shown:0.0} / {after.shown:0.0}");
        foreach (string front in new[] { "Unclear", "Ours" })
        {
            _frontIs = front;
            w = await Watch(4);
            Ok(w.shown == null, front == "Ours" ? "他在全屏上点了她：照旧藏着" : "焦点正在换手：照旧藏着", $"{w.shown:0.0}");
        }
        _frontIs = null;
        w = await Watch(0.5);
        _full = false;
        w = await Watch(5);
        Ok(w.shown is > 2 and < 4.5, "真的退出了全屏：三秒后露出来，还是那张", $"{w.shown:0.0}");
        await Close("甲");

        _full = true;
        await Task.Delay(1500);
        await Show("乙");
        w = await Watch(4);
        Ok(w.shown == null, "全屏时来的：一直没露面", $"第 {w.shown:0.0} 秒露了");
        await Show("点的", direct: true);
        Ok((await Watch(1)).shown == null, "全屏时来的急件（到点提醒的卡片）：也不露");
        _frontIs = "Ours";
        Ok((await Watch(1)).shown != null, "他在她的聊天框里打「/截图」：马上弹");
        await Close("点的");
        Ok((await Watch(1)).shown is null or < 0.3 && !await Ui(Seen), "收起它：后面那张照旧等着");
        _frontIs = null; _full = false;
        Ok((await Watch(4.5)).shown is > 1 and < 4.5, "退出全屏：攒着的那张露出来");
        await Close("乙");
        Ok(!await Ui(Seen), "收起：没了");
        // 直接关窗口（如 Alt+F4）不会点卡片自己的叉。队首必须让出位置，收尾只做一次。
        int closed = 0;
        await Show("外部关闭", reply: _ => { });
        await Show("下一张");
        await Ui(() =>
        {
            var current = cards.GetField("_current", Any).GetValue(null);
            one.GetField("Closed").SetValue(current, (Action)(() => closed++));
            ((Window)cards.GetField("_window", Any).GetValue(null)).Close();
        });
        bool advanced = (await Watch(1)).shown != null && await Ui(() => (bool)cards.GetMethod("IsShowing", Any).Invoke(null, new object[] { "下一张" }));
        Ok(advanced && closed == 1, "直接关窗口：只收尾一次，队列继续弹下一张", $"收尾 {closed} 次，下一张 {advanced}");
        await Close("下一张");
        await Show("后来提醒", direct: true);
        Ok(await Ui(Seen), "直接关窗口后新来的提醒仍能弹出");
        await Close("后来提醒");

        string log = string.Join("\n", ReadShared(Path.Combine(_root, "data", "logs", "log.txt")).Split('\n').Where(l => l.Contains("角落卡片：")));
        Ok(log.Length == 0, "日志里没有报错", log);
        Console.WriteLine(bad == 0 ? "全部通过" : $"有 {bad} 条不对");
        if (bad > 0) throw new InvalidOperationException("角落卡片有不对的");
    }

    private static string ReadShared(string file)
    {
        using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return new StreamReader(f).ReadToEnd();
    }
}
