using System;
using System.Globalization;
using LolisChat.Core;
using LolisChat.Kernel;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 节日：世界快照里带着今天是什么节（holidays.txt 里写了名字的 + 固定日子的，见 <see cref="LolisChat.Kernel.World.Festivals"/>）。
    /// 这里把它写进实况（她知道今天是什么日子，聊天、委托会应景一点），那天第一次碰到时在事件簿里记一笔。
    /// 节日题材的画在画画那边（开工抽题材时，节日那天大多画节日）。
    /// </summary>
    internal sealed class FestivalModule : ILolisModule
    {
        private KernelHost _k;
        private string _noted;

        public string Name => "节日";

        public void Start(LolisChatPlugin host)
        {
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，节日不启动");
            host.State.AddFragment(() => _k.World.Current.Festival is string f ? $"今天是{f}（心里有数就行，话题沾边才提，提过就别再提）" : null);
            _k.Heartbeat.Every("节日", TimeSpan.FromMinutes(5), _ =>
            {
                var w = _k.World.Current;
                if (w.Festival == null) return;
                string key = w.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (_noted == key) return;
                _noted = key;
                Log.Write("节日：今天是" + w.Festival);
                host.Note("life", "今天是" + w.Festival);
            }, TimeSpan.FromSeconds(50));
            var today = _k.World.Current.Festival;
            Log.Write("节日就绪：holidays.txt 里写了名字的日子 + 固定日子的节日" + (today == null ? "" : "；今天是" + today));
        }

        public void Dispose() { }
    }
}
