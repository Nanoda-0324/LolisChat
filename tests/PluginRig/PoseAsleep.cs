using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;
using PetMain = VPet_Simulator.Core.Main;

/// <summary>pose 睡 里的一段：她睡着时叫她玩、派她干活、用玩具，都回绝，只冒气泡，她接着睡；日程表到点开的不拦；聊天记录里的小字。</summary>
internal static partial class Program
{
    private static async Task Refuses(object mod, Action fresh, Action<bool, string, string> ok)
    {
        var journal = Get(Get(mod, "Kernel"), "Journal");
        List<string> Notes() => ((IEnumerable)Call(journal, "Recent", 500, new[] { "note.sys" })).Cast<object>().Select(e => (string)Get(e, "Text")).ToList();
        bool Asleep() => _main.State == PetMain.WorkingState.Sleep;
        bool Down() => Asleep() && _main.DisplayType is { Type: GraphInfo.GraphType.Sleep, Animat: GraphInfo.AnimatType.B_Loop };
        string Says() => _main.MsgBar is MessageBar bar ? bar.TText.Text : "";
        async Task Sleeps(string what, string line)
        {
            bool said = await Soon(() => Says() == line, 6);
            ok(said, what + "：气泡 " + line, await Ui(Says));
            await Task.Delay(1500);
            ok(await Ui(Down) && !new[] { "sleeppeek", "sleeptalk", "dreamtalk", "Default" }.Any(Played().Contains), "…一直睡着：不睁眼、不说梦话、不起身", Played());
        }

        fresh(); bool started = await Ui(() => _main.StartWork(new GraphHelper.Work { Name = "虚构的活", Type = GraphHelper.Work.WorkType.Work, Graph = "study", MoneyBase = 1, Time = 10 }));
        ok(!started && await Ui(Asleep) && _workChecked == 0, "从菜单派她去干活：没去（VPet 后来写的检查没把我们的盖掉）", _main.State + "，问过 VPet " + _workChecked + " 次");
        await Sleeps("派她干活", "（她睡着了，等她醒了再去）");

        Task Use(string name, string kind) => Ui(() => { new Item { Name = name, ItemType = kind }.Use(null); return 0; });
        await Soon(() => Item.UseAction["Toy"].Count == 2, 3);   // 等 VPet 登记完才插进去的
        fresh(); await Use("虚构的逗猫棒", "Toy");
        ok(!_usedByVPet.Contains("虚构的逗猫棒"), "用玩具：我们先接下了，VPet 不播玩的动画", string.Join("、", _usedByVPet));
        await Sleeps("用玩具", "（她睡着了，等她醒了再玩）");

        await Use("指南针", "Tool"); await Use("虚构的工具", "Tool");
        ok(!_usedByVPet.Contains("指南针") && _usedByVPet.Contains("虚构的工具"), "用指南针也回绝；别的工具照用", string.Join("、", _usedByVPet));

        fresh(); Call(Get(mod, "Play"), "Open", T("LolisChat.Features.Play.Games").GetField("Rps").GetValue(null));
        await Sleeps("叫她玩小游戏", "（她睡着了，等她醒了再玩）");
        int hints = Notes().Count(t => t.StartsWith("提示 · 如需执行此操作"));
        ok(hints == 1, "聊天记录里那行「如需执行此操作」只插了一次", string.Join("｜", Notes()));
        Forward(10); await Task.Delay(1500);
        ok(Notes().Count(t => t.StartsWith("提示 · 她睡着了")) == 2, "…回绝的那两种话也记进了小字，连着的不重复", string.Join("｜", Notes()));
    }
}
