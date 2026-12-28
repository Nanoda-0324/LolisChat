#nullable enable
using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Abilities;

/// <summary>小助手关掉的那一刻：正在办的停下，还没动手的不动手，提醒留着但不带小助手的话。</summary>
internal static partial class Program
{
    /// <summary>一直等到被取消的假工具。</summary>
    private sealed class HangTool : ITool
    {
        public readonly TaskCompletionSource Started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        public string Name { get; init; } = "hang";
        public string Description => "等";
        public string ParametersSchema => "{\"type\":\"object\",\"properties\":{}}";
        public bool AlwaysInChat { get; init; }
        public async Task<string> ExecuteAsync(JsonElement args, CancellationToken ct)
        {
            Started.TrySetResult();
            await Task.Delay(TimeSpan.FromSeconds(AlwaysInChat ? 0.3 : 20), ct);
            return "办完了";
        }
    }

    private static async Task ErrandOffTests()
    {
        Console.WriteLine("[小助手·关掉就停] 动手的那一下再核对一次");
        var memo = new ErrandMemo();
        object turn = new object();
        memo.Switch(true);
        int batch = memo.Batch, did = 0;
        var token = memo.Token;
        Check(memo.Act(batch, () => did++) && did == 1, "开着：照做");
        memo.Switch(false);
        Check(token.IsCancellationRequested && !memo.Act(batch, () => did++) && did == 1 && !memo.Current(batch), "关掉：在等网络的收到取消，还没动手的不动手");
        memo.Switch(true);
        Check(!memo.Act(batch, () => did++) && did == 1 && !memo.Token.IsCancellationRequested, "马上又打开：上一批的还是不做，新的一批不受影响");

        // 正在动手时拨开关：要么做完了才关上，要么关上了没做，没有「关上以后才做」
        int late = 0;
        for (int i = 0; i < 200; i++)
        {
            memo.Switch(true);
            int b = memo.Batch;
            bool off = false;
            var act = Task.Run(() => memo.Act(b, () => { if (Volatile.Read(ref off)) late++; }));
            memo.Switch(false);
            Volatile.Write(ref off, true);
            await act;
        }
        Check(late == 0, "一边动手一边关，试 200 次：没有一次是关上以后才动手");

        memo.Switch(true); batch = memo.Batch;
        int won = 0;
        Parallel.For(0, 16, _ => { if (memo.TryClaim(batch, turn)) Interlocked.Increment(ref won); });
        Check(won == 1 && memo.Did(turn) && memo.TryClaim(batch, new object()), "一轮只办一样：同时来 16 个只有一个占得到，下一轮重新算");
        memo.Switch(false);
        Check(!memo.TryClaim(batch, new object()), "关着：占不到");

        // 别的替他办事的工具（上网、看图、外来的）：关上时正在办的也停
        var errand = new HangTool();
        var own = new HangTool { Name = "own", AlwaysInChat = true };
        var tools = new ToolRegistry().Add(errand).Add(own);
        var run = tools.ExecuteAsync(new ToolCall { Name = "hang", Arguments = "{}" }, default);
        var mine = tools.ExecuteAsync(new ToolCall { Name = "own", Arguments = "{}" }, default);
        await Task.WhenAll(errand.Started.Task, own.Started.Task);
        tools.Errands = false;
        Check((await run).Contains("刚关上") && await mine == "办完了", "正在查的停下、说明是关上了；她自己的事不受影响");
        tools.Errands = true;
        using var stop = new CancellationTokenSource(50);
        bool thrown = false;
        try { await tools.ExecuteAsync(new ToolCall { Name = "hang", Arguments = "{}" }, stop.Token); } catch (OperationCanceledException) { thrown = true; }
        Check(thrown, "他自己叫停的，照旧往外抛");

        // 提醒：留着照响，说现成的，备注不进聊天记录
        using (var rig = new NudgeRig { Write = (r, ct) => Task.FromResult<(string, string?)?>(("泡面好啦，快去吃嘛", null)) })
        {
            rig.Set("泡面"); rig.Run(20);
            rig.TurnOff();
            rig.Run(50);
            Check(rig.Bubbles.Single().text == "时间到啦：泡面" && rig.Stubs.Single() == null, "想好了那句以后关掉：到点说现成的，不进聊天记录（" + rig.Bubbles.Single().text + "）");
        }
        using (var rig = new NudgeRig { Write = (r, ct) => Task.FromResult<(string, string?)?>(("泡面好啦，快去吃嘛", null)) })
        {
            rig.Set("泡面"); rig.Busy = true; rig.Run(63);
            rig.TurnOff(); rig.Busy = false; rig.Run(5);
            Check(rig.Bubbles.Single().text == "时间到啦：泡面" && rig.Stubs.Single() == null, "到点了还在排队（他正在聊天）时关掉：一样");
        }
        using (var rig = new NudgeRig { Write = (r, ct) => Task.FromResult<(string, string?)?>(("泡面好啦，快去吃嘛", null)) })
        {
            rig.Set("泡面"); rig.Run(65);
            Check(rig.Bubbles.Single().text == "泡面好啦，快去吃嘛" && rig.Stubs.Single()!.Contains("泡面"), "一直开着：说她写的，记进聊天记录");
        }
    }
}
