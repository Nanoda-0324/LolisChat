using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;

/// <summary>
/// 插件协议：拿 examples/HelloLolis 编出来的示例 mod，和真的 LolisChat 装在一起跑一遍。示例先启动（登记先记着），再启动 LolisChat。
///   EXAMPLE=示例 dll PluginRig mods &lt;dll 文件夹&gt; &lt;工作文件夹&gt;
/// </summary>
internal static partial class Program
{
    private static MainPlugin _guest;

    /// <summary>像 VPet 那样：先把示例的 dll 读进来，再叫它 LoadPlugin。</summary>
    private static void GuestFirst(IMainWindow host)
    {
        var dll = Assembly.LoadFrom(Path.GetFullPath(Environment.GetEnvironmentVariable("EXAMPLE") ?? throw new ArgumentException("要给 EXAMPLE=HelloLolis.dll")));
        _guest = (MainPlugin)Activator.CreateInstance(dll.GetType("HelloLolis.HelloPlugin"), host);
        _guest.LoadPlugin();
    }

    private static async Task Mods(object mod)
    {
        void Ok(bool ok, string what, string got = null) { Console.WriteLine((ok ? "通过" : "不对") + "  " + what + (ok || got == null ? "" : "\n    实际：" + got)); if (!ok) _wrong++; }
        var link = _guest.GetType().Assembly.GetType("LolisLink");
        object Link(string name, params object[] args) => link.GetMethod(name, Any).Invoke(null, args);
        int Said(string line) { lock (_opens) return _opens.Count(o => o.Contains(line)); }
        string All() { lock (_opens) return string.Join("｜", _opens); }
        Task Still() => Soon(() => _main.DisplayType.Type == GraphInfo.GraphType.Default, 15);
        async Task<JsonNode> Ask(string text)
        {
            int before = Count();
            Call(Get(mod, "TalkBox"), "Responded", text);
            await Until(() => Count() > before && !(bool)Get(Get(mod, "Agent"), "Busy"));
            lock (Bodies) return JsonNode.Parse(Bodies[before]);
        }
        string Last(JsonNode body) => (string)body["messages"].AsArray().Last(m => (string)m["role"] == "user")["content"];
        string Tools(JsonNode body) => body["tools"]?.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) ?? "";

        Set(Get(Get(Get(mod, "Settings"), "Body"), "Value"), "IdleActions", false);
        await Still();
        Ok((bool)link.GetProperty("Installed", Any).GetValue(null) && (int)link.GetProperty("Version", Any).GetValue(null) == 2 && (bool)link.GetProperty("Ready", Any).GetValue(null), "示例找得到 LolisChat，协议第 2 版");
        string list = await (Task<string>)Call(Get(Get(mod, "Kernel"), "Console"), "RunAsync", "mod接口");
        Ok(new[] { "工具 mod_add_water", "资料 mod:喝水计数器", "实况 喝水计数器", "听事件 喝水计数器" }.All(list.Contains), "LolisChat 启动前登记的，启动后都补上了", list);

        // 加的东西跟着聊天走
        string plain = Last(await Ask("今天好累啊"));
        Ok(!plain.Contains("喝水计数器") && !plain.Contains("杯水"), "没说到、没数过：什么都不带", plain);
        await Still();
        string how = Last(await Ask("喝水计数器怎么用呀"));
        Ok(how.Contains("「喝水计数器怎么用」") && how.Contains("每天的目标是八杯"), "说到了：资料跟着这一轮发出去", how);
        var chat = Get(mod, "ChatTools");
        bool errands = (bool)Get(chat, "Errands");
        await Still();
        Ok(errands == Tools(await Ask("我刚喝了一杯水")).Contains("mod_add_water"), "工具归「小助手」管", "小助手 " + errands);

        // 当场就办的
        await Still();
        await Ui(() => _guest.GetType().GetMethod("Drink").Invoke(_guest, new object[] { 1 }));
        Ok(await Soon(() => Said("第 1 杯，记下啦。") == 1, 25), "照原话说一句，一个字不改", All());
        await Still();
        int asked = Count();
        await Ui(() => _guest.GetType().GetMethod("Drink").Invoke(_guest, new object[] { 1 }));
        await Task.Delay(2500);
        Ok(Said("第 2 杯") == 0 && Count() == asked, "一分钟里第二句：不收，也没花请求", All());
        string after = Last(await Ask("我接着忙了"));
        Ok(after.Contains("他今天喝了 2 杯水"), "数过了：实况里多一句", after);
        bool told; lock (Bodies) told = JsonNode.Parse(Bodies.Last())["messages"].AsArray().Any(m => ((string)m["content"] ?? "").Contains("第 1 杯，记下啦。"));
        Ok(told, "她记得自己说过那句（进了聊天历史）");

        await Still();
        var acts = (string[])await Task.Run(() => Link("Actions"));
        Ok(acts.Length > 0 && !(bool)await Task.Run(() => Link("Act", "没有这个动作")), $"做得出来的动作列得出来（{acts.Length} 个）；不认识的不做");
        Ok(!(bool)await Task.Run(() => Link("Open", "没有这一栏")) && (bool)await Task.Run(() => Link("Open", "回忆册"))
            && await Soon(() => Application.Current.Windows.OfType<Window>().Any(w => w.IsVisible && w.Title.Contains("回忆册"))), "打开主面板的回忆册；没有的栏目返回 false",
            await Ui(() => string.Join("、", Application.Current.Windows.OfType<Window>().Where(w => w.IsVisible).Select(w => w.Title))));
        var now = (IReadOnlyDictionary<string, string>)Link("Status");
        Ok(now["activity"] == "Idle" && now["canSee"] == "true" && now["low"] == "false" && now["quiet"] == "false" && double.Parse(now["morale"], System.Globalization.CultureInfo.InvariantCulture) > 0, "问她现在怎么样", string.Join("；", now));

        // 听她那边的事：聊天内容不外说，抛异常不连累别人
        var heard = new List<string>();
        Link("Listen", "虚构的耳朵", (Action<string, string>)((k, t) => { lock (heard) heard.Add(k + "=" + t); }));
        Link("Listen", "坏耳朵", (Action<string, string>)((_, _) => throw new InvalidOperationException("虚构的错")));
        void Note(string kind, string text) => Call(Get(Get(mod, "Kernel"), "Journal"), "Add", kind, text, null, null);
        Note("life.unknown", "未知内容"); Note("life.start", "开始学习 · 虚构"); Note("talk.user", "虚构的私房话"); Note("bond.quest.done", "完成委托 · 虚构");
        await Task.Delay(400);
        string ears; lock (heard) ears = string.Join("、", heard.OrderBy(h => h));
        Ok(ears == "bond.quest.done=完成委托、life.start=开工", "只收到开工和完成委托的摘要，不含正文、聊天或新类型", ears);
        Ok((bool)Link("Listen", "虚构的耳朵", null) && !(bool)Link("Listen", "虚构的耳朵", null), "不听了就撤掉");

        Console.WriteLine(_wrong == 0 ? "全部通过" : $"有 {_wrong} 条不对");
        if (_wrong > 0) throw new InvalidOperationException("插件协议有不对的");
    }
}
