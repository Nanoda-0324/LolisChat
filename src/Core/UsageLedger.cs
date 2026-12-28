using System;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;

namespace LolisChat.Core
{
    /// <summary>按天记 usage：一行一条 jsonl（t 时间 / m 模型 / p 输入 / c 输出 / h 命中 / mi 未命中 / rt 思考 / tag 来源 / pf 档案）。</summary>
    public sealed class UsageLedger
    {
        private readonly string _dir;
        private readonly object _lock = new object();

        public UsageLedger(string dir) { _dir = dir; }

        /// <summary>当前模型档案名。结果里没写明走了哪份档案时用它（pf，算钱按那份档案的价格）。</summary>
        public Func<string> Profile { get; set; }

        /// <summary>记一次对话接口的请求（聊天、旁路、看图）。</summary>
        public void Record(ChatResult r, string tag = null)
        {
            if (r?.Usage == null) return;
            string pf = r.Profile;   // 走了备用线路就记备用那份
            if (string.IsNullOrEmpty(pf)) try { pf = Profile?.Invoke(); } catch { }
            var o = new JsonObject
            {
                ["m"] = r.Model, ["p"] = r.Usage.Prompt, ["c"] = r.Usage.Completion,
                ["h"] = r.Usage.CacheHit, ["mi"] = r.Usage.CacheMiss, ["rt"] = r.Usage.Reasoning,
            };
            if (tag != null) o["tag"] = tag;
            if (!string.IsNullOrEmpty(pf)) o["pf"] = pf;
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
