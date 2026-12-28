#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace LolisChat.Features.Life
{
    /// <summary>VPet 日程表里签的一张套餐（工作的叫工作中介，学习的叫培训机构）。</summary>
    /// <param name="Active">还在有效期里。</param>
    /// <param name="Level">能干到几级的活。</param>
    /// <param name="Commission">抽成（0.2 = 抽两成）。</param>
    /// <param name="Renews">到期自动续费。</param>
    public sealed record WorkPass(string Name, bool Active, int Level, double Commission, DateTime End, bool Renews = false);

    /// <summary>
    /// 她能不能自己去工作、学习。VPet 的规矩（核心 mod 里的 Mod Balance Rules）：自动工作、学习要有对应的套餐，
    /// 看有效期、等级，照套餐抽成；玩耍不用。他点了头的（聊天里让她去、点了「去吧」、自己从菜单点的）不算自动。
    /// </summary>
    /// <param name="Work">工作套餐；没签是 null。</param>
    /// <param name="Study">学习套餐；没签是 null。</param>
    /// <param name="ScheduleOn">VPet 自己的日程表正开着。</param>
    public sealed record WorkPasses(WorkPass? Work, WorkPass? Study, bool ScheduleOn = false)
    {
        public static readonly WorkPasses None = new WorkPasses(null, null);

        public WorkPass? For(ActKind k) => k switch { ActKind.Work => Work, ActKind.Study => Study, _ => null };

        /// <summary>这件活她自己去为什么不行；行是 null。和 VPet 日程表开工时查的一样：比的是没加倍时的等级。</summary>
        /// <param name="at">到哪一刻去（排以后的日程时看：到那时套餐过期了没有）；不给就是现在。</param>
        public string? WhyNot(ActKind kind, int levelLimit, DateTime? at = null)
        {
            if (kind == ActKind.Play) return null;
            string name = SelfCareLogic.KindName(kind) + "套餐";
            return For(kind) is not { } p ? "没签" + name
                : !p.Active ? name + "到期了"
                : at > p.End && !p.Renews ? name + "那时到期了"
                : p.Level < levelLimit ? $"{name}只到 {p.Level} 级"
                : null;
        }

        public bool May(ActOption o) => WhyNot(o.Kind, o.LevelLimit) == null;

        /// <summary>不用问他就能去的。</summary>
        public List<ActOption> Allowed(IEnumerable<ActOption> options) => options.Where(o => o != null && May(o)).ToList();

        /// <summary>设置页和调试命令里的一行：「工作：基础套餐，抽 20%，到 12-31；学习：没签」。</summary>
        public string Describe()
        {
            string One(ActKind k) => SelfCareLogic.KindName(k) + "：" + (For(k) is not { } p ? "没签"
                : p.Active ? $"{p.Name}，到 {p.Level} 级，{(p.Commission > 0 ? $"抽 {p.Commission * 100:0}%" : "不抽成")}，{p.End:MM-dd HH:mm} 到期"
                : p.Name + "，已经到期");
            return One(ActKind.Work) + "；" + One(ActKind.Study);
        }
    }
}
