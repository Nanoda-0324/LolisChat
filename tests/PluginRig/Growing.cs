using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;

/// <summary>
/// 成长：事件簿里攒着的活，从他按发送走到请求里那一句；关掉以后和没这个功能一样；回忆册那张卡搭得出来。规矩本身在 CoreTest 里测。
///   PluginRig growth &lt;dll 文件夹&gt; &lt;工作文件夹&gt;       同一个工作文件夹再开一次 = 重启。
///   设 LOLIS_RIG_SHOTS=文件夹：顺手把样例（全是编的）存成 PNG
/// </summary>
internal static partial class Program
{
    private static string End(DateTime at, string name, string reason = "TimeFinish", double spend = 30) => new JsonObject
    {
        ["at"] = at.ToString("yyyy-MM-ddTHH:mm:ss"), ["kind"] = "life.end", ["text"] = "工作 · " + name,
        ["data"] = new JsonObject { ["name"] = name, ["spend"] = spend.ToString("0.0"), ["count"] = "1", ["reason"] = reason, ["type"] = "Work" },
    }.ToJsonString() + "\n";

    /// <summary>十月、十一月：写代码 90 回、烧烤 40 回、跳绳 6 回，研究 40 回；学书法到昨天为止 29 回。</summary>
    private static void SeedGrowth()
    {
        object layout = T("LolisChat.Plugin.LolisChatPlugin").GetField("Layout", Any).GetValue(null);
        string journal = Directory.CreateDirectory((string)Get(layout, "JournalDir")).FullName;
        var months = new Dictionary<string, StringBuilder>();
        void Add(DateTime at, string name, string reason = "TimeFinish", double spend = 30)
        {
            string m = at.ToString("yyyy-MM"); if (!months.TryGetValue(m, out var sb)) months[m] = sb = new StringBuilder();
            sb.Append(End(at, name, reason, spend));
        }
        var from = new DateTime(2026, 10, 5, 10, 0, 0);
        for (int i = 0; i < 90; i++) Add(from.AddDays(i / 3).AddHours(i % 3), i % 2 == 0 ? "写代码LV10" : "写代码LV20");
        for (int i = 0; i < 40; i++) { Add(from.AddDays(i / 2).AddHours(5 + i % 2), "烧烤"); Add(from.AddDays(i).AddHours(8), "研究"); }
        for (int i = 0; i < 6; i++) Add(from.AddDays(i).AddHours(9), "跳绳");
        for (int i = 0; i < 29; i++) Add(Fixed.AddDays(-1 - i / 2).AddMinutes(-i % 2 * 40), "学书法");
        for (int i = 0; i < 50; i++) Add(Fixed.AddDays(-1 - i / 2).AddMinutes(-i % 2 * 50), "摸鱼", "MenualStop", 2);   // 开了就关
        foreach (var (m, sb) in months) File.WriteAllText(Path.Combine(journal, m + ".jsonl"), sb.ToString());
    }

    private static string AllText(DependencyObject o)
    {
        var sb = new StringBuilder();
        void Walk(DependencyObject d)
        {
            if (d is TextBlock t) sb.Append(t.Inlines.Count > 0 ? string.Concat(t.Inlines.OfType<Run>().Select(r => r.Text)) : t.Text).Append('\n');
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Walk(VisualTreeHelper.GetChild(d, i));
        }
        Walk(o);
        return sb.ToString();
    }

    private static async Task Growing(object mod, bool again)
    {
        void Ok(bool ok, string what, string got = null) { Console.WriteLine((ok ? "通过" : "不对") + "  " + what + (ok || got == null ? "" : "\n    实际：" + got)); if (!ok) _wrong++; }
        object kernel = Get(mod, "Kernel"), settings = Get(mod, "Settings"), cfg = Get(Get(settings, "Growth"), "Value");
        string file = (string)Call(Get(kernel, "Layout"), "State", "growth.json"), journal = (string)Get(Get(kernel, "Layout"), "JournalDir");
        Task<string> Command(string line) => (Task<string>)Call(Get(kernel, "Console"), "RunAsync", line);
        void On(bool on) => cfg.GetType().GetProperty("Enabled").SetValue(cfg, on);
        async Task<string> Ask(string text)
        {
            int before = Count();
            Call(Get(mod, "TalkBox"), "Responded", text);
            await Until(() => Count() > before && !(bool)Get(Get(mod, "Agent"), "Busy"));
            lock (Bodies) return (string)JsonNode.Parse(Bodies[before])["messages"].AsArray().Last(m => (string)m["role"] == "user")["content"];
        }
        async Task<string> Album()
        {
            return await await Ui(async () =>
            {
                var view = (FrameworkElement)Activator.CreateInstance(T("LolisChat.Plugin.AlbumView"), Any, null, new object[] { mod, null, null }, null);
                var w = new Window { Content = view, Width = 900, Height = 900, Left = -4000, Top = -4000, ShowInTaskbar = false, ShowActivated = false };
                w.Show(); Call(view, "Shown"); w.UpdateLayout(); await Task.Delay(50);
                string all = AllText((DependencyObject)view); w.Close(); return all;
            });
        }

        if (again)
        {
            _skew = TimeSpan.FromHours(2);
            await Command("成长");
            Ok(!(await Ask("又开了。")).Contains("你最近把"), "重启以后：练熟了那句不说第二遍");
            Ok(!(await Ask("你烧烤呢")).Contains("这事你常做"), "…一天一次也还记着");
            Ok((await Command("成长 你最拿手什么")).Contains("你做熟了的事：") && !(await Command("成长 你最拿手什么")).Contains("写代码"), "…不让提的还是不提", await Command("成长 你最拿手什么"));
            await Diaries(mod, Ask, Command, Ok);
        }
        else
        {
            Ok((await Ask("你写代码累不累")) is var early && !early.Contains("常做"), "还没数过事件簿：什么都不提", early);
            string list = await Command("成长");
            Ok(list.Contains("写代码：拿手（90 回，30 天") && list.Contains("烧烤：熟手（40 回，20 天") && list.Contains("学书法：会一点（29 回") && list.Contains("跳绳：会一点") && !list.Contains("研究") && !list.Contains("摸鱼"),
                "从事件簿里数出来：LV10、LV20 合成一样；研究按作品算；开了就关的不算", list);
            Ok(!(await Ask("我今天写代码写了一天")).Contains("常做"), "他说的是自己：不给");
            string line = Get(mod, "State") is var state ? (string)Call(state, "Line", true, false, true) : null;
            Ok(!line.Contains("写代码"), "她自己开口的那种请求里没有", line);
            string said = await Ask("你写代码累不累"), next = await Ask("那你烧烤呢");
            Ok(said.Contains("「写代码」这事你常做，很拿手（想提就提）") && !said.Contains("90"), "说到她常做的：给一句，不带数", said);
            Ok(!next.Contains("这事你常做"), "…当天不再给第二句", next);
            string best = await Ask("你最拿手什么");
            Ok(best.Contains("你做熟了的事：写代码、烧烤"), "问她拿手什么：答得上来", best);

            // 做满第 30 回
            object info = new WorkTimer.FinishWorkInfo(new GraphHelper.Work { Name = "学书法", Type = GraphHelper.Work.WorkType.Study, Time = 30 }, 1, WorkTimer.FinishWorkInfo.StopReason.TimeFinish);
            object log = ((System.Collections.IEnumerable)GetField(mod, "_started")).Cast<object>().First(m => m.GetType().Name == "WorkLogModule");
            Call(log, "OnWorkEnd", info);
            string last = File.ReadAllLines(Path.Combine(journal, "2026-12.jsonl")).Last(l => l.Contains("life.end"));
            Ok(last.Contains("\"inner\":\"学书法\""), "收工的记录里带内部名", last);
            using (new FileStream(Path.Combine(journal, "2026-10.jsonl"), FileMode.Open, FileAccess.Read, FileShare.None))
                Ok((await Command("成长")).Contains("写代码：拿手") && !(await Ask("在吗")).Contains("你最近把"), "十月的事件簿读不到：手上的先留着，不下结论");
            list = await Command("成长");
            Ok(list.Contains("学书法：熟手（30 回"), "…读得到了再数", list);
            string up = await Ask("晚上好"), after = await Ask("吃了吗");
            Ok(up.Contains("你最近把「学书法」练熟了") && !after.Contains("你最近把"), "刚练熟：提一次", up + "\n" + after);

            // 回忆册
            string album = await Album();
            Ok(album.Contains("成长") && album.Contains("做熟练的事") && album.Contains("拿手") && album.Contains("学书法练到「熟手」") && !album.Contains("全部 "), "回忆册：成长那张卡搭得出来，只多一两条就不折", album);
            ((Action<string, bool>)Get(mod, "HidePractice"))("写代码", true);
            string hid = await Ask("你最拿手什么");
            Ok(hid.Contains("你做熟了的事：") && !hid.Contains("做熟了的事：写代码") && (await Album()).Contains("她不提的："), "点了「别提」：以后不提，回忆册里列着能放回去", hid);

            await Knowing(mod, Ask, Command, Album, Ok);

            On(false);
            string off = await Ask("你最拿手什么"), offAlbum = await Album();
            Ok(!off.Contains("做熟了") && !offAlbum.Contains("做熟练的事") && Get(mod, "Growth") is Delegate g && g.DynamicInvoke() == null, "设置里关掉：什么都不给，回忆册里也没有", off + "\n" + offAlbum);
            On(true);
            Ok((await Ask("你最拿手什么")).Contains("你做熟了的事"), "再打开：又有了");

            if (Environment.GetEnvironmentVariable("LOLIS_RIG_SHOTS") is string shots && shots.Length > 0)
                await await Ui(() => (Task)T("LolisChat.Plugin.MainPanel").GetMethod("RenderSamples", Any).Invoke(null, new object[] { mod, Path.GetFullPath(shots) }));
        }
        string text = ReadShared((string)T("LolisChat.Plugin.LolisChatPlugin").GetMethod("DataFile", Any).Invoke(null, new object[] { "log.txt" }));
        Ok(File.Exists(file) && !text.Contains("成长出错") && !text.Contains("成长：读事件簿出错"), "日志里没有报错");
        Console.WriteLine(_wrong == 0 ? "全部通过" : $"有 {_wrong} 条不对");
        if (_wrong > 0) throw new InvalidOperationException("成长有不对的");
    }
}
