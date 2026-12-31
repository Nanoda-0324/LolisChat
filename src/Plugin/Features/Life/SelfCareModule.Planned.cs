#nullable enable
using System;
using System.Linq;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Life;
using VPet_Simulator.Core;

namespace LolisChat.Plugin
{
    /// <summary>日程到点让她去做一件事的结果：去了 / 这会儿不行，过会儿再看 / 今天不去了。</summary>
    internal enum Going { Went, Wait, No }

    /// <summary>
    /// 日程到点了（<see cref="TimetableModule"/> 来叫）：开工前看什么、没套餐时来问他，都和她自己挑活共用一套。
    /// 照日程去的工作、学习也算自动，要套餐、照套餐抽成；没套餐就问他，他点了头才去。
    /// </summary>
    internal sealed partial class SelfCareModule
    {
        private (ActOption o, string slot, TaskCompletionSource<(Going, string?)> done, Func<bool> still)? _planned;
        /// <summary>日程上的这一条他点过头了，那会儿没开起来：接着试，不再问一遍。只认这一条，后面同名的另问。</summary>
        private sealed record Nod(string Slot, DateTime At);
        private volatile Nod? _nodded;
        private const double NodMinutes = 60;

        private bool Nodded(string slot) => _nodded is { } n && n.Slot == slot && (_k.Clock.Now - n.At).TotalMinutes is >= 0 and < NodMinutes;

        /// <summary>她这会儿为什么开不了工；能开是 null。界面线程上调。</summary>
        private string? Busy()
        {
            if (VPetTravel.Now(MW)?.Unfinished == true) return "她在旅行";   // 停在半路、等他看故事也算：她开了活，他就接不上了
            if (MW.ScheduleTask?.IsOn == true) return "VPet 的日程表已开启";
            if (MW.Core.Save?.Mode == IGameSave.ModeType.Ill) return "她病了";   // 硬开，VPet 会弹一个窗口出来
            return MW.Main.State switch
            {
                Main.WorkingState.Sleep => "她在睡觉",
                Main.WorkingState.Travel => "她在旅行",
                Main.WorkingState.Work => $"她在忙「{DisplayName(MW.Main.NowWork)}」",
                Main.WorkingState.Nomal => _host.Pose?.Staying != null ? "她正蹲着" : null,   // 等她起来，别从地上直接拽去干活
                _ => "她在忙别的",
            };
        }

        /// <summary>去做日程上的这件。要问他的，等他答了（或者没理、没问成）才回来。why 是没去成的原因，日历上给他看。</summary>
        /// <param name="slot">日程上的哪一条（同名的能排好几条，点头只算这一条的）。</param>
        /// <param name="still">日程上还有没有这条：问到一半被删了、换掉了，就不问了。</param>
        private async Task<(Going going, string? why)> GoPlannedAsync(string name, string slot, Func<bool> still)
        {
            Task<(Going, string?)>? asking = null;
            var r = await MW.Dispatcher.InvokeAsync(() => GoPlanned(name, slot, still, out asking)).Task.ConfigureAwait(false);
            return asking == null ? r : await asking.ConfigureAwait(false);
        }

        private (Going, string?) GoPlanned(string name, string slot, Func<bool> still, out Task<(Going, string?)>? asking)
        {
            asking = null;
            if (!still()) return (Going.Wait, "日程里已经没有这一条");
            var now = _k.Clock.Now;
            var save = MW.Core.Save!;
            var o = Options().FirstOrDefault(x => x.Name == name);
            if (o == null) return (Going.No, "现在没有这项活动");
            if (_host.Pet.Current is { } doing && DisplayName(doing) == name) return (Going.Went, null);   // 正好在做：就算这条
            if (Busy() is string busy) return (Going.Wait, busy);
            if (o.LevelLimit > save.Level) return (Going.No, $"需要 {o.LevelLimit} 级");   // 等级不够硬开，VPet 也会弹窗口
            if (save.StrengthFood < save.StrengthMax * _cfg.HungerFloor || save.StrengthDrink < save.StrengthMax * _cfg.HungerFloor) return (Going.Wait, "她饿了或渴了");
            if (_host.Play?.Playing == true) return (Going.Wait, "你们在玩游戏");
            if (_host.Agent.Busy || !_logic.Quiet(_cfg, now)) return (Going.Wait, "你们在说话");

            SchedulePass.Renew(MW);
            bool nodded = Nodded(slot);
            if (!nodded && SchedulePass.Read(MW).WhyNot(o.Kind, o.LevelLimit) is string no)
            {
                if (_ask.Asking != null || _ask.Resting(now) || !Askable()) return (Going.Wait, no + "，没能来问你");
                var done = new TaskCompletionSource<(Going, string?)>(TaskCreationOptions.RunContinuationsAsynchronously);
                _planned = (o, slot, done, still);   // 先记下再问：问完马上有结果也接得住
                if (!Ask(o, now, planned: true)) { _planned = null; return (Going.Wait, no + "，没能来问你"); }
                asking = done.Task;
                Log.Write($"日程：「{o.Name}」到点了（{no}），来问他");
                return default;
            }
            if (!StartOption(o, nodded ? ActSource.Agreed : ActSource.Planned, out string how)) return (Going.Wait, "VPet 没有让她开始");
            _nodded = null;
            _logic.ResetRests();
            Log.Write($"日程：到点了，去{SelfCareLogic.KindName(o.Kind)}「{o.Name}」{how}");
            return (Going.Went, null);
        }

        /// <summary>来问他的那件有结果了：是日程上的，告诉日程。</summary>
        private void Settle(ActOption o, Going going, string why, bool agreed = false)
        {
            if (_planned is not { } p || !ReferenceEquals(p.o, o)) return;
            _planned = null;
            _nodded = going == Going.Wait && agreed ? new Nod(p.slot, _k.Clock.Now) : null;
            p.done.TrySetResult((going, going == Going.Went ? null : why));
        }
    }
}
