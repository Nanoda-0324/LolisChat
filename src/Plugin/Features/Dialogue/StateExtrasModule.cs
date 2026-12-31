using System;
using System.IO;
using LolisChat.Core;
using LolisChat.Features.Dialogue;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 实况补全：困倦度、离开标记、回复模式（详尽时才出现）、前台窗口开关。
    /// 文件：
    ///   离开标记见 Presence
    ///   reply_mode.txt / foreground.txt —— 在数据目录
    /// 他熄屏走了或 foreground.txt 写了 off 时，实况里不报前台窗口。
    /// </summary>
    internal sealed class StateExtrasModule : ILolisModule
    {
        private LolisChatPlugin _host;

        public string Name => "实况补全";

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            host.State.AddFragment(() => _host.StaysUp(_host.Now) ? null : StateExtras.Nightly(_host.Now));   // 跨年夜困不困由跨年那一句说
            host.State.AddFragment(() => { var a = host.Presence.Marker(); return a.Away ? StateExtras.AwayFragment : null; });
            // 没息屏但好久没动键鼠：也告诉她多半不在（和上一条二选一）
            host.State.AddFragment(() => host.Presence.ScreenOff ? null : StateExtras.IdleAwayFragment(host.Presence.IdleSeconds, host.ProactiveConfig.Drive.AwayMinutes));
            host.State.AddFragment(() => StateExtras.ReplyMode(ReadSwitch("reply_mode.txt")));
            host.State.AddForegroundGuard(() => host.Presence.ScreenOff);
            host.State.AddForegroundGuard(() => StateExtras.ForegroundOff(ReadSwitch("foreground.txt")));
            Log.Write("实况补全就绪：困倦度、离开标记、回复模式、前台开关");
        }

        private string ReadSwitch(string name)
        {
            try
            {
                string p = LolisChatPlugin.DataFile(name);
                return File.Exists(p) ? File.ReadAllText(p) : null;
            }
            catch { return null; }
        }

        public void Dispose() { }
    }
}
