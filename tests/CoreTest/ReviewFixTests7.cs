using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Companion;
using LolisChat.Features.Dialogue;
using LolisChat.Kernel;
using LolisChat.Kernel.Settings;

/// <summary>12-23 第二次复审（Astra，大项三和上一批修复）挑出来的。气泡真的画没画出来在 PluginRig pose 里看。</summary>
internal static partial class Program
{
    private static async Task ReviewFix7Tests()
    {
        await FixShownHistory();
        FixReminderNote();
        FixGitOptions();
        FixProjectWords();
        FixDraftSource();
        await FixNeverSent();
        FixSlashOff();
        FixClosedEditor();
    }

    private static async Task FixShownHistory()
    {
        Console.WriteLine("[复审7·历史] 气泡已经画出来的话，一定接在他下一句前面");
        var e = new Env();
        var turns = new List<TurnInfo>();
        e.Events.TurnCompleted += t => { lock (turns) turns.Add(t); };
        var hold = new TaskCompletionSource();
        e.Api.Script.Enqueue(FakeApi.Text("第一轮"));
        e.Api.Script.Enqueue(FakeApi.Text("第二轮"));
        await e.Agent.RunTurnAsync("先聊一句", null, CancellationToken.None);
        // 气泡一画出来他就回话：两件事紧挨着
        for (int i = 0; i < 20; i++)
        {
            e.Api.Script.Enqueue(FakeApi.Text("接着聊" + i));
            e.Agent.AppendShown("［系统·陪写］", "［实况］", "歇会儿眼睛" + i, "monologue", "自若");
            await e.Agent.RunTurnAsync("好的" + i, null, CancellationToken.None, wait: true);
        }
        await e.Agent.IdleAsync();
        var all = e.History.Messages.Select(m => m.Content).ToList();
        bool order = Enumerable.Range(0, 20).All(i => all.IndexOf("歇会儿眼睛" + i) is int at && at > 0 && all[at - 1].Contains("［系统·陪写］") && all[at + 1].Contains("好的" + i));
        Check(order, "他马上回话：她那句排在他的话前面，二十次都没漏");
        Check(e.Api.Requests.Last()["messages"].ToJsonString().Contains("歇会儿眼睛19") || LastRequestHas(e, "歇会儿眼睛19"), "…那一轮的请求里也有她刚说的");
        for (int i = 0; i < 100 && Count(turns) < 41; i++) await Task.Delay(10);
        Check(turns.Count(t => t.Tag == "monologue" && !t.Failed) == 20, "每句照常发一次「说完了」");

        static bool LastRequestHas(Env e, string word) => e.Api.Requests.Last()["messages"].AsArray().Any(m => ((string)m["content"])?.Contains(word) == true);
        static int Count(List<TurnInfo> list) { lock (list) return list.Count; }
    }

    private static void FixReminderNote()
    {
        Console.WriteLine("[复审7·提醒] 备注等气泡画出来才进历史；播起手时关了小助手，只说原文、不进");
        NudgeCall Call(DateTime due) => new NudgeCall { Key = "timer:3", Source = "提醒", Tag = "timer", At = due, Text = "到点了", HistoryStub = "［备注］" };
        using (var rig = new NudgeRig { Drawing = NudgeRig.Draw.Hold })
        {
            rig.Desk.Due(Call(NudgeRig.T0.AddSeconds(5)));
            while (rig.Held.Count == 0) rig.Run(1);
            Check(rig.Stubs.Count == 0, "交给 VPet 了、气泡还没画：历史里还没有");
            var (text, receipt) = rig.Held[0];
            Check(receipt.Before(last: false), "起手前问一次：照说");
            rig.TurnOff();
            Check(receipt.Before(last: true) && !receipt.After(true) && text == "到点了", "起手播到一半关了小助手：原文照响一次，备注不进历史");
            rig.Run(40);
            Check(rig.Bubbles.Count == 0 && rig.Cards.Count == 0, "…不再响第二次，也没有多余的卡片");
        }
        using (var rig = new NudgeRig { Drawing = NudgeRig.Draw.Hold })
        {
            rig.Desk.Due(Call(NudgeRig.T0.AddSeconds(5)));
            while (rig.Held.Count == 0) rig.Run(1);
            var receipt = rig.Held[0].receipt;
            Check(receipt.Before(last: false) && receipt.Before(last: true) && receipt.After(true) && rig.Stubs.Single() == "［备注］", "一直开着：画出来了，备注进历史一次");
        }
        using (var rig = new NudgeRig { Drawing = NudgeRig.Draw.Fail })
        {
            rig.Desk.Due(Call(NudgeRig.T0.AddSeconds(5)));
            rig.Run(20);
            Check(rig.Stubs.Count == 0 && rig.Cards.Count > 0, "气泡没画成：历史里没有，改用卡片");
        }
    }

    private static void FixGitOptions()
    {
        Console.WriteLine("[复审7·危险命令] 选项后面跟的值不是选项");
        foreach (string bad in new[] { "git clean -fd -enotes", "git clean -fd -e notes", "git clean -fd -e -n", "git clean -fde n", "git clean -fd --exclude=--dry-run", "git clean -fd --exclude --dry-run", "git push -f -o nothing", "git push -onothing -f" })
            Check(CommandCheck.Look(bad, CommandShell.Cmd).Kind == CommandKind.Danger, "要问：" + bad);
        foreach (string fine in new[] { "git clean -n", "git clean -fdn", "git clean -fd --dry-run", "git clean -fdn -enotes", "git push -n -f", "git checkout -bfix main", "git switch -cfeature" })
            Check(CommandCheck.Look(fine, CommandShell.Cmd).Kind == CommandKind.Plain, "不用问：" + fine);
    }

    private static void FixProjectWords()
    {
        Console.WriteLine("[复审7·打开项目] 说出来的只有固定的几句，没有路径");
        string here = Path.GetTempPath();
        var p = new WorkProject { Name = "甲", Dir = here, History = "a" };
        var hands = new FakeHands { How = new OpenedFolder(false, false, "Windows 没让它启动") };
        var r = ProjectOpening.Run(p, "默认", hands);
        Check(!r.Done && !r.Text.Contains(here) && r.Text.Contains("Windows 没让它启动"), "编辑器、文件夹都没打开：" + r.Text);
        hands = new FakeHands { Busy = "工作台的输入框里有没发的字，发掉或者删掉再切" };
        r = ProjectOpening.Run(p, "默认", hands);
        Check(!r.Done && r.Text == "没有切到「甲」：工作台的输入框里有没发的字，发掉或者删掉再切" && hands.Did == "切甲", "有草稿：没切，也没开编辑器");
    }

    private static void FixDraftSource()
    {
        Console.WriteLine("[复审7·逐项确认] 切了项目以后，撤销自己打的字不算她带来的");
        var c = new WorkConsent();
        c.Bring("整理一下下载文件夹"); c.Typed("整理一下下载文件夹");
        c.Typed("整理一下下载文件夹，别删东西");
        c.Typed("");
        Check(!c.FromChat, "全删掉：不算了");
        c.Typed("整理一下下载文件夹，别删东西", undo: true);
        Check(c.FromChat, "撤销回来（改过几个字的那份）：还是她带来的");
        c.Typed(""); c.End();
        c.Typed("看看日志"); c.Typed("看看"); c.Typed("看看日志", undo: true);
        Check(!c.FromChat, "删光、切了项目，自己打字再撤销：不问");
        c.Typed("整理一下下载文件夹");
        Check(!c.FromChat, "…自己写了一样的几个字：不问");
        c.Typed(""); c.Typed("整理一下下载文件夹，别删东西", undo: true);
        Check(c.FromChat, "…一路撤销回到她带来的那份：还是要问");
    }

    private static async Task FixNeverSent()
    {
        Console.WriteLine("[复审7·花费] 对方收到了、回得太慢：算发出去了，次数不退");
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var got = new TaskCompletionSource<int>();
        _ = Task.Run(async () => { using var s = await server.AcceptTcpClientAsync(); var buf = new byte[4096]; got.TrySetResult(await s.GetStream().ReadAsync(buf)); await Task.Delay(3000); });
        async Task<Exception> Fails(HttpClient http, string url)
        {
            try { await http.PostAsync(url, new StringContent("{}")); return null; }
            catch (Exception ex) { return ex; }
        }
        using (var http = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromMilliseconds(500) })
        {
            var ex = await Fails(http, $"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}/");
            Check(got.Task.IsCompleted && ex != null && !DeepSeekClient.NeverSent(ex), "收到了请求、没在时限里回：" + ex?.GetType().Name);
        }
        using (var http = new HttpClient(new SocketsHttpHandler { UseProxy = false, ConnectTimeout = TimeSpan.FromMilliseconds(200), ConnectCallback = async (_, ct) => { await Task.Delay(-1, ct); return null; } }))
        {
            var ex = await Fails(http, "http://127.0.0.1:9/");
            Check(ex != null && DeepSeekClient.NeverSent(ex), "一直连不上：算没发出去，次数退掉：" + ex?.GetType().Name);
        }
    }

    private static void FixSlashOff()
    {
        Console.WriteLine("[复审7·斜杠指令] 陪写代码关着：让她帮写指令时一个字都不提");
        var cfg = SlashConfig.Default();
        bool Off(string a) => a == SlashActions.Project;
        string off = SlashDraft.System(cfg.Taken(Off), Off), on = SlashDraft.System(cfg.Taken());
        Check(!off.Contains("项目") && !off.Contains("project") && on.Contains("/项目") && on.Contains("- project："), "关着没有，开着才有");
        cfg.Commands.Add(new SlashCommand { Names = new List<string> { "/开工" }, Steps = new List<SlashStep> { new SlashStep(SlashActions.Project, "甲") } });
        Check(SlashDraft.System(cfg.Taken(Off), Off).Contains("/开工"), "他自己起的名字还是占着");
    }

    private static void FixClosedEditor()
    {
        Console.WriteLine("[复审7·设置页] 关了窗口，编辑框就不算还在");
        var work = new UnsavedWork();
        var item = work.Add("绘画提示词", () => false, () => null);
        bool put = false;
        Check(work.Has(item), "开着：在");
        work.Clear();   // SettingsView.Detach
        Check(!work.Has(item), "关了：不在。她写好的先留着，等下次打开");
        work.Leave(() => put = true, only: item);
        Check(put, "不会再问他");
    }
}
