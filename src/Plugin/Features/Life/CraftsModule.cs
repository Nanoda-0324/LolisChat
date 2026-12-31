using System;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Life;
using VPet_Simulator.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 手艺台的接线：VPet 的开工 / 收工交给 <see cref="CraftBench"/>；画画、研究这些手艺在各自的模块里登记上来（所以这个模块要排在它们前面）。
    /// 启动时她已经在干活（VPet 存档恢复的活不会触发开工）：等各门手艺都登记好（心跳开始后），在 UI 线程上接上重启前做到一半的那份。
    /// 做到哪存在 state\crafts.json。调试台「手艺」看手上的手艺活。
    /// </summary>
    internal sealed class CraftsModule : ILolisModule
    {
        private LolisChatPlugin _host;
        private CraftBench _bench;
        private volatile bool _sawStart;

        public string Name => "手艺";

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            var k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，手艺台不启动");
            _bench = new CraftBench(k.Heartbeat, k.Layout.State("crafts.json"), k.Log) { Hours = k.Hours };
            host.Crafts = _bench;
            host.Pet.WorkStarted += w =>
            {
                _sawStart = true;
                if (w != null) _bench.WorkStarted(SelfCareModule.DisplayName(w), w.Time, own: host.OwnActivityStarting?.Invoke() == true, alone: host.AloneActivityStarting?.Invoke() == true);
            };
            host.Pet.WorkEnded += info => _bench.WorkEnded(info.Reason == WorkTimer.FinishWorkInfo.StopReason.TimeFinish, info.Reason.ToString());
            k.Heartbeat.After("手艺：接上重启前的", TimeSpan.FromSeconds(2), _ => host.MW.Dispatcher.BeginInvoke(new Action(ResumeAtStartup)));
            k.Console.Register("手艺", "手艺：手上的手艺活、做到哪一步", _ => Describe());
        }

        /// <summary>开工事件在 UI 线程上来，这里也在 UI 线程上做：两边不会抢。启动后已经开过新活就不用管了（那边处理过存盘里的）。</summary>
        private void ResumeAtStartup()
        {
            try
            {
                if (_sawStart) return;
                var main = _host.MW.Main;
                var w = main.State == Main.WorkingState.Work ? main.NowWork : null;
                if (w != null) _bench.WorkStarted(SelfCareModule.DisplayName(w), w.Time, resumed: true);
                else _bench.NoWorkAtStartup();
                Log.Write($"手艺台就绪：{string.Join("、", _bench.Names)}" + (w != null ? $"；她正在「{SelfCareModule.DisplayName(w)}」" : ""));
            }
            catch (Exception ex) { Log.Write("手艺台：接上重启前的失败 " + ex.Message); }
        }

        private string Describe()
        {
            var all = _bench.All;
            if (all.Count == 0) return $"手上没有手艺活（装着：{string.Join("、", _bench.Names)}）";
            return string.Join("\n", all.Select(x =>
            {
                var j = x.job.Copy();
                return $"{j.Craft}：跟着「{j.Work}」，{j.StartedAt:HH:mm} 开工，过程 {j.StepsDone}/{j.Steps.Count} 步" + (x.closing ? "，在收工" : "")
                    + "｜" + string.Join("，", j.Notes.Select(kv => kv.Key + "=" + Txt.Brief(kv.Value, 30)));
            }));
        }

        public void Dispose() { }
    }
}
