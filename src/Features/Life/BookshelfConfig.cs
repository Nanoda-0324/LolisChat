using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Life
{
    /// <summary>小书架的开关和文件夹（设置页「她的生活 · 小书架」）。以前放在 senses 节里，启动时自动挪过来（见 LolisSettings）。</summary>
    [SettingsSection("bookshelf", "她的生活", "小书架", Order = 4,
        Summary = "把 .txt 放进「书架」文件夹，她闲着时会读，聊天时会提起。")]
    public sealed class BookshelfConfig
    {
        [Setting("翻书架", Switch = true)]
        public bool Enabled { get; set; } = true;

        /// <summary>书架文件夹；空 = 工作区\书架。</summary>
        public string Dir { get; set; } = "";
    }
}
