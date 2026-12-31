#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;

namespace LolisChat.Features.Life
{
    /// <summary>往哪儿加、从哪儿删：某一套里，或者只在某一天。</summary>
    public readonly record struct TimetablePlace(int Plan, DateTime Day)
    {
        public static TimetablePlace In(int plan) => new TimetablePlace(plan, default);
        public static TimetablePlace On(DateTime day) => new TimetablePlace(0, day.Date);
    }

    /// <summary>
    /// 怎么排日程（纯逻辑）：存几套、改哪一条、套用到哪几天、撤销。改不了的都返回一句为什么。
    /// 只能排今天起一个月内的日子。随便怎么改，都不会把已经过了点的补出来（<see cref="NoBackfill"/>）。
    /// 不加锁、不存盘：由模块管。
    /// </summary>
    public sealed class TimetableBook
    {
        public const int MaxPlans = 12, MaxItems = 24, NameChars = 12, SayChars = 100, Colors = 6;
        /// <summary>过去的日子留多久（月历上看得到当时排的哪套）。</summary>
        private const int KeepDays = 31;
        /// <summary>能连着退几步；这几分钟内撤销的，当那一下没发生过。</summary>
        private const int UndoSteps = 10, OopsMinutes = 5;
        /// <summary>钟点刚过去这么久还算数：写「15:05」时正是 15:05。</summary>
        private const double JustNowMinutes = 2;

        private readonly LinkedList<(string what, DateTime at, TimetableState was)> _undo = new LinkedList<(string, DateTime, TimetableState)>();
        private TimetableState _s;

        public TimetableBook(TimetableState state) { _s = state; }

        /// <summary>重新读到文件、没存上放回来时换成那一份；之前的撤销对不上了，清掉。</summary>
        public void Use(TimetableState state)
        {
            _s = state;
            _undo.Clear();
        }

        // ---------------- 哪些日子 ----------------

        /// <summary>最远能排到哪天：下个月的同一天。</summary>
        public static DateTime Last(DateTime today) => today.Date.AddMonths(1);
        public static bool Allowed(DateTime day, DateTime today) => day.Date >= today.Date && day.Date <= Last(today);

        /// <summary>快捷套用的几种。</summary>
        public static readonly IReadOnlyList<(string id, string label)> Spans = new[]
        {
            ("week-work", "本周工作日"), ("week-rest", "本周末"), ("next-work", "下周工作日"), ("next-rest", "下周末"),
            ("month-work", "一个月内的工作日"), ("month-rest", "一个月内的周末"), ("month-all", "一个月内每天"),
        };

        /// <summary>这一种从今天算起是哪几天（周一算一周的头一天；工作日 = 周一到周五）。这周的已经过完了就是空的。</summary>
        public static List<DateTime> Span(string id, DateTime today)
        {
            var nextWeek = today.Date.AddDays(7 - ((int)today.DayOfWeek + 6) % 7);
            static bool Rest(DateTime d) => d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            return Enumerable.Range(0, (Last(today) - today.Date).Days + 1).Select(n => today.Date.AddDays(n)).Where(d =>
                (!id.StartsWith("week") || d < nextWeek) && (!id.StartsWith("next") || d >= nextWeek && d < nextWeek.AddDays(7))
                && (!id.EndsWith("work") || !Rest(d)) && (!id.EndsWith("rest") || Rest(d))).ToList();
        }

        /// <summary>这一套用在今天起的几天。</summary>
        public static int Used(TimetableState s, int plan, DateTime today) => s.Days.Count(d => d.Plan == plan && string.CompareOrdinal(d.Date, Timetable.DateKey(today)) >= 0);

        /// <summary>这几天里排着别的一套的有几天。</summary>
        public static int Taken(TimetableState s, int plan, IEnumerable<DateTime> days) => days.Count(d => Timetable.PlanOf(s, d) is { } p && p.Id != plan);

        /// <summary>已经排到哪天了；今天起一天都没排是 null。</summary>
        public static DateTime? Until(TimetableState s, DateTime today) =>
            Enumerable.Range(0, (Last(today) - today.Date).Days + 1).Select(n => Last(today).AddDays(-n)).Select(d => (DateTime?)d).FirstOrDefault(d => Timetable.PlanOf(s, d!.Value) != null);

        // ---------------- 一套 ----------------

        private TimetablePlan? Find(int id) => _s.Plans.FirstOrDefault(p => p.Id == id);
        private const string Gone = "这一套已经不在了", RowGone = "这一条已经不在了";

        /// <summary>新建一套（copyOf：照着哪一套抄）。</summary>
        public (TimetablePlan? plan, string? why) New(DateTime now, int copyOf = 0)
        {
            if (_s.Plans.Count >= MaxPlans) return (null, $"最多保存 {MaxPlans} 套日程");
            var from = Find(copyOf);
            string stem = from?.Name ?? "日程";
            if (stem.Length > NameChars - 3) stem = stem.Substring(0, NameChars - 3);
            var p = new TimetablePlan
            {
                Id = _s.NextId,
                Name = Enumerable.Range(from == null ? 1 : 2, MaxPlans + 1).Select(n => $"{stem} {n}").First(n => _s.Plans.All(x => x.Name != n)),
                Color = Enumerable.Range(0, Colors).OrderBy(c => _s.Plans.Count(x => x.Color % Colors == c)).First(),
                Items = (from?.Items ?? new List<TimetableItem>()).Select(i => i.Copy()).ToList(),
            };
            Did($"新建了「{p.Name}」", now, () => { _s.NextId++; _s.Plans.Add(p); });
            return (p, null);
        }

        public string? Rename(int id, string name, DateTime now)
        {
            name = Txt.OneLine(name);
            if (Find(id) is not { } p) return Gone;
            if (name.Length == 0) return "请填写名字";
            if (name.Length > NameChars) return $"名字最多 {NameChars} 个字";
            if (_s.Plans.Any(x => x != p && x.Name == name)) return $"已经有一套日程叫「{name}」";
            return Did($"「{p.Name}」改名为「{name}」", now, () => p.Name = name);
        }

        /// <summary>删掉一套：今天起用着它的日子就空着（只在那天的几条还在）。</summary>
        public string? Drop(int id, DateTime now)
        {
            if (Find(id) is not { } p) return Gone;
            return Did($"删除了「{p.Name}」", now, () =>
            {
                _s.Plans.Remove(p);
                foreach (var d in _s.Days.Where(d => d.Plan == id)) Pick(d, 0);
            });
        }

        // ---------------- 一条 ----------------

        /// <summary>
        /// 加一条；old：换掉哪一条（改）。加不了返回为什么。
        /// 往某一天加、old 是那套里的：只改这天（那套不动）。往某一天加的活和那套里的撞了钟点：这天做加的这件。
        /// </summary>
        public string? Put(TimetablePlace to, TimetableItem item, DateTime now, TimetableItem? old = null)
        {
            if (Timetable.Clock(item.At) is not { } at) return "请把时间写成 15:00 这样";
            string say = Txt.OneLine(item.Say);
            if (item.IsSay && say.Length == 0) return "请填写到时间时要她说什么";
            if (say.Length > SayChars) return $"一句最多 {SayChars} 个字";
            var made = new TimetableItem { At = at.ToString(@"hh\:mm"), Do = item.IsSay ? "" : item.Do.Trim(), Say = item.IsSay ? say : "", Hers = item.IsSay && item.Hers };

            var plan = Find(to.Plan);
            if (to.Plan > 0 && plan == null) return Gone;
            if (to.Plan == 0 && !Allowed(to.Day, now)) return $"只能安排今天到 {Last(now):MM-dd} 的日程";
            var day = to.Plan > 0 ? null : Timetable.DayOf(_s, to.Day);
            var list = plan?.Items ?? day?.Extra ?? new List<TimetableItem>();
            var under = to.Plan > 0 ? null : Timetable.PlanOf(_s, to.Day)?.Items;   // 往某一天加：那天用的那套
            var was = old == null ? null : list.FirstOrDefault(i => i.Row == old.Row);
            var below = was != null || old == null ? null : under?.FirstOrDefault(i => i.Row == old.Row);
            if (old != null && was == null && below == null) return RowGone;
            if (list.Any(i => i != was && i.Row == made.Row) || under?.Any(i => i != below && i.Row == made.Row && day?.Skip.Contains(i.Row) != true) == true) return "这一条已经有了";
            if (!made.IsSay && list.FirstOrDefault(i => i != was && !i.IsSay && i.At == made.At) is { } busy) return $"{made.At} 已经排了「{busy.Do}」";
            if (was == null && list.Count >= MaxItems) return $"最多 {MaxItems} 条";

            string where = plan != null ? $"「{plan.Name}」" : $"{to.Day:MM-dd} ";
            string over = !made.IsSay && under?.FirstOrDefault(i => i != below && !i.IsSay && i.At == made.At && day?.Skip.Contains(i.Row) != true) is { } hit ? $"，这天不做「{hit.Do}」了" : "";
            return Did(where + (old == null ? "增加了" : "修改了") + $" {made.At} {Txt.Brief(made.What, 12)}{over}", now, () =>
            {
                if (to.Plan == 0 && day == null) _s.Days.Add(day = new TimetableDay { Date = Timetable.DateKey(to.Day), Extra = list });
                if (was != null) list.Remove(was);
                if (below != null) day!.Skip.Add(below.Row);
                list.Add(made);
            });
        }

        public string? Remove(TimetablePlace from, TimetableItem item, DateTime now)
        {
            var plan = Find(from.Plan);
            var list = from.Plan > 0 ? plan?.Items : Timetable.DayOf(_s, from.Day)?.Extra;
            if (list?.FirstOrDefault(i => i.Row == item.Row) is not { } was) return RowGone;
            return Did((plan != null ? $"「{plan.Name}」" : $"{from.Day:MM-dd} ") + $"删除了 {was.At} {Txt.Brief(was.What, 12)}", now, () => list.Remove(was));
        }

        /// <summary>那套里的这一条，只有这天不做 / 又做了。</summary>
        public string? Skip(DateTime day, TimetableItem item, bool skip, DateTime now)
        {
            if (Timetable.DayOf(_s, day) is not { } d || Timetable.PlanOf(_s, day)?.Items.Any(i => i.Row == item.Row) != true) return RowGone;
            if (d.Skip.Contains(item.Row) == skip) return null;
            return Did($"{day:MM-dd} {(skip ? "不做" : "恢复了")} {item.At} {Txt.Brief(item.What, 12)}", now, () => { if (skip) d.Skip.Add(item.Row); else d.Skip.Remove(item.Row); });
        }

        // ---------------- 套用 ----------------

        /// <summary>把一套套到这几天（plan 0 = 不排）；一个月以外的不管。返回套了几天。</summary>
        /// <param name="onlyEmpty">排着别的一套的日子不动。</param>
        public int Apply(int plan, IEnumerable<DateTime> days, DateTime now, bool onlyEmpty = false) =>
            Paint(plan, days.Where(d => !onlyEmpty || Timetable.PlanOf(_s, d) == null), Array.Empty<DateTime>(), now);

        /// <summary>月历上点好的一批：on 用这一套，off 不排了。算一次改动。返回动了几天。</summary>
        public int Paint(int plan, IEnumerable<DateTime> on, IEnumerable<DateTime> off, DateTime now)
        {
            if (plan != 0 && Find(plan) == null) return 0;
            List<(DateTime day, TimetableDay? was, int to)> Real(IEnumerable<DateTime> days, int to) => days.Where(d => Allowed(d, now)).Select(d => (d.Date, Timetable.DayOf(_s, d), to)).Where(x => (x.Item2?.Plan ?? 0) != to).ToList();
            var all = Real(on, plan);
            int set = plan == 0 ? 0 : all.Count, replaced = set == 0 ? 0 : all.Count(x => x.was is { Plan: > 0 });
            all.AddRange(Real(off, 0));
            if (all.Count == 0) return 0;
            int cleared = all.Count - set;
            string what = string.Join("，", new[]
            {
                set > 0 ? $"「{Find(plan)!.Name}」套用到了 {set} 天" : "", replaced > 0 ? $"替换了 {replaced} 天原来的安排" : "", cleared > 0 ? $"清空了 {cleared} 天的安排" : "",
            }.Where(x => x.Length > 0));
            Did(what, now, () =>
            {
                foreach (var (day, was, to) in all)
                {
                    var d = was;
                    if (d == null) _s.Days.Add(d = new TimetableDay { Date = Timetable.DateKey(day) });
                    Pick(d, to);
                }
            });
            return all.Count;
        }

        private static void Pick(TimetableDay d, int plan)
        {
            d.Plan = plan;
            d.Skip.Clear();
        }

        /// <summary>快排到头了：照前一周的样子接着排到一个月。返回接了几天。</summary>
        public int Extend(DateTime now)
        {
            if (Until(_s, now) is not { } last || last >= Last(now)) return 0;
            var picks = new Dictionary<DateTime, int>();
            for (var d = last.AddDays(1); d <= Last(now); d = d.AddDays(1))
            {
                int plan = picks.GetValueOrDefault(d.AddDays(-7), Timetable.PlanOf(_s, d.AddDays(-7))?.Id ?? 0);
                if (plan > 0) picks[d] = plan;
            }
            if (picks.Count == 0) return 0;
            Did($"按前一周的安排，接着排了 {picks.Count} 天", now, () =>
            {
                foreach (var (day, plan) in picks)
                {
                    var d = Timetable.DayOf(_s, day);
                    if (d == null) _s.Days.Add(d = new TimetableDay { Date = Timetable.DateKey(day) });
                    Pick(d, plan);
                }
            });
            return picks.Count;
        }

        // ---------------- 撤销、不补过了点的 ----------------

        /// <summary>刚才那一下做了什么（「「休息」套到了 3 天，换掉了 2 天原来的」）；没有能撤销的是 null。</summary>
        public string? Undoable => _undo.Last?.Value.what;

        /// <summary>改一下：先留底，改完收拾，过了点的不补。总是返回 null（改成了）。</summary>
        private string? Did(string what, DateTime now, Action change)
        {
            var was = _s.Copy();
            var pending = Timetable.Pending(_s, now);
            change();
            Tidy(now);
            NoBackfill(pending, now);
            _undo.AddLast((what, now, was));
            if (_undo.Count > UndoSteps) _undo.RemoveFirst();
            return null;
        }

        /// <summary>退回到刚才那一下之前（能连着退）。走到哪了的记号不动。</summary>
        public string? Undo(DateTime now)
        {
            if (_undo.Last?.Value is not { } u) return "没有可以撤销的操作";
            _undo.RemoveLast();
            var pending = Timetable.Pending(_s, now);
            var waiting = (now - u.at).TotalMinutes is >= 0 and < OopsMinutes ? Timetable.Pending(u.was, now).Select(s => s.Key).ToHashSet() : new HashSet<string>();   // 这几分钟里到点的也算
            (_s.Plans, _s.Days) = (u.was.Plans, u.was.Days);
            Tidy(now);
            NoBackfill(pending, now, s => waiting.Contains(s.Key));
            return null;
        }

        /// <summary>
        /// 这一改冒出来的、已经过了点的几条：记成「排上时已经过点了」，不去做、不提醒、也不算错过（下午套上一套，早上的不会一股脑补出来）。
        /// 例外：钟点刚过去的；正在等她腾出空的那件活换了个内容。
        /// </summary>
        private void NoBackfill(IReadOnlyCollection<Slot> before, DateTime now, Func<Slot, bool>? fine = null)
        {
            var after = Timetable.Pending(_s, now);
            foreach (var s in after)
            {
                if (before.Any(b => b.Key == s.Key) || (now - s.At).TotalMinutes < JustNowMinutes || fine?.Invoke(s) == true) continue;
                if (!s.Item.IsSay && before.Any(b => !b.Item.IsSay && b.At == s.At && after.All(a => a.Key != b.Key))) continue;
                Timetable.Mark(_s, s, RowState.Past, null, now);
            }
        }

        // ---------------- 收拾、搬旧的 ----------------

        /// <summary>去掉空的日子和太久以前的。返回动了没有。</summary>
        public bool Tidy(DateTime now)
        {
            int n = _s.Days.RemoveAll(d => d.Plan == 0 && d.Extra.Count == 0 || string.CompareOrdinal(d.Date, Timetable.DateKey(now.AddDays(-KeepDays))) < 0);
            _s.Days.Sort((a, b) => string.CompareOrdinal(a.Date, b.Date));
            return n > 0;
        }

        /// <summary>
        /// 把 12-25 以前那张平的单子搬成存档，套到今天起一个月。都是「每天」的是一套；分工作日、周末的是两套。只搬一次。
        /// 今天早就过了点的不补，刚到点还在等的照旧去。返回动了没有。
        /// </summary>
        public bool Import(IReadOnlyCollection<TimetableRow>? rows, DateTime now, int waitMinutes) => Import(rows, now, waitMinutes, out _);

        // Moved 只代表检查过旧表。只有这次真搬全了，调用方存盘成功后才可以清旧表。
        internal bool Import(IReadOnlyCollection<TimetableRow>? rows, DateTime now, int waitMinutes, out bool copied)
        {
            copied = false;
            if (_s.Moved) return false;
            _s.Moved = true;
            var good = (rows ?? Array.Empty<TimetableRow>()).Where(r => r != null && !string.IsNullOrWhiteSpace(r.Do) && Timetable.Clock(r.At) != null).ToList();
            if (good.Count == 0 || _s.Plans.Count > 0 || _s.Days.Count > 0) return true;
            void Move(string name, string span, Func<TimetableRow, bool> mine)
            {
                var items = good.Where(mine).Select(r => new TimetableItem { At = Timetable.Clock(r.At)!.Value.ToString(@"hh\:mm"), Do = r.Do.Trim() }).DistinctBy(i => i.Row).ToList();
                if (items.Count == 0) return;
                int id = _s.NextId++;
                _s.Plans.Add(new TimetablePlan { Id = id, Name = name, Color = _s.Plans.Count, Items = items });
                _s.Days.AddRange(Span(span, now).Select(d => new TimetableDay { Date = Timetable.DateKey(d), Plan = id }));
            }
            if (good.All(r => r.Days == "every")) Move("每天", "month-all", _ => true);
            else
            {
                Move("工作日", "month-work", r => r.Days != "rest");
                Move("周末", "month-rest", r => r.Days != "work");
            }
            Tidy(now);
            NoBackfill(Array.Empty<Slot>(), now, s => !Timetable.Late(s, now, waitMinutes));
            copied = good.Count == rows?.Count && good.All(r => r.Days is "every" or "work" or "rest");
            return true;
        }
    }
}
