using System;
using System.Linq;
using LolisChat.Core;
using LolisChat.Kernel.World;

namespace LolisChat.Plugin
{
    // 桌面上他在用什么跟她聊：我们的输入框、VPet 原版的选项对话，还是别的聊天 mod。
    public sealed partial class LolisChatPlugin
    {
        private bool _petLoaded;

        /// <summary>
        /// 现在摆在她身上的是谁的输入框。看摆着的，不看下拉框里选的（<see cref="VPet_Simulator.Windows.Interface.IMainWindow.TalkBoxCurr"/>）：换回原版对话以后，那里还留着上次选的。
        /// VPet 还没装好、说不准时是 null。界面线程调。
        /// </summary>
        internal TalkMode? Talking()
        {
            var shown = MW.Main?.ToolBar?.MainGrid?.Children;
            if (shown == null || !_petLoaded) return MW.TalkBoxCurr is LolisTalkBox ? TalkMode.Ours : null;   // 输入框是最后才摆上的：先别当成没有别人
            if (TalkBox != null && shown.Contains(TalkBox)) return TalkMode.Ours;
            try
            {
                return MW.TalkAPI.Any(api => api is not LolisTalkBox && api?.This is { } box && shown.Contains(box)) ? TalkMode.Other : TalkMode.Original;
            }
            catch (Exception)
            {
                // 第三方接口可能还没准备好。这一拍当作未知，下次轮询再认。
                return null;
            }
        }

        /// <summary>这会儿有哪些情形让一部分功能歇着；停的是哪些见 <see cref="Limits"/>。原版的选项对话不算：接着模型的话什么都不停。界面线程调。</summary>
        internal Setback Setbacks() =>
            (ProactiveConfig.OnlyAsked ? Setback.Passive : 0) | (ModelReady ? 0 : Setback.NoModel) | (Talking() == TalkMode.Other ? Setback.OtherChat : 0);

        /// <summary>他在原版的选项对话里挑了一句：也算理她了。那句是现成的，不拿去判断他凶没凶她、翻记忆。</summary>
        private void OnPicked(string line)
        {
            Note(ChatNote.His, Txt.Brief(line, 200));
            Events.RaiseUserSpoke("");
        }
    }
}
