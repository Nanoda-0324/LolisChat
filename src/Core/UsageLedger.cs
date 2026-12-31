using System;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;

namespace LolisChat.Core
{
    /// <summary>按天记 usage：一行一条 jsonl（t 时间 / m 模型 / p 输入 / c 输出 / h 命中 / mi 未命中 / rt 思考 / tag 来源 / pf 档案 / at 发给哪个域名 / pr、pc 当时的价格）。</summary>
    public sealed class UsageLedger
    {
        private readonly string _dir;
        private readonly object _lock = new object();

        public UsageLedger(string dir) { _dir = dir; }

        /// <summary>当前模型档案名。结果里没写明走了哪份档案时用它（pf，算钱按那份档案的价格）。</summary>
        public Func<string> Profile { get; set; }

        /// <summary>按档案名找价格。当时的价格跟着记下：同一份档案以后可能换成别家，旧账不能按新一家的价算。</summary>
        public Func<string, ModelProfile> Prices { get; set; }

        // 在实际线路发出前取价。只留来源和价格，不能把整份档案、密钥带到结果里。
        internal sealed record Rate(string At, double Hit, double Miss, double Out, double Factor, string Currency);

        internal Rate AtSend(LolisConfig cfg)
        {
            string at = ModelPresets.OriginOf(cfg.ApiBaseUrl);
            if (at.Length == 0 || string.IsNullOrEmpty(cfg.Profile)) return null;
            ModelProfile p = null;
            try { p = Prices?.Invoke(cfg.Profile); } catch { }
            return p != null && ModelPresets.SameOrigin(p.BaseUrl, at)
                ? new Rate(at, p.PriceHit, p.PriceMiss, p.PriceOut, p.OffPeakFactor, p.Currency)
                : new Rate(at, 0, 0, 0, 1, null);
        }

        /// <summary>记一次对话接口的请求（聊天、旁路、看图）。</summary>
        public void Record(ChatResult r, string tag = null)
        {
            if (r?.Usage == null || r.Recorded) return;
            var usage = r.Unrecorded ?? r.Usage;
            string pf = r.Profile;   // 走了备用线路就记备用那份
            if (string.IsNullOrEmpty(pf)) try { pf = Profile?.Invoke(); } catch { }
            var o = new JsonObject
            {
                ["m"] = r.Model, ["p"] = usage.Prompt, ["c"] = usage.Completion,
                ["h"] = usage.CacheHit, ["mi"] = usage.CacheMiss, ["rt"] = usage.Reasoning,
            };
            if (tag != null) o["tag"] = tag;
            if (!string.IsNullOrEmpty(pf)) o["pf"] = pf;
            string at = ModelPresets.OriginOf(r.BaseUrl);
            ModelProfile p = null;
            if (r.SentRate is Rate sent)
            {
                o["at"] = sent.At;
                if (sent.Hit > 0 || sent.Miss > 0 || sent.Out > 0)
                {
                    o["pr"] = new JsonArray(sent.Hit, sent.Miss, sent.Out, sent.Factor);
                    o["pc"] = sent.Currency;
                }
            }
            else if (!string.IsNullOrEmpty(pf) && at.Length > 0) try { p = Prices?.Invoke(pf); } catch { }
            if (p != null)   // 档案表里没有的（单独的看图接口）不记，照旧估
            {
                o["at"] = at;
                if (p.HasPrice && ModelPresets.SameOrigin(p.BaseUrl, at)) { o["pr"] = new JsonArray(p.PriceHit, p.PriceMiss, p.PriceOut, p.OffPeakFactor); o["pc"] = p.Currency; }
            }
            Append(o);
        }

        /// <summary>价格不按档案算的请求（如出图）：直接记算好的钱，currency = USD / CNY。</summary>
        public void RecordCost(string model, int prompt, int completion, double cost, string currency, string tag) => Append(new JsonObject
        {
            ["m"] = model, ["p"] = prompt, ["c"] = completion, ["rt"] = 0,
            ["cost"] = Math.Round(cost, 6), ["cur"] = string.IsNullOrWhiteSpace(currency) ? "USD" : currency.Trim().ToUpperInvariant(), ["tag"] = tag,
        });

        private void Append(JsonObject o)
        {
            if (_dir == null) return;
            try
            {
                var now = DateTime.Now;
                o["t"] = now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
                o["z"] = (int)TimeZoneInfo.Local.GetUtcOffset(now).TotalMinutes;   // 记账时的时区（分钟）：峰谷按北京时间算，不能拿本地钟点直接比
                lock (_lock)
                {
                    Directory.CreateDirectory(_dir);
                    File.AppendAllText(Path.Combine(_dir, "usage-" + now.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".jsonl"), o.ToJsonString() + "\n");
                }
            }
            catch (Exception ex) { Log.Write("记账失败：" + ex.Message); }
        }
    }
}
