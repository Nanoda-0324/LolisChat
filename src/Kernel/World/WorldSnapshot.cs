#nullable enable
using System;

namespace LolisChat.Kernel.World
{
    /// <summary>他现在跟电脑是什么关系。</summary>
    public enum Presence
    {
        /// <summary>在电脑前、在动键鼠。</summary>
        Here,
        /// <summary>有一阵没动键鼠了，多半走开了。</summary>
        Away,
        /// <summary>熄屏了（外部脚本写了离开标记）。</summary>
        ScreenOff,
    }

    /// <summary>她现在在干嘛（VPet 本体的状态）。</summary>
    public enum PetActivity
    {
        Idle,
        Working,
        Studying,
        Playing,
        Sleeping,
        /// <summary>走在旅行的路上（旅行 DLC）：人还在桌面上，聊天照常，干不了活、睡不了觉；去哪在 ActivityName，细节在 Trip。</summary>
        Traveling,
        /// <summary>生病等别的状态。</summary>
        Other,
    }

    /// <summary>
    /// 这一拍的世界：所有功能在同一拍里看到的是同一份，不各自现查。只读。
    ///
    /// 「他看不看得见她」只有一个定义：<see cref="CanSee"/>。以前各处口径不一（比如全屏时她说的话被算成「被晾着」），
    /// 所以凡是「他得看见才算数 / 才值得说」的判断，一律用它。
    /// </summary>
    public sealed record WorldSnapshot
    {
        public DateTime Now { get; init; }

        // ---- 他 ----
        public Presence Presence { get; init; } = Presence.Here;
        /// <summary>多少秒没动键鼠。</summary>
        public double IdleSeconds { get; init; }
        /// <summary>前台是全屏程序（游戏、看电影）。</summary>
        public bool Fullscreen { get; init; }
        /// <summary>他正在打字（输入框里有字），或者他的那一轮对话还没结束。</summary>
        public bool UserEngaged { get; init; }
        /// <summary>他上一次跟她说话的时间（没说过为 null）。</summary>
        public DateTime? LastUserMessage { get; init; }

        // ---- 她 ----
        public PetActivity Activity { get; init; } = PetActivity.Idle;
        /// <summary>手上那件活的名字（没在干活为 null）；旅行时是去哪。</summary>
        public string? ActivityName { get; init; }
        /// <summary>还没了结的那趟旅行（在路上、停在半路、等他看故事、等他看结算）；没有为 null。</summary>
        public TripNow? Trip { get; init; }
        /// <summary>她正在跑一轮对话（回他、主动开口）。</summary>
        public bool Speaking { get; init; }
        /// <summary>心气 0~100（平常 60）。</summary>
        public double Morale { get; init; } = 60;
        /// <summary>开口欲：0 到「开口欲最多涨到」（drive.max，默认 150）。</summary>
        public double Drive { get; init; }
        /// <summary>VPet 心情 / 上限，0~1；还没读到为 -1。</summary>
        public double Feeling { get; init; } = -1;
        /// <summary>VPet 饱腹 / 体力上限，0~1；还没读到为 -1。</summary>
        public double Food { get; init; } = -1;
        /// <summary>VPet 口渴 / 体力上限，0~1；还没读到为 -1。</summary>
        public double Drink { get; init; } = -1;
        /// <summary>VPet 存档里的状态档：Happy / Nomal / PoorCondition / Ill（沿用 VPet 的拼写）；还没读到为 null。</summary>
        public string? Mode { get; init; }
        /// <summary>VPet 存档里的金币；还没读到为 -1。</summary>
        public double Money { get; init; } = -1;

        /// <summary>她归我们管：VPet 里用的是我们的输入框、原版的选项对话，或者关着聊天（<see cref="TalkMode"/>）。选了别的聊天 mod 时，陪伴、睡觉这些都不管。</summary>
        public bool InCharge { get; init; } = true;

        // ---- 时间和环境 ----
        /// <summary>在安静时段里（不主动开口），或者他让她安静一会儿（见 <see cref="HushUntil"/>）。</summary>
        public bool QuietHours { get; init; }
        /// <summary>他让她安静一会儿，到几点；没有是 null。这时候连「安静时段也能说」的话都先不说，只放紧急的。</summary>
        public DateTime? HushUntil { get; init; }
        /// <summary>对话模式选了「被动应答」：她一直不起头，他要的、他定的照说（<see cref="LolisChat.Kernel.Voice.Utterance.Asked"/>）。</summary>
        public bool OnlyAsked { get; init; }
        /// <summary>她这会儿能不能起头找他：不在安静时段、没让她安静、对话模式也不是「被动应答」。想找他的都先看这个。</summary>
        public bool MayStart => !QuietHours && HushUntil == null && !OnlyAsked;
        /// <summary>在夜间睡眠时段里（跨年那晚她不睡，不算）。</summary>
        public bool NightWindow { get; init; }
        /// <summary>前台场景（打游戏、写代码、看视频……）；没感知为 null。</summary>
        public string? Scene { get; init; }
        /// <summary>今天是什么节（「圣诞节」；怎么认见 <see cref="Festivals"/>）；不是节日为 null。</summary>
        public string? Festival { get; init; }
        /// <summary>真的在放的歌（「歌名 - 歌手」）；没放为 null。</summary>
        public string? Song { get; init; }

        /// <summary>他看得见她：没熄屏、没走开、没全屏。</summary>
        public bool CanSee => Presence == Presence.Here && !Fullscreen;

        /// <summary>他人不在电脑前（走开或熄屏）。</summary>
        public bool IsAway => Presence != Presence.Here;

        /// <summary>空的世界（启动前、测试用）。</summary>
        public static WorldSnapshot Empty(DateTime now) => new WorldSnapshot { Now = now };
    }
}
