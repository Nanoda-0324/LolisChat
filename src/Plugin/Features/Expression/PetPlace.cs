using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using VPet_Simulator.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 她在屏幕上的位置：VPet 主窗口、头部/身体区域（VPet 自己的摸头/摸身体判定框）、所在屏幕的工作区。
    /// 坐标都是 WPF 的设备无关单位（DIP）。只在 UI 线程调。
    /// </summary>
    internal static class PetPlace
    {
        public static Window Pet(LolisChatPlugin h) => h.MW as Window ?? Application.Current?.MainWindow;

        /// <summary>她的窗口现在看得见（没最小化、没藏起来）。</summary>
        public static bool Visible(Window pet) => pet != null && pet.IsVisible && pet.WindowState != WindowState.Minimized && pet.ActualWidth > 10;

        /// <summary>
        /// 跟着她的小窗口（伴随层、自己的气泡、脚边状态条）现在能不能弹：她的窗口看得见，而且前台不是全屏（游戏、看片）。
        /// 这些小窗口的所有者是她的窗口，弹出来时 Windows 会把她连同小窗口一起提到最上面，盖到全屏的游戏上。
        /// </summary>
        public static bool CanPopUp(Window pet) => Visible(pet) && !Desktop.IsFullscreen();

        /// <summary>她躲在屏幕边上，只露半个身子。</summary>
        public static bool AtEdge(Main main) => main.DisplayType?.Type is GraphInfo.GraphType.SideHide_Left_Main or GraphInfo.GraphType.SideHide_Left_Rise
            or GraphInfo.GraphType.SideHide_Right_Main or GraphInfo.GraphType.SideHide_Right_Rise;

        /// <summary>躲在屏幕边上的话，走出来站好（和 VPet 里点她一下一样）。</summary>
        public static void ComeOut(Main main)
        {
            if (!AtEdge(main)) return;
            bool left = main.DisplayType.Type is GraphInfo.GraphType.SideHide_Left_Main or GraphInfo.GraphType.SideHide_Left_Rise;
            var c = main.Core.Controller;
            c.MoveWindows((left ? -c.GetWindowsDistanceLeft() : c.GetWindowsDistanceRight()) / c.ZoomRatio, 0);
            main.DisplayCEndtoNomal(main.Core.Graph.FindName(left ? GraphInfo.GraphType.SideHide_Left_Main : GraphInfo.GraphType.SideHide_Right_Main));
        }

        /// <summary>头部区域，她窗口里的坐标；拿不到返回 null。</summary>
        public static Rect? Head(LolisChatPlugin h)
        {
            try { var gc = h.MW.Core.Graph.GraphConfig; return Area(h, gc.TouchHeadLocate, gc.TouchHeadSize); }
            catch { return null; }
        }

        /// <summary>身体区域，她窗口里的坐标；拿不到返回 null。</summary>
        public static Rect? Body(LolisChatPlugin h)
        {
            try { var gc = h.MW.Core.Graph.GraphConfig; return Area(h, gc.TouchBodyLocate, gc.TouchBodySize); }
            catch { return null; }
        }

        private static Rect? Area(LolisChatPlugin h, Point locate, Size size)
        {
            var win = Pet(h);
            if (win == null) return null;
            var grid = h.MW.Main.MainGrid;
            var a = grid.TranslatePoint(locate, win);
            var b = grid.TranslatePoint(new Point(locate.X + size.Width, locate.Y + size.Height), win);
            var r = new Rect(a, b);
            return r.Width > 2 && r.Height > 2 ? r : (Rect?)null;
        }

        /// <summary>窗口内的框 → 屏幕坐标。</summary>
        public static Rect OnScreen(Window pet, Rect inWindow)
        {
            var r = inWindow;
            r.Offset(pet.Left, pet.Top);
            return r;
        }

        /// <summary>她所在那块屏幕的工作区（去掉任务栏）。</summary>
        public static Rect WorkArea(Window pet)
        {
            try
            {
                var hwnd = new WindowInteropHelper(pet).Handle;
                var wa = System.Windows.Forms.Screen.FromHandle(hwnd).WorkingArea;
                var m = PresentationSource.FromVisual(pet)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
                return new Rect(m.Transform(new Point(wa.Left, wa.Top)), m.Transform(new Point(wa.Right, wa.Bottom)));
            }
            catch { return SystemParameters.WorkArea; }
        }

        /// <summary>不抢焦点、不进任务栏和 Alt+Tab 的小窗口（点它也不会把焦点从他正在用的窗口抢走）。</summary>
        public static void NoActivate(Window w, bool clickThrough = false)
        {
            w.SourceInitialized += (_, __) =>
            {
                var hwnd = new WindowInteropHelper(w).Handle;
                long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
                ex |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
                if (clickThrough) ex |= WS_EX_TRANSPARENT | WS_EX_LAYERED;
                SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex));
            };
        }

        private const int GWL_EXSTYLE = -20;
        private const long WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000;
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
    }
}
