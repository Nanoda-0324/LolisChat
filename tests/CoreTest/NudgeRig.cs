#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Features.Abilities;
using LolisChat.Features.Companion;
using LolisChat.Kernel;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.World;

/// <summary>
/// 一套假的「提醒从定下到送到」：假时钟、临时文件夹里的真存档、假的气泡和卡片。一步一秒，两秒跳一次心跳，和插件里一样。
/// Restart() = VPet 关了重开（只剩盘上的）；Kill() 同样，但不收尾（直接断电）。
/// </summary>
internal sealed class NudgeRig : IDisposable, ISpeaker
{
    public static readonly DateTime T0 = new DateTime(2026, 12, 22, 21, 0, 0);
    public readonly string Dir = Path.Combine(Path.GetTempPath(), "lolis_nudge_" + Guid.NewGuid().ToString("N").Substring(0, 8));
    public readonly ManualClock Clock = new ManualClock(T0);
    public readonly List<string> Log = new List<string>();
    /// <summary>真的画出来的气泡、卡片（跨重启一直记着）。</summary>
    public readonly List<(string text, DateTime at)> Bubbles = new List<(string, DateTime)>();
    public readonly List<string> Cards = new List<string>();
    /// <summary>画气泡的时候他看得见的那几个（他不在时冒的不算说过两遍）。</summary>
    public int SeenBubbles;

    /// <summary>他看得见吗；他在跟她聊天吗。</summary>
    public bool Seen = true, Busy;
    /// <summary>气泡怎么画：当场画好、抛错、过一会儿报没画成、一直没回音（回执收在 Held 里）。</summary>
    public enum Draw { Now, Throw, Fail, Hold }
    public Draw Drawing = Draw.Now;
    public readonly List<(string text, IShowReceipt receipt)> Held = new List<(string, IShowReceipt)>();
    /// <summary>每句话要补进聊天记录的那条（null = 不进）。</summary>
    public readonly List<string?> Stubs = new List<string?>();
    /// <summary>小助手关上了：和 ErrandModule 一样，提醒留着、只说现成的。</summary>
    public void TurnOff() { _on = false; Desk.Plain("timer:"); }
    private bool _on = true;
    /// <summary>卡片画得出来吗。</summary>
    public bool CardWorks = true;
    /// <summary>请她写的那句；null = 没接模型。</summary>
    public Func<Reminder, CancellationToken, Task<(string text, string? mood)?>>? Write;
    /// <summary>交出去之前停一下（模拟心跳正好走到这里）。</summary>
    public Action<Reminder>? BeforeHandOver;

    public VoiceArbiter Voice = null!;
    public NudgeDesk Desk = null!;
    public ReminderDesk Book = null!;
    public FocusDesk Focus = null!;
    public readonly FocusConfig FocusCfg = new FocusConfig();
    private readonly List<(DateTime at, TaskCompletionSource done)> _delays = new List<(DateTime, TaskCompletionSource)>();
    private Task? _speaking;
    private int _beat;

    public string NudgesPath => Path.Combine(Dir, "nudges.json");
    public string RemindersPath => Path.Combine(Dir, "reminders.json");
    public string FocusPath => Path.Combine(Dir, "focus.json");

    public NudgeRig(bool open = true) { Directory.CreateDirectory(Dir); if (open) Open(); }

    public void Open()
    {
        void Say(string m) { lock (Log) Log.Add(m); }
        Voice = new VoiceArbiter(this, Clock, () => new VoiceRules());
        Desk = new NudgeDesk(new StateFile<NudgeState>(NudgesPath, KernelJson.Settings, Say, NudgeState.Fix), Voice, Clock, () => Seen, Say, Delay);
        Book = new ReminderDesk(new StateFile<ReminderState>(RemindersPath, KernelJson.Settings, Say), Clock);
        Focus = new FocusDesk(new StateFile<FocusState>(FocusPath, KernelJson.Settings, Say), Clock);
        _speaking = null;
        _delays.Clear();
        Held.Clear();
    }

    public void Restart() { Desk.Close(); Book.Close(); Focus.Close(); Open(); }
    public void Kill() => Open();

    public static string Key(int id) => "timer:" + id;

    /// <summary>定一个几秒后到点的提醒。</summary>
    public Reminder Set(string note, double seconds = 60)
    {
        var (made, why) = Book.Add(Clock.Now.AddSeconds(seconds), note);
        return made ?? throw new InvalidOperationException(why);
    }

    public bool Cancel(int id) => Book.Cancel(id, r => Desk.Withdraw(Key(r.Id)));

    /// <summary>快进：这段时间里没到点的事，不用一秒一秒走。</summary>
    public void Skip(double seconds) => Clock.Advance(TimeSpan.FromSeconds(seconds));

    /// <summary>过几秒：每秒看一次开口仲裁，每两秒跳一次心跳。</summary>
    public void Run(double seconds)
    {
        for (int i = 0; i < seconds; i++) { Clock.Advance(TimeSpan.FromSeconds(1)); Fire(); Step(); }
    }

    public void Step()
    {
        if (_beat++ % 2 == 0) Beat();
        Speak();
    }

    /// <summary>提醒那边的一次心跳（和 ErrandModule、FocusModule、NudgeModule 里的顺序一样）。</summary>
    public void Beat()
    {
        Focus.Tick(FocusCfg, (e, at) => new NudgeCall { Key = "focus", Source = "专心计时", Tag = "focus", At = at, Text = FocusTimer.Fallback(e) }, Desk.Due);
        Book.Tick(NudgeDesk.PrepareSeconds, r => { if (Line(r) is { } line) Desk.Prepare(Key(r.Id), r.Due, line); }, r =>
        {
            BeforeHandOver?.Invoke(r);
            return Desk.Due(new NudgeCall { Key = Key(r.Id), Source = "提醒", Tag = "timer", At = r.Due, Text = ReminderBook.Fallback(r), Line = Line(r), HistoryStub = _on ? "［系统·提醒｜" + r.Note + "］" : null },
                late: (Clock.Now - r.Due).TotalSeconds > NudgeDesk.LateSeconds);
        });
        if (Write != null) Thread.Sleep(2);   // 她那句在后台写，给它一点真时间
        Desk.Tick();
        if (!Desk.HasCard) return;
        var list = Desk.TakeForCard();
        if (CardWorks) Cards.AddRange(list.Select(n => n.Text));
        Desk.CardDone(list, CardWorks);
        Settle();
    }

    private Func<CancellationToken, Task<(string text, string? mood)?>>? Line(Reminder r) => _on && Write is { } w ? ct => w(r, ct) : null;

    private void Speak()
    {
        if (Voice.Tick(new WorldSnapshot { Now = Clock.Now, Fullscreen = !Seen, UserEngaged = Busy }) is Task t) _speaking = t;
        Settle();
    }

    /// <summary>等后台那句走到头，或者走到「等假时钟」那里。</summary>
    public void Settle()
    {
        var until = DateTime.UtcNow.AddSeconds(5);
        while (_speaking is { IsCompleted: false } && DateTime.UtcNow < until)
        {
            lock (_delays) if (_delays.Count > 0) break;
            if (Paused) break;
            Thread.Sleep(1);
        }
    }

    private Task Delay(TimeSpan span, CancellationToken ct)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_delays) _delays.Add((Clock.Now + span, done));
        return done.Task;
    }

    private void Fire()
    {
        lock (_delays)
            foreach (var d in _delays.Where(d => Clock.Now >= d.at).ToList()) { _delays.Remove(d); d.done.TrySetResult(); }
        Settle();
    }

    SpeakResult ISpeaker.Speak(SpokenLine line)
    {
        if (Drawing == Draw.Throw) throw new InvalidOperationException("画不出来（测试）");
        var receipt = new Kept(this, line);
        if (Drawing == Draw.Hold) { Held.Add((line.Text, receipt)); return SpeakResult.Ok; }
        Show(line.Text, receipt, Drawing == Draw.Now);
        return SpeakResult.Ok;
    }

    /// <summary>和插件里一样：气泡画出来了、送达那边也说要，才补进历史（记在 Stubs 里，不补的记 null）。</summary>
    private sealed class Kept : IShowReceipt
    {
        private readonly NudgeRig _rig;
        private readonly SpokenLine _line;
        public Kept(NudgeRig rig, SpokenLine line) { _rig = rig; _line = line; }
        public bool Before(bool last) => _line.Receipt!.Before(last);
        public bool After(bool shown)
        {
            bool keep = _line.Receipt!.After(shown);
            if (shown) lock (_rig.Stubs) _rig.Stubs.Add(keep ? _line.HistoryStub : null);
            return keep;
        }
    }

    /// <summary>VPet 那边：起手前、出字前各问一次还要不要画，画了再回话。</summary>
    public bool Show(string text, IShowReceipt receipt, bool works = true)
    {
        if (!receipt.Before(last: false) || !receipt.Before(last: true)) return false;
        if (works) lock (Bubbles) { Bubbles.Add((text, Clock.Now)); if (Seen) SeenBubbles++; }
        receipt.After(works);
        return works;
    }

    /// <summary>仲裁挑中以后、开始想那句之前停住：把排着的那个候选换成「等放行再想」的，别的都一样。</summary>
    public TaskCompletionSource PauseBeforeCompose()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var queue = (List<Utterance>)typeof(VoiceArbiter).GetField("_queue", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(Voice)!;
        var u = queue.Single();
        queue[0] = new Utterance(u.Source, async ct => { await gate.Task; return await u.Compose(ct); })
        {
            Key = u.Key, Priority = u.Priority, NeedsPresence = u.NeedsPresence, AllowInQuiet = u.AllowInQuiet, AllowWhileBusy = u.AllowWhileBusy,
            StillValid = u.StillValid, Spoken = u.Spoken, Dropped = u.Dropped,
        };
        Paused = true;
        return gate;
    }
    public bool Paused;

    public int Queued => Voice.Pending(new WorldSnapshot { Now = Clock.Now }).Count;

    /// <summary>盘上现在的样子（不是内存里的）。</summary>
    public List<Nudge> DiskNudges => new StateFile<NudgeState>(NudgesPath, KernelJson.Settings, null, NudgeState.Fix).Value.Items;
    public List<Reminder> DiskReminders => new StateFile<ReminderState>(RemindersPath, KernelJson.Settings).Value.Items;

    /// <summary>别的程序占着这个文件：读得到、换不掉（write）；读都读不到（read）。</summary>
    public static IDisposable Lock(string path, bool read = false)
    {
        if (!File.Exists(path)) File.WriteAllText(path, "{}");
        return new FileStream(path, FileMode.Open, FileAccess.Read, read ? FileShare.None : FileShare.Read);
    }

    public bool Logged(string part) { lock (Log) return Log.Any(l => l.Contains(part)); }

    public void Dispose() { try { Directory.Delete(Dir, true); } catch { } }
}
