using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;

/// <summary>假的 VPet 主窗口：只给插件启动和聊天用得到的几样，别的一律返回空。</summary>
public class FakeWindow : DispatchProxy
{
    private readonly Dictionary<string, object> _values = new Dictionary<string, object>();
    public readonly List<MainPlugin> Plugins = new List<MainPlugin>();
    /// <summary>VPet 报「她拿了一件东西、从哪来的」时要叫的。</summary>
    public Action<Food, int, string> TookItem;
    /// <summary>VPet 的设置窗口（真的在 MainWindow 上，没进接口，插件按名字找）；要用的场景自己放一个替身。</summary>
    public object winSetting { get; set; }
    /// <summary>上一次打开照片图库时要找的字。</summary>
    public string Searched;

    public static FakeWindow Of(IMainWindow w) => (FakeWindow)(object)w;
    /// <summary>某个属性以后都返回这个；给 Func&lt;object&gt; 就是每次现问。</summary>
    public void Give(string property, object value) => _values["get_" + property] = value;

    /// <param name="pet">要真的 VPet 主控件时，拿数据做一个；不给就是空壳。</param>
    public static IMainWindow Create(Dispatcher ui, Func<GameCore, Main> pet = null, List<System.IO.DirectoryInfo> mods = null)
    {
        var w = Create<IMainWindow, FakeWindow>();
        var f = Of(w);
        var core = new GameCore { Save = new GameSave("小测"), Graph = (GraphCore)RuntimeHelpers.GetUninitializedObject(typeof(GraphCore)) };
        foreach (var x in typeof(GraphCore).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            if (x.FieldType.IsGenericType && x.FieldType.GetConstructor(Type.EmptyTypes) != null) x.SetValue(core.Graph, Activator.CreateInstance(x.FieldType));
        f._values["get_Dispatcher"] = ui;
        f._values["get_Core"] = core;
        f._values["get_Main"] = pet?.Invoke(core) ?? RuntimeHelpers.GetUninitializedObject(typeof(Main));
        if (pet != null) f._values["get_MODPath"] = mods;
        f._values["get_Plugins"] = f.Plugins;
        f._values["get_Set"] = Create<ISetting, Quiet>();
        return w;
    }

    protected override object Invoke(MethodInfo m, object[] args)
    {
        if (_values.TryGetValue(m.Name, out var v)) return v is Func<object> live ? live() : v;
        if (m.Name == "add_Event_TakeItemHandle") { TookItem += (Action<Food, int, string>)args[0]; return null; }
        if (m.Name == "ShowGallery") { Searched = (string)args[0] ?? "（整个图库）"; return null; }
        if (m.Name == "get_TalkBoxCurr") return ((List<ITalkAPI>)Invoke(typeof(IMainWindow).GetProperty("TalkAPI").GetMethod, null)).LastOrDefault();
        return _values[m.Name] = Quiet.Default(m.ReturnType);
    }
}

/// <summary>VPet 的设置，「自动购买」开着，别的都是默认值。</summary>
public class AutoShopping : Quiet
{
    public static ISetting On() => Create<ISetting, AutoShopping>();

    protected override object Invoke(MethodInfo m, object[] args) => m.Name == "get_AutoBuy" ? true : base.Invoke(m, args);
}

/// <summary>什么都不做的假接口：返回默认值，列表给空的。</summary>
public class Quiet : DispatchProxy
{
    protected override object Invoke(MethodInfo m, object[] args) => Default(m.ReturnType);

    public static object Default(Type t)
    {
        if (t == typeof(void)) return null;
        if (t.IsValueType) return Activator.CreateInstance(t);
        if (t == typeof(string)) return "";
        if (t.IsGenericType && t.IsInterface && t.GetGenericTypeDefinition() == typeof(IEnumerable<>)) return Array.CreateInstance(t.GetGenericArguments()[0], 0);
        return t.IsGenericType && t.GetConstructor(Type.EmptyTypes) != null ? Activator.CreateInstance(t) : null;
    }
}
