using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Kernel;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.World;

/// <summary>要紧的话（到点提醒）不被一句还没想好的闲话堵住。</summary>
internal static partial class Program
{
    private static async Task VoiceYieldTests()
    {
        Console.WriteLine("[开口仲裁·让位] 闲话还在想，要紧的话等 5 秒就让它先说");
        var clock = new ManualClock(new DateTime(2026, 12, 23, 10, 0, 0));
        KSpeaker speaker = null;
        VoiceArbiter voice = null;
        TaskCompletionSource<SpokenLine> thinking = null;
        string dropped = null;
        bool? settled = null;
        CancellationToken given = default;
        // 她在跑一轮（主动搭话走的就是整轮对话）：Speaking 是真的，但不是他在说话
        WorldSnapshot W(bool speaking = true, bool user = false) => new WorldSnapshot { Now = clock.Now, Speaking = speaking || user, UserEngaged = user };
        Task Begin(bool yields, bool obeys)
        {
            speaker = new KSpeaker();
            voice = new VoiceArbiter(speaker, clock, () => new VoiceRules(), new MemoryLog());
            thinking = new TaskCompletionSource<SpokenLine>(TaskCreationOptions.RunContinuationsAsynchronously);
            dropped = null; settled = null;
            using var started = new ManualResetEventSlim(false);
            voice.Offer(new Utterance("主动搭话", ct => { given = ct; started.Set(); if (obeys) ct.Register(() => thinking.TrySetCanceled(ct)); return thinking.Task; }) { Yields = yields, Dropped = r => dropped = r });
            var talk = voice.Tick(W(speaking: false));
            started.Wait(TimeSpan.FromSeconds(10));
            voice.Offer(KSay("到点提醒", "该喝水啦", VoicePriority.Urgent, quiet: true));
            return talk;
        }
        async Task Said(int n, bool speaking) { for (int i = 0; i < 400 && speaker.Lines.Count < n; i++) { var t = voice.Tick(W(speaking)); if (t != null) await t; else await Task.Delay(10); } }

        var small = Begin(yields: true, obeys: true);
        _ = voice.Tick(W());
        Check(voice.Composing == "主动搭话" && voice.Pending(W()).Single().Waiting == null, "闲话占着位置：提醒能说、先等着（她自己在想，不算「他正在说话」）");
        clock.Advance(TimeSpan.FromSeconds(4)); _ = voice.Tick(W());
        Check(!given.IsCancellationRequested, "不到 5 秒：再等等");
        clock.Advance(TimeSpan.FromSeconds(1)); _ = voice.Tick(W());
        await small;
        Check(dropped == "让给要紧的话（到点提醒）" && given.IsCancellationRequested, "等了 5 秒：闲话作罢，正在等的请求也停掉（" + dropped + "）");
        await Said(1, speaking: false);
        Check(speaker.Lines.Count == 1 && speaker.Lines[0].Text == "该喝水啦", "提醒说出来了");

        var stubborn = Begin(yields: true, obeys: false);
        _ = voice.Tick(W()); clock.Advance(TimeSpan.FromSeconds(5)); _ = voice.Tick(W());
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await stubborn;
        Check(sw.Elapsed.TotalSeconds is > 1.5 and < 4 && voice.Composing == null, "不理取消的：最多再等 2 秒");
        await Said(1, speaking: true);
        Check(speaker.Lines.Count == 1, "它那一轮还没停、占着「她在说话」，也挡不住提醒");
        thinking.SetResult(new SpokenLine("在干嘛呀") { Settle = said => settled = said });
        for (int i = 0; i < 200 && settled == null; i++) await Task.Delay(10);
        Check(settled == false && speaker.Lines.Count == 1, "迟到的那句不说，写进历史的也撤回");

        var firm = Begin(yields: false, obeys: true);
        _ = voice.Tick(W()); clock.Advance(TimeSpan.FromSeconds(30)); _ = voice.Tick(W());
        Check(!given.IsCancellationRequested && voice.Composing == "主动搭话" && voice.Pending(W()).Single().Waiting == "他正在跟她说话", "没标「可以让」的（定点那句）：不抢");
        thinking.SetResult(new SpokenLine("晚安")); await firm;
        Check(speaker.Lines.Single().Text == "晚安", "它照样说完");

        var again = Begin(yields: true, obeys: true);
        _ = voice.Tick(W(user: true)); clock.Advance(TimeSpan.FromSeconds(30)); _ = voice.Tick(W(user: true));
        Check(!given.IsCancellationRequested, "他正在说话：提醒本来就得等，不抢");
        _ = voice.Tick(W()); clock.Advance(TimeSpan.FromSeconds(3)); _ = voice.Tick(W());
        Check(!given.IsCancellationRequested, "他说完才开始数 5 秒");
        thinking.SetResult(new SpokenLine("嘿")); await again;
        Check(speaker.Lines.Single().Text == "嘿" && dropped == null, "数完之前闲话想好了：先说完");

        var many = Begin(yields: true, obeys: true);
        voice.Withdraw("到点提醒");
        voice.Offer(KSay("报喜", "做到啦", VoicePriority.High));
        _ = voice.Tick(W()); clock.Advance(TimeSpan.FromSeconds(30)); _ = voice.Tick(W());
        Check(!given.IsCancellationRequested, "不够要紧的（报喜）：不抢");
        thinking.SetResult(null); await many;
    }
}
