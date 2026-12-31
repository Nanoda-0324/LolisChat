#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Life;
using LolisChat.Kernel;
using VPet_Simulator.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 她的日程：到点让她去做排好的事（规矩、文字在 <see cref="Timetable"/>，怎么排在 <see cref="TimetableBook"/>；开工、没套餐时来问他用自理那套，
    /// 见 SelfCareModule.Planned.cs；到点提醒他在 TimetableModule.Say.cs）。
    /// 她在忙、在睡就等一会儿，等过头了算错过，今天不补。VPet 自己的日程表开着时她的活整个停下，两份日程不会打架；提醒照说。
    /// 存着的几套、哪天用哪套、走到哪了都在 state\timetable.json 里，一次写完；设置节 timetable 只剩开关和等多久。
    /// </summary>
    internal sealed partial class TimetableModule : ILolisModule
    {
        private const string Unread = "日程记录暂时无法读取，请过一会儿再试", Off = "当时日程已关闭";
        private readonly object _sync = new object();
        private readonly Dictionary<string, string> _why = new Dictionary<string, string>();   // 每条到点以后，是什么一直拦着
        private LolisChatPlugin _host = null!;
        private KernelHost _k = null!;
        private StateFile<TimetableState> _state = null!;
        private TimetableBook _book = null!;
        private bool _opened;
        private volatile bool _paused;

        public string Name => "日程";

        private TimetableConfig Cfg => _host.Settings.Timetable.Value;
        private bool On => Cfg.Enabled;

        /// <summary>排法变了：加了、改了、套用了。哪个线程都可能。</summary>
        public event Action? Edited;
        /// <summary>走到哪变了（到点了、做完了、停下了）。哪个线程都可能。</summary>
        public event Action? Walked;

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，日程不启动");
            _state = new StateFile<TimetableState>(_k.Layout.State("timetable.json"), JsonOptions.Data, m => Log.Write("日程：" + m), TimetableState.Fix, keepBackup: true);
            _book = new TimetableBook(_state.Value);
            Open();
            host.Timetable = this;
            host.NextPlanned = () => On && !_paused ? Locked(s => Timetable.UntilNext(s, _k.Clock.Now)) : null;
            host.State.AddFragment(() => On ? Locked(s => Timetable.Fragment(s, _k.Clock.Now, acts: !_paused)) : null);
            host.Pet.WorkEnded += i =>
            {
                if (i.work == null) return;
                bool mine;
                lock (_sync) if (mine = Timetable.Ended(_state.Value, SelfCareModule.DisplayName(i.work), i.Reason == WorkTimer.FinishWorkInfo.StopReason.TimeFinish)) _state.Save();
                if (mine) Walked?.Invoke();
            };
            host.Settings.Timetable.Changed += (_, _) => { SayTick(); Walked?.Invoke(); };
            _k.Heartbeat.EveryAsync("日程", TimeSpan.FromSeconds(15), _ => TickAsync(), TimeSpan.FromSeconds(20));
            _k.Heartbeat.Every("日程提醒", TimeSpan.FromSeconds(5), _ => SayTick(), TimeSpan.FromSeconds(12));
            _k.Console.Register("日程", "日程 [加 15:00 随手画画 | 说 12:30 该吃饭啦 | 让她说 12:30 该吃饭啦 | 删 1 | 套 工作日 下周工作日 | 撤销]：看今天的时刻表和存着的几套；加、删的只在今天；把一套套到哪几天", Command);
            Log.Write(Locked(s => $"日程就绪：存着 {s.Plans.Count} 套，今天 {Timetable.Of(s, _k.Clock.Now).Count} 条，enabled={Cfg.Enabled}"));
        }

        private T Locked<T>(Func<TimetableState, T> f) { lock (_sync) return f(_state.Value); }

        // ---------------- 读、改 ----------------

        /// <summary>第一次读到文件：收拾上次没走完的，把旧写法搬进来。没读到返回 false，过会儿再来。不要拿着锁调（会写设置）。</summary>
        private bool Open()
        {
            lock (_sync) if (_opened) return true;
            var cfg = Cfg;
            bool moved = false;
            var doing = _host.Pet.Current;   // 要等界面线程：不能拿着锁问，界面那边也在等这把锁
            lock (_sync)
            {
                if (_opened) return true;
                if (!_state.TryReload()) return false;
                _book.Use(_state.Value);
                var before = _state.Value.Copy();
                var now = _k.Clock.Now;
                bool dirty = Timetable.Restarted(_state.Value, doing != null ? SelfCareModule.DisplayName(doing) : null);
                dirty |= _book.Tidy(now);
                // 设置这会儿读不全：手上的是默认的空单子，别当成「没有旧的」把那张清了，下次启动再搬
                if (_host.Settings.Sure("timetable") && !_host.Settings.Timetable.Section.Unread("rows")) dirty |= _book.Import(cfg.Rows, now, cfg.WaitMinutes, out moved);
                if (dirty && !_state.Save()) { PutBack(before); return false; }
                _opened = true;
            }
            if (!moved || !ReferenceEquals(cfg, Cfg)) return true;
            Log.Write($"日程：以前排的 {cfg.Rows.Count} 条搬进存档，套到 {TimetableBook.Last(_k.Clock.Now):MM-dd}");
            // 清不掉就留着。以后光凭搬过的标记不能确定两边还是同一张单子。
            try { _host.Settings.Timetable.Patch("rows", new List<TimetableRow>()); }
            catch (Exception ex) { Log.Write("日程：旧的那张单子还留着 " + ex.Message); }
            return true;
        }

        private void PutBack(TimetableState before)
        {
            _state.Replace(before);
            _book.Use(before);
        }

        /// <summary>现在的样子（另抄一份，界面随便用）。</summary>
        public TimetableState Look() => Locked(s => s.Copy());

        /// <summary>刚才那一下能不能撤销：一句做了什么，没有是 null。</summary>
        public string? Undoable { get { lock (_sync) return _book.Undoable; } }

        /// <summary>改一下排法；op 返回为什么改不了，改成了是 null。存不上就放回原样。交出去、还没说出口的提醒，改没了的当场收回。</summary>
        public string? Change(Func<TimetableBook, string?> op)
        {
            if (!Open()) return Unread;
            bool on = On;
            lock (_sync)
            {
                var before = _state.Value.Copy();
                if (op(_book) is string why) return why;
                if (!_state.Save()) { PutBack(before); return "未能保存，请过一会儿再试"; }
                if (TakeBack(_k.Clock.Now, on)) _state.Save();
            }
            Edited?.Invoke();
            return null;
        }

        /// <summary>退回到上一下之前。</summary>
        public string? Undo() => Change(b => b.Undo(_k.Clock.Now));

        // ---------------- 到点去做 ----------------

        private async Task TickAsync()
        {
            if (!Open()) return;   // 今天走到哪暂时读不到：先不动，免得做过的再做一遍
            var cfg = Cfg;
            bool paused = await _host.MW.Dispatcher.InvokeAsync(() => _host.MW.ScheduleTask?.IsOn == true).Task.ConfigureAwait(false);
            if (paused != _paused)
            {
                _paused = paused;
                if (cfg.Enabled) Log.Write(paused ? "日程：VPet 的日程表开着，她的活先停下（提醒照说）" : "日程：VPet 的日程表关了，接着照这边来");
                Walked?.Invoke();
            }

            var due = Locked(s => Timetable.Pending(s, _k.Clock.Now)).Where(d => !d.Item.IsSay).ToList();
            // 他点过头、那会儿没开起来的，从点头起再等一小时
            bool Late(Slot d) => Timetable.Late(d, _k.Clock.Now, cfg.WaitMinutes) && _host.PlannedAgreed?.Invoke(d.Key) != true;
            foreach (var late in due.Where(Late))
                Mark(late, RowState.Missed, !cfg.Enabled ? Off : paused ? "VPet 的日程表已开启" : _why.GetValueOrDefault(late.Key, "当时 VPet 没有打开"));
            var next = due.FirstOrDefault(d => !Late(d));
            if (next == null || !cfg.Enabled || paused || _host.GoPlanned == null) return;

            var (going, why) = await _host.GoPlanned(next.Item.Do, next.Key, () => On && Here(next)).ConfigureAwait(false);
            if (!Here(next)) return;   // 问他的这几分钟里，这条删了、换掉了
            if (going == Going.Went) Mark(next, RowState.Doing, null);
            else if (going == Going.No) Mark(next, RowState.Missed, why);
            else if (why != null) _why[next.Key] = why;
        }

        /// <summary>这条还排着、还没走。</summary>
        private bool Here(Slot slot) => Locked(s => Timetable.Of(s, slot.At).Any(x => x.Key == slot.Key && x.State == RowState.Ahead));

        private void Mark(Slot s, RowState to, string? why)
        {
            lock (_sync) { Timetable.Mark(_state.Value, s, to, why, _k.Clock.Now); _state.Save(); }
            _why.Remove(s.Key);
            if (to == RowState.Missed) Log.Write($"日程：{s.At:HH:mm}「{s.Item.What}」今天错过了（{why}）");
            Walked?.Invoke();
        }

        // ---------------- 看（卡片和调试命令用） ----------------

        /// <summary>VPet 自己的日程表开着，她的活停着。</summary>
        public bool Paused => _paused;

        /// <summary>这件活要先告诉他的：现在没有、等级不够、那会儿她在睡、和同一张时刻表里别的挨得太近。没有、或者是提醒，返回 null。界面线程上调。</summary>
        /// <param name="day">排在哪一天；存着的一套里的，按今天算。</param>
        public string? Worry(TimetableItem item, IEnumerable<TimetableItem> with, DateTime day)
        {
            if (item.IsSay || _host.AllActivities?.Invoke() is not { } all || Timetable.Clock(item.At) is not { } at) return null;
            var o = all.options.FirstOrDefault(x => x.Name == item.Do);
            if (o == null) return "现在没有这项活动";
            if (o.LevelLimit > all.level) return $"需要 {o.LevelLimit} 级，她现在 {all.level} 级";
            if (_host.NightAt(day.Date + at)) return "那时她应该在睡觉，很可能会错过";
            return Timetable.Crowded(with, item, o.Minutes, Cfg.WaitMinutes) is { } next ? $"要做 {o.Minutes} 分钟，会赶不上 {next.At} 的「{next.Do}」" : null;
        }

        /// <summary>整张时刻表只说一次的：里面有几件工作、学习没有套餐，到点每件都会先来问他。都能自己去是 null。界面线程上调。</summary>
        public string? Passes(IEnumerable<TimetableItem> items, DateTime day)
        {
            if (_host.AllActivities?.Invoke() is not { } all) return null;
            var passes = SchedulePass.Read(_host.MW);
            var asks = items.Where(i => !i.IsSay).Select(i => (i, o: all.options.FirstOrDefault(x => x.Name == i.Do))).Where(x => x.o != null && x.o.LevelLimit <= all.level)
                .Select(x => (x.i, why: passes.WhyNot(x.o!.Kind, x.o.LevelLimit, day.Date + Timetable.Clock(x.i.At)))).Where(x => x.why != null).ToList();
            return asks.Count == 0 ? null : $"{string.Join("、", asks.Select(x => x.i.Do).Distinct().Take(4))}{(asks.Select(x => x.i.Do).Distinct().Count() > 4 ? " 等" : "")}：{string.Join("、", asks.Select(x => x.why).Distinct())}，到时间后{(asks.Count > 1 ? "每件都" : "")}会先问你，你同意后才去。";
        }

        /// <summary>今天给她排的活（小计划先从里面挑）；关着、停着是空的。</summary>
        public IReadOnlyCollection<string> ActsToday() => !On || _paused ? Array.Empty<string>()
            : Locked(s => Timetable.Of(s, _k.Clock.Now).Where(x => !x.Item.IsSay && x.State is RowState.Ahead or RowState.Doing).Select(x => x.Item.Do).Distinct().ToList());

        private string Command(string[] args)
        {
            var now = _k.Clock.Now;
            var today = TimetablePlace.On(now);
            string? said = null;
            if (args.Length >= 3 && args[0] is "加" or "说" or "让她说")
            {
                var item = args[0] != "加" ? new TimetableItem { At = args[1], Say = string.Join(" ", args.Skip(2)), Hers = args[0] == "让她说" } : new TimetableItem { At = args[1], Do = args[2] };
                var known = _host.MW.Dispatcher.Invoke(() => _host.AllActivities?.Invoke().options);
                said = !item.IsSay && known?.Any(o => o.Name == item.Do) != true ? $"没有「{item.Do}」这件活" : Change(b => b.Put(today, item, now));
            }
            else if (args.Length == 2 && args[0] == "删")
            {
                var slots = Locked(s => Timetable.Of(s, now));
                said = !int.TryParse(args[1], out int n) || n < 1 || n > slots.Count ? "删第几条？"
                    : Change(b => slots[n - 1].Own ? b.Remove(today, slots[n - 1].Item, now) : b.Skip(now, slots[n - 1].Item, true, now));
            }
            else if (args.Length == 1 && args[0] == "撤销") said = Undo();
            else if (args.Length == 3 && args[0] == "套")
            {
                int plan = Locked(s => s.Plans.FirstOrDefault(p => p.Name == args[1])?.Id ?? 0);
                string? span = TimetableBook.Spans.FirstOrDefault(x => x.label == args[2]).id;
                said = plan == 0 ? $"没有叫「{args[1]}」的" : span == null ? "套到哪几天：" + string.Join("、", TimetableBook.Spans.Select(x => x.label))
                    : Change(b => { b.Apply(plan, TimetableBook.Span(span, now), now); return null; });
            }
            if (said != null) return said;
            return Locked(s =>
            {
                var slots = Timetable.Of(s, now);
                return (slots.Count == 0 ? "今天一条都没排" : (Cfg.Enabled ? _paused ? "VPet 的日程表开着，她的活停着\n" : "" : "日程关着\n")
                    + string.Join("\n", slots.Select((x, i) => $"{i + 1}. {x.At:HH:mm} {(x.Item.IsSay ? $"提醒「{x.Item.Say}」" : x.Item.Do)}{(x.Own ? "（只在今天）" : "")}：{Timetable.StateText(x, now)}")))
                    + (s.Plans.Count == 0 ? "" : "\n存着的：" + string.Join("、", s.Plans.Select(p => $"{p.Name}（{p.Items.Count} 条，用在 {TimetableBook.Used(s, p.Id, now)} 天）")));
            });
        }

        public void Dispose() { }
    }
}
