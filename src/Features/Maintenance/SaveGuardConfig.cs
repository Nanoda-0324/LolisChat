using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Maintenance
{
    /// <summary>
    /// 存档保护：存档自检（最新存档像是别人的，就从快照里换回她的），以及给外部脚本用的在线换档通道。
    /// 是为「切 Steam 账号时云同步把别的账号的存档拉下来」这种情况做的，大多数人碰不上，所以默认都关。
    /// </summary>
    [SettingsSection("saveguard", "能力与安全", "存档保护", Order = 7,
        Summary = "切换 Steam 账号后，她的存档曾被别的账号覆盖时，再开启这一项。")]
    public sealed class SaveGuardConfig
    {
        [Setting("存档自检", Switch = true,
            Hint = "等级突然降低时换回备份，多个账号共用这台电脑时不要开启")]
        public bool Enabled { get; set; }

        [Setting("在线换档通道", Level = SettingLevel.Tune,
            Hint = "供外部程序切换存档使用，不需要时请保持关闭")]
        public bool SwapChannel { get; set; }
    }
}
