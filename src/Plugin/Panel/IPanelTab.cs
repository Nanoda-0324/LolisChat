namespace LolisChat.Plugin
{
    /// <summary>主面板里的一栏（聊天、回忆册……，见 <see cref="MainPanel"/>）。第一次切过去时才搭，之后一直留着，切回来调 <see cref="Shown"/>。</summary>
    internal interface IPanelTab
    {
        /// <summary>切到这一栏（刚搭好、或者从别的栏切回来）：重读一遍要显示的东西。</summary>
        void Shown();

        /// <summary>切到别的栏了：还在后台忙的（解小图）先停下，切回来 <see cref="Shown"/> 会重来。</summary>
        void Hidden() { }

        /// <summary>主面板关了：退订事件、停定时器。</summary>
        void Detach();
    }
}
