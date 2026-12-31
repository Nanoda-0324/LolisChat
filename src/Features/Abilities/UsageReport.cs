using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;

namespace LolisChat.Features.Abilities
{
    /// <summary>账本里的一条请求（jsonl：t/m/p/c/h/mi/rt/tag）。</summary>
    public sealed class UsageRecord
    {
        public DateTime Time;
        public string Model = "";
        public string Tag;
        /// <summary>当时用的模型档案名（pf）；旧记录没有。</summary>
        public string Profile;
        /// <summary>当时发给哪个域名（at）；旧记录没有。</summary>
        public string At;
        /// <summary>当时的价格（pr、pc），只有价格几项有用；没设价格的、旧记录是 null。</summary>
        public ModelProfile Then;
        public int Prompt, Completion, Reasoning;
        public int? CacheHit, CacheMiss;
        /// <summary>记账时已经算好的钱（如出图，按 paint.json 的价格）；有它就不再按档案价格算。</summary>
        public double? FixedCost;
        public string FixedCurrency;
        /// <summary>记账时本机的 UTC 偏移（分钟）；旧记录没有，按北京时间算（当时只在东八区用）。</summary>
        public int? UtcOffsetMinutes;
        /// <summary>这次请求在北京时间几点（判峰谷用）。</summary>
        public DateTime Beijing => UtcOffsetMinutes is int z ? Time.AddMinutes(8 * 60 - z) : Time;
    }

    public sealed class UsageSummary
    {
        public string Label = "";
        public int Requests, PeakRequests;
        public long Prompt, Completion, CacheHit, CacheMiss, Reasoning;
        public double CostPeakUsd, CostOffPeakUsd;

        public long Total => Prompt + Completion;
        public double CostUsd => CostPeakUsd + CostOffPeakUsd;
        /// <summary>命中率：命中 / 总输入（旧账里只报了命中、未命中记成 0 的，也按总输入算，不会算出 100%）。</summary>
        public double CacheRate => Prompt > 0 ? Math.Min(100, 100.0 * CacheHit / Prompt) : 0;

        public void Add(UsageRecord r, Pricing p)
        {
            Requests++;
            Prompt += r.Prompt; Completion += r.Completion; Reasoning += r.Reasoning;
            CacheHit += r.CacheHit ?? 0; CacheMiss += r.CacheMiss ?? 0;
            double c = p.Cost(r);
            if (p.IsPeak(r.Beijing)) { PeakRequests++; CostPeakUsd += c; } else CostOffPeakUsd += c;
        }
    }

    /// <summary>读账本出报告。可以读多个目录（同格式合并）。</summary>
    public sealed class UsageBook
    {
        private readonly IReadOnlyList<string> _dirs;
        private readonly Pricing _pricing;

        public UsageBook(IReadOnlyList<string> dirs, Pricing pricing) { _dirs = dirs; _pricing = pricing; }

        public Pricing Pricing => _pricing;

        /// <summary>一次请求的花费（人民币），工作台实时累计用。</summary>
        public double CostCny(ChatResult r, DateTime at)
        {
            if (r?.Usage == null) return 0;
            var rec = new UsageRecord { Time = at, Model = r.Model, Profile = r.Profile, Prompt = r.Usage.Prompt, Completion = r.Usage.Completion, CacheHit = r.Usage.CacheHit, CacheMiss = r.Usage.CacheMiss,
                UtcOffsetMinutes = (int)TimeZoneInfo.Local.GetUtcOffset(at).TotalMinutes };
            return _pricing.Cost(rec) * _pricing.CnyRate;
        }

        public List<UsageRecord> Load(DateTime day)
        {
            var list = new List<UsageRecord>();
            string name = "usage-" + day.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".jsonl";
            foreach (string dir in _dirs)
            {
                string path = Path.Combine(dir, name);
                if (!File.Exists(path)) continue;
                string[] lines;
                try
                {
                    using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var sr = new StreamReader(fs);
                    lines = sr.ReadToEnd().Split('\n');
                }
                catch { continue; }
                foreach (string line in lines)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    try
                    {
                        using var doc = JsonDocument.Parse(line);
                        var o = doc.RootElement;
                        var r = new UsageRecord { Time = day.Date };
                        if (o.TryGetProperty("t", out var t) && TimeSpan.TryParseExact(t.GetString(), @"hh\:mm\:ss", CultureInfo.InvariantCulture, out var ts)) r.Time = day.Date + ts;
                        if (o.TryGetProperty("m", out var m) && m.ValueKind == JsonValueKind.String) r.Model = m.GetString();
                        if (o.TryGetProperty("tag", out var g) && g.ValueKind == JsonValueKind.String) r.Tag = g.GetString();
                        if (o.TryGetProperty("pf", out var pfv) && pfv.ValueKind == JsonValueKind.String) r.Profile = pfv.GetString();
                        if (o.TryGetProperty("at", out var at) && at.ValueKind == JsonValueKind.String) r.At = at.GetString();
                        if (o.TryGetProperty("pr", out var pr) && pr.ValueKind == JsonValueKind.Array && pr.GetArrayLength() == 4
                            && pr.EnumerateArray().All(v => v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double x) && double.IsFinite(x) && x >= 0)
                            && pr[3].GetDouble() is > 0 and <= 1 && o.TryGetProperty("pc", out var pc) && pc.ValueKind == JsonValueKind.String
                            && pc.GetString()?.ToUpperInvariant() is "USD" or "CNY")
                            r.Then = new ModelProfile { PriceHit = pr[0].GetDouble(), PriceMiss = pr[1].GetDouble(), PriceOut = pr[2].GetDouble(),
                                OffPeakFactor = pr[3].GetDouble(), Currency = pc.GetString() };
                        r.Prompt = Int(o, "p"); r.Completion = Int(o, "c"); r.Reasoning = Int(o, "rt");
                        if (o.TryGetProperty("h", out var h) && h.ValueKind == JsonValueKind.Number) r.CacheHit = h.GetInt32();
                        if (o.TryGetProperty("mi", out var mi) && mi.ValueKind == JsonValueKind.Number) r.CacheMiss = mi.GetInt32();
                        if (o.TryGetProperty("cost", out var cv) && cv.ValueKind == JsonValueKind.Number) r.FixedCost = cv.GetDouble();
                        if (o.TryGetProperty("cur", out var cu) && cu.ValueKind == JsonValueKind.String) r.FixedCurrency = cu.GetString();
                        if (o.TryGetProperty("z", out var z) && z.ValueKind == JsonValueKind.Number) r.UtcOffsetMinutes = z.GetInt32();
                        list.Add(r);
                    }
                    catch { }
                }
            }
            return list;
        }

        private static int Int(JsonElement o, string n) => o.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;

        /// <summary>from～to 之间有账本文件的日子（从早到晚）。</summary>
        public List<DateTime> LedgerDays(DateTime from, DateTime to)
        {
            var days = new SortedSet<DateTime>();
            foreach (string dir in _dirs)
            {
                try
                {
                    if (!Directory.Exists(dir)) continue;
                    foreach (string f in Directory.GetFiles(dir, "usage-*.jsonl"))
                    {
                        string n = Path.GetFileNameWithoutExtension(f);
                        if (n.Length == 14 && DateTime.TryParseExact(n.Substring(6, 8), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d >= from && d <= to) days.Add(d);
                    }
                }
                catch { }
            }
            return days.ToList();
        }

        public DateTime EarliestDay(DateTime today)
        {
            var earliest = today.Date;
            foreach (string dir in _dirs)
            {
                try
                {
                    if (!Directory.Exists(dir)) continue;
                    foreach (string f in Directory.GetFiles(dir, "usage-*.jsonl"))
                    {
                        string n = Path.GetFileNameWithoutExtension(f);
                        if (n.Length >= 14 && DateTime.TryParseExact(n.Substring(6, 8), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d < earliest) earliest = d;
                    }
                }
                catch { }
            }
            return earliest;
        }

        /// <summary>一段时间的汇总：总计、按来源（花费从高到低）、按天（从早到晚）。设置页画表用。</summary>
        public sealed class Breakdown
        {
            public UsageSummary Total;
            public List<UsageSummary> ByTag = new List<UsageSummary>();
            public List<UsageSummary> ByDay = new List<UsageSummary>();
            public double CnyRate;
        }

        /// <summary>period：today / yesterday / week / month / all。</summary>
        public Breakdown Summarize(string period, DateTime now)
        {
            DateTime from, to = now;
            string label;
            switch ((period ?? "today").Trim().ToLowerInvariant())
            {
                case "yesterday": from = now.Date.AddDays(-1); to = now.Date.AddTicks(-1); label = "昨天"; break;
                case "week": from = now.Date.AddDays(-6); label = "最近 7 天"; break;
                case "month": from = now.Date.AddDays(-29); label = "最近 30 天"; break;
                case "all": from = EarliestDay(now); label = "全部记录（自 " + from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "）"; break;
                default: from = now.Date; label = "今天"; break;
            }
            var b = new Breakdown { Total = new UsageSummary { Label = label }, CnyRate = _pricing.CnyRate };
            var byTag = new Dictionary<string, UsageSummary>();
            // 只读真有账本的那几天（「全部」跨好几年也不会漏掉早的，也不用一天天去找不存在的文件）
            foreach (var d in LedgerDays(from.Date, to.Date))
            {
                var day = new UsageSummary { Label = d.ToString("MM-dd", CultureInfo.InvariantCulture) + " " + Txt.WeekDay(d) };
                foreach (var r in Load(d))
                {
                    if (r.Time > to) continue;
                    b.Total.Add(r, _pricing);
                    day.Add(r, _pricing);
                    string key = TagName(r.Tag);
                    if (!byTag.TryGetValue(key, out var s)) byTag[key] = s = new UsageSummary { Label = key };
                    s.Add(r, _pricing);
                }
                if (day.Requests > 0) b.ByDay.Add(day);
            }
            b.ByTag = byTag.Values.OrderByDescending(s => s.CostUsd).ToList();
            return b;
        }

        /// <summary>给她看的一段文字（get_token_usage）。</summary>
        /// <summary>用量报告（工具 token_usage 发给模型、调试命令看的那段字）。数字一律按小数点写，不跟系统语言走（德语系统上不会变成 63,3%）。</summary>
        public string Report(string period, DateTime now)
        {
            static string F(FormattableString s) => FormattableString.Invariant(s);
            var b = Summarize(period, now);
            var total = b.Total;
            var sb = new StringBuilder();
            sb.AppendLine(F($"【{total.Label}】请求 {total.Requests} 次"));
            sb.AppendLine(F($"输入 {total.Prompt:N0} / 输出 {total.Completion:N0}（合计 {total.Total:N0} tokens），其中思考 {total.Reasoning:N0}"));
            sb.AppendLine(F($"缓存命中 {total.CacheHit:N0} / 未命中 {total.CacheMiss:N0}，命中率 {total.CacheRate:F1}%"));
            sb.Append(F($"花费约 ¥{total.CostUsd * _pricing.CnyRate:F4}（峰时 {total.PeakRequests} 次 ¥{total.CostPeakUsd * _pricing.CnyRate:F4}；汇率 {_pricing.CnyRate:F2}）"));
            if (b.ByTag.Count > 0)
            {
                sb.AppendLine().Append("按来源：");
                sb.Append(string.Join("；", b.ByTag
                    .Select(s => F($"{s.Label} {s.Requests} 次 ¥{s.CostUsd * _pricing.CnyRate:F4}"))));
            }
            return sb.ToString();
        }

        public static string TagName(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return "聊天";
            if (tag.StartsWith("proactive")) return "主动搭话";
            if (tag == "monologue") return "自言自语";
            if (tag == "codemate") return "陪写代码";
            if (tag == "selfcare") return "自理时选活动";
            if (tag == "selfcare-ask") return "想去工作，来问你";
            if (tag == "moments-ask") return "饿了或者无聊，来找你";
            if (tag == "vision") return "看图";
            if (tag == "diary") return "日记";
            if (tag == "memory-tidy") return "记忆整理（一次性）";
            if (tag == "work") return "工作台";
            if (tag == "feedback") return "评分回应";
            if (tag == "paint") return "学画画·想画什么";
            if (tag == "paint-image") return "学画画·出图";
            return tag;
        }
    }

    /// <summary>get_token_usage：聊天里问"今天花了多少 token"就能查。</summary>
    public sealed class TokenUsageTool : ITool
    {
        private readonly Func<UsageBook> _book;
        public TokenUsageTool(Func<UsageBook> book) { _book = book; }

        public string Name => "get_token_usage";
        public string Description => "查用量账本：请求数、token、缓存命中、估算花费，按来源分开。period 默认 today。";
        public string ParametersSchema => @"{""type"":""object"",""properties"":{""period"":{""type"":""string"",""enum"":[""today"",""yesterday"",""week"",""month"",""all""]}}}";

        public Task<string> ExecuteAsync(JsonElement args, CancellationToken ct)
        {
            string p = ToolRegistry.Str(args, "period", "today");
            var book = _book();
            return Task.FromResult(book.Report(p, DateTime.Now));
        }
    }
}
