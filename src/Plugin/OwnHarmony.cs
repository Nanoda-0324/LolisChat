#nullable enable
using System;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using LolisChat.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 别的 mod 先装上一份旧的 Harmony 时，用我们自己带的那份。
    /// VPet 把所有插件的 dll 装在一处，同名的只认先装上的：先来的 0Harmony 比我们要的旧，我们的就装不进来，一碰补丁整个启动不了。
    /// 平常照旧大家共用一份。不能图省事改个名字各用各的：两份 Harmony 互相不知道对方，改到 VPet 的同一处时，后改的会把先改的冲掉。
    /// </summary>
    internal static class OwnHarmony
    {
        private const string Name = "0Harmony";
        private static readonly object Sync = new object();
        private static bool _ready;
        private static Assembly? _own;

        /// <summary>插件一建起来就叫，要赶在碰到 <see cref="VPetPatches"/> 之前：那边的方法一编译就要用 Harmony。</summary>
        public static void Ready()
        {
            lock (Sync) { if (_ready) return; _ready = true; }
            (AssemblyLoadContext.GetLoadContext(typeof(OwnHarmony).Assembly) ?? AssemblyLoadContext.Default).Resolving += Find;
        }

        /// <summary>.NET 找不到合用的那份时来问；先装上的够新就不会问到这里。</summary>
        private static Assembly? Find(AssemblyLoadContext from, AssemblyName want)
        {
            if (!string.Equals(want.Name, Name, StringComparison.OrdinalIgnoreCase)) return null;
            lock (Sync)
            {
                try
                {
                    if (_own == null)
                    {
                        string file = Path.Combine(Path.GetDirectoryName(typeof(OwnHarmony).Assembly.Location) ?? "", Name + ".dll");
                        if (!File.Exists(file)) return null;
                        _own = new AssemblyLoadContext("LolisChat " + Name).LoadFromAssemblyPath(file);
                        Log.Write($"补丁：别的 mod 先装了一份旧的 Harmony，改用自己带的 {_own.GetName().Version}");
                    }
                    return want.Version == null || _own.GetName().Version >= want.Version ? _own : null;
                }
                catch (Exception ex) { Log.Write("补丁：自己带的 Harmony 没装上 " + ex.Message); return null; }
            }
        }
    }
}
