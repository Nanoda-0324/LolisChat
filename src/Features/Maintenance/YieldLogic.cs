#nullable enable
using System;
using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Maintenance
{
    /// <summary>全屏时让路：他打游戏、看片时，桌宠整个改用省电的方式跑。</summary>
    [SettingsSection("yield", "能力与安全", "全屏时让路", Order = 8, Summary = "你全屏玩游戏时，减少桌宠占用的处理器资源。")]
    public sealed class YieldConfig
    {
        [Setting("全屏时让路", Level = SettingLevel.Tune,
            Hint = "她还在，只是动画可能慢半拍")]
        public bool Enabled { get; set; } = true;
    }

    /// <summary>什么时候让、什么时候恢复：全屏稳住 <see cref="Settle"/> 才让（切出去看一眼、开机画面不算），一退出就恢复。</summary>
    public sealed class YieldLogic
    {
        public static readonly TimeSpan Settle = TimeSpan.FromSeconds(6);
        private DateTime? _since;

        /// <summary>现在让着没有。</summary>
        public bool On { get; private set; }

        /// <summary>看一眼；要换就返回新的状态，不用换是 null。</summary>
        public bool? Step(DateTime now, bool fullscreen)
        {
            if (!fullscreen) _since = null;
            else if (_since is not DateTime s || now < s) _since = now;   // 钟往回拨了就重新数
            bool want = _since is DateTime from && (On || now - from >= Settle);
            return want == On ? null : On = want;
        }
    }
}
