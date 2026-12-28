#nullable enable
namespace LolisChat.Features.Life
{
    /// <summary>
    /// 收工时到底进账多少。VPet 收工事件里的累计数不管怎么收的工都乘了「1 + 完成奖励」，可那份奖励只有干到时间才真的给，
    /// 半路收工的要除掉，不然写出来的比实际多。
    /// </summary>
    public static class WorkGain
    {
        public static double Real(double count, double finishBonus, bool finished) =>
            finished || finishBonus <= 0 ? count : count / (1 + finishBonus);
    }
}
