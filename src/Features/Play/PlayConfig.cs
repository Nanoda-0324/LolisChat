#nullable enable
using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Play
{
    /// <summary>小游戏的设置（settings.json 的「play」节）。</summary>
    [SettingsSection("play", "我们之间", "小游戏", Order = 3,
        Summary = "从菜单「自定 → 小功能」开始，或者对她说「来猜拳」。")]
    public sealed class PlayConfig
    {
        [Setting("小游戏", Level = SettingLevel.Tune, Keywords = "猜拳 石头剪刀布 掷骰子 色子 玩")]
        public bool Enabled { get; set; } = true;

        [Setting("她会主动找你玩", Level = SettingLevel.Tune, Keywords = "邀请 猜拳 骰子",
            Hint = "一天最多一次，连着两次没玩成就停一周")]
        public bool Invites { get; set; } = true;
    }
}
