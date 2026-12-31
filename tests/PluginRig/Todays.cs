using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

/// <summary>聊天页顶上的「委托与心愿」：平时一个按钮，点开是今天的几件。由 panes.sh 带着跑。</summary>
internal static partial class Program
{
    private static async Task Todays(object mod, Func<Window> panel, Func<FrameworkElement> view)
    {
        void Ok(bool ok, string what, string got = null) { Console.WriteLine((ok ? "通过" : "不对") + "  " + what + (ok || got == null ? "" : "\n    实际：" + got)); if (!ok) _wrong++; }
        object quests = Get(mod, "Quests"), head = await Ui(() => GetField(view(), "_head")), card = await Ui(() => Get(head, "Today"));
        var timer = await Ui(() => (DispatcherTimer)GetField(view(), "_statusTimer"));
        Border Button() => (Border)Get(card, "Key");
        FrameworkElement Card() => (FrameworkElement)Get(card, "Card");
        bool Opened() => (bool)Get(card, "IsOpen");
        void Refresh() { Call(view(), "RefreshStatus"); panel().UpdateLayout(); if (Opened()) Card().UpdateLayout(); }
        void Give(string kind, double hour, double until, bool daily, int target)
        {
            object q = Activator.CreateInstance(T("LolisChat.Features.Bond.Quest"));
            Set(q, "Kind", Enum.Parse(T("LolisChat.Features.Bond.QuestKind"), kind)); Set(q, "Daily", daily); Set(q, "Target", target); Set(q, "Announced", true);
            Set(q, "IssuedAt", Fixed.Date.AddHours(hour)); Set(q, "Deadline", Fixed.Date.AddHours(until).AddSeconds(until == 24 ? -1 : 0));
            Call(quests, "Issue", q);
        }

        object Section(string name) => Get(Get(Get(mod, "Settings"), name), "Value");
        void Switch(bool on) { Set(Section("Quests"), "Enabled", on); Set(Section("Wishlist"), "Enabled", on); Refresh(); }
        await Ui(() => Switch(true));
        Ok(await Ui(() => Button().IsVisible && string.IsNullOrEmpty(((TextBlock)GetField(card, "_count")).Text)), "还没有委托：按钮上不带数", await Ui(() => Words(Button())));
        await Ui(() => { Give("Pat", 10.5, 24, true, 12); Give("Chat", 14.75, 15.25, false, 3); Give("Hold", -3, -2.5, false, 1); Refresh(); });
        string bar = await Ui(() => Words((DependencyObject)head));
        Ok(bar.Contains("委托与心愿") && await Ui(() => ((TextBlock)GetField(card, "_count")).Text) == "2" && !bar.Contains("摸摸头") && !bar.Contains("陪聊"), "两件能做：按钮上写 2，顶上那条不再写是哪几件", bar);
        await Ui(() => { panel().Activate(); Click(Button()); });
        string open = await Ui(() => { Card().UpdateLayout(); return Opened() ? Words(Card()) : "（没打开）"; });
        Ok(new[] { "摸摸头 ×12", "剩余 9 小时", "0/12", "陪聊 3 句", "剩余 15 分钟", "星糖 +10" }.All(open.Contains) && !open.Contains("抱起来"), "点开：今天的两件，进度、奖励、剩余时间都在，昨天的不在", open);
        string where = await Ui(() =>
        {
            var key = new Rect(Button().PointToScreen(new Point(0, 0)), Button().PointToScreen(new Point(Button().ActualWidth, Button().ActualHeight)));
            var sheet = new Rect(Card().PointToScreen(new Point(0, 0)), Card().PointToScreen(new Point(Card().ActualWidth, Card().ActualHeight)));
            return Math.Abs(sheet.Right - key.Right) < 3 && sheet.Top >= key.Bottom && sheet.Top - key.Bottom < 14 ? "" : $"按钮 {key}，卡片 {sheet}";
        });
        Ok(where == "", "卡片从按钮底下摊开，右边和按钮对齐", where);
        await Ui(() => { Call(quests, "Pat", Fixed); Refresh(); });
        Ok((await Ui(() => Words(Card()))).Contains("1/12"), "开着时摸一下：进度跟着走", await Ui(() => Words(Card())));
        await Ui(() => Call(view(), "Hidden"));
        Ok(!await Ui(Opened), "切到别的栏：跟着收起");
        await Ui(() => Switch(false));
        Ok(!await Ui(() => Button().IsVisible), "委托、心愿都关了：按钮也不摆");
        await Ui(() => Switch(true));

        // 样例：每一种都有一件（全是编的）
        if (Environment.GetEnvironmentVariable("LOLIS_RIG_SHOTS") is not { Length: > 0 }) return;
        await Ui(() =>
        {
            timer.Stop();
            object x = T("LolisChat.Plugin.PanelSample").GetMethod("Create", Any).Invoke(null, new object[] { Folder("委托样例") });
            Call(head, "Show", Activator.CreateInstance(T("LolisChat.Plugin.ChatFace"), 72.0, "有点开心", null, Get(x, "Quests"), Get(x, "Wish"), Get(x, "Status")), true);
            panel().Activate(); Call(card, "Open"); Card().UpdateLayout();
        });
        await Task.Delay(400);
        await Snap(() => (FrameworkElement)System.Windows.Media.VisualTreeHelper.GetParent(Card()), "委托与心愿_卡片");   // 连外边的影子一起
        await Snap(() => (FrameworkElement)panel().Content, "委托与心愿_聊天页");
        await Ui(() => { Call(card, "Hide"); timer.Start(); Refresh(); });
    }
}
