#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Features.Life;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Muse;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 日程里写好的提醒：到点照原话说（勾了「换成她自己的话」才请她写一句）。怎么送到他眼前归「到点提醒」（<see cref="NudgeDesk"/>）：
    /// 安静时段、睡着也说，没看见的补卡片，断电不丢不重。和「到点去做」分开走：那边来问他时可能要等好几分钟。
    /// 交过去和收回都在日程的锁里做（锁的顺序：日程 → 到点提醒 → 开口仲裁），删掉的不会抢在收回前面说出来。
    /// </summary>
    internal sealed partial class TimetableModule
    {
        private readonly Dictionary<string, DateTime> _thinking = new Dictionary<string, DateTime>();   // 先请她想着的那几条、是几点那次的；还没到点就删了、改了的要收回

        /// <summary>交给「到点提醒」的键不带日期：每天同一条的，他一直没看见也只留最新一天的。</summary>
        private const string NudgePrefix = NudgeBox.PlanTag + ":";
        private static string NudgeKey(TimetableItem i) => NudgePrefix + i.Row;

        private void SayTick()
        {
            if (_host.Nudges is not { } nudges || !Open()) return;
            var now = _k.Clock.Now;
            bool on = On, pays = _host.ModelReady && _k.World.Current.InCharge && nudges.Seen();   // 他不在跟前就不花钱想，说原话
            var told = new List<string>();
            bool walked;
            lock (_sync)
            {
                walked = TakeBack(now, on);
                if (on && pays)
                    foreach (var s in Timetable.SaySoon(_state.Value, now, NudgeDesk.PrepareSeconds))
                        if (!_thinking.TryGetValue(NudgeKey(s.Item), out var at) || at != s.At)
                        {
                            _thinking[NudgeKey(s.Item)] = s.At;
                            nudges.Prepare(NudgeKey(s.Item), s.At, Line(s.Item));
                        }

                foreach (var s in Timetable.Pending(_state.Value, now).Where(x => x.Item.IsSay))
                {
                    double late = (now - s.At).TotalSeconds;
                    if (late > Timetable.SayLateHours * 3600) Timetable.Mark(_state.Value, s, RowState.Missed, "当时 VPet 没有打开", now);
                    else if (!on && late > NudgeDesk.LateSeconds) Timetable.Mark(_state.Value, s, RowState.Missed, Off, now);   // 刚到点的先留着：手滑关了马上打开，不会丢
                    else if (on && nudges.Due(Call(s, pays), late: late > NudgeDesk.LateSeconds))
                    {
                        _thinking.Remove(NudgeKey(s.Item));
                        Timetable.Mark(_state.Value, s, RowState.Done, null, now);
                        told.Add($"{s.Item.At} 提醒了你一次");
                    }
                    else continue;   // 那边没记好：留着，过几秒再交（认得出是同一条，不会重说）
                    walked = true;
                }
                if (walked) _state.Save();
            }
            foreach (string line in told)
            {
                _k.Journal.Add(JournalKinds.Errand, line);
                Log.Write("日程：" + line);
            }
            if (walked) Walked?.Invoke();
        }

        /// <summary>
        /// 拿想好了的、交出去了还没说出口的，和现在的时刻表对一遍：删了、改了、换掉了、日程关了、满十二小时没看见的，都收回。
        /// 没说出口的把「提醒过了」的记号也去掉。返回记号动了没有（调的那边存盘）。拿着锁调。
        /// </summary>
        private bool TakeBack(DateTime now, bool on)
        {
            if (_host.Nudges is not { } nudges) return false;
            var s = _state.Value;
            var says = Timetable.Of(s, now.AddDays(-1)).Concat(Timetable.Of(s, now)).Concat(Timetable.Of(s, now.AddDays(1))).Where(x => x.Item.IsSay).ToList();
            var hers = says.Where(x => on && x.Item.Hers && x.State == RowState.Ahead).Select(x => (NudgeKey(x.Item), x.At)).ToHashSet();   // 连几点那次一起认：明天那条还要她说，今天的改回原话也要收回
            foreach (string gone in _thinking.Where(t => !hers.Contains((t.Key, t.Value))).Select(t => t.Key).ToList()) { _thinking.Remove(gone); nudges.Withdraw(gone); }

            bool moved = false;
            foreach (var n in nudges.Pending(NudgePrefix))
            {
                var slot = says.FirstOrDefault(x => x.At == n.At && NudgeKey(x.Item) == n.Key);
                bool old = (now - n.At).TotalHours > Timetable.SayLateHours;
                if (on && slot != null && !old || !nudges.Withdraw(n.Key)) continue;   // false：已经说出口了
                if (slot != null && old) Timetable.Mark(s, slot, RowState.Missed, "你没有看到", now);
                else s.Marks.RemoveAll(m => m.Key == Timetable.DateKey(n.At) + " " + n.Key.Substring(NudgePrefix.Length));
                moved = true;
            }
            return moved;
        }

        private NudgeCall Call(Slot s, bool pays) => new NudgeCall
        {
            Key = NudgeKey(s.Item), Source = "日程", Tag = NudgeBox.PlanTag, At = s.At, Text = s.Item.Say, Mood = "招手",
            HistoryStub = Timetable.SayStub(s.Item), Line = s.Item.Hers && pays ? Line(s.Item) : null,
            Until = s.At.AddHours(Timetable.SayLateHours),
        };

        /// <summary>请她换成自己的话。</summary>
        private Func<CancellationToken, Task<(string, string?)?>> Line(TimetableItem item) => async ct =>
        {
            var r = await _k.Muse.AskAsync(new MuseRequest(NudgeBox.PlanTag, Timetable.SayInstruction(item)) { Shape = MuseShape.Line, RecentChat = 2, MaxTokens = 300, Matter = Matter.Always }, ct).ConfigureAwait(false);
            if (r.Ok && !r.Silent && !string.IsNullOrWhiteSpace(r.Text)) return (r.Text, r.Mood);
            Log.Write("日程：提醒那句没写成，说原话（" + (r.Error ?? "没出声") + "）");
            return null;
        };
    }
}
