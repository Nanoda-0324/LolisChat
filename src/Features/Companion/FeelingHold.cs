#nullable enable
using System;

namespace LolisChat.Features.Companion
{
    /// <summary>
    /// 她伤着心时，把 VPet 的心情压在低处：最多到上限的几成（<see cref="MoraleConfig.LowFeelingCap"/>），喂、摸、玩加上去的也留不住，哄好了才涨得回来。
    ///
    /// 压掉多少记着账（taken）。VPet 自己有一条规矩：心情 25 以下，好感和经验每小时各掉十来点；压低以后很快会碰到那条线，
    /// 就从账里拿一点出来托着，哄好了也从账里还一截。托的、还的都只出自压掉的那些，合起来不会比没装 LolisChat 时更多：
    /// 官方不许 mod 直接加属性、锁住状态。账用完了就随 VPet 自己的规矩掉。纯逻辑，插件层的 FeelingPress 去改。
    /// </summary>
    public static class FeelingHold
    {
        /// <summary>托在这儿：VPet 心情 25 以下开始掉好感，留一点余地。</summary>
        public const double Keep = 30;
        /// <summary>哄好以后还到上限的这个比例为止：再低，VPet 自己还当她低落，心气也会因为「心情低」接着往下掉。</summary>
        public const double Healed = 0.5;

        /// <summary>伤着心时心情该是多少，账上还剩多少。</summary>
        /// <param name="now">现在的心情。</param>
        /// <param name="max">心情上限。</param>
        /// <param name="cap">最多到上限的几成；1 = 不压。</param>
        /// <param name="taken">压掉了、还没还的。</param>
        public static (double feeling, double taken) Press(double now, double max, double cap, double taken)
        {
            taken = Math.Max(0, taken);
            if (cap >= 1) return (now, taken);
            double top = Math.Max(1, max * Math.Max(0, cap));
            if (now > top) return (top, Math.Min(taken + now - top, max - top));   // 心情本来就涨不过上限，多的不记
            double lift = Math.Clamp(Math.Min(Keep, top) - now, 0, taken);
            return (now + lift, taken - lift);
        }

        /// <summary>刚哄好时心情该是多少：还到一半，账上不够就有多少还多少。</summary>
        public static double AfterHeal(double now, double max, double taken) => Math.Max(now, Math.Min(max * Healed, now + Math.Max(0, taken)));
    }
}
