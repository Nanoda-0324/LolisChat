#nullable enable
using System;
using System.Linq;
using LolisChat.Core;
using VPet_Simulator.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 她吃东西、喝东西、拆礼物的那段动画（VPet 的，手里真拿着那件东西）。这段是给他看的，别的动作都给它让路。
    /// 半路换成别的，要先走它自己的收尾（<see cref="Finish"/>）：VPet 靠这一下知道「吃完了」，漏了的话，下一回喂她就没有动画。
    /// </summary>
    internal static class FoodShow
    {
        private static readonly string[] Names = { "eat", "drink", "gift" };

        /// <summary>正吃着、喝着、拆着礼物。任意线程。</summary>
        public static bool On(Main main) => main.DisplayType is { Type: GraphInfo.GraphType.Common, Animat: GraphInfo.AnimatType.Single } now && Names.Contains(now.Name?.ToLowerInvariant());

        /// <summary>正播着的那一段；没有是 null。UI 线程。</summary>
        public static FoodAnimation? Now(Main main) => !On(main) ? null
            : new[] { main.PetGrid.Tag, main.PetGrid2.Tag }.OfType<FoodAnimation>().FirstOrDefault(f => ReferenceEquals(f.GraphInfo, main.DisplayType) && f.Control?.PlayState == true);

        /// <summary>从头播到东西收起来，一共多少毫秒：后面只剩她自己的样子了。</summary>
        public static int Seen(FoodAnimation show)
        {
            int last = show.Animations.FindLastIndex(a => a.IsVisiable);
            return show.Animations.Take(last + 1).Sum(a => a.Time);
        }

        /// <summary>提前收尾，和它自己播完一样。UI 线程。</summary>
        public static void Finish(FoodAnimation show)
        {
            if (show.Control is not { EndAction: { } end } now) return;
            now.EndAction = null;
            end();
        }

        /// <summary>
        /// 要放吃东西的动画了。上一回是被拎起来、被摸断的，VPet 还以为她没吃完，这一回就不放：替它把那一格改回来。
        /// 挂在 VPet 主窗口的 DisplayFoodAnimation 上。
        /// </summary>
        internal static void Again(object __instance, ref bool ___showeatanm)
        {
            try { if (!___showeatanm && __instance is VPet_Simulator.Windows.Interface.IMainWindow mw && !On(mw.Main)) ___showeatanm = true; }
            catch (Exception ex) { Log.Write("喂她：没能替 VPet 补上动画 " + ex.Message); }
        }
    }
}
