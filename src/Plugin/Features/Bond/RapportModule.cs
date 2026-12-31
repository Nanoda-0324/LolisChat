#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Bond;
using LolisChat.Kernel;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 默契：只有你们俩懂的话（日记模块写日记时顺带交来）、他常喂她什么。规矩在 <see cref="Rapport"/>，存 state\rapport.json。
    /// 他说话里带到了，那一轮给她一句；回忆册「成长」里看得到，点一下能忘掉。
    /// </summary>
    internal sealed class RapportModule : ILolisModule
    {
        private readonly object _sync = new object();
        private LolisChatPlugin _host = null!;
        private KernelHost _k = null!;
        private StateFile<RapportState> _state = null!;
        private (string key, DateTime at)? _pending;
        private SaveRetry _save = null!;

        public string Name => "默契";

        /// <summary>「和你的默契」开着没有。</summary>
        public bool On => _host.Settings.Growth.Value.Rapport;

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，默契不启动");
            _state = new StateFile<RapportState>(_k.Layout.State("rapport.json"), JsonOptions.Data, m => Log.Write("默契：" + m), Fix, keepBackup: true);
            _save = new SaveRetry(_state.Save, _k.Clock);
            _k.Heartbeat.Every("默契补存", TimeSpan.FromSeconds(30), _ => { lock (_sync) _save.Flush(); });
            host.Events.UserSpoke += OnUserSpoke;
            host.Pet.TookItemFrom += OnItem;
            host.State.AddOneShot(Take);
            host.Rapport = this;
            _k.Console.Register("默契", "默契：你们之间的话、你常喂她什么", _ =>
            {
                lock (_sync)
                {
                    var s = _state.Value;
                    return (s.Words.Count == 0 ? "还没有你们之间的话" : string.Join("\n", s.Words.Select(w => $"「{w.Say}」{w.Mean}（{w.Days.Count} 天{(w.Days.Count < 2 ? "，再出现一天才算" : "")}）")))
                        + $"\n常喂的：吃的 {Rapport.Usual(s, false) ?? "还没有"}，喝的 {Rapport.Usual(s, true) ?? "还没有"}";
                }
            });
            Log.Write($"默契就绪：enabled={On}");
        }

        private static void Fix(RapportState s)
        {
            (s.Words ??= new List<SharedWord>()).RemoveAll(w => w == null || string.IsNullOrWhiteSpace(w.Say) || w.Days == null || w.Days.Count == 0);
            (s.Forgotten ??= new List<string>()).RemoveAll(f => f == null);
            (s.Fed ??= new List<FedItem>()).RemoveAll(f => f == null || string.IsNullOrWhiteSpace(f.Name));
        }

        /// <summary>改一下、改了才存；暂时读不到就不改（免得拿空的盖掉原来的）。</summary>
        private bool Change(Func<RapportState, bool> act)
        {
            lock (_sync)
            {
                if (!_state.TryReload()) { Log.Write("默契：记录暂时读不到，这次没记"); return false; }
                if (!act(_state.Value)) return false;
                _save.Mark();
                return _save.Flush(now: true);
            }
        }

        /// <summary>日记里写到的一句（日记模块写完那天的日记时交来）。</summary>
        public void Learn((string say, string mean) ours, DateTime day, IReadOnlyList<string> spoken, Func<string, int> daysSaid)
        {
            if (On && Change(s => Rapport.Learn(s, ours.say, ours.mean, day, spoken, daysSaid))) Log.Write($"默契：记下你们之间的话「{ours.say}」");
        }

        /// <summary>算数的那些（回忆册用）；关着是空的。</summary>
        public IReadOnlyList<SharedWord> Words() { lock (_sync) return On ? Rapport.Known(_state.Value) : Array.Empty<SharedWord>(); }

        public void Forget(string say)
        {
            bool unsaved;
            lock (_sync)
            {
                if (_pending?.key == Rapport.Key(say)) _pending = null;
                Change(s => Rapport.Forget(s, say));
                unsaved = _save.Dirty;
            }
            if (unsaved) _host.Float?.Invoke("已忘掉，稍后保存", true);
        }

        /// <summary>他常喂她的吃的 / 喝的（讨吃的时用）。</summary>
        public string? Usual(bool drink) { lock (_sync) return On ? Rapport.Usual(_state.Value, drink) : null; }

        private void OnItem(FoodInfo f) { if (On && _host.FedByHim(f)) Change(s => Rapport.Fed(s, f.Name, f.Type, _k.Clock.Now)); }

        private void OnUserSpoke(string text)
        {
            try
            {
                lock (_sync)
                {
                    _pending = null;
                    if (!On || _state.Value.Words.Count == 0) return;
                    var now = _k.Clock.Now;
                    SharedWord? word = null;
                    Change(s => { (bool changed, word) = Rapport.Heard(s, text, now); return changed; });
                    if (word != null) _pending = (Rapport.Key(word.Say), now);
                }
            }
            catch (Exception ex) { Log.Write("默契出错：" + ex.Message); }
        }

        /// <summary>放进这一轮的实况。他那句没进对话（斜杠指令这类）的，过两分钟就不算了。</summary>
        private string? Take()
        {
            lock (_sync)
            {
                if (_pending is not { } p) return null;
                _pending = null;
                if (!On || (_k.Clock.Now - p.at).TotalMinutes is < 0 or > 2) return null;
                string? line = null;
                Change(s => (line = Rapport.Take(s, p.key, _k.Clock.Now)) != null);
                return line;
            }
        }

        public void Dispose()
        {
            if (_host == null) return;
            _host.Events.UserSpoke -= OnUserSpoke;
            _host.Pet.TookItemFrom -= OnItem;
            lock (_sync) _save?.Flush(now: true);
        }
    }
}
