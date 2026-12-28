#nullable enable
namespace LolisChat.Kernel.World
{
    /// <summary>一趟旅行走到哪一步了。</summary>
    public enum TripStage
    {
        /// <summary>在路上（可能停着，见 <see cref="TripNow.Paused"/>）。</summary>
        OnRoad,
        /// <summary>到了地方，这一站的故事等他来看。</summary>
        AtPlace,
        /// <summary>玩完回来了，只差他看一眼结算。</summary>
        Home,
    }

    /// <summary>
    /// 她这一趟旅行现在的样子（旅行 DLC 报的）。没装 DLC、没在旅行时整个是 null。
    /// 路上她还在桌面上（一个赶路的小画面），能照常聊天；VPet 一把她的状态换成干活或睡觉，DLC 就把旅行停掉——所以路上不能让她去干活、去睡。
    /// </summary>
    public sealed record TripNow
    {
        public string Id { get; init; } = "";
        public TripStage Stage { get; init; }
        /// <summary>去哪（「梦想乡」）；读不到为 null。</summary>
        public string? Place { get; init; }
        /// <summary>那个地方在哪一带；读不到为 null。</summary>
        public string? Region { get; init; }
        public string? Vehicle { get; init; }
        public bool Paused { get; init; }
        public string? PauseReason { get; init; }
        /// <summary>还要多少分钟到。</summary>
        public double MinutesLeft { get; init; }
        /// <summary>路上正碰上的事（限时等他选）；没有为 null。</summary>
        public string? RoadEvent { get; init; }
        /// <summary>故事窗口开着：他正陪她看这一站的故事。</summary>
        public bool Watching { get; init; }

        /// <summary>还没走完（停在半路也算）：她自己不开活，免得他想接着走的时候走不了。</summary>
        public bool Unfinished => Stage != TripStage.Home;
        public string? Where => Place ?? Region;
    }
}
