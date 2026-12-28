using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

/// <summary>「小助手」开着、关着时各发出去什么：摆好一种开关状态，照样聊几句，把请求体存下来。由 compare.sh 调。</summary>
internal static partial class Program
{
    /// <summary>他说这两句时，假接口替她调工具（见 <see cref="Reply"/>）。</summary>
    private const string OpenBench = "把这件活带去工作台。", LookAround = "看看文件夹里有什么。";

    /// <summary>摆好这种状态，然后照样说几句话。固定条件都一样，只有开关和留下的东西不同。</summary>
    private static async Task Run(object mod, string state, string outDir)
    {
        object kernel = Get(mod, "Kernel"), errand = GetOrNull(mod, "Errand");
        async Task<string> Cmd(string line) => await (Task<string>)Call(Get(kernel, "Console"), "RunAsync", line);
        const string receipt = "他点了卡片，「虚构歌单」已经交给系统打开了";

        switch (state)
        {
            case "on-off":         // 开过再关
                await Cmd("小助手 开"); await Cmd("小助手 关");
                break;
            case "kept":           // 开着时定了提醒，关掉、留着
            case "kept-quit":      // 同上，然后就退出
                await Cmd("小助手 开"); Console.WriteLine("  " + await Cmd("小助手 定 30 " + Note)); await Cmd("小助手 关");
                break;
            case "restarted":      // kept-quit 以后重启（工作文件夹接着用）
                Console.WriteLine("  留着的提醒：" + await Cmd("小助手 提醒"));
                break;
            case "note":           // 点了卡片、回执还没说出去就关掉
                await Cmd("小助手 开"); PutNote(errand, receipt); await Cmd("小助手 关");
                break;
            case "on":             // 开着、有提醒、有没说的回执
                await Cmd("小助手 开"); await Cmd("小助手 定 30 " + Note); PutNote(errand, receipt);
                break;
            case "on-quit":        // 打开就退出；on-restarted 是退出以后重启（启动时就开着）
                await Cmd("小助手 开");
                break;
            case "workbench":      // 她从聊天把活带去工作台
                await Cmd("小助手 开");
                break;
            case "draft":          // 同上，工作台输入框里有他没发的草稿
                await Cmd("小助手 开"); _draft = true;
                break;
            case "project-gone":   // 工作台干到一半，项目的文件夹没了
                await Cmd("小助手 开"); GoneProject(mod);
                break;
        }
        await Task.Delay(300);
        await Until(() => GetOrNull(Get(Get(kernel, "World"), "Current"), "Festival") != null);   // 那天是冬至：头一份实况是后台读的，电脑忙的时候会晚到，旁路请求里就少一句
        if (state.EndsWith("-quit")) return;
        if (GetOrNull(Get(mod, "ChatTools"), "PutAway") is IEnumerable<string> away) File.WriteAllLines(Path.Combine(outDir, "收起来的.txt"), away);

        var names = new List<string>();
        async Task Say(string name, Func<Task> act)
        {
            int before = Count();
            await act();
            names.AddRange(Enumerable.Repeat(name, Count() - before));
        }
        Task Chat(string text) => Say("聊天", async () =>
        {
            int before = Count();
            Call(Get(mod, "TalkBox"), "Responded", text);   // 他按发送走的就是这里
            await Until(() => Count() > before && !(bool)Get(Get(mod, "Agent"), "Busy"));
        });

        if (state is "workbench" or "draft") await Chat(OpenBench);
        else
        {
            await Chat("今天下午有点困，帮我想想晚饭吃什么。");
            await Chat("那就吃面吧。");
            await Say("旁路", async () =>   // 带实况的旁路请求：嘀咕、到点那句都走这条路
            {
                var req = Activator.CreateInstance(T("LolisChat.Kernel.Muse.MuseRequest"), "对照", "随口说一句话。");
                foreach (var (name, value) in new (string, object)[] { ("WithState", true), ("WithPersona", true), ("RecentChat", 2) }) req.GetType().GetProperty(name).SetValue(req, value);
                await (Task)Call(Get(kernel, "Muse"), "AskAsync", req, CancellationToken.None);
            });
            await Say("工作台", () => (Task)Call(Get(mod, "WorkAgent"), "RunTurnAsync", LookAround, Call(mod, "WorkStateLine"), CancellationToken.None, "work"));
        }

        lock (Bodies)
            for (int i = 0; i < Bodies.Count; i++) File.WriteAllText(Path.Combine(outDir, $"{i + 1}-{names.ElementAtOrDefault(i) ?? "多出来的"}.json"), Bodies[i]);
        Console.WriteLine($"  {state}：抓到 {Bodies.Count} 个请求（{string.Join("、", names)}）");
    }

    /// <summary>放一条没说出去的回执：新版在 ErrandMemo 里，ccd9eea 以前是模块上的字段。</summary>
    private static void PutNote(object errand, string text)
    {
        if (errand.GetType().GetField("_memo", Any)?.GetValue(errand) is object memo) Call(memo, "Tell", Get(memo, "Batch"), text);
        else errand.GetType().GetField("_note", Any).SetValue(errand, text);
    }

    /// <summary>当前项目指到一个不存在的文件夹。</summary>
    private static void GoneProject(object mod)
    {
        object p = Get(Get(mod, "Projects"), "CurrentProject");
        p.GetType().GetProperty("Dir").SetValue(p, @"Z:\虚构项目");
    }
}
