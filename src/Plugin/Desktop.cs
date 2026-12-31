using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using LolisChat.Features.Expression;

namespace LolisChat.Plugin
{
    /// <summary>问 Windows 的几件事：键鼠多久没动、前台是哪个程序、是不是全屏、CPU 忙不忙。别处不直接调 Win32。都不抛异常。</summary>
    internal static class Desktop
    {
        /// <summary>键鼠多少秒没动。</summary>
        public static double IdleSeconds()
        {
            var li = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
            return GetLastInputInfo(ref li) ? unchecked((uint)Environment.TickCount - li.dwTime) / 1000.0 : 0;
        }

        /// <summary>最后一次键鼠输入的记号：两次问到的不一样，就是中间动过手。</summary>
        public static long LastInput()
        {
            var li = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
            return GetLastInputInfo(ref li) ? li.dwTime : 0;
        }

        /// <summary>前台窗口盖满所在显示器且不是"最大化"（游戏、全屏视频）；桌面、任务栏、Alt+Tab 的切换界面不算。</summary>
        public static bool IsFullscreen()
        {
            IntPtr h = GetForegroundWindow();
            string cls = h == IntPtr.Zero ? "" : ClassOf(h);
            return h != IntPtr.Zero && !Switcher(cls) && Covers(h, cls);
        }

        /// <summary>Alt+Tab、Win+Tab 那几种一闪而过、也盖满屏幕的窗口。</summary>
        private static bool Switcher(string cls) => cls is "XamlExplorerHostIslandWindow" or "MultitaskingViewFrame" or "ForegroundStaging" or "TaskSwitcherWnd";

        /// <summary>最前面的窗口是哪种：比 <see cref="IsFullscreen"/> 多分出「我们自己的」和「说不准」（焦点正在换手、Alt+Tab 的切换界面）。</summary>
        public static FrontWindow Front()
        {
            IntPtr h = GetForegroundWindow();
            if (h == IntPtr.Zero) return FrontWindow.Unclear;
            string cls = ClassOf(h);
            if (Switcher(cls)) return FrontWindow.Unclear;
            GetWindowThreadProcessId(h, out uint pid);
            if (pid == Environment.ProcessId) return FrontWindow.Ours;
            return Covers(h, cls) ? FrontWindow.Full : FrontWindow.Plain;
        }

        private static string ClassOf(IntPtr h)
        {
            var cls = new StringBuilder(256);
            return GetClassName(h, cls, cls.Capacity) > 0 ? cls.ToString() : "";
        }

        private static bool Covers(IntPtr h, string cls)
        {
            if (h == GetDesktopWindow() || h == GetShellWindow()) return false;
            if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "NotifyIconOverflowWindow") return false;
            if (!GetWindowRect(h, out RECT w)) return false;
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(MonitorFromWindow(h, 2), ref mi)) return false;
            var m = mi.rcMonitor;
            return BubbleReplayLogic.IsFullscreenRect(w.Left, w.Top, w.Right, w.Bottom, m.Left, m.Top, m.Right, m.Bottom, IsZoomed(h));
        }

        /// <summary>前台窗口：进程号、进程名、标题；没有或读不到返回 null。</summary>
        public static (int pid, string process, string title)? Foreground()
        {
            try
            {
                IntPtr h = GetForegroundWindow();
                if (h == IntPtr.Zero) return null;
                GetWindowThreadProcessId(h, out uint pid);
                var title = new StringBuilder(256);
                GetWindowText(h, title, title.Capacity);
                using var p = Process.GetProcessById((int)pid);
                return ((int)pid, p.ProcessName, title.ToString().Trim());
            }
            catch { return null; }
        }

        /// <summary>
        /// 这些进程的窗口标题：露着的排前面，藏起来的也给（收进托盘的播放器，主窗口只是藏着，标题还在；Process.MainWindowTitle 读不到它）。
        /// 弹窗（挂在别的窗口下面的）和没标题的不给。只读 Windows 记着的标题，不去问那个程序，它卡住了也不等。
        /// </summary>
        public static List<(int pid, string title)> Titles(ICollection<int> pids)
        {
            var shown = new List<(int pid, string title)>();
            var hidden = new List<(int pid, string title)>();
            EnumWindows((h, _) =>
            {
                GetWindowThreadProcessId(h, out uint pid);
                if (!pids.Contains((int)pid) || GetWindow(h, 4 /*GW_OWNER*/) != IntPtr.Zero) return true;
                var title = new StringBuilder(256);
                if (GetWindowText(h, title, title.Capacity) > 0) (IsWindowVisible(h) ? shown : hidden).Add(((int)pid, title.ToString()));
                return true;
            }, IntPtr.Zero);
            shown.AddRange(hidden);
            return shown;
        }

        /// <summary>进程的 exe 路径；管理员权限的进程读不到，返回 null。</summary>
        public static string PathOf(int pid)
        {
            try { using var p = Process.GetProcessById(pid); return p.MainModule?.FileName; } catch { return null; }
        }

        /// <summary>开机以来的 CPU 计时（空闲、总共），两次相减就是这段时间的占用。</summary>
        public static bool CpuTimes(out long idle, out long total)
        {
            bool ok = GetSystemTimes(out idle, out long kernel, out long user);
            total = kernel + user;   // kernel 时间里已经含 idle
            return ok;
        }

        /// <summary>
        /// 让 Windows 按「效率」方式跑本进程（多用小核、不升频率），或者恢复成由系统自己定。
        /// 只管本进程，开出去的程序不受影响。太老的 Windows 不认，返回 false。
        /// </summary>
        public static bool Efficient(bool on)
        {
            const int PowerThrottling = 4; const uint ExecutionSpeed = 1;
            var s = new POWER_THROTTLING { Version = 1, ControlMask = on ? ExecutionSpeed : 0, StateMask = on ? ExecutionSpeed : 0 };
            try { return SetProcessInformation(GetCurrentProcess(), PowerThrottling, ref s, Marshal.SizeOf<POWER_THROTTLING>()); }
            catch (EntryPointNotFoundException) { return false; }
        }

        [StructLayout(LayoutKind.Sequential)] private struct POWER_THROTTLING { public uint Version, ControlMask, StateMask; }
        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetProcessInformation(IntPtr process, int kind, ref POWER_THROTTLING info, int size);
        [StructLayout(LayoutKind.Sequential)] private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }
        [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int count);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, StringBuilder s, int n);
        private delegate bool EachWindow(IntPtr hWnd, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EachWindow each, IntPtr lParam);
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
        [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern IntPtr GetDesktopWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO mi);
        [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    }
}
