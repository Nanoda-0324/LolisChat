#nullable enable
using System;
using LolisChat.Core;
using VPet_Simulator.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// VPet 自己隔一阵会从它的闲时动作里随便挑一个让她做（干着活时也会）。这里先问一声我们有没有合适的：有就做我们的，没有才照它原来的来。
    /// 走的是 VPet 留给 mod 的口子 <see cref="Main.DisplayIdel"/>；别的 mod 后来又换了的，退出时不去动它。
    /// </summary>
    internal sealed class IdleSwap : IDisposable
    {
        private readonly Main _main;
        private volatile bool _disposed;
        private readonly Func<bool> _ours, _swap;

        /// <param name="ours">做一个我们挑的动作，做不成返回 false。VPet 的后台线程上来。</param>
        public IdleSwap(Main main, Func<bool> ours)
        {
            _main = main;
            _ours = ours;
            Native = main.DisplayIdel;
            _swap = Idle;
            main.DisplayIdel = _swap;
        }

        /// <summary>VPet 原来的那个。</summary>
        public Func<bool> Native { get; }

        private bool Idle()
        {
            try { if (!_disposed && _ours()) return true; }
            catch (Exception ex) { Log.Write("闲时动作：没换成 " + ex.Message); }
            return Native();
        }

        public void Dispose()
        {
            _disposed = true;
            if (_main.DisplayIdel == _swap) _main.DisplayIdel = Native;
        }
    }
}
