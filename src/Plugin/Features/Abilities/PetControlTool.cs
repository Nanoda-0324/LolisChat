using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;

namespace LolisChat.Plugin
{
    internal static class PetActions
    {
        public enum WakeResult { Woke, Ill, NotAsleep }

        /// <summary>
        /// 叫醒睡着的她：走法同 VPet 菜单里再点一次「睡觉」（状态改回平常、播起床动画）。
        /// 生病时 VPet 菜单也不让叫醒，照它的规矩不动。只在界面线程调。
        /// </summary>
        public static WakeResult Wake(Main m)
        {
            if (m.State != Main.WorkingState.Sleep) return WakeResult.NotAsleep;
            if (m.Core.Save.Mode == IGameSave.ModeType.Ill) return WakeResult.Ill;
            m.State = Main.WorkingState.Nomal;
            m.Display(GraphInfo.GraphType.Sleep, GraphInfo.AnimatType.C_End, m.DisplayNomal);
            return WakeResult.Woke;
        }
    }

    /// <summary>M1 只做最常用的三个：睡、醒、看状态。工作/学习/玩耍列表留到 M2。</summary>
    internal sealed class PetControlTool : ITool
    {
        private readonly IMainWindow _mw;
        public PetControlTool(IMainWindow mw) { _mw = mw; }

        public string Name => "control_pet";
        public bool AlwaysInChat => true;
        public string Description => "管你自己的身体：sleep 你去睡，wakeup 你醒来，check 看你自己的体力、饱腹、心情这些数值。是他困了、他要去睡，不用调。";
        public string ParametersSchema =>
@"{""type"":""object"",""properties"":{""action"":{""type"":""string"",""enum"":[""sleep"",""wakeup"",""check""]}},""required"":[""action""]}";

        public async Task<string> ExecuteAsync(JsonElement args, CancellationToken ct)
        {
            string action = ToolRegistry.Str(args, "action", "");
            return await _mw.Dispatcher.InvokeAsync(() =>
            {
                var main = _mw.Main;
                switch (action)
                {
                    case "sleep":
                        if (main.State == Main.WorkingState.Work) return "正在干活，先别睡（要睡先 stop_activity）。";
                        if (main.State == Main.WorkingState.Travel) return "你在旅行的路上，睡下旅行就停了。没睡。真要睡，让他先在旅行界面里点暂停或者回家。";
                        main.DisplaySleep(true);
                        return "已经躺下了。";
                    case "wakeup":
                        switch (PetActions.Wake(main))
                        {
                            case PetActions.WakeResult.Woke: return "醒了。";
                            case PetActions.WakeResult.Ill: return "你在生病，VPet 不让起来，先躺着吧。";
                        }
                        if (main.State == Main.WorkingState.Nomal) main.DisplayToNomal();   // 只是在打盹的动画：收掉
                        return main.State == Main.WorkingState.Work ? "你醒着呢，正在干活。" : "你本来就醒着。";
                    case "check":
                        var s = main.Core.Save;
                        return $"等级 {s.Level}，金钱 {s.Money:F0}，体力 {s.Strength:F0}/{s.StrengthMax:F0}，饱腹 {s.StrengthFood:F0}，口渴 {s.StrengthDrink:F0}，心情 {s.Feeling:F0}/{s.FeelingMax:F0}，好感 {s.Likability:F0}/{s.LikabilityMax:F0}";
                    default:
                        return "不认识的动作：" + action;
                }
            }).Task.ConfigureAwait(false);
        }
    }
}
