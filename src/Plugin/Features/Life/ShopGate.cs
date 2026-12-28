#nullable enable
using System;
using LolisChat.Core;
using LolisChat.Features.Life;

namespace LolisChat.Plugin
{
    /// <summary>
    /// VPet「自动购买」（和自动吃背包里的东西）前面的一道门：每次结算后它看缺什么、马上花钱补，这里决定这一次让不让。
    ///   · 没掉到「才自己买」那条线（设置「吃喝和心情 · 自理程度」，<see cref="Needs.MayShop"/>）：不让，等他来喂
    ///   · 她低落、心情压着的时候：不为心情买（<see cref="FeelingPress"/>；压着它会一直买到没钱），饿了渴了照上面那条
    /// VPet 自己关着自动购买时不拦：那时它只会冒一句饿了。两处都要用，谁先要谁挂上（<see cref="Open"/>）；挂不上就和没装一样。
    /// </summary>
    internal static class ShopGate
    {
        private static LolisChatPlugin? _host;
        private static bool _held;
        /// <summary>数值读不到（还没存档，或者 VPet 关着数据计算）。</summary>
        public static readonly NeedLevels Unknown = new NeedLevels(-1, -1, -1);

        /// <summary>把门装上（装过了就不再装）。返回装上没有。</summary>
        public static bool Open(LolisChatPlugin host)
        {
            if (_host != null) return ReferenceEquals(_host, host);
            if (!VPetPatches.Apply(VPetPatches.AutoShop)) return false;
            _host = host;
            return true;
        }

        public static void Close(LolisChatPlugin host)
        {
            if (!ReferenceEquals(_host, host)) return;
            _host = null;
            VPetPatches.Remove(VPetPatches.AutoShop);
        }

        /// <summary>她这会儿的几样数值（肚子里还没消化的也算）。VPet 关着数据计算时都是读不到。低落、心情压着时不看心情。任意线程。</summary>
        public static NeedLevels Levels(LolisChatPlugin host)
        {
            var s = host.MW.Core.Save;
            if (s == null || host.MW.Core.Controller?.EnableFunction == false) return Unknown;
            double Of(double value, double max) => max > 0 ? value / max : -1;
            return new NeedLevels(Of(s.StrengthFood + s.StoreStrengthFood, s.StrengthMax), Of(s.StrengthDrink + s.StoreStrengthDrink, s.StrengthMax),
                host.FeelingPress is { On: true } ? -1 : Of(s.Feeling, s.FeelingMax));
        }

        // Harmony 前缀：VPet 看缺什么、要不要自己买。返回 false = 这次不看了
        internal static bool MayShop()
        {
            try
            {
                if (_host is not { } host) return true;
                var set = host.MW.Set;
                if (set != null && !set.AutoBuy && !set.AutoEatInventory && !set.AutoGiftInventory) return true;
                var v = Levels(host);
                if (v == Unknown) return true;
                bool may = Needs.MayShop(v, host.Settings.Needs.Value);
                bool held = !may && Needs.VPetWouldShop(v);
                if (held && !_held) Log.Write($"吃喝：饱腹 {v.Food:P0}、口渴 {v.Drink:P0}" + (v.Feeling < 0 ? "" : $"、心情 {v.Feeling:P0}") + "，先不自己买，等他来（自理程度）");
                _held = held;
                return may;
            }
            catch { return true; }
        }
    }
}
