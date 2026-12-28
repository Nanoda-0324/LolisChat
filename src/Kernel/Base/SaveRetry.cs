#nullable enable
using System;
using LolisChat.Kernel.Time;

namespace LolisChat.Kernel
{
    /// <summary>
    /// 「改了、还没存进去」的记账：存不进去（磁盘满、被占用）不当没事，隔一会儿再存，2 秒起每次翻倍，最长一分钟。
    /// 丢了会出事的小状态（提醒、送达记录）用它：<see cref="Dirty"/> 为 true 时内存里的比盘上新，别的文件先别照着它删东西。
    /// 不加锁：和状态本身一起由调用方管。
    /// </summary>
    public sealed class SaveRetry
    {
        private readonly Func<bool> _save;
        private readonly IClock _clock;
        private DateTime _next = DateTime.MinValue;
        private double _gap = 2;

        public SaveRetry(Func<bool> save, IClock clock) { _save = save; _clock = clock; }

        public bool Dirty { get; private set; }

        public void Mark() => Dirty = true;

        /// <summary>有没存的就存；返回盘上是不是已经和内存一样。now：不管上次失败多久了，马上试一次。</summary>
        public bool Flush(bool now = false)
        {
            if (!Dirty) return true;
            if (!now && !Later.Due(_next, _clock.Now, 2)) return false;
            if (_save()) { Dirty = false; _gap = 2; _next = DateTime.MinValue; return true; }
            _next = _clock.Now.AddSeconds(_gap);
            _gap = Math.Min(60, _gap * 2);
            return false;
        }
    }
}
