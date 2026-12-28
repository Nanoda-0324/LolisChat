using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;

/// <summary>姿势台架的「饿」：饿了、闷了真的来找他说一句；他喂了、他正忙着就不来。几条线怎么算在 CoreTest 里测，拦不拦 VPet 自己买在 floats 台架。</summary>
internal static partial class Program
{
    private static async Task Hungry(object mod, Func<Task> stand, Action<bool, string, string> ok)
    {
        Set(Get(Get(Get(mod, "Settings"), "Body"), "Value"), "IdleActions", false);
        Set(Get(mod, "ProactiveConfig"), "Enabled", false);   // 出的声只能是「来找他」
        _main.Core.Controller = System.Reflection.DispatchProxy.Create<IController, Counting>();   // 数值在动
        var save = _main.Core.Save;
        string log = Directory.GetFiles(_root, "log.txt", SearchOption.AllDirectories).First();
        List<string> Lines(string word) { using var r = new StreamReader(new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)); return r.ReadToEnd().Split('\n').Where(l => l.Contains(word)).ToList(); }
        string Asked() { lock (Bodies) return Bodies.Count == 0 ? "" : string.Join("\n", System.Text.Json.Nodes.JsonNode.Parse(Bodies[^1])["messages"].AsArray().Select(m => (string)m["content"])); }
        string LastLine() => ((System.Collections.IEnumerable)Get(Get(mod, "History"), "Messages")).Cast<object>().Select(m => (string)Get(m, "Content")).LastOrDefault() ?? "";
        async Task Wait(double minutes) { await Ui(() => _main.MsgBar.ForceClose()); await stand(); Forward(minutes * 60); await Task.Delay(1500); }
        async Task<bool> Came(int before) => await Soon(() => Lines("来找他：「").Count > before, 6);

        save.StrengthFood = save.StrengthDrink = save.StrengthMax * 0.9; save.Feeling = save.FeelingMax * 0.8;
        await Wait(2);
        ok(Lines("来找他：").Count == 0, "吃饱喝足、心情也好：不来找", string.Join("\n", Lines("来找他")));

        save.StrengthFood = save.StrengthMax * 0.55; await Wait(2);
        ok(await Came(0) && Asked().Contains("你有点饿了") && Asked().Contains("别直接开口要"), "饱腹 55%：来找他，只露一点", Asked()[^Math.Min(300, Asked().Length)..]);
        ok(await Soon(() => LastLine().Contains("好呀，听你的。")), "…说出来了，也留在聊天记录里", LastLine());
        await Wait(30);
        ok(!await Came(1), "半小时后他还没管：先不催", string.Join("\n", Lines("来找他")));
        await Wait(65);
        ok(await Came(1) && Asked().Contains("别直接开口要") && !Asked().Contains("找过他"), "过了一个半小时还没管：再来，还是只露一点，不提之前找过", Asked()[^Math.Min(300, Asked().Length)..]);
        await Wait(125);
        ok(await Came(2) && Asked().Contains("找过他 2 次") && Asked().Contains("讨点吃的"), "又两个小时没管：这回直说，知道之前找过", Asked()[^Math.Min(300, Asked().Length)..]);

        FakeWindow.Of(((MainPlugin)mod).MW).TookItem(new Food { Name = "虚构的饭", Type = Food.FoodType.Meal, StrengthFood = 10 }, 1, "betterbuy");
        save.StrengthFood = save.StrengthMax * 0.9; await Wait(65);
        ok(!await Came(3), "喂饱了：不来了", string.Join("\n", Lines("来找他")));

        save.Feeling = save.FeelingMax * 0.4; await Wait(65);
        ok(await Came(3) && Asked().Contains("你闷了") && Asked().Contains("别直接开口要"), "心情四成、他半天没理她：来找他陪", Asked()[^Math.Min(300, Asked().Length)..]);
        ok(LastLine().Length > 0 && Lines("出错").Count == 0, "日志里没有报错", string.Join("\n", Lines("出错")));
        save.StrengthDrink = save.StrengthMax * 0.5; _full = true; await Wait(65);
        ok(!await Came(4), "渴了但他在全屏：不来", string.Join("\n", Lines("来找他")));
        _full = false;
        ok(Asked().Length > 0 && (await Command(mod, "吃喝")).Contains("渴，想找他"), "「吃喝」：列出数值、几条线、想不想找他", await Command(mod, "吃喝"));
        await SayAs(mod, "在干嘛呢");
        ok(Asked().Contains("渴了（心里有数就行"), "聊天时她也知道自己渴着", Asked()[^Math.Min(400, Asked().Length)..]);
    }
}
