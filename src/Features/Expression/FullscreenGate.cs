#nullable enable
using System;

namespace LolisChat.Features.Expression
{
    /// <summary>这会儿最前面的窗口是哪种。</summary>
    public enum FrontWindow
    {
        /// <summary>别的程序的普通窗口、桌面。</summary>
        Plain,
        /// <summary>盖满整块屏的（游戏、全屏视频）。</summary>
        Full,
        /// <summary>我们自己的窗口（他点了她、在聊天框里打字），底下可能还盖着全屏的游戏。</summary>
        Ours,
        /// <summary>说不准：焦点正在换手、Alt+Tab 的切换界面。</summary>
        Unclear,
    }

    /// <summary>
    /// 右下角的卡片这会儿能不能露出来。进全屏马上藏；离开全屏要稳住 <see cref="SettleSeconds"/> 秒才露出来：
    /// 焦点晃一下、切出去看一眼又切回来，都不会在游戏上闪一下。只有自己的窗口在前面、说不准时照旧。纯逻辑，时间由外面喂。
    /// </summary>
    public sealed class FullscreenGate
    {
        /// <summary>离开全屏多少秒没再回去才算真的退出了。</summary>
        public const double SettleSeconds = 3;

        private DateTime? _plainSince;

        /// <summary>他在全屏（或者刚离开，还没稳住）。</summary>
        public bool Full { get; private set; }

        /// <summary>看了一眼最前面的窗口；返回 <see cref="Full"/>。</summary>
        public bool Feed(FrontWindow front, DateTime now)
        {
            if (front == FrontWindow.Full) { Full = true; _plainSince = null; }
            else if (front == FrontWindow.Plain && Full)
            {
                if (_plainSince is not DateTime since || now < since) _plainSince = now;
                else if ((now - since).TotalSeconds >= SettleSeconds) { Full = false; _plainSince = null; }
            }
            return Full;
        }

        /// <summary>
        /// 一张卡片这会儿该不该露着。direct：他刚做的事的直接回应（截图、点了天气），不等稳住，前面不是全屏就露；说不准时照旧（showing）。
        /// </summary>
        public bool MayShow(FrontWindow front, bool direct, bool showing) => !direct ? !Full
            : front switch { FrontWindow.Full => false, FrontWindow.Unclear => showing, _ => true };
    }
}
