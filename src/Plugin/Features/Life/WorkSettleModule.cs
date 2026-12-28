using System;
using LolisChat.Core;
using VPet_Simulator.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 睡下时把手上的活收掉。
    ///
    /// DisplaySleep(true) 直接把 State 改成 Sleep，不管当时是不是在干活，计时器还挂着：到点它会结账、把她弄醒。
    /// 这里在前面挂一个 Harmony 前缀（登记在 <see cref="VPetPatches.WorkSettle"/>），正在干活就先按"手动停止"收掉计时器，再照常去睡。
    ///
    /// 不加钱也不加经验：VPet 是边干边进账的（WorkTimer.GetCount 只是累计显示），旧版在这里又加一遍，等于多发一份。
    /// 也不管 DisplaySleep(false)：那是随机打个盹的动画，播完接着干活；旧版把它也当成去睡，一天掐断好几件活。
    /// 配置：settings.json 的「worksettle」节（改完重启生效）。
    /// </summary>
    internal sealed class WorkSettleModule : ILolisModule
    {
        public string Name => "睡下收活";

        public void Start(LolisChatPlugin host)
        {
            if (!host.Settings.WorkSettle.Value.Enabled)
            {
                VPetPatches.Skip(VPetPatches.WorkSettle, "设置里关着");
                Log.Write("睡下收活：设置里关着，不挂补丁");
                return;
            }
            if (!VPetPatches.Apply(VPetPatches.WorkSettle)) throw new InvalidOperationException("补丁没挂上（见上一行），睡下收活先停用");
            Log.Write("睡下收活就绪：真的睡下时先停掉手上的活；打盹的动画不管，也不另外加钱加经验");
        }

        // Harmony 前缀：只在 Main.DisplaySleep 前调用；任何异常都吞掉，绝不影响原方法
        internal static void Prefix(Main __instance, bool force)
        {
            try
            {
                if (!force || __instance == null) return;
                if (__instance.Dispatcher.CheckAccess()) StopWork(__instance);
                else __instance.Dispatcher.Invoke(() => StopWork(__instance));
            }
            catch (Exception ex) { Log.Write("睡下收活异常：" + ex.Message); }
        }

        private static void StopWork(Main m)
        {
            if (m.State != Main.WorkingState.Work || m.NowWork == null || m.WorkTimer == null) return;
            string name = SelfCareModule.DisplayName(m.NowWork);
            m.WorkTimer.Stop(null, WorkTimer.FinishWorkInfo.StopReason.MenualStop);
            Log.Write($"睡下收活：「{name}」停了，干了多少已经进账");
        }

        public void Dispose()
        {
            VPetPatches.Remove(VPetPatches.WorkSettle);
        }
    }
}
