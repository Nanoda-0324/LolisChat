#nullable enable
using System;
using LolisChat.Core;
using LolisChat.Features.Life;
using VPet_Simulator.Windows.Interface;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 接 VPet 的日程套餐：读现在签的是哪张、勾了自动续费的到期照官方的续、她自己开的活照套餐抽成。规矩在 <see cref="WorkPasses"/>。
    /// 都要在界面线程上调；读不到（VPet 改了接口）就当没签，她只自己去玩。
    /// </summary>
    internal static class SchedulePass
    {
        private static WorkPass? Of(ScheduleTask.Package? p) =>
            p == null ? null : new WorkPass(p.NameTrans, p.IsActive(), p.Level, p.Commissions, p.EndTime, p.AutoRenew);

        public static WorkPasses Read(IMainWindow mw)
        {
            try { return mw.ScheduleTask is { } t ? new WorkPasses(Of(t.PackageWork), Of(t.PackageStudy), t.IsOn) : WorkPasses.None; }
            catch (Exception ex) { Log.Write("日程套餐：读不到，当没签 " + ex.Message); return WorkPasses.None; }
        }

        /// <summary>到期的套餐里有他勾了「自动续费」的：照 VPet 日程表开工时那样续上（花的是她的钱；钱不够它自己不续）。</summary>
        public static void Renew(IMainWindow mw)
        {
            static bool Due(ScheduleTask.Package? p) => p is { AutoRenew: true } && !p.IsActive();
            try
            {
                if (mw.ScheduleTask is not { } t || !Due(t.PackageWork) && !Due(t.PackageStudy)) return;
                if (t.AutoRenew()) Log.Write("日程套餐：到期了，照他勾的自动续费续上了——" + Read(mw).Describe());
            }
            catch (Exception ex) { Log.Write("日程套餐：没续上 " + ex.Message); }
        }

        /// <summary>
        /// 抽成由 VPet 自己扣：套餐的抽成是一个只在「日程生效」时起作用的效果，她自己开的活干着时就让它生效，干完还给日程表。
        /// 随时可以再调，状态没变就什么都不做。
        /// </summary>
        public static void Charge(IMainWindow mw, bool hers)
        {
            try
            {
                if (mw.Buff is not { } buff) return;
                bool on = hers || mw.ScheduleTask?.IsOn == true;
                if (buff.IsScheduleOn != on) buff.IsScheduleOn = on;
            }
            catch (Exception ex) { Log.Write("日程套餐：抽成没接上 " + ex.Message); }
        }
    }
}
