using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Threading;
using HarmonyLib;

/// <summary>
/// 每个场景都盯着的一条：后台线程拿着自己的锁，又去等界面线程。界面那边正好也要这把锁时，两头互相等，整个 VPet 卡死。
/// 真撞上要赶在同一刻，平常试不出来，所以不等它卡，看到有人这么写就算不对。
/// 做法：把插件里当锁用的对象都找出来（光秃秃的 object、只读），<c>Dispatcher.Invoke</c> 真要等的时候看这个线程手里拿着哪把。
/// </summary>
internal static partial class Program
{
    private static readonly ConcurrentDictionary<string, string> _stuck = new ConcurrentDictionary<string, string>();
    private static volatile (string name, object gate)[] _gates = Array.Empty<(string, object)>();
    private static (string name, object gate)[] _staticGates;
    private static Timer _gateTimer;

    private static void WatchLocks(object plugin)
    {
        var h = new Harmony("lolischat.rig.locks");
        var waits = typeof(Dispatcher).GetMethods(Any).Where(m => m.Name is "InvokeImpl" or "LegacyInvokeImpl").ToList();
        if (waits.Count == 0) throw new MissingMethodException("Dispatcher 里等界面线程的方法改名了，LockWatch 要跟着改");
        foreach (var m in waits) h.Patch(m, new HarmonyMethod(typeof(Program).GetMethod(nameof(OnWait), Any)));
        // 静态的锁先在界面线程上找好：第一次碰一个类会把它的静态东西建出来，画笔这些建在别的线程上就不能用了
        _staticGates = _mod.GetTypes().Where(t => !t.ContainsGenericParameters && !t.IsEnum && t.Name[0] != '<')
            .SelectMany(t => t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            .Where(f => f.FieldType == typeof(object) && f.IsInitOnly).Select(f => ($"{f.DeclaringType.Name}.{f.Name}", f.GetValue(null))).ToArray();
        _gateTimer = new Timer(_ => { try { _gates = Gates(plugin); } catch (Exception ex) { Console.WriteLine("找锁出错：" + ex.Message); } }, null, 0, 3000);   // 有的东西用到才建
    }

    private static void OnWait(Dispatcher __instance)
    {
        if (__instance.CheckAccess()) return;
        foreach (var (name, gate) in _gates)
            if (Monitor.IsEntered(gate)) _stuck.TryAdd(name, string.Join("\n", Environment.StackTrace.Split('\n').Where(l => l.Contains("LolisChat.")).Take(8)));
    }

    /// <summary>插件里现在有哪些锁：从插件对象出发，顺着自己人的字段和它们放着的列表找一遍，加上静态的。</summary>
    private static (string, object)[] Gates(object plugin)
    {
        var found = new List<(string, object)>(_staticGates);
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var todo = new Queue<object>();
        void Look(FieldInfo f, object on)
        {
            if (f.FieldType.IsValueType || f.FieldType == typeof(string) || f.FieldType.ContainsGenericParameters) return;
            object v = f.GetValue(on);
            if (v == null) return;
            if (f.FieldType == typeof(object) && f.IsInitOnly && v.GetType() == typeof(object)) { if (seen.Add(v)) found.Add(($"{f.DeclaringType.Name}.{f.Name}", v)); }
            else if (Ours(v.GetType()) || v is IList { Count: < 500 }) todo.Enqueue(v);
        }
        todo.Enqueue(plugin);
        while (todo.TryDequeue(out object o))
        {
            if (!seen.Add(o)) continue;
            if (o is IList list) { try { foreach (object x in list) if (x != null && Ours(x.GetType())) todo.Enqueue(x); } catch (InvalidOperationException) { } }   // 正在改的下次再看
            for (var t = o.GetType(); t != null && Ours(t); t = t.BaseType)
                foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)) Look(f, o);
        }
        return found.ToArray();
    }

    private static bool Ours(Type t) => t.Assembly == _mod && !t.IsValueType;

    /// <summary>有就说出来，返回有没有。</summary>
    private static bool Stuck()
    {
        foreach (var (name, where) in _stuck) Console.WriteLine($"不对  拿着锁 {name} 去等界面线程，会卡死（先问好再拿锁）\n{where}");
        return !_stuck.IsEmpty;
    }
}
