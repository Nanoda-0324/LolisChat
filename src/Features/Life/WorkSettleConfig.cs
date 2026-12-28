using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Life
{
    /// <summary>work_settle.json：她真的睡下时先把手上的活收掉（插件里挂的 Harmony 补丁，改完重启生效）。</summary>
    [SettingsSection("worksettle", "她的生活", "自己找事做", Summary = "她真的睡下时，先把手上的活收掉：干了多少已经进账，不另外加钱加经验。", Order = 4)]
    public sealed class WorkSettleConfig
    {
        [Setting("睡下时收掉手上的活", Hint = "干了多少照样算。重启 VPet 生效", Level = SettingLevel.Tune)]
        public bool Enabled { get; set; } = true;
    }
}
