using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Life
{
    /// <summary>work_settle.json：她真的睡下时先把手上的活收掉（插件里挂的 Harmony 补丁，改完重启生效）。</summary>
    [SettingsSection("worksettle", "她的生活", "自己找事做", Summary = "她真的睡下时先结束手上的工作，已完成的部分照算，不额外加钱和经验。", Order = 4)]
    public sealed class WorkSettleConfig
    {
        [Setting("睡下时结束手上的工作", Hint = "已完成的部分照算。重启 VPet 后生效", Level = SettingLevel.Tune, Keywords = "睡下时收掉手上的活")]
        public bool Enabled { get; set; } = true;
    }
}
