using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Bond
{
    /// <summary>馋嘴心愿单的开关（设置页「我们之间 · 心愿簿」）。以前放在 senses 节里，启动时自动挪过来（见 LolisSettings）。</summary>
    [SettingsSection("wishlist", "我们之间", "心愿簿", Order = 2)]
    public sealed class WishlistConfig
    {
        [Setting("馋嘴心愿单", Hint = "喂到她想吃的，心气会涨")]
        public bool Enabled { get; set; } = true;
    }
}
