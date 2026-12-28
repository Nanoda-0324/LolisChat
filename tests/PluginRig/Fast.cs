using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using HarmonyLib;

/// <summary>
/// 整个世界快几十倍：钟、歇一会儿、定时器一起快，插件和 VPet 都不知道。动画照原来的名字和长短做一套小图，
/// 一秒钟里翻不了几十张，所以张数减少、每张久一点，整段还是原来那么长。
/// </summary>
internal static partial class Program
{
    /// <summary>快几倍。1 = 照常。</summary>
    private static int _fast = 1;

    private static void SpeedUp(int times)
    {
        _fast = times;
        var h = new Harmony("lolischat.rig.fast");
        void Before(MethodBase m, string prefix) => h.Patch(m ?? throw new MissingMemberException(prefix), new HarmonyMethod(typeof(Program).GetMethod(prefix, Any)));
        Before(typeof(DateTime).GetProperty(nameof(DateTime.Now)).GetMethod, nameof(Now));
        // 开机多少毫秒是系统里的，换不掉：把插件里问它的地方改成问这边
        var asked = typeof(Environment).GetProperty(nameof(Environment.TickCount64)).GetMethod;
        foreach (var m in _mod.GetTypes().SelectMany(t => t.GetMethods(Any | BindingFlags.DeclaredOnly)).Where(m => m.GetMethodBody() != null && !m.ContainsGenericParameters && !m.DeclaringType.ContainsGenericParameters))
            if (PatchProcessor.ReadMethodBody(m).Any(i => asked.Equals(i.Value)))
                try { h.Patch(m, transpiler: new HarmonyMethod(typeof(Program).GetMethod(nameof(AskHere), Any))); }
                catch (InvalidOperationException) { Console.WriteLine($"      （快进时 {m.DeclaringType.Name}.{m.Name} 还按真的钟走：它带 catch when，补丁打不上）"); }
        Before(typeof(Thread).GetMethod(nameof(Thread.Sleep), new[] { typeof(int) }), nameof(Nap));
        // Task.Delay、System.Threading.Timer、System.Timers.Timer 最后都落在它身上
        var queued = typeof(Timer).Assembly.GetType("System.Threading.TimerQueueTimer", true);
        foreach (var c in queued.GetConstructors(Any).Where(c => c.GetParameters().Any(p => p.Name == "dueTime" && p.ParameterType == typeof(uint)))) Before(c, nameof(Sooner));
        Before(queued.GetMethods(Any).First(m => m.Name == "Change" && m.GetParameters()[0].ParameterType == typeof(uint)), nameof(Sooner));
        Before(typeof(DispatcherTimer).GetProperty(nameof(DispatcherTimer.Interval)).SetMethod, nameof(SoonerUi));
    }

    private static long Ticks() => 1_000_000 + (long)(_run.Elapsed * _fast).TotalMilliseconds;
    private static IEnumerable<CodeInstruction> AskHere(IEnumerable<CodeInstruction> code) => code.Select(i => i.operand is MethodInfo { Name: "get_TickCount64" } ? new CodeInstruction(i) { operand = typeof(Program).GetMethod(nameof(Ticks), Any) } : i);
    private static int Quick(double ms) => ms <= 0 ? (int)ms : Math.Max(1, (int)(ms / _fast));
    private static void Nap(ref int millisecondsTimeout) => millisecondsTimeout = Quick(millisecondsTimeout);
    private static void Sooner(ref uint dueTime, ref uint period)
    {
        if (dueTime != uint.MaxValue) dueTime = (uint)Quick(dueTime);
        if (period != uint.MaxValue) period = (uint)Quick(period);
    }
    private static void SoonerUi(ref TimeSpan value) => value = TimeSpan.FromMilliseconds(Math.Max(1, value.TotalMilliseconds / _fast));

    /// <summary>真的歇这么久，不跟着快。</summary>
    private static void Real(int ms) { using var never = new ManualResetEvent(false); never.WaitOne(ms); }

    /// <summary>照一个真的动画文件夹做一套小图：文件夹、名字、长短都一样，画是一块纯色。做过了就用现成的。</summary>
    private static string Small(string from, string to)
    {
        using var one = new System.Threading.Mutex(false, "LolisRigSmall");   // 几个剧本同时起步：一个做，别的等着用
        try { one.WaitOne(); } catch (System.Threading.AbandonedMutexException) { }
        try { return File.Exists(Path.Combine(to, "好了")) ? to : Shrink(from, to); }
        finally { one.ReleaseMutex(); }
    }

    private static string Shrink(string from, string to)
    {
        const int Shortest = 600;
        byte[] dot;
        using (var m = new MemoryStream())
        {
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(8, 8, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, Enumerable.Repeat((byte)120, 8 * 8 * 4).ToArray(), 32)));
            png.Save(m); dot = m.ToArray();
        }
        Parallel.ForEach(Directory.GetDirectories(from, "*", SearchOption.AllDirectories).Append(from), dir =>
        {
            string here = Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir))).FullName;
            foreach (string f in Directory.GetFiles(dir, "*.lps")) File.Copy(f, Path.Combine(here, Path.GetFileName(f)), true);
            var frames = Directory.GetFiles(dir, "*.png");
            if (frames.Length == 0) return;
            int Ms(string f) => int.TryParse(Path.GetFileNameWithoutExtension(f).Split('_')[^1], out int ms) ? ms : 125;
            int all = frames.Sum(Ms), n = frames.Length == 1 ? 1 : Math.Clamp(all / Shortest, 2, frames.Length);   // 只有一张的是占位的图，照样一张
            for (int i = 0; i < n; i++) File.WriteAllBytes(Path.Combine(here, frames.Length == 1 ? Path.GetFileName(frames[0]) : $"x_{i:000}_{Math.Max(1, all / n)}.png"), dot);
        });
        File.WriteAllText(Path.Combine(to, "好了"), "");
        return to;
    }
}
