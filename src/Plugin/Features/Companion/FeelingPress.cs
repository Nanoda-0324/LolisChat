#nullable enable
using System;
using LolisChat.Core;
using LolisChat.Features.Companion;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 她伤着心时，VPet 的心情压在低处（压到多少见 <see cref="FeelingHold"/>）。VPet 每次结算数值以后压一次；伤心那一下、我们自己改了心情、
    /// 喂她摸她之后飘数值前也压——免得飘着「心情 +20」，条上却没动。压掉的记着账（<see cref="Taken"/>），哄好了放开，从账里还一截。
    /// 心气关着、「和 VPet 心情挂钩」关着、VPet 自己关着数据计算时不碰。
    ///
    /// VPet 开着「自动购买」时，心情不到一半就会自己花钱买礼物、买零食给她补；压着心情它会一直买，买到没钱。
    /// 所以压着的时候由 <see cref="ShopGate"/> 拦住这一步；那个补丁挂不上，就干脆不压。
    /// </summary>
    internal sealed class FeelingPress
    {
        private static FeelingPress? _live;
        private readonly LolisChatPlugin _host;
        private readonly object _sync = new object();   // VPet 的计时器线程和界面线程都会来改账
        private bool _pressing;
        private double _taken;

        /// <param name="taken">上次存盘时压掉了、还没还的心情。</param>
        public FeelingPress(LolisChatPlugin host, double taken) => (_host, _taken) = (host, taken);

        /// <summary>压掉了、还没还的心情，跟着心气一起存盘。</summary>
        public double Taken { get { lock (_sync) return _taken; } }

        /// <summary>存档这会儿才读到：上次压掉的也记上。</summary>
        public void Owe(double taken) { lock (_sync) _taken = Math.Max(_taken, taken); }

        public void Start()
        {
            if (!ShopGate.Open(_host)) return;
            _live = this;
            _host.MW.Main.FunctionSpendHandle += Press;
        }

        public void Stop()
        {
            if (_live != this) return;
            _live = null;
            _host.MW.Main.FunctionSpendHandle -= Press;
            ShopGate.Close(_host);
        }

        /// <summary>这会儿压着没有。任意线程。</summary>
        public bool On => Works && _host.Morale?.IsHurt == true;

        private bool Works
        {
            get
            {
                var c = _host.ProactiveConfig.Morale;
                return _live == this && c.Enabled && c.FeelingLink && c.LowFeelingCap < 1 && _host.MW.Core.Controller?.EnableFunction == true;
            }
        }

        /// <summary>该压就压。任意线程（VPet 自己就是在计时器线程上改这些数的）。</summary>
        public void Press()
        {
            try
            {
                var s = _host.MW.Core.Save;
                bool on = On;   // 在锁外问：它要拿心气的锁
                if (!on && Taken > 0 && _host.Morale?.IsHurt == false && _host.MW.Core.Controller?.EnableFunction == true) { Release(); return; }   // 哄好那会儿 VPet 关着数据计算，没还成的，现在还
                lock (_sync)
                {
                    if (!on || s == null || s.FeelingMax <= 0) { _pressing = false; return; }
                    double was = s.Feeling;
                    (double to, _taken) = FeelingHold.Press(was, s.FeelingMax, _host.ProactiveConfig.Morale.LowFeelingCap, _taken);
                    if (!_pressing) SpeakLog.Write($"心情：她低落着，压到 {to:0}/{s.FeelingMax:0}（原来 {was:0}），哄好了才涨得上去");
                    _pressing = true;
                    if (to != was) s.Feeling = to;
                }
            }
            catch (Exception ex) { Log.Write("压心情时出错 " + ex.Message); }
        }

        /// <summary>哄好了：不压了，从账里还一截，账清掉。</summary>
        public void Release()
        {
            try
            {
                var s = _host.MW.Core.Save;
                bool can = _host.MW.Core.Controller?.EnableFunction == true;   // 只看现在改不改得了：压心情的开关后来关掉了，压掉的也要还
                lock (_sync)
                {
                    _pressing = false;
                    if (!can || s == null || s.FeelingMax <= 0) return;   // 还不了：账留着，下次结算再还（见 Press）
                    double taken = _taken;
                    _taken = 0;
                    double was = s.Feeling, to = FeelingHold.AfterHeal(was, s.FeelingMax, taken);
                    if (to == was) return;
                    s.Feeling = to;
                    SpeakLog.Write($"心情：哄好了，还回到 {to:0}/{s.FeelingMax:0}（原来 {was:0}，压掉过 {taken:0}）");
                }
            }
            catch (Exception ex) { Log.Write("放开心情时出错 " + ex.Message); }
        }
    }
}
