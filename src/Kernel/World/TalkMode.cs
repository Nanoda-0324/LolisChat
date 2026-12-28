#nullable enable
namespace LolisChat.Kernel.World
{
    /// <summary>桌面上他在用什么跟她聊（VPet 设置面板 → 聊天设置）。</summary>
    public enum TalkMode
    {
        /// <summary>我们的输入框。</summary>
        Ours,
        /// <summary>VPet 原版的选项对话，或者关着聊天框：没有别的 mod 在替她说话，她的日子照过，想打字就去主面板。</summary>
        Original,
        /// <summary>别的聊天 mod：她归人家管，我们不出声。</summary>
        Other,
    }
}
