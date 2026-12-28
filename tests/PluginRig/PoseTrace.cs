using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using VPet_Simulator.Core;

/// <summary>姿势、小游戏两套台架共用：记下 VPet 播了哪几段、气泡开过哪几句，和「起手播到一半时插一手」。</summary>
internal static partial class Program
{
    /// <summary>按顺序播过的每一段：「sittalk.A」；连着转的循环只记一次，后面带「+」。</summary>
    private static readonly List<string> _played = new List<string>();
    /// <summary>最近换过的动画，带时间：不对的时候看是谁在什么时候顶掉了谁。</summary>
    private static readonly Queue<string> _timeline = new Queue<string>();
    private static string Timeline() { lock (_played) return string.Join("｜", _timeline); }

    /// <summary>VPet 换动画了（在换动画的那条线程上）。</summary>
    private static void OnShown(GraphInfo g)
    {
        string name = $"{(g.Type is GraphInfo.GraphType.StateONE or GraphInfo.GraphType.StateTWO or GraphInfo.GraphType.Default ? g.Type.ToString() : g.Name)}{g.Animat switch { GraphInfo.AnimatType.A_Start => ".A", GraphInfo.AnimatType.B_Loop => ".B", GraphInfo.AnimatType.C_End => ".C", _ => "" }}";
        lock (_played)
        {
            if (_timeline.LastOrDefault()?.EndsWith(" " + name) != true) _timeline.Enqueue($"{DateTime.Now:ss.fff} {name}");
            if (_timeline.Count > 24) _timeline.Dequeue();
            if (_played.Count > 0 && _played[^1].TrimEnd('+') == name) _played[^1] = name + "+"; else _played.Add(name);
        }
        if (g.Type == GraphInfo.GraphType.Say && g.Animat == GraphInfo.AnimatType.A_Start) Interlocked.Exchange(ref _onMouth, null)?.Invoke();
    }

    /// <summary>VPet 的气泡每开一次，记下开的是哪句。</summary>
    private static readonly List<string> _opens = new List<string>();
    private static readonly List<DateTime> _opened = new List<DateTime>();   // 各是几时开的
    private static void OnOpen(string text, bool __runOriginal) { if (__runOriginal) lock (_opens) { _opens.Add(text); _opened.Add(DateTime.Now); } }   // 我们的补丁说不开，就没开
    private static int Opens(string text) { lock (_opens) return _opens.Count(t => t == text); }

    /// <summary>下一次说话的起手开始时做什么（只响一次）。</summary>
    private static Action _onMouth;

    /// <summary>下一句的起手播到一半时做这件事。回来的是：做的时候起手真的还在播（机器忙得来不及就是 false）。先调它，再说话。</summary>
    private static async Task<bool> Midway(Action act, double seconds = 20)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Action mine = _onMouth = () => Task.Delay(150).ContinueWith(_ => _main.Dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() =>
        {
            bool still = _main.DisplayType.Type == GraphInfo.GraphType.Say && _main.DisplayType.Animat == GraphInfo.AnimatType.A_Start;
            act();
            done.TrySetResult(still);
        })));
        bool came = await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromSeconds(seconds))) == done.Task;
        if (_onMouth == mine) _onMouth = null;   // 没等到就先走了的，别把下一次挂上的摘掉
        return came && done.Task.Result;
    }

    private static string Played() { lock (_played) return string.Join(" ", _played); }
}
