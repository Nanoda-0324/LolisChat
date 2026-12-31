#nullable enable
using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Calendar
{
    /// <summary>过节、跨年的开关（settings.json 的 days 节）。</summary>
    [SettingsSection("days", "我们之间", "特殊日子", Summary = "哪天是什么日子，看主面板的「日历」。", Order = 4)]
    public sealed class SpecialDaysConfig
    {
        [Setting("过节时来祝贺你", Costs = true, Level = SettingLevel.Tune, Hint = "在 VPet 里填过生日的话，生日当天也会祝贺")]
        public bool Greet { get; set; } = true;

        [Setting("节日那天主面板摆上照片", Level = SettingLevel.Tune, Hint = "用你在 VPet 里解锁过的照片")]
        public bool Banner { get; set; } = true;

        [Setting("跨年夜陪你到零点", Costs = true, Level = SettingLevel.Tune, Hint = "12 月 31 日晚上，她不睡觉，陪你到零点")]
        public bool NewYear { get; set; } = true;
    }
}
