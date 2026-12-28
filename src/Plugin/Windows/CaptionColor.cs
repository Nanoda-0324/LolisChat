#nullable enable
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace LolisChat.Plugin
{
    /// <summary>窗口最顶上那条系统标题栏的底色（Windows 11 才认，别的版本照系统自己的来）。</summary>
    internal static class CaptionColor
    {
        private const int Caption = 35, Words = 36, SystemDefault = -1;   // DWMWA_CAPTION_COLOR、DWMWA_TEXT_COLOR；0xFFFFFFFF = 系统自己的

        /// <summary>换上；null = 换回系统的。窗口还没有句柄时等有了再换。</summary>
        public static void Set(Window window, Color? back, Color words)
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero) return;
            Put(handle, Caption, back is { } c ? Pack(c) : SystemDefault);
            Put(handle, Words, back == null ? SystemDefault : Pack(words));
        }

        private static int Pack(Color c) => c.R | c.G << 8 | c.B << 16;

        private static void Put(IntPtr handle, int what, int value)
        {
            try { DwmSetWindowAttribute(handle, what, ref value, sizeof(int)); }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr handle, int attribute, ref int value, int size);
    }
}
