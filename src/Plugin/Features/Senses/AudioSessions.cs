using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using LolisChat.Kernel.Time;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 哪些进程正在出声：走 Windows 的音频会话（Core Audio），枚举所有播放设备上的会话，
    /// 会话处于「活动」状态、且音量峰值不是 0 才算在出声（暂停了的播放器窗口标题还挂着歌名，但没声音）。
    /// 歌与歌之间、或者一段很轻的前奏会短暂没声：记下每个进程最后一次出声的时间，Grace 秒内都算在放。
    /// 只读，不改任何音量。出错时返回空（当作没在放）。
    /// </summary>
    internal static class AudioSessions
    {
        public const double Grace = 20;
        private static readonly Dictionary<string, DateTime> _lastAudible = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private static readonly object _sync = new object();

        /// <summary>名字以 processName 开头的进程最近（Grace 秒内）出过声。会现采一次。</summary>
        public static bool Audible(string processName)
        {
            var now = DateTime.Now;
            Sample(now);
            lock (_sync)
                foreach (var kv in _lastAudible)
                    if (kv.Key.StartsWith(processName, StringComparison.OrdinalIgnoreCase) && (now - kv.Value).TotalSeconds <= Grace) return true;
            return false;
        }

        private static DateTime _lastSample = DateTime.MinValue;

        /// <summary>采一次：间隔不到 2 秒的重复调用直接用上次的结果。峰值连取三次（隔 40 毫秒），取最大。</summary>
        private static void Sample(DateTime now)
        {
            lock (_sync)
            {
                if (Later.Within(_lastSample, now, TimeSpan.FromSeconds(2))) return;
                _lastSample = now;
            }
            var loud = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                for (int round = 0; round < 3; round++)
                {
                    foreach (var name in AudibleNow()) loud.Add(name);
                    if (round < 2) Thread.Sleep(40);
                }
            }
            catch (Exception ex) { Core.Log.Write("音频会话读取失败：" + ex.Message); return; }
            lock (_sync) foreach (var n in loud) _lastAudible[n] = now;
        }

        /// <summary>这一刻在出声的进程名。</summary>
        private static List<string> AudibleNow()
        {
            var names = new List<string>();
            IMMDeviceEnumerator enumerator = null;
            IMMDeviceCollection devices = null;
            try
            {
                // 这个对象整个进程只有一个。别的 mod 带的旧版 NAudio 正占着时，用自己声明的类去 new 会转换失败，一直当没人出声；按编号建、只转接口就没事
                enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(MMDeviceEnumeratorId));
                if (enumerator.EnumAudioEndpoints(0 /*eRender*/, 1 /*DEVICE_STATE_ACTIVE*/, out devices) != 0 || devices == null) return names;
                devices.GetCount(out int count);
                for (int d = 0; d < count; d++)
                {
                    IMMDevice dev = null;
                    IAudioSessionManager2 mgr = null;
                    IAudioSessionEnumerator sessions = null;
                    try
                    {
                        if (devices.Item(d, out dev) != 0 || dev == null) continue;
                        var iid = typeof(IAudioSessionManager2).GUID;
                        if (dev.Activate(ref iid, 23 /*CLSCTX_ALL*/, IntPtr.Zero, out object o) != 0 || o == null) continue;
                        mgr = (IAudioSessionManager2)o;
                        if (mgr.GetSessionEnumerator(out sessions) != 0 || sessions == null) continue;
                        sessions.GetCount(out int n);
                        for (int i = 0; i < n; i++)
                        {
                            IAudioSessionControl2 ctl = null;
                            try
                            {
                                if (sessions.GetSession(i, out ctl) != 0 || ctl == null) continue;
                                ctl.GetState(out int state);
                                if (state != 1 /*AudioSessionStateActive*/) continue;
                                if (!(ctl is IAudioMeterInformation meter) || meter.GetPeakValue(out float peak) != 0 || peak < 0.0005f) continue;
                                ctl.GetProcessId(out uint pid);
                                if (pid == 0) continue;
                                try { using var p = Process.GetProcessById((int)pid); names.Add(p.ProcessName); } catch { }
                            }
                            finally { Release(ctl); }
                        }
                    }
                    finally { Release(sessions); Release(mgr); Release(dev); }
                }
            }
            finally { Release(devices); Release(enumerator); }
            return names;
        }

        private static void Release(object o) { try { if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o); } catch { } }

        // ---- Core Audio 接口（只声明用到的，前面的方法占位保住虚表顺序）----

        private static readonly Guid MMDeviceEnumeratorId = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int Item(int index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        }

        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionManager2
        {
            [PreserveSig] int GetAudioSessionControl(IntPtr sessionGuid, int flags, out IntPtr control);
            [PreserveSig] int GetSimpleAudioVolume(IntPtr sessionGuid, int flags, out IntPtr volume);
            [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
        }

        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionEnumerator
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int GetSession(int index, out IAudioSessionControl2 session);
        }

        [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionControl2
        {
            // IAudioSessionControl
            [PreserveSig] int GetState(out int state);
            [PreserveSig] int GetDisplayName(out IntPtr name);
            [PreserveSig] int SetDisplayName(IntPtr name, IntPtr context);
            [PreserveSig] int GetIconPath(out IntPtr path);
            [PreserveSig] int SetIconPath(IntPtr path, IntPtr context);
            [PreserveSig] int GetGroupingParam(out Guid param);
            [PreserveSig] int SetGroupingParam(IntPtr param, IntPtr context);
            [PreserveSig] int RegisterAudioSessionNotification(IntPtr client);
            [PreserveSig] int UnregisterAudioSessionNotification(IntPtr client);
            // IAudioSessionControl2
            [PreserveSig] int GetSessionIdentifier(out IntPtr id);
            [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
            [PreserveSig] int GetProcessId(out uint pid);
        }

        [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioMeterInformation
        {
            [PreserveSig] int GetPeakValue(out float peak);
        }
    }
}
