#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Kernel.Journal;

namespace LolisChat.Features.Life
{
    /// <summary>
    /// 工作日志：她每件活的开工、收工，跟着音乐应援的每一场，都是事件簿里的一条（life.start / life.end / life.music），不另写文件。
    /// 这里是纯逻辑：拼条目、排成给人看的一行（get_work_log 工具和导出用）、导入 1.x 的 worklog.txt。
    /// </summary>
    public static class WorkLog
    {
        /// <summary>工作日志在事件簿里的几种条目。</summary>
        public static readonly string[] Kinds = { JournalKinds.ActivityStarted, JournalKinds.ActivityEnded, JournalKinds.Music };

        public static bool Is(JournalEntry e) => Array.IndexOf(Kinds, e.Kind) >= 0;

        public static string TypeName(string? workType) => workType switch { "Study" => "学习", "Play" => "玩耍", _ => "工作" };

        public static string ReasonName(string? reason) => reason switch
        {
            "TimeFinish" => "时间到", "MenualStop" => "手动停止", "StateFail" => "状态不满足", _ => "其他",
        };

        /// <summary>开工。type 是 VPet 的工作类型（Work / Study / Play），name 是显示名，inner 是内部名。</summary>
        public static JournalEntry Started(DateTime at, string type, string name, string inner, int minutes, int levelLimit, double moneyBase, double finishBonus) => new JournalEntry
        {
            At = at,
            Kind = JournalKinds.ActivityStarted,
            Text = $"开始{TypeName(type)} · {name}（预计 {minutes} 分钟）",
            Data = new Dictionary<string, string>
            {
                ["type"] = type, ["name"] = name, ["inner"] = inner, ["minutes"] = I(minutes), ["level"] = I(levelLimit),
                ["money"] = N(moneyBase, "0.##"), ["bonus"] = N(finishBonus, "0.##"),
            },
        };

        /// <summary>
        /// 收工。type 不知道时传 null；startedAt 是开工那一刻（算挂钟经过多久）；snapshot 是收工时的数值快照（等级、金钱、体力……）。
        /// </summary>
        public static JournalEntry Ended(DateTime at, string? type, string name, double spendMinutes, double count, string reason, DateTime? startedAt, string? snapshot, string? inner = null)
        {
            var data = new Dictionary<string, string> { ["name"] = name, ["spend"] = N(spendMinutes, "0.0"), ["count"] = N(count, "0.##"), ["reason"] = reason };
            if (type != null) data["type"] = type;
            if (!string.IsNullOrWhiteSpace(inner)) data["inner"] = inner!;
            if (startedAt != null) { data["from"] = T(startedAt.Value); data["wall"] = N((at - startedAt.Value).TotalMinutes, "0.0"); }
            if (!string.IsNullOrWhiteSpace(snapshot)) data["snapshot"] = snapshot!.Trim();
            return new JournalEntry
            {
                At = at,
                Kind = JournalKinds.ActivityEnded,
                Text = $"{(type != null ? TypeName(type) : "收工")} · {name} · 用时 {N(spendMinutes, "0")} 分钟（{ReasonName(reason)}）",
                Data = data,
            };
        }

        /// <summary>应援一场，记在这一场结束的时刻。</summary>
        public static JournalEntry Music(MusicSession s) => new JournalEntry
        {
            At = s.To,
            Kind = JournalKinds.Music,
            Text = $"跟着音乐应援 · {(s.Minutes < 1 ? "不到 1 分钟" : N(s.Minutes, "0") + " 分钟")}（{string.Join("、", s.Kinds)}）",
            Data = new Dictionary<string, string>
            {
                ["from"] = T(s.From), ["to"] = T(s.To), ["minutes"] = N(s.Minutes, "0.0"), ["kinds"] = string.Join("、", s.Kinds),
                ["avg"] = Vol(s.Avg), ["peak"] = Vol(s.Peak), ["segments"] = I(s.Segments),
            },
        };

        /// <summary>
        /// 排成给人看的文字（工具和导出用）。开工、收工和 1.x 的 worklog.txt 一个写法，收工下面跟一行数值快照；应援一场一行。
        /// </summary>
        public static string Line(JournalEntry e)
        {
            string stamp = $"[{Stamp(e.At)}]";
            switch (e.Kind)
            {
                case JournalKinds.ActivityStarted:
                    return $"{stamp} 开始 {TypeName(e.Get("type"))}：{e.Get("name")}（内部名 {e.Get("inner")}） 预计 {e.Get("minutes")} 分钟 等级限制 {e.Get("level")} 基础收益 {e.Get("money")} 完成加成 {e.Get("bonus")}";
                case JournalKinds.ActivityEnded:
                    var sb = new StringBuilder($"{stamp} 结束 {e.Get("name")} 实际用时 {e.Get("spend")} 分钟 收获 {e.Get("count")} 结束原因 {ReasonName(e.Get("reason"))}");
                    if (e.Get("wall") is string wall) sb.Append(" 挂钟经过 ").Append(wall).Append(" 分钟");
                    if (e.Get("snapshot") is string snap) sb.Append("\n        ").Append(snap);
                    return sb.ToString();
                case JournalKinds.Music:
                    var from = ParseT(e.Get("from")) ?? e.At;
                    var to = ParseT(e.Get("to")) ?? e.At;
                    return $"[{Stamp(from)}] 应援 {e.Get("kinds")} 到 {to.ToString("HH:mm:ss", CultureInfo.InvariantCulture)} 共 {e.Get("minutes")} 分钟（{e.Get("segments")} 段） 平均 {e.Get("avg")} 峰值 {e.Get("peak")}";
                default:
                    return $"{stamp} {e.Text}";
            }
        }

        /// <summary>导出成一份文字（调试命令「工作日志 导出」）。</summary>
        public static string Export(IEnumerable<JournalEntry> entries, DateTime now)
        {
            var sb = new StringBuilder($"{Who.Name}工作日志（从事件簿导出，{Stamp(now)}）\n\n");
            foreach (var e in entries.Where(Is).OrderBy(e => e.At)) sb.Append(Line(e)).Append('\n');
            return sb.ToString();
        }

        // ---------------- 导入 1.x 的 worklog.txt ----------------

        private const string StampRx = @"^\[(?<t>\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)\] ";
        private static readonly Regex StartRx = new Regex(StampRx + @"开始 (?<type>工作|学习|玩耍)：(?<name>.+?)（内部名 (?<inner>.*?)） 预计 (?<min>-?\d+) 分钟 等级限制 (?<lv>-?\d+) 基础收益 (?<money>[-\d.]+) 完成加成 (?<bonus>[-\d.]+)$");
        private static readonly Regex EndRx = new Regex(StampRx + @"结束 (?<name>.+?) 实际用时 (?<spend>[-\d.]+) 分钟 收获 (?<count>[-\d.]+) 结束原因 (?<reason>\S+)(?: 挂钟经过 (?<wall>[-\d.]+) 分钟)?$");
        private static readonly Regex MusicStartRx = new Regex(StampRx + @"开始 应援 (?<kind>\S+) 音量 (?<vol>\S+)$");
        private static readonly Regex MusicSwitchRx = new Regex(StampRx + @"应援 切换 (?<kind>\S+) 音量 (?<vol>\S+)$");
        private static readonly Regex MusicEndRx = new Regex(StampRx + @"结束 应援 (?<kind>\S+) 持续 (?<min>[\d.]+) 分钟 平均 (?<avg>\S+) 峰值 (?<peak>\S+)$");

        /// <summary>
        /// 读 1.x 的 worklog.txt：开工、收工各一条（收工下面那行数值快照并进收工那条），应援的开始 / 切换 / 结束合成一场一条
        /// （停了不到 <see cref="MusicWatch.Gap"/> 又开始的算同一场，和现在一样）。认不出的行（挂载横幅、最早几天的旧写法）跳过；
        /// 进程重启打断的半段应援（有开始没结束）不算。
        /// </summary>
        public static List<JournalEntry> ParseLegacy(IEnumerable<string> lines)
        {
            var res = new List<JournalEntry>();
            var sessions = new MusicSessions(MusicWatch.Gap);
            var lastStart = new Dictionary<string, string>();   // 显示名 → 最近一次开工的类型（收工那行没写类型）
            JournalEntry? lastEnd = null;
            DateTime? segFrom = null;
            var segKinds = new List<string>();
            foreach (var raw in lines)
            {
                string line = raw.TrimEnd('\r');
                if (line.Trim().Length == 0) continue;
                if (line.StartsWith("=", StringComparison.Ordinal)) { segFrom = null; lastEnd = null; continue; }   // 挂载横幅 = 进程重启过
                if (char.IsWhiteSpace(line[0]))
                {
                    if (lastEnd != null && line.TrimStart().StartsWith("状态 ", StringComparison.Ordinal)) lastEnd.Data!["snapshot"] = line.Trim();
                    lastEnd = null;
                    continue;
                }
                lastEnd = null;
                Match m;
                if ((m = MusicStartRx.Match(line)).Success)
                {
                    segFrom = At(m);
                    segKinds = new List<string> { m.Groups["kind"].Value };
                }
                else if ((m = MusicSwitchRx.Match(line)).Success)
                {
                    if (segFrom != null && !segKinds.Contains(m.Groups["kind"].Value)) segKinds.Add(m.Groups["kind"].Value);
                }
                else if ((m = MusicEndRx.Match(line)).Success)
                {
                    var to = At(m);
                    var kinds = segFrom != null ? segKinds : new List<string>();
                    if (!kinds.Contains(m.Groups["kind"].Value)) kinds.Add(m.Groups["kind"].Value);
                    var from = segFrom ?? to.AddMinutes(-D(m, "min"));
                    var done = sessions.Add(new MusicSegment { From = from, To = to, Kinds = kinds, Avg = VolOf(m.Groups["avg"].Value), Peak = VolOf(m.Groups["peak"].Value) });
                    if (done != null) res.Add(Music(done));
                    segFrom = null;
                }
                else if ((m = StartRx.Match(line)).Success)
                {
                    string type = TypeKey(m.Groups["type"].Value), name = m.Groups["name"].Value;
                    lastStart[name] = type;
                    res.Add(Started(At(m), type, name, m.Groups["inner"].Value, (int)D(m, "min"), (int)D(m, "lv"), D(m, "money"), D(m, "bonus")));
                }
                else if ((m = EndRx.Match(line)).Success)
                {
                    var at = At(m);
                    string name = m.Groups["name"].Value;
                    DateTime? started = m.Groups["wall"].Success ? at.AddMinutes(-D(m, "wall")) : null;
                    res.Add(lastEnd = Ended(at, lastStart.TryGetValue(name, out var type) ? type : null, name, D(m, "spend"), D(m, "count"), ReasonKey(m.Groups["reason"].Value), started, null));
                }
            }
            if (sessions.Flush() is MusicSession last) res.Add(Music(last));
            return res;
        }

        private static string TypeKey(string word) => word switch { "学习" => "Study", "玩耍" => "Play", _ => "Work" };

        private static string ReasonKey(string word) => word switch { "时间到" => "TimeFinish", "手动停止" => "MenualStop", "状态不满足" => "StateFail", _ => "Other" };

        // ---------------- 小工具 ----------------

        public static string Stamp(DateTime t) => t.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

        public static string Vol(double v) => v < 0 ? "不可用" : v.ToString("0.00", CultureInfo.InvariantCulture);

        private static double VolOf(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : -1;

        private static string I(int v) => v.ToString(CultureInfo.InvariantCulture);
        private static string N(double v, string format) => v.ToString(format, CultureInfo.InvariantCulture);
        private static string T(DateTime t) => t.ToString("s", CultureInfo.InvariantCulture);
        private static DateTime? ParseT(string? s) => DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;
        private static DateTime At(Match m) => DateTime.ParseExact(m.Groups["t"].Value, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        private static double D(Match m, string g) => double.TryParse(m.Groups[g].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
    }

    /// <summary>应援的一段：VPet 的应援从开始到停（中间换跟唱 / 循环摇摆不算断）。</summary>
    public sealed class MusicSegment
    {
        public DateTime From { get; init; }
        public DateTime To { get; init; }
        public IReadOnlyList<string> Kinds { get; init; } = Array.Empty<string>();
        /// <summary>平均音量（-1 = 读不到）。</summary>
        public double Avg { get; init; } = -1;
        public double Peak { get; init; } = -1;
        public double Minutes => Math.Max(0, (To - From).TotalMinutes);
    }

    /// <summary>应援的一场：停了不到一会儿又开始的几段算一场（VPet 的应援常常停一下又起来）。</summary>
    public sealed class MusicSession
    {
        public DateTime From { get; init; }
        public DateTime To { get; init; }
        /// <summary>真在应援的分钟数（各段加起来，中间停的不算）。</summary>
        public double Minutes { get; init; }
        public IReadOnlyList<string> Kinds { get; init; } = Array.Empty<string>();
        public double Avg { get; init; } = -1;
        public double Peak { get; init; } = -1;
        public int Segments { get; init; }
    }

    /// <summary>把一段一段的应援合成一场一场：离上一段结束不到 gap 就并进去。</summary>
    public sealed class MusicSessions
    {
        private readonly TimeSpan _gap;
        private readonly List<MusicSegment> _open = new List<MusicSegment>();

        public MusicSessions(TimeSpan gap) { _gap = gap; }

        /// <summary>有一场还在攒（最后一段结束还不到 gap）。</summary>
        public bool Pending => _open.Count > 0;

        /// <summary>来了一段。离上一段结束已经够 gap 的话，上一场先结束，返回它。</summary>
        public MusicSession? Add(MusicSegment s)
        {
            MusicSession? done = _open.Count > 0 && s.From - _open[_open.Count - 1].To >= _gap ? Close() : null;
            _open.Add(s);
            return done;
        }

        /// <summary>现在离最后一段结束已经够 gap：这一场结束，返回它；还不到、或者没在攒，返回 null。</summary>
        public MusicSession? Due(DateTime now) => _open.Count > 0 && now - _open[_open.Count - 1].To >= _gap ? Close() : null;

        /// <summary>不管到没到，在攒的这一场就此结束（退出时用）。</summary>
        public MusicSession? Flush() => _open.Count > 0 ? Close() : null;

        private MusicSession Close()
        {
            var segs = _open.ToList();
            _open.Clear();
            static double Weight(MusicSegment x) => Math.Max(x.Minutes, 1 / 60.0);
            var heard = segs.Where(x => x.Avg >= 0).ToList();
            return new MusicSession
            {
                From = segs[0].From,
                To = segs[segs.Count - 1].To,
                Minutes = segs.Sum(x => x.Minutes),
                Kinds = segs.SelectMany(x => x.Kinds).Distinct().ToList(),
                Avg = heard.Count == 0 ? -1 : heard.Sum(x => x.Avg * Weight(x)) / heard.Sum(Weight),
                Peak = segs.Max(x => x.Peak),
                Segments = segs.Count,
            };
        }
    }

    /// <summary>
    /// 音乐应援的状态机：每秒喂一次「在不在应援、哪种、音量」。
    /// On / Kind / Minutes 说的是眼下这一段（实况和开口欲用）；一段停了先攒着，停够 <see cref="Gap"/> 没再起，就把这一场交出来记进事件簿。
    /// </summary>
    public sealed class MusicWatch
    {
        /// <summary>停多久算这一场结束。</summary>
        public static readonly TimeSpan Gap = TimeSpan.FromMinutes(2);

        public bool On { get; private set; }
        public string Kind { get; private set; } = "";

        private readonly MusicSessions _sessions = new MusicSessions(Gap);
        private readonly List<string> _kinds = new List<string>();
        private DateTime _start;
        private double _sum, _max = -1, _last = -1;
        private int _count;

        /// <summary>喂一秒。返回刚结束的一场（多数时候是 null）。</summary>
        public MusicSession? Feed(DateTime now, bool on, string? kind, double vol)
        {
            if (on)
            {
                if (!On)
                {
                    On = true; _start = now; Kind = string.IsNullOrEmpty(kind) ? "应援" : kind!;
                    _kinds.Clear(); _kinds.Add(Kind);
                    _sum = Math.Max(0, vol); _count = 1; _max = vol; _last = vol;
                    return null;
                }
                if (_count < 1_000_000) { _sum += Math.Max(0, vol); _count++; }
                if (vol > _max) _max = vol;
                _last = vol;
                if (!string.IsNullOrEmpty(kind) && kind != Kind) { Kind = kind!; if (!_kinds.Contains(Kind)) _kinds.Add(Kind); }
                return null;
            }
            if (!On) return _sessions.Due(now);
            On = false;
            return _sessions.Add(Segment(now));
        }

        /// <summary>退出时：眼下这一段和在攒的那一场都收起来交出去。</summary>
        public IReadOnlyList<MusicSession> Flush(DateTime now)
        {
            var res = new List<MusicSession>();
            if (On) { On = false; if (_sessions.Add(Segment(now)) is MusicSession done) res.Add(done); }
            if (_sessions.Flush() is MusicSession last) res.Add(last);
            return res;
        }

        private MusicSegment Segment(DateTime now) => new MusicSegment
        {
            From = _start, To = now, Kinds = _kinds.ToList(), Avg = _count > 0 ? _sum / _count : -1, Peak = _max,
        };

        public double Minutes(DateTime now) => On ? (now - _start).TotalMinutes : 0;

        public string StateText(DateTime now) => !On ? "（无）"
            : $"进行中 {Kind} 音量{WorkLog.Vol(_last)} 平均{WorkLog.Vol(_count > 0 ? _sum / _count : -1)} 峰值{WorkLog.Vol(_max)} 持续{Minutes(now):0.0}分钟";
    }

    /// <summary>get_work_log：看她最近干过的活和应援记录（从事件簿里读）。</summary>
    public sealed class WorkLogTool : ITool
    {
        private readonly Func<int, IReadOnlyList<JournalEntry>> _recent;

        /// <param name="recent">最近 n 条工作日志（老的在前）。</param>
        public WorkLogTool(Func<int, IReadOnlyList<JournalEntry>> recent) { _recent = recent; }

        public string Name => "get_work_log";
        public bool AlwaysInChat => true;
        public string Description => "看你自己（桌宠本体）最近的工作/学习/玩耍开始结束记录和音乐应援记录，含收获和结束原因。lines 默认 30。";
        public string ParametersSchema => @"{""type"":""object"",""properties"":{""lines"":{""type"":""integer""}}}";

        public Task<string> ExecuteAsync(JsonElement args, CancellationToken ct)
        {
            int n = Math.Clamp(ToolRegistry.Int(args, "lines", 30), 1, 300);
            var lines = _recent(n).Select(WorkLog.Line).ToList();
            return Task.FromResult(lines.Count == 0 ? "工作日志还是空的。" : string.Join("\n", lines));
        }
    }
}
