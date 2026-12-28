#nullable enable
using System;
using LolisChat.Core;
using LolisChat.Features.Maintenance;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 全屏时让路（设置「能力与安全 · 全屏时让路」）：每两秒看一眼，全屏稳住了就让 Windows 按「效率」方式跑整个 VPet，退出就恢复。
    /// 只用效率方式，不降优先级：降了优先级，这时候打开的别的程序也会跟着一直低下去。
    /// </summary>
    internal sealed class YieldModule : ILolisModule, IDisposable
    {
        private readonly YieldLogic _logic = new YieldLogic();

        public string Name => "全屏让路";

        public void Start(LolisChatPlugin host)
        {
            var k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，全屏让路不启动");
            var cfg = k.Settings.Section<YieldConfig>();
            k.Heartbeat.Every("全屏让路", TimeSpan.FromSeconds(2), b =>
            {
                if (_logic.Step(b.Now, cfg.Value.Enabled && k.World.Current.Fullscreen) is not bool on) return;
                if (_cannot) return;
                bool ok = Desktop.Efficient(on);
                _cannot = !ok;
                Log.Write(!ok ? "全屏让路：这台电脑的 Windows 不支持" : on ? "全屏让路：他全屏着，桌宠改用效率方式跑" : "全屏让路：退出全屏了，恢复照常");
            });
        }

        private bool _cannot;   // 老版本的 Windows 没有这个：说一次就行，不再试

        public void Dispose() { if (_logic.On && !_cannot) Desktop.Efficient(false); }
    }
}
