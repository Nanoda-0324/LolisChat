using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

/// <summary>
/// 接 LolisChat 的一层薄壳，整个文件抄进你的 mod 就能用：不用引用 LolisChat.dll，他没装 LolisChat 时每个方法都安静地什么也不做。
/// 每样是什么意思、有什么限制，看 docs/改装指南.md 的「插件协议」。
/// </summary>
internal static class LolisLink
{
    /// <summary>装了 LolisChat 没有。VPet 先把所有 mod 的 dll 都读进来才叫 LoadPlugin，所以从 LoadPlugin 起就问得准。</summary>
    public static bool Installed => Api != null;
    /// <summary>协议第几版；没装是 0。</summary>
    public static int Version => (int?)Api?.GetField("Version")?.GetValue(null) ?? 0;
    /// <summary>LolisChat 启动好了没有（登记类的不用等它，会先记着）。</summary>
    public static bool Ready => (bool?)Api?.GetProperty("Ready")?.GetValue(null) ?? false;

    // ---- 给她加东西（第 1 版起） ----

    /// <summary>给她的聊天加一个工具；他开着「小助手」时她才用得上。</summary>
    public static bool RegisterTool(string owner, string name, string description, string parametersJsonSchema, Func<string, string> execute, string keywords = null) =>
        Call("RegisterTool", false, owner, name, description, parametersJsonSchema, execute, keywords);
    public static bool UnregisterTool(string name) => Call("UnregisterTool", false, name);
    /// <summary>往知识库放一段资料；空字符串等于撤回。</summary>
    public static bool SetKnowledge(string owner, string text) => Call("SetKnowledge", false, owner, text);
    /// <summary>每轮聊天的实况里加一句；传 null 等于撤回。</summary>
    public static bool SetStateLine(string owner, Func<string> line) => Call("SetStateLine", false, owner, line);
    /// <summary>请她找机会用自己的口吻说一件事（要花一次小请求）。</summary>
    public static bool Suggest(string owner, string what) => Call("Suggest", false, owner, what);

    // ---- 当场就办（第 2 版起，不花钱） ----

    /// <summary>照原话说一句，可以一起做个动作。</summary>
    public static bool Say(string owner, string text, string action = null) => Call("Say", false, owner, text, action);
    public static bool Act(string action) => Call("Act", false, action);
    public static string[] Actions() => Call("Actions", Array.Empty<string>());
    /// <summary>打开主面板的一栏：聊天、回忆册、相册、她的一天、日历、小铺、工作台、设置（小铺关着返回 false）。</summary>
    public static bool Open(string page) => Call("Open", false, page);
    public static IReadOnlyDictionary<string, string> Status() => Call<IReadOnlyDictionary<string, string>>("Status", new Dictionary<string, string>());
    /// <summary>她那边有事时叫你一声（种类, 说明）；在后台线程上来。传 null 等于不听了。</summary>
    public static bool Listen(string owner, Action<string, string> heard) => Call("Listen", false, owner, heard);

    private static Type _api;
    private static Type Api => _api ??= AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "LolisChat")?.GetType("LolisChat.LolisChatApi");

    /// <summary>没装、版本太旧没有这个方法：返回 otherwise。</summary>
    private static T Call<T>(string method, T otherwise, params object[] args)
    {
        try { return Api?.GetMethod(method, BindingFlags.Public | BindingFlags.Static)?.Invoke(null, args) is T got ? got : otherwise; }
        catch { return otherwise; }
    }
}
