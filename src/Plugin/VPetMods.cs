#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Kernel.World;
using VPet_Simulator.Windows.Interface;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 从 VPet 读「现在开着哪些 mod、哪些插件真的在跑」，交给 <see cref="PartnerSet.Detect"/> 认搭配 mod。
    /// 用的都是插件接口上公开的东西（<c>IMainWindow.OnModInfo</c>、<c>IMainWindow.Plugins</c>）。读不到就当一个都没有。
    /// </summary>
    internal static class VPetMods
    {
        public static PartnerSet Detect(IMainWindow mw)
        {
            var mods = new List<ModSeen>();
            var asms = new List<string>();
            try
            {
                foreach (var m in mw.OnModInfo ?? Enumerable.Empty<IModInfo>())
                    if (m != null) mods.Add(new ModSeen(m.Name ?? "", m.ItemID));
            }
            catch (Exception ex) { LolisChat.Core.Log.Write("搭配 mod：读不到开着的 mod 清单 " + ex.Message); }
            try
            {
                foreach (var p in mw.Plugins ?? new List<MainPlugin>())
                    if (p != null && p.GetType().Assembly.GetName().Name is string n) asms.Add(n);
            }
            catch (Exception ex) { LolisChat.Core.Log.Write("搭配 mod：读不到插件清单 " + ex.Message); }
            return PartnerSet.Detect(mods, asms);
        }
    }
}
