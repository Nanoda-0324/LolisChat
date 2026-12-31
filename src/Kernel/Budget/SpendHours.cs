#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LolisChat.Kernel.Time;

namespace LolisChat.Kernel.Budget
{
    /// <summary>
    /// 分时段设置：现在归哪份档案管。她自己起头、要花钱的事，动手前来问一声（<see cref="Wait"/>）；
    /// 该不该安静看 <see cref="QuietAt"/>；间隔、比例这些数，各功能拿 <see cref="Here"/> 盖在自己的设置上。
    /// 灵感服务替所有旁路请求问；会先占名额、先记「今天做过了」的地方，占之前自己也要问一遍，免得白占。
    /// 他找她聊天、他点的、他定好的不归这里管。
    /// </summary>
    public sealed class SpendHours
    {
        /// <summary>往后看几天：这么久还没换过，就当一直是这样。</summary>
        private const int LookDays = 8;

        private readonly IClock _clock;
        private readonly Func<HoursSettings> _settings;
        private readonly Func<DateTime, bool> _dayOff;

        /// <param name="dayOff">那天是不是法定节假日。</param>
        public SpendHours(IClock clock, Func<HoursSettings> settings, Func<DateTime, bool>? dayOff = null)
        {
            _clock = clock;
            _settings = settings;
            _dayOff = dayOff ?? (_ => false);
        }

        /// <summary>一次绘制或查询内，同一天只查一次休息日。下次重新取，文件改动照常生效。</summary>
        internal SpendHours ForDisplay()
        {
            var days = new Dictionary<DateTime, bool>();
            bool Off(DateTime d)
            {
                if (!days.TryGetValue(d.Date, out bool off)) days[d.Date] = off = _dayOff(d.Date);
                return off;
            }
            return new SpendHours(_clock, _settings, Off);
        }

        /// <summary>现在归哪份档案管；常态是 null。</summary>
        public HourProfile? Here => At(_clock.Now);

        /// <summary>那一刻归哪份管：开着的里头，排在最前面、时段对得上的那份。</summary>
        public HourProfile? At(DateTime at) => At(_settings(), at);

        private HourProfile? At(HoursSettings s, DateTime at) => s.Enabled ? s.Profiles.FirstOrDefault(p => p.Enabled && In(p, at)) : null;

        private bool In(HourProfile p, DateTime at)
        {
            double m = at.TimeOfDay.TotalMinutes;
            foreach (var x in p.Spans)
                if (x.Range() is { } r && (m >= r.from && m < r.to && On(x.Days, at.Date) || m + 1440 < r.to && On(x.Days, at.Date.AddDays(-1)))) return true;   // 后半句：昨天开始、过了零点还没完的
            return false;
        }

        /// <summary>下一次换档案（进、出、换成另一份）是几点；一直是现在这样（往后八天都没变）是 null。</summary>
        public DateTime? Next(DateTime at) => ForDisplay().NextChange(at);

        private DateTime? NextChange(DateTime at)
        {
            var s = _settings();
            string? now = At(s, at)?.Id;
            foreach (var edge in Edges(s.Profiles.Where(p => p.Enabled), at))
                if (At(s, edge)?.Id != now) return edge;
            return null;
        }

        /// <summary>往后几天里每一段的开头和结尾，按先后排。</summary>
        private IEnumerable<DateTime> Edges(IEnumerable<HourProfile> profiles, DateTime at)
        {
            var edges = new SortedSet<DateTime>();
            foreach (var x in profiles.SelectMany(p => p.Spans))
            {
                if (x.Range() is not { } r) continue;
                for (int d = -1; d <= LookDays; d++)
                {
                    var day = at.Date.AddDays(d);
                    if (!On(x.Days, day)) continue;
                    edges.Add(day.AddMinutes(r.from));
                    edges.Add(day.AddMinutes(r.to));
                }
            }
            edges.RemoveWhere(e => e <= at);
            return edges;
        }

        private bool On(HourDays days, DateTime day)
        {
            bool weekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            return days switch
            {
                HourDays.Daily => true,
                HourDays.Workday => !weekend && !_dayOff(day),
                HourDays.Weekend => weekend || _dayOff(day),
                _ => (int)day.DayOfWeek == (days - HourDays.Mon + 1) % 7,
            };
        }

        /// <summary>这份档案和排在它前面的哪一份撞上了（往后八天里看，两份都开着才算）：那份的名字；没撞是 null。</summary>
        public string? Behind(string id) => ForDisplay().Overlap(id);

        private string? Overlap(string id)
        {
            var all = _settings().Profiles;
            if (all.FirstOrDefault(p => p.Id == id) is not { Enabled: true } mine) return null;
            // 这一段可能早就开始了，八天内也未必会再来一次。
            var now = _clock.Now;
            bool Both(HourProfile p, DateTime t) => In(mine, t) && In(p, t);
            return all.TakeWhile(p => p.Id != id).FirstOrDefault(p => p.Enabled &&
                (Both(p, now) || Edges(new[] { mine, p }, now).Any(t => Both(p, t))))?.Name;
        }

        /// <summary>界面上的一句：现在归哪份管，下一次什么时候变。总开关关着是 null。</summary>
        public string? Status()
        {
            var s = _settings();
            if (!s.Enabled) return null;
            var now = _clock.Now;
            var here = At(s, now);
            var next = Next(now);
            string? then = next is { } at && At(s, at) is { } p ? $"「{p.Name}」" : null;
            if (here == null) return next == null ? "常态，近期没有时段" : $"常态，{Clock(next.Value, now)} 起采用{then}";
            return $"「{here.Name}」，" + (next == null ? "持续有效" : Clock(next.Value, now) + (then == null ? " 恢复常态" : " 转为" + then));
        }

        /// <summary>这一类在现在这份档案里停用：一句为什么（写进日志）；能做是 null。</summary>
        public string? Wait(Matter matter) => Here is { } p && !p.Allows(matter) ? Till(p) + "停用" : null;

        /// <summary>那一刻该不该安静（不起头找他）。</summary>
        public bool QuietAt(DateTime at) => At(at)?.Quiet == true;

        /// <summary>现在该安静：一句为什么（写进日志）；不用是 null。</summary>
        public string? Hush => Here is { Quiet: true } p ? Till(p) + "不主动搭话" : null;

        private string Till(HourProfile p)
        {
            var now = _clock.Now;
            return p.Name + "：" + (Next(now) is { } at ? Clock(at, now) + " 前" : "一直");
        }

        /// <summary>「安静一会儿 · 今晚」到明早几点：安静的那份档案过夜到几点；没有是 8 点。</summary>
        public TimeSpan Morning => TimeSpan.FromMinutes(_settings().Profiles.Where(p => p.Quiet).SelectMany(p => p.Spans).Where(x => x.Overnight).Select(x => HourSpan.Minutes(x.To)).FirstOrDefault() ?? 480);

        /// <summary>「18:00」；不在今天的带上日期。</summary>
        private static string Clock(DateTime at, DateTime now) =>
            at.ToString(at.Date == now.Date ? "HH:mm" : "M月d日 HH:mm", CultureInfo.InvariantCulture);
    }
}
