using LolisChat.Core;
using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Senses
{
    /// <summary>
    /// 桌面感知的开关，改了几秒内生效。（心愿单、小书架的开关以前也放在这里，现在各回各的节：wishlist、bookshelf。）
    /// </summary>
    [SettingsSection("senses", "能力与安全", "她能感知什么", Summary = "你在播放的歌、在用的程序、电脑运行状态。", Order = 1)]
    public sealed class SensesConfig
    {
        /// <summary>听歌：认出常见播放器窗口标题里的歌名。</summary>
        [Setting("听歌", Hint = "歌名会随对话发给模型")]
        public bool Music { get; set; } = true;
        /// <summary>场景切换：前台程序归成「打游戏」「写代码」这类，只在切换时提一次。</summary>
        [Setting("场景切换", Hint = "只看是哪个程序，不看窗口标题")]
        public bool Scene { get; set; } = true;
        /// <summary>电脑状态：长时间高负载、开机很久。</summary>
        [Setting("电脑状态", Hint = "很忙或者开机很久时，告诉她一声", Level = SettingLevel.Tune)]
        public bool Machine { get; set; } = true;
    }
}
