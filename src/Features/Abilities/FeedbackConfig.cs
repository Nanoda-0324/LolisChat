using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Abilities
{
    /// <summary>发言本（/5 打分、note_takeaway 写收获）的设置：本子放在哪。</summary>
    [SettingsSection("feedback", "她", "打分与发言本", Summary = "用 /5 给她的话打分，她会记住并改进。", Order = 2)]
    public sealed class FeedbackConfig
    {
        [Setting("发言本保存位置", Hint = "不填时保存在工作区", Level = SettingLevel.Tune, Keywords = "发言本放在哪")]
        public string NotebookPath { get; set; } = "";
    }
}
