#nullable enable
using System;
using System.Reflection;
using VPet_Simulator.Windows.Interface;

namespace LolisChat.Plugin
{
    /// <summary>
    /// VPet 存档里的统计数（摸头次数这类，成就看它们）。反射读写：统计表的类型连着 LinePutScript，
    /// 直接引用就得硬绑它的版本（同 SaveSwapModule 的做法）。读写不了就什么也不做。只在 UI 线程调。
    /// </summary>
    internal static class VPetStats
    {
        private static MethodInfo? _get, _set;

        /// <summary>某项统计 +n。返回加完的值；做不了返回 null。</summary>
        public static int? Add(IMainWindow mw, string name, int n = 1)
        {
            try
            {
                object? save = mw.GetType().GetProperty("GameSavesData")?.GetValue(mw);
                object? stats = save?.GetType().GetField("Statistics")?.GetValue(save) ?? save?.GetType().GetProperty("Statistics")?.GetValue(save);
                if (stats == null) return null;
                var t = stats.GetType();
                _get ??= t.GetMethod("GetInt", new[] { typeof(string), typeof(int) });
                _set ??= t.GetMethod("SetInt", new[] { typeof(string), typeof(int) });
                if (_get == null || _set == null) return null;
                int v = (int)_get.Invoke(stats, new object[] { name, 0 })! + n;
                _set.Invoke(stats, new object[] { name, v });
                return v;
            }
            catch { return null; }
        }

        /// <summary>某项统计现在是多少（秒数这类大的也行）；读不了返回 null。</summary>
        public static long? Get(IMainWindow mw, string name)
        {
            try
            {
                object? save = mw.GetType().GetProperty("GameSavesData")?.GetValue(mw);
                object? stats = save?.GetType().GetField("Statistics")?.GetValue(save) ?? save?.GetType().GetProperty("Statistics")?.GetValue(save);
                return stats?.GetType().GetMethod("GetInt64", new[] { typeof(string), typeof(long) })?.Invoke(stats, new object[] { name, 0L }) as long?;
            }
            catch { return null; }
        }

        /// <summary>兼容检查用：统计表和它的 GetInt / SetInt 在不在。</summary>
        public static bool Available(IMainWindow mw)
        {
            try
            {
                object? save = mw.GetType().GetProperty("GameSavesData")?.GetValue(mw);
                object? stats = save?.GetType().GetField("Statistics")?.GetValue(save) ?? save?.GetType().GetProperty("Statistics")?.GetValue(save);
                var t = stats?.GetType();
                return t?.GetMethod("GetInt", new[] { typeof(string), typeof(int) }) != null && t.GetMethod("SetInt", new[] { typeof(string), typeof(int) }) != null;
            }
            catch { return false; }
        }
    }
}
