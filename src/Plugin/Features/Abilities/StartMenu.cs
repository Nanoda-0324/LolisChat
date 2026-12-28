using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using Microsoft.Win32;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 开始菜单里的程序和网址：读两处开始菜单的快捷方式，哪些收由 <see cref="OpenCatalog.Accept"/>（.lnk）、<see cref="UrlShortcut.Entry"/>（.url，Steam 游戏多是这种）定。
    /// 只读，不改任何东西。
    /// </summary>
    internal static class StartMenu
    {
        /// <summary>.url 都很小，比这大的不是。</summary>
        private const int MaxUrlFile = 64 * 1024;

        /// <summary>扫一遍（一两百个快捷方式，不到一秒）。</summary>
        public static List<OpenEntry> Scan()
        {
            var found = new List<OpenEntry>();
            OnSta(() => ScanInto(found), "开始菜单没读成");
            return found;
        }

        /// <summary>这个快捷方式打开的是 VPet 自己。收藏里能写任意文件，光看文件名看不出来。</summary>
        public static bool StartsVPet(string file)
        {
            bool yes = false;
            string ext = Path.GetExtension(file);
            if (ext.Equals(".url", StringComparison.OrdinalIgnoreCase)) OnSta(() => yes = UrlShortcut.StartsVPet(UrlShortcut.Steam(ReadUrl(file))), "快捷方式没读成");
            else if (ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase))
                OnSta(() => yes = Resolve(file) is var (target, args) && (OpenCatalog.IsVPet(target) || Path.GetFileName(target).Equals("steam.exe", StringComparison.OrdinalIgnoreCase) && UrlShortcut.StartsVPet(args)), "快捷方式没读成");
            return yes;
        }

        /// <summary>读快捷方式的 COM 要单线程套间，所以自己开一条线程。</summary>
        private static void OnSta(Action read, string failed)
        {
            var t = new Thread(() =>
            {
                try { read(); }
                catch (Exception ex) { Log.Write("小助手：" + failed + " " + ex.Message); }
            }) { IsBackground = true, Name = "LolisChat 快捷方式" };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
        }

        /// <summary>他自己的和所有用户共用的两处。</summary>
        private static IEnumerable<string> Folders() => new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms }.Select(Environment.GetFolderPath);

        private static string ReadUrl(string file) => new FileInfo(file).Length > MaxUrlFile ? null : UrlShortcut.Read(File.ReadAllText(file));

        private static void ScanInto(List<OpenEntry> found)
        {
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var all = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
            bool steam;
            using (var key = Registry.ClassesRoot.OpenSubKey("steam")) steam = key != null;   // Steam 卸了，图标可能还在：点了没反应
            foreach (string dir in Folders())
            {
                if (dir.Length == 0 || !Directory.Exists(dir)) continue;
                foreach (string lnk in Directory.EnumerateFiles(dir, "*.lnk", all))
                {
                    try
                    {
                        var (target, args) = Resolve(lnk);
                        string file = Path.GetFileNameWithoutExtension(lnk), shown = DisplayName(lnk) ?? file;
                        if (OpenCatalog.Accept(file, target, args, windows) is not OpenKind kind || OpenCatalog.Accept(shown, target, args, windows) == null) continue;
                        found.Add(new OpenEntry(kind, shown, lnk, shown == file ? null : new[] { file }, target + " " + args));
                    }
                    catch (Exception) { }   // 坏的快捷方式：跳过这一个
                }
                foreach (string url in Directory.EnumerateFiles(dir, "*.url", all))
                {
                    try
                    {
                        string file = Path.GetFileNameWithoutExtension(url);
                        if (UrlShortcut.Entry(DisplayName(url) ?? file, file, ReadUrl(url)) is { } e && (steam || !e.IsSteam)) found.Add(e);
                    }
                    catch (Exception) { }
                }
            }
            // Win11 把这两个换成了应用商店版，开始菜单里没有快捷方式；系统目录里的老名字还在，照样能开
            foreach (var (name, exe) in new[] { ("记事本", "notepad"), ("计算器", "calc") })
            {
                string path = Path.Combine(windows, "System32", exe + ".exe");
                if (File.Exists(path)) found.Add(new OpenEntry(OpenKind.Program, name, path, new[] { exe }, path + " "));
            }
        }

        /// <summary>开始菜单上显示的名字：系统自带的程序，文件名是英文，显示的是中文。</summary>
        private static string DisplayName(string file)
        {
            var info = new ShFileInfo();
            string ext = Path.GetExtension(file);
            return SHGetFileInfo(file, 0, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), 0x200 /* SHGFI_DISPLAYNAME */) == IntPtr.Zero || string.IsNullOrWhiteSpace(info.DisplayName)
                ? null : info.DisplayName.EndsWith(ext, StringComparison.OrdinalIgnoreCase) ? info.DisplayName.Substring(0, info.DisplayName.Length - ext.Length) : info.DisplayName;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ShFileInfo
        {
            public IntPtr Icon;
            public int IconIndex;
            public uint Attributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHGetFileInfoW")]
        private static extern IntPtr SHGetFileInfo(string path, uint attributes, ref ShFileInfo info, uint size, uint flags);

        private static (string target, string args) Resolve(string lnk)
        {
            var link = (IShellLinkW)new ShellLink();
            try
            {
                ((IPersistFile)link).Load(lnk, 0);
                var path = new StringBuilder(1024);
                link.GetPath(path, path.Capacity, IntPtr.Zero, 0);
                var args = new StringBuilder(2048);
                link.GetArguments(args, args.Capacity);
                return (path.ToString(), args.ToString().Trim());
            }
            finally { Marshal.FinalReleaseComObject(link); }
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLink { }

        // 只用得到前面几个方法，但顺序要和系统的接口一致
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        private interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, IntPtr findData, uint flags);
            void GetIDList(out IntPtr idList);
            void SetIDList(IntPtr idList);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int max);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int max);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int max);
        }
    }
}
