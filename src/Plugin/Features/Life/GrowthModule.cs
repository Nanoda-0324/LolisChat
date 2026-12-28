#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Bond;
using LolisChat.Features.Expression;
using LolisChat.Features.Life;
using LolisChat.Kernel;
using LolisChat.Kernel.Journal;

namespace LolisChat.Plugin
{
    /// <summary>回忆册「成长」那张卡要的：她常做的活、一路上哪天到了哪一档。</summary>
    /// <param name="Practices">熟的在前。</param>
    /// <param name="Hidden">他不让在聊天里提的（<see cref="Practice.Key"/>）。</param>
    /// <param name="Steps">新的在前。</param>
    /// <param name="Partial">有的月份的事件簿这会儿读不出来，数会偏少。</param>
    internal sealed record GrowthView(IReadOnlyList<Practice> Practices, IReadOnlyList<string> Hidden, IReadOnlyList<(DateTime day, string text)> Steps, bool Partial)
    {
        /// <summary>见识：研究过几个问题、一起听过几首歌……，没有的不列。</summary>
        public IReadOnlyList<string> Seen { get; init; } = Array.Empty<string>();
        /// <summary>只有你们俩懂的话。</summary>
        public IReadOnlyList<SharedWord> Words { get; init; } = Array.Empty<SharedWord>();
    }

    /// <summary>
    /// 成长：从事件簿的收工记录里数她每样活做到哪一档（<see cref="Practices"/>）。
    /// 事件簿有新的收工就标一下，后台十分钟看一次，要重读就从头读一遍：不另存计数，也就不会和事件簿对不上。
    /// 他说了话的那一轮，说到她常做的事、问她拿手什么、哪样刚练熟，给她一句（<see cref="Growth.For"/>）。
    /// 状态 state\growth.json：提过哪些、他不让提哪些。
    /// </summary>
    internal sealed class GrowthModule : ILolisModule
    {
        private readonly object _sync = new object(), _reading = new object();   // 读文件只占着后一个：他正说话时不等它
        private LolisChatPlugin _host = null!;
        private KernelHost _k = null!;
        private StateFile<GrowthState> _state = null!;
        private volatile bool _dirty = true;
        private bool _partial;
        private IReadOnlyList<PracticeRound> _rounds = Array.Empty<PracticeRound>();
        private IReadOnlyList<(DateTime day, string text)> _notes = Array.Empty<(DateTime, string)>();
        private (GrowthLine line, DateTime at)? _pending;

        public string Name => "成长";

        private bool On => _host.Settings.Growth.Value.Enabled;
        private DateTime Today => DayTimeline.DayOf(_k.Clock.Now);

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，成长不启动");
            _state = new StateFile<GrowthState>(_k.Layout.State("growth.json"), JsonOptions.Data, m => Log.Write("成长：" + m), Fix, keepBackup: true);
            _k.Journal.Added += e => { if (Matters(e)) _dirty = true; };
            _k.Heartbeat.Every("成长", TimeSpan.FromMinutes(10), _ => { if (On) Refresh(); }, TimeSpan.FromMinutes(1));
            host.Events.UserSpoke += OnUserSpoke;
            host.State.AddOneShot(Take);
            host.Growth = View;
            host.HidePractice = Hide;
            _k.Console.Register("成长", "成长 [一句话]：她每样活做到哪一档；带话 = 他这么说会给她哪一句（只看）", args =>
            {
                Refresh();
                var all = All();
                if (args.Length > 0) lock (_sync) return Growth.For(string.Join(" ", args), Who.Name, all, _state.Value, Today)?.Text ?? "没有要给她的";
                return all.Count == 0 ? "事件簿里还没有做完的活" : string.Join("\n", all.Select(p => Num.Format($"{p.Name}：{(p.Level == 0 ? "还不算会" : p.Word)}（{p.Times} 回，{p.Days} 天，{p.First:yyyy-MM-dd} 起）")));
            });
            Log.Write($"成长就绪：enabled={On}");
        }

        private static void Fix(GrowthState s)
        {
            (s.Hidden ??= new List<string>()).RemoveAll(h => h == null);
            (s.Told ??= new List<string>()).RemoveAll(t => t == null);
            s.Said ??= new Dictionary<string, string>();
        }

        private static bool Matters(JournalEntry e) => e.Kind == JournalKinds.ActivityEnded || e.Text.StartsWith(ProficiencyModule.NoteHead, StringComparison.Ordinal);

        /// <summary>画画、研究有作品可数，不在这里算。</summary>
        private bool HasWorks(string? name) => name != null && (PaintLogic.IsPaintWork(_host.Settings.Paint.Value, name) || Research.IsResearchWork(_host.Settings.Outputs.Value, name));

        /// <summary>有新的就从头读一遍事件簿。哪个月读不到：手上的先留着，下次再来。</summary>
        private void Refresh()
        {
            lock (_reading)
            {
                if (!_dirty) return;
                _dirty = false;   // 先清：读的工夫里又来一条，下次再读
                try
                {
                    bool all = _k.Journal.TryRead(Milestones.Earliest, _k.Clock.Now.AddMinutes(1), Matters, out var book);
                    if (!all) _dirty = true;
                    if (!all && _rounds.Count > 0) { lock (_sync) _partial = true; return; }
                    var rounds = book.Where(e => !HasWorks(e.Get("name"))).Select(e => Practices.Round(e, DayTimeline.DayOf)).OfType<PracticeRound>().ToList();
                    var notes = book.Where(e => e.Kind != JournalKinds.ActivityEnded).Select(e => (DayTimeline.DayOf(e.At), e.Text[ProficiencyModule.NoteHead.Length..])).ToList();
                    lock (_sync) { _partial = !all; _rounds = rounds; _notes = notes; }
                }
                catch (Exception ex) { _dirty = true; Log.Write("成长：读事件簿出错 " + ex.Message); }
            }
        }

        private IReadOnlyList<Practice> All() { lock (_sync) return Practices.From(_rounds, Today); }

        private GrowthView? View()
        {
            if (!On) return null;
            Refresh();
            var all = All();
            lock (_sync)
            {
                _state.TryReload();
                return new GrowthView(all, _state.Value.Hidden, Growth.Steps(all).Concat(_notes.Select(n => (n.day, n.text))).OrderByDescending(s => s.day).ToList(), _partial)
                    { Seen = Seen(), Words = _host.Rapport?.Words() ?? Array.Empty<SharedWord>() };
            }
        }

        private List<string> Seen()
        {
            var set = _host.Settings;
            int asked = set.Growth.Value.Lore ? Lores.Distinct(_host.Lore?.Invoke() ?? Array.Empty<Lore>()).Count : 0;
            int songs = set.Senses.Value.Music ? _host.TopSongs?.Invoke(SongBook.Keep).Count ?? 0 : 0;
            int trips = 0;
            try { trips = LolisChatPlugin.TravelNotes(set.Outputs.Value).Files("*.md").Count(); } catch (IOException) { }   // 没去过就没有这个文件夹
            return new[] { (asked, "弄明白了 {0} 个问题"), (songs, "和你一起听过 {0} 首歌"), (trips, "写了 {0} 篇游记") }.Where(x => x.Item1 > 0).Select(x => string.Format(x.Item2, x.Item1)).ToList();
        }

        private void OnUserSpoke(string text)
        {
            try
            {
                lock (_sync)
                {
                    _pending = null;   // 上一句没用上的作废：过时了再提就怪了
                    if (!On || _rounds.Count == 0 || !_state.TryReload()) return;   // 他不让提的有哪些暂时读不到：先不提
                    if (Growth.For(text, Who.Name, Practices.From(_rounds, Today), _state.Value, Today) is { } line) _pending = (line, _k.Clock.Now);
                }
            }
            catch (Exception ex) { Log.Write("成长出错：" + ex.Message); }
        }

        /// <summary>放进这一轮的实况。他那句没进对话（斜杠指令这类）的，过两分钟就不算了。</summary>
        private string? Take()
        {
            lock (_sync)
            {
                if (_pending is not { } p) return null;
                _pending = null;
                if (!On || (_k.Clock.Now - p.at).TotalMinutes is < 0 or > 2) return null;
                if (p.line.Told != null || p.line.Said != null)
                {
                    if (!_state.TryReload()) return null;
                    Swap(Growth.Used(_state.Value, p.line, Today));
                }
                return p.line.Text;
            }
        }

        private void Hide(string key, bool hide)
        {
            lock (_sync)
            {
                if (!_state.TryReload()) { Log.Write("成长：记录暂时读不到，这次没改成"); return; }
                Swap(Growth.Hide(_state.Value, key, hide));
                _pending = null;
            }
            Log.Write($"成长：「{key}」以后{(hide ? "不提" : "可以提")}");
        }

        private void Swap(GrowthState s) { _state.Replace(s); _state.Save(); }

        public void Dispose() { try { if (_host != null) _host.Events.UserSpoke -= OnUserSpoke; } catch { } }
    }
}
