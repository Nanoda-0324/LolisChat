using System;
using Panuon.WPF.UI;
using VPet_Simulator.Windows.Interface;

namespace LolisActions
{
    /// <summary>
    /// 动作 mod 自己只有画，什么时候做、做哪个都由 LolisChat 管。这里只干一件事：在 VPet 的 mod 设置里点它的「设置」，打开 LolisChat 设置里的「LolisActions」页。
    /// </summary>
    public sealed class ActionsPlugin : MainPlugin
    {
        /// <summary>LolisChat 放在 VPet 的 DynamicResources 里的那扇门，名字见它的 SettingsDoor.cs。</summary>
        private const string Door = "LolisChat.动作设置";

        public ActionsPlugin(IMainWindow mainwin) : base(mainwin) { }

        /// <summary>要和 info.lps 里的 mod 名一样：VPet 按它认这个「设置」是哪个 mod 的。</summary>
        public override string PluginName => "LolisActions";

        public override void Setting()
        {
            if (MW.DynamicResources.TryGetValue(Door, out var open) && open is Action go) { go(); return; }
            MessageBoxX.Show("动作的开关、频率和试做由 LolisChat 管。\n装上最新的 LolisChat 并允许它的代码插件，这里就能打开设置。\n没装也行：她闲着时照样会做其中 8 个动作。", "LolisActions");
        }
    }
}
