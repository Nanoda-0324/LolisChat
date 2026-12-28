using System;
using System.Runtime.InteropServices;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 关显示器（和按显示器的电源键差不多，动一下键鼠就亮）：广播 WM_SYSCOMMAND / SC_MONITORPOWER。
    /// 用 SendMessageTimeout 加 SMTO_ABORTIFHUNG，有窗口挂住了也不干等。
    /// </summary>
    internal static class DisplayPower
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);

        private static readonly IntPtr Broadcast = (IntPtr)0xffff;
        private const uint WM_SYSCOMMAND = 0x0112, SC_MONITORPOWER = 0xF170, SMTO_ABORTIFHUNG = 0x0002;

        /// <summary>关屏。返回有没有窗口接到这条消息（最多试三次）。别在界面线程上调。</summary>
        public static bool Off()
        {
            for (int i = 0; i < 3; i++)
            {
                if (SendMessageTimeout(Broadcast, WM_SYSCOMMAND, (IntPtr)SC_MONITORPOWER, (IntPtr)2, SMTO_ABORTIFHUNG, 800, out _) != IntPtr.Zero) return true;
                System.Threading.Thread.Sleep(400);
            }
            return false;
        }
    }
}
