#nullable enable
namespace LolisChat.Features.Companion
{
    /// <summary>对话模式：两个人怎么聊。</summary>
    public enum TalkStyle
    {
        /// <summary>主动互动：她也会来找他，会出小委托、邀他玩，不理她会失落。</summary>
        Both,
        /// <summary>
        /// 被动应答，像 VPet 原版：她不起头（搭话、嘀咕、出题、讨吃的、邀玩、祝贺都不说），不理她也不掉心气、不低落。
        /// 他要的照样给：回他的话、到点提醒、专心计时、他让画的画。
        /// </summary>
        Asked,
    }
}
