using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using LolisChat.Core;
using LolisChat.Kernel;
using LolisChat.Kernel.Time;

namespace LolisChat.Features.Memory
{
    /// <summary>
    /// 小惦记：他随口提过、过几天值得问一句的事（「过两天去体检」「周末想打完那关」）。
    /// 写日记那次旁路请求顺带提取（不多花一次调用），到了该问的那天挂进实况一天，之后作废。
    /// 文件 open_loops.json。
    /// </summary>
    public sealed class OpenLoops
    {
        public sealed class Item
        {
            public string What { get; set; }
            public DateTime From { get; set; }
            public DateTime Ask { get; set; }
            /// <summary>已经挂进实况几次（到 MaxShows 就不再挂）。</summary>
            public int Shown { get; set; }
            /// <summary>上次挂进实况的时间。</summary>
            public DateTime Last { get; set; }
        }

        public const int MaxPerDay = 2;
        /// <summary>到日子后还能顺延几天（那天他没开电脑也不至于作废）。</summary>
        public const int GraceDays = 2;
        /// <summary>每件最多挂进几轮实况：第一回没问出口，隔一阵再给一次机会；再多就成了反复念叨。</summary>
        public const int MaxShows = 2;
        public const double ShowGapHours = 3;

        private static bool Due(Item x, DateTime now) => x.Ask.Date <= now.Date && (now.Date - x.Ask.Date).TotalDays <= GraceDays && x.Shown < MaxShows
            && !Later.Within(x.Last, now, TimeSpan.FromHours(ShowGapHours));
        private static bool Expired(Item x, DateTime now) => (now.Date - x.Ask.Date).TotalDays > GraceDays || x.Shown >= MaxShows;
        private readonly object _sync = new object();
        private readonly StateFile<List<Item>> _state;

        public OpenLoops(string path)
        {
            _state = new StateFile<List<Item>>(path, JsonOptions.Data, Log.Write, l => l.RemoveAll(x => x == null));
        }

        public IReadOnlyList<Item> Items { get { lock (_sync) return _state.Value.ToList(); } }

        /// <summary>加几条（同一件事不重复加）；过期的顺手清掉。</summary>
        public int Add(IEnumerable<Item> items, DateTime now)
        {
            int n = 0;
            lock (_sync)
            {
                if (!_state.TryReload()) return 0;
                _state.Value.RemoveAll(x => Expired(x, now));
                foreach (var it in items ?? Enumerable.Empty<Item>())
                {
                    if (string.IsNullOrWhiteSpace(it?.What) || Expired(it, now)) continue;   // 和清旧条目同一个判断：顺延期内的照收
                    if (_state.Value.Any(x => x.What == it.What)) continue;
                    _state.Value.Add(it); n++;
                }
                Save();
            }
            return n;
        }

        /// <summary>该问的（到日子起顺延 GraceDays 天、每件最多 MaxShows 轮、两轮隔 ShowGapHours，一次最多 MaxPerDay 件），拼成一句；没有返回 null。</summary>
        public string Fragment(DateTime now)
        {
            List<Item> due;
            lock (_sync)
            {
                if (!_state.TryReload()) return null;
                due = _state.Value.Where(x => Due(x, now)).OrderBy(x => x.Ask).ThenBy(x => x.From).Take(MaxPerDay).ToList();
                if (due.Count == 0) return null;
                foreach (var x in due) { x.Shown++; x.Last = now; }
                Save();
            }
            return "你记着想问问他：" + string.Join("；", due.Select(x => $"{x.What}（他 {x.From:MM-dd} 说的）"))
                + "——找个自然的时候顺口问一句，问过就不用再提";
        }

        private void Save() => _state.Save();

        /// <summary>
        /// 从日记回复的 JSON 里取 loops：[{"what":"…","ask":"MM-dd"}]。ask 是相对那一天的日子（1~7 天后）；
        /// 不合法、超出 7 天、早于那天的一律丢掉。
        /// </summary>
        public static List<Item> Parse(string reply, DateTime day)
        {
            var res = new List<Item>();
            try
            {
                var arr = Diary.Read(reply)?["loops"] as JsonArray;
                if (arr == null) return res;
                foreach (var n in arr)
                {
                    string what = n?["what"]?.GetValue<string>()?.Trim();
                    string ask = n?["ask"]?.GetValue<string>()?.Trim();
                    if (string.IsNullOrEmpty(what) || string.IsNullOrEmpty(ask)) continue;
                    if (!DateTime.TryParseExact(ask, "MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d)) continue;
                    var when = new DateTime(day.Year, d.Month, d.Day);
                    if (when < day.Date) when = when.AddYears(1);       // 12-30 说「01-02 问」
                    double gap = (when - day.Date).TotalDays;
                    if (gap < 1 || gap > 7) continue;
                    res.Add(new Item { What = what.Length > 40 ? what.Substring(0, 40) : what, From = day.Date, Ask = when });
                    if (res.Count >= 2) break;
                }
            }
            catch { }
            return res;
        }
    }
}
