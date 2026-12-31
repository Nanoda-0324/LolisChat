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
    /// 写日记那次旁路请求顺带提取（不多花一次调用），到了该问的那天挂进实况，问出口了（或者他自己聊到了）就算完，之后作废。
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
            /// <summary>哪时聊到的（她问了，或者他自己说起）；没聊到是默认值。</summary>
            public DateTime Talked { get; set; }
        }

        public const int MaxPerDay = 2;
        /// <summary>到日子后还能顺延几天（那天他没开电脑也不至于作废）。</summary>
        public const int GraceDays = 2;
        /// <summary>每件最多挂进几轮实况：第一回没问出口，隔一阵再给一次机会；再多就成了反复念叨。</summary>
        public const int MaxShows = 2;
        public const double ShowGapHours = 3;
        /// <summary>聊到过的记这么多天：她一问，当天的日记又会把它当成新的惦记，不拦就换个说法接着问。</summary>
        public const int TalkedDays = 7;
        /// <summary>刚挂出去这么多分钟内的那句，提到一处就算问了：排队、想话、说出口要一会儿。</summary>
        private const double FreshMinutes = 10;
        /// <summary>重合到这么多算同一件事（和研究题目同一条线，见 Lores.SameAt）。</summary>
        private const double SameAt = 0.3;
        /// <summary>约定、日子、「结果」这类字哪件事里都有，说明不了是哪件。</summary>
        private static readonly HashSet<string> Vague = new HashSet<string>(StringComparer.Ordinal)
            { "说好", "答应", "打算", "准备", "上次", "下次", "一次", "最近", "周末", "早上", "中午", "下午", "晚上", "后天", "一下", "一起", "时间", "一直",
              "结果", "情况", "进展", "消息", "后来", "顺利", "终于", "加油", "这周", "本周", "下周", "上周",
              "周一", "周二", "周三", "周四", "周五", "周六", "周日", "星期", "期一", "期二", "期三", "期四", "期五", "期六", "期日", "期天" };

        private static bool Done(Item x) => x.Talked != default;
        private static bool Due(Item x, DateTime now) => !Done(x) && x.Ask.Date <= now.Date && (now.Date - x.Ask.Date).TotalDays <= GraceDays && x.Shown < MaxShows
            && !Later.Within(x.Last, now, TimeSpan.FromHours(ShowGapHours));
        private static bool Fresh(Item x, DateTime now) => Later.Within(x.Last, now, TimeSpan.FromMinutes(FreshMinutes));
        // 最后一轮还在等回复时，补写日记不能把它清掉。Due 仍会拦住第三次展示。
        private static bool Expired(Item x, DateTime now) => Done(x)
            ? !Later.Within(x.Talked, now, TimeSpan.FromDays(TalkedDays))
            : !Fresh(x, now) && ((now.Date - x.Ask.Date).TotalDays > GraceDays || x.Shown >= MaxShows);
        private readonly object _sync = new object();
        private readonly StateFile<List<Item>> _state;

        public OpenLoops(string path)
        {
            _state = new StateFile<List<Item>>(path, JsonOptions.Data, Log.Write, l => l.RemoveAll(x => x == null));
        }

        public IReadOnlyList<Item> Items { get { lock (_sync) return _state.Value.ToList(); } }

        private static HashSet<string> Terms(string s) { var t = TextPairs.Topic(s); t.ExceptWith(Vague); return t; }

        private static bool Same(string a, string b) => a == b || TextPairs.Alike(Terms(a), Terms(b)) >= SameAt;

        /// <summary>还记着的和这几天聊到过的，写日记时告诉她别再列。</summary>
        public List<string> Known(DateTime now)
        {
            lock (_sync)
            {
                if (!_state.TryReload()) return new List<string>();
                return _state.Value.Where(x => !Expired(x, now)).Select(x => x.What).ToList();
            }
        }

        /// <summary>
        /// 一轮说完了：看聊没聊到记着的事，聊到的不再问。刚挂出去的，她那句提到一处就算；别的时候要对上两处（只有一处可对的，对上就算），免得随口一个词就划掉。
        /// 还没到该问的日子不算：「明天去体检」是预告，结果还没问呢。返回划掉几件。
        /// </summary>
        public int Heard(string hers, IEnumerable<string> his, DateTime now)
        {
            var she = Terms(hers);
            var he = Terms(string.Join("\n", his ?? Enumerable.Empty<string>()));
            if (she.Count + he.Count == 0) return 0;
            lock (_sync)
            {
                if (!_state.TryReload()) return 0;
                var hit = _state.Value.Where(x => !Done(x) && x.Ask.Date <= now.Date && !Expired(x, now) && Mentioned(x)).ToList();
                if (hit.Count == 0) return 0;
                foreach (var x in hit) x.Talked = now;
                Save();
                return hit.Count;
            }

            bool Mentioned(Item x)
            {
                var own = Terms(x.What);
                if (own.Count == 0) return false;
                int need = Math.Min(2, own.Count);
                int asked = own.Count(she.Contains);
                return asked >= (Fresh(x, now) ? 1 : need) || own.Count(he.Contains) >= need;
            }
        }

        /// <summary>加几条（同一件事不重复加，换个说法也算）；过期的顺手清掉。</summary>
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
                    if (_state.Value.Any(x => Same(x.What, it.What))) continue;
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
