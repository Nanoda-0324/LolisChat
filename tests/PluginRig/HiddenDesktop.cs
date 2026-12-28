using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

/// <summary>
/// 台架会真的开窗口（右下角卡片、身边卡片、面板），有几样还是置顶的。整个台架放到一个单独的、不显示的桌面里跑，
/// 谁的屏幕上都看不见，也抢不走焦点。想盯着看时设 LOLIS_RIG_VISIBLE=1。
/// </summary>
internal static class HiddenDesktop
{
    private const string Mark = "LOLIS_RIG_DESKTOP";

    /// <summary>还在他的桌面上：到看不见的桌面里把自己再开一遍，等它跑完，返回它的结果。已经在里面、或者要看着跑：返回 null，照常往下走。</summary>
    public static int? Rerun(string[] args)
    {
        if (Environment.GetEnvironmentVariable(Mark) != null || Environment.GetEnvironmentVariable("LOLIS_RIG_VISIBLE") == "1") return null;
        string name = "LolisRig" + Environment.ProcessId;
        IntPtr desktop = CreateDesktop(name, null, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);   // GENERIC_ALL
        if (desktop == IntPtr.Zero) throw new Win32Exception();   // 宁可不跑，也别弹到他桌面上
        try
        {
            Environment.SetEnvironmentVariable(Mark, name);
            var start = new StartupInfo
            {
                Size = Marshal.SizeOf<StartupInfo>(), Desktop = @"winsta0\" + name, Flags = 0x100,   // 输出接着用这边的
                In = GetStdHandle(-10), Out = GetStdHandle(-11), Error = GetStdHandle(-12),
            };
            foreach (var h in new[] { start.In, start.Out, start.Error }) SetHandleInformation(h, 1, 1);
            var line = new StringBuilder(string.Join(" ", new[] { Environment.ProcessPath }.Concat(args).Select(Quote)));
            if (!CreateProcess(null, line, IntPtr.Zero, IntPtr.Zero, true, 0, IntPtr.Zero, null, ref start, out var child)) throw new Win32Exception();
            CloseHandle(child.Thread);
            using var job = new KillWithMe(child.Process);
            WaitForSingleObject(child.Process, 0xFFFFFFFF);
            GetExitCodeProcess(child.Process, out int code);
            CloseHandle(child.Process);
            return code;
        }
        finally { CloseDesktop(desktop); }
    }

    /// <summary>命令行里的一个参数（Windows 的引号规矩：引号前的反斜杠要成双）。</summary>
    private static string Quote(string a)
    {
        if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return a;
        var s = new StringBuilder("\"");
        int slashes = 0;
        foreach (char c in a)
        {
            if (c == '\\') { slashes++; continue; }
            s.Append('\\', c == '"' ? slashes * 2 + 1 : slashes).Append(c);
            slashes = 0;
        }
        return s.Append('\\', slashes * 2).Append('"').ToString();
    }

    /// <summary>外面这一层被停掉（超时、关了终端）时，里面那个跟着停，不留在看不见的桌面里。</summary>
    private sealed class KillWithMe : IDisposable
    {
        private readonly IntPtr _job = CreateJobObject(IntPtr.Zero, null);
        public KillWithMe(IntPtr process)
        {
            var limits = new byte[IntPtr.Size == 8 ? 144 : 112];   // JOBOBJECT_EXTENDED_LIMIT_INFORMATION，只填一项
            BitConverter.GetBytes(0x2000).CopyTo(limits, 16);       // KILL_ON_JOB_CLOSE
            if (!SetInformationJobObject(_job, 9, limits, limits.Length) || !AssignProcessToJobObject(_job, process)) Console.WriteLine("台架：没能绑在一起，停它时要手动收：" + new Win32Exception().Message);
        }
        public void Dispose() => CloseHandle(_job);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size; public string Reserved, Desktop, Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short Show, Reserved2; public IntPtr Reserved3, In, Out, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo { public IntPtr Process, Thread; public int ProcessId, ThreadId; }

    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateDesktop(string name, string device, IntPtr mode, int flags, uint access, IntPtr security);
    [DllImport("user32")] private static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("kernel32")] private static extern IntPtr GetStdHandle(int which);
    [DllImport("kernel32")] private static extern bool SetHandleInformation(IntPtr h, int mask, int flags);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(string app, StringBuilder line, IntPtr processSecurity, IntPtr threadSecurity, bool inherit, int flags, IntPtr environment, string folder, ref StartupInfo start, out ProcessInfo info);
    [DllImport("kernel32")] private static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32")] private static extern bool GetExitCodeProcess(IntPtr h, out int code);
    [DllImport("kernel32")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr CreateJobObject(IntPtr security, string name);
    [DllImport("kernel32", SetLastError = true)] private static extern bool SetInformationJobObject(IntPtr job, int kind, byte[] info, int size);
    [DllImport("kernel32", SetLastError = true)] private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
}
