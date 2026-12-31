#nullable enable
using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Dialogue
{
    /// <summary>
    /// 连发合并的设置（settings.json 的「merge」节），规矩在 <see cref="TalkQueue"/>。默认关：单发一条也得多等一会儿，要不要由他定。
    /// </summary>
    [SettingsSection("merge", "陪伴", "连发合并", Summary = "你连着发几条消息时，她合在一起回复一次。她思考时你又发来一条，会重新请求，可能重复计费。", Order = 1.2)]
    public sealed class TalkConfig
    {
        [Setting("合并连续发送的消息", Switch = true, Hint = "关闭时，收到消息后立即开始回复", Keywords = "连发 多条 消息 合并 等待 打字 插话 两次对话")]
        public bool Enabled { get; set; }
        [Setting("等待时间", Unit = "秒", Hint = "发送后等待这段时间，再开始回复", Min = 0.5, Max = 10, Level = SettingLevel.Tune)]
        public double RestSeconds { get; set; } = 2;
        /// <summary>她还没开口、没动手、想了不到 <see cref="TalkQueue.Redo"/> 时又来一条：收回那次，合起来重新问。</summary>
        [Setting("她思考时也合并", Costs = true, Hint = "你又发来一条时，放弃正在写的回复，重新请求，会增加费用", Keywords = "思考中继续合并", Level = SettingLevel.Tune)]
        public bool WhileThinking { get; set; } = true;
        [Setting("停止打字后等待", Unit = "秒", Hint = "输入框里有没发出的字时，你停手这么久，她就不再等", Min = 1, Max = 30, Level = SettingLevel.Tune)]
        public double TypingSeconds { get; set; } = 6;
        [Setting("最长等待", Unit = "秒", Hint = "从第一条消息算起，到这个时间就开始回复", Min = 2, Max = 60, Level = SettingLevel.Tune)]
        public double MostSeconds { get; set; } = 15;
    }
}
