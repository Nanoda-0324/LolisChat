#nullable enable
using System;
using LolisChat.Core;
using LolisChat.Kernel.Settings;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 给我们自己的子 mod 留的门：VPet 的 mod 设置里点子 mod 的「设置」，直接打开这边对应的那一页。
    /// 放在 VPet 给 mod 之间传东西的 DynamicResources 里，子 mod 只要按名字取一个 Action 来叫，不用引用 LolisChat，也不用反射。
    /// （别人写的 mod 走 LolisChatApi，见 docs/改装指南.md。）
    /// </summary>
    internal static class SettingsDoor
    {
        /// <summary>动作 mod「LolisActions」用的那扇，名字和 addons/LolisActions 里的一样。</summary>
        public const string Acts = "LolisChat.动作设置";

        public static void Open(LolisChatPlugin host) => host.MW.DynamicResources[Acts] = new Action(() =>
        {
            try { host.MW.Dispatcher.Invoke(() => MainPanel.OpenSettings(host, SettingsPages.Acts)); }
            catch (Exception ex) { Log.Write("动作设置打不开：" + ex); }
        });
    }
}
