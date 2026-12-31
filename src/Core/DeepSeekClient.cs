using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace LolisChat.Core
{
    /// <summary>
    /// OpenAI 兼容接口（/chat/completions），普通和流式两种。
    /// 请求体只由 messages + tools 决定，没有任何每次都变的字段，方便前缀缓存命中。
    /// 主线路连不上时自动改走备用（见 LineGuard）。
    /// </summary>
    public sealed class DeepSeekClient : IDisposable
    {
        private readonly HttpClient _http;
        private readonly Func<LolisConfig> _cfg;
        internal UsageLedger Ledger { get; set; }
        internal string RetryTag { get; set; }
        internal Func<Action> ReserveRetry { get; set; }

        public DeepSeekClient(Func<LolisConfig> cfg, HttpMessageHandler handler = null)
        {
            _cfg = cfg;
            // 连不上 15 秒就放弃，好早点换备用线路；连接最多复用 5 分钟，中转站换了 IP 也跟得上；代理按设置走（NetProxy）
            _http = new HttpClient(handler ?? NetProxy.Handler());
            _http.Timeout = System.Threading.Timeout.InfiniteTimeSpan; // 超时由每次请求的 CancellationToken 控制
        }

        /// <summary>发送前的脱敏（隐私防护）。所有客户端共用；null = 不脱敏。</summary>
        public static PrivacyGuard Privacy { get; set; }

        /// <summary>线路看护：主线路连不上时改走备用。所有客户端共用；null = 不切。</summary>
        public static LineGuard Line { get; set; }

        /// <summary>看着模型有没有老是写不完。所有客户端共用；null = 不看。</summary>
        public static AnswerWatch Answers { get; set; }

        /// <param name="onSent">请求真的发出去了（可能已经在算钱）时叫一声；重试、换备用时可能叫几次。没填密钥、压根没连上不叫。</param>
        public Task<ChatResult> SendAsync(IReadOnlyList<Msg> messages, JsonArray tools, CancellationToken ct, Action onSent = null) =>
            SendPlainAsync(new LineGuard.Turn(Line, _cfg()), messages, tools, ct, onSent, RetryTag);

        private Task<ChatResult> SendPlainAsync(LineGuard.Turn route, IReadOnlyList<Msg> messages, JsonArray tools, CancellationToken ct, Action onSent, string tag)
        {
            // 首个回答已经产生用量，扩容失败不能再让线路看护重发或切到备用。
            bool answered = false;
            return route.SendAsync(cfg => SendOnceAsync(cfg, messages, tools, ct, onSent, () => answered = true, tag, route), ct, () => !answered);
        }

        private async Task<ChatResult> SendOnceAsync(LolisConfig cfg, IReadOnlyList<Msg> messages, JsonArray tools, CancellationToken ct, Action onSent, Action answered, string tag, LineGuard.Turn route)
        {
            Task<ChatResult> Ask(LolisConfig c) => AskOnceAsync(c, messages, tools, ct, onSent);
            var (sent, r) = await FitAsync(cfg, Ask).ConfigureAwait(false);
            if (ThinkRoom.Again(sent, r) is { } wide)
            {
                // 换了档案、断了线、次数用完：停在首答。没放宽过，也不算它写不完
                if (!route.CanRepeat(cfg, Line, _cfg())) return r;
                Action refund = null;
                if (ReserveRetry != null && (refund = ReserveRetry()) == null) return r;
                answered();
                // 首笔先按原档案、原价落账，重问被拒、超时或取消也不丢。
                Ledger?.Record(r, tag);
                bool went = false;
                try
                {
                    var (_, again) = await FitAsync(wide, c => AskOnceAsync(c, messages, tools, ct, () => { went = true; onSent?.Invoke(); })).ConfigureAwait(false);
                    // 调用方看到两次合计，外层账本只再记最后一笔。
                    var a = r.Usage ?? new Usage();
                    var b = again.Usage ?? new Usage();
                    if (Ledger != null) again.Unrecorded = b;
                    again.Usage = new Usage
                    {
                        Prompt = a.Prompt + b.Prompt, Completion = a.Completion + b.Completion,
                        CacheHit = a.CacheHit + b.CacheHit, CacheMiss = a.CacheMiss + b.CacheMiss,
                        Reasoning = a.Reasoning + b.Reasoning
                    };
                    r = again;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    // 刚才那次是通的：按没写完算，别当成线路断了。它已经记过账，外层不再记
                    r.Recorded = Ledger != null;
                    Log.Write("没写完，放宽了再问没成：" + LineGuard.Reason(ex));
                }
                finally { if (!went) refund?.Invoke(); }
            }
            Answers?.Note(cfg, r);
            return r;
        }

        /// <summary>照这个模型的脾气发（见 <see cref="ThinkRoom"/>）：接口不认最低一档的，照原来的写法重发。</summary>
        private static async Task<(LolisConfig sent, ChatResult r)> FitAsync(LolisConfig cfg, Func<LolisConfig, Task<ChatResult>> ask)
        {
            var sent = ThinkRoom.For(cfg);
            ChatResult r;
            try { r = await ask(sent).ConfigureAwait(false); }
            catch (HttpRequestException ex) when (ThinkRoom.LowRefused(sent, ex)) { r = await ask(sent = ThinkRoom.For(cfg)).ConfigureAwait(false); }
            ThinkRoom.Learn(sent, r);
            return (sent, r);
        }

        private async Task<ChatResult> AskOnceAsync(LolisConfig cfg, IReadOnlyList<Msg> messages, JsonArray tools, CancellationToken ct, Action onSent)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(Timeout(cfg));
            using var req = Request(cfg, messages, tools, stream: false);
            var rate = Ledger?.AtSend(cfg);
            using var resp = await PostAsync(req, HttpCompletionOption.ResponseContentRead, timeout.Token, onSent).ConfigureAwait(false);
            string text = await resp.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) throw ApiError(resp, text);
            ChatResult r;
            try { r = ParseResponse(text); }
            catch (JsonException ex) { throw new HttpRequestException("返回的不是接口数据：" + Txt.Cut(text, 60), ex); }   // 维护页、被劫持的网页
            r.Profile = cfg.Profile; r.BaseUrl = cfg.ApiBaseUrl; r.SentRate = rate;
            return r;
        }

        private async Task<HttpResponseMessage> PostAsync(HttpRequestMessage req, HttpCompletionOption option, CancellationToken ct, Action onSent)
        {
            ct.ThrowIfCancellationRequested();
            bool sent = true;   // 说不准的都算发出去了：对方可能已经收到、开始算钱
            try { return await _http.SendAsync(req, option, ct).ConfigureAwait(false); }
            catch (Exception ex) when (NeverSent(ex)) { sent = false; throw; }
            finally { if (sent) onSent?.Invoke(); }
        }

        /// <summary>能确定请求没送出去的错：找不到域名、拒绝连接、网络不通、代理或加密连接没建起来、连接阶段就超时。只认得出名字的这几种。</summary>
        internal static bool NeverSent(Exception ex)
        {
            if (ex is HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError or HttpRequestError.ProxyTunnelError or HttpRequestError.SecureConnectionError }) return true;
            // 连接阶段超时（ConnectTimeout）。HttpClient.Timeout 到点也是「取消，里面一个超时」，但那个超时里头还包着原来的取消：那时请求多半已经送到了
            if (ex is OperationCanceledException { InnerException: TimeoutException { InnerException: null } }) return true;
            for (var e = ex; e != null; e = e.InnerException)
                if (e is SocketException s)
                    return s.SocketErrorCode is SocketError.HostNotFound or SocketError.TryAgain or SocketError.NoData or SocketError.ConnectionRefused
                        or SocketError.NetworkUnreachable or SocketError.NetworkDown or SocketError.HostUnreachable or SocketError.HostDown;
            return false;
        }

        private static TimeSpan Timeout(LolisConfig cfg) => TimeSpan.FromSeconds(Math.Max(10, cfg.RequestTimeoutSeconds));

        private static HttpRequestMessage Request(LolisConfig cfg, IReadOnlyList<Msg> messages, JsonArray tools, bool stream)
        {
            if (string.IsNullOrWhiteSpace(cfg.ApiKey)) throw new InvalidOperationException($"档案「{cfg.Profile}」还没填密钥。");
            var guard = Privacy;
            var body = BuildBody(cfg, guard?.Filter(messages, cfg.ChatEndpoint) ?? messages, tools);
            guard?.FilterToolText(body["tools"] as JsonArray, cfg.ChatEndpoint);
            if (stream)
            {
                body["stream"] = true;
                body["stream_options"] = new JsonObject { ["include_usage"] = true };
            }
            var req = new HttpRequestMessage(HttpMethod.Post, cfg.ChatEndpoint) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.ApiKey);
            return req;
        }

        private static HttpRequestException ApiError(HttpResponseMessage resp, string text) =>
            new HttpRequestException("API " + (int)resp.StatusCode + "：" + Txt.Cut(text, 300), null, resp.StatusCode);

        /// <summary>
        /// 流式请求（SSE）：边生成边回调 onContent / onReasoning（在后台线程上），最后拼成和非流式一样的 ChatResult。
        /// 工具调用的参数是分片来的，也在这里拼好。用量在最后一个块里（stream_options.include_usage）。
        /// 超时按「多久没动静」算：只要还在往外出字，多长都不掐。
        /// </summary>
        public Task<ChatResult> SendStreamAsync(IReadOnlyList<Msg> messages, JsonArray tools, CancellationToken ct,
            Action<string> onContent, Action<string> onReasoning = null, Action onSent = null) =>
            SendStepAsync(new LineGuard.Turn(Line, _cfg()), messages, tools, ct, true, onContent, onReasoning, onSent);

        internal Task<ChatResult> SendStepAsync(LineGuard.Turn route, IReadOnlyList<Msg> messages, JsonArray tools,
            CancellationToken ct, bool stream, Action<string> onContent, Action<string> onReasoning, Action onSent, string tag = null)
        {
            if (!stream) return SendPlainAsync(route, messages, tools, ct, onSent, tag);
            // 工具片段也算开始生成。每次尝试用自己的累加器，断流后不重复付费。
            StreamAccumulator acc = null;
            return route.SendAsync(async cfg =>
            {
                var (_, r) = await FitAsync(cfg, c => StreamOnceAsync(c, messages, tools, ct, onSent, onContent, onReasoning, acc = new StreamAccumulator())).ConfigureAwait(false);
                Answers?.Note(cfg, r);
                return r;
            }, ct, () => acc?.Started != true);
        }

        private async Task<ChatResult> StreamOnceAsync(LolisConfig cfg, IReadOnlyList<Msg> messages, JsonArray tools, CancellationToken ct, Action onSent,
            Action<string> onContent, Action<string> onReasoning, StreamAccumulator acc)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(Timeout(cfg));
            using var req = Request(cfg, messages, tools, stream: true);
            var rate = Ledger?.AtSend(cfg);
            using var resp = await PostAsync(req, HttpCompletionOption.ResponseHeadersRead, timeout.Token, onSent).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) throw ApiError(resp, await resp.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false));
            using var stream = await resp.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var reader = new System.IO.StreamReader(stream, Encoding.UTF8);
            string line;
            bool ended = false;
            while ((line = await reader.ReadLineAsync(timeout.Token).ConfigureAwait(false)) != null)
            {
                timeout.CancelAfter(Timeout(cfg));
                var (content, reasoning, end) = acc.Feed(line);
                if (!string.IsNullOrEmpty(reasoning)) onReasoning?.Invoke(reasoning);
                if (!string.IsNullOrEmpty(content)) onContent?.Invoke(content);
                if (end) { ended = true; break; }
            }
            var r = acc.Result();
            // 连接正常关了，但既没有结束标志也没有结束原因：是中途断了，不能当成一句完整的回答存进历史（已经显示出来的那半截照样看得见）
            if (!ended && string.IsNullOrEmpty(r.FinishReason)) throw new System.IO.IOException("回复中途断开（接口没有返回结束标志）");
            r.Profile = cfg.Profile; r.BaseUrl = cfg.ApiBaseUrl; r.SentRate = rate;
            return r;
        }

        internal static JsonObject BuildBody(LolisConfig cfg, IReadOnlyList<Msg> messages, JsonArray tools)
        {
            var arr = new JsonArray();
            foreach (var m in messages) arr.Add(ToJson(m));

            var body = new JsonObject
            {
                ["model"] = cfg.Model,
                ["messages"] = arr,
                ["max_tokens"] = cfg.MaxTokens,
            };
            string level = cfg.EffectiveThinkingLevel;
            ThinkingSwitch.Of(cfg).Write(body, level);
            if (tools != null && tools.Count > 0)
                body["tools"] = tools.DeepClone();
            return body;
        }

        internal static JsonObject ToJson(Msg m)
        {
            var o = new JsonObject { ["role"] = m.Role };
            // assistant 只带 tool_calls 时 content 给 null；其余一律给字符串
            if (m.Content != null || !m.HasToolCalls) o["content"] = m.HasToolCalls ? m.Content ?? "" : ToneTag.Mark(m.Tone) + (string.IsNullOrEmpty(m.Mood) ? "" : "[" + m.Mood + "]") + m.Content + PicTag.Mark(m.Pic);
            else o["content"] = null;
            if (!string.IsNullOrEmpty(m.Reasoning)) o["reasoning_content"] = m.Reasoning;
            if (m.HasToolCalls)
            {
                var calls = new JsonArray();
                foreach (var c in m.ToolCalls)
                    calls.Add(new JsonObject
                    {
                        ["id"] = c.Id,
                        ["type"] = "function",
                        ["function"] = new JsonObject { ["name"] = c.Name, ["arguments"] = c.Arguments ?? "{}" },
                    });
                o["tool_calls"] = calls;
            }
            if (m.Role == "tool") o["tool_call_id"] = m.ToolCallId;
            return o;
        }

        internal static ChatResult ParseResponse(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0)
                throw new HttpRequestException("接口没有返回内容" + ErrorOf(root), null, System.Net.HttpStatusCode.OK);
            var choice = choices[0];
            var msg = choice.GetProperty("message");

            var m = new Msg { Role = "assistant" };
            if (msg.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String) m.Content = c.GetString();
            if (msg.TryGetProperty("reasoning_content", out var r) && r.ValueKind == JsonValueKind.String) m.Reasoning = r.GetString();
            if (msg.TryGetProperty("tool_calls", out var tc) && tc.ValueKind == JsonValueKind.Array && tc.GetArrayLength() > 0)
            {
                m.ToolCalls = new List<ToolCall>();
                foreach (var call in tc.EnumerateArray())
                {
                    var fn = call.GetProperty("function");
                    m.ToolCalls.Add(new ToolCall
                    {
                        Id = call.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String && id.GetString().Length > 0 ? id.GetString() : Guid.NewGuid().ToString("N"),
                        Name = fn.GetProperty("name").GetString(),
                        // 有的中转把参数直接给成对象，不是字符串
                        Arguments = !fn.TryGetProperty("arguments", out var a) || a.ValueKind == JsonValueKind.Null ? "{}" : a.ValueKind == JsonValueKind.String ? a.GetString() : a.GetRawText(),
                    });
                }
            }

            var res = new ChatResult
            {
                Message = m,
                FinishReason = choice.TryGetProperty("finish_reason", out var fr) && fr.ValueKind == JsonValueKind.String ? fr.GetString() : null,
                Model = root.TryGetProperty("model", out var md) ? md.GetString() : null,
                Usage = new Usage(),
            };
            if (root.TryGetProperty("usage", out var u) && u.ValueKind == JsonValueKind.Object) res.Usage = ParseUsage(u);
            return res;
        }

        /// <summary>回包里带的错误说明，如「：余额不足」；没有返回空串。</summary>
        internal static string ErrorOf(JsonElement root)
        {
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("error", out var e) || e.ValueKind == JsonValueKind.Null) return "";
            string m = e.ValueKind == JsonValueKind.Object && e.TryGetProperty("message", out var x) && x.ValueKind == JsonValueKind.String ? x.GetString() : e.ToString();
            return "：" + Txt.Cut(m, 200);
        }

        internal static Usage ParseUsage(JsonElement u)
        {
            var usage = new Usage
            {
                Prompt = Int(u, "prompt_tokens"),
                Completion = Int(u, "completion_tokens"),
                CacheHit = Int(u, "prompt_cache_hit_tokens"),
                CacheMiss = Int(u, "prompt_cache_miss_tokens"),
            };
            // 只报了一边（命中或未命中）：另一边按总输入补出来，不当成 0（不然命中率 100%、钱少算）
            bool hasHit = Has(u, "prompt_cache_hit_tokens"), hasMiss = Has(u, "prompt_cache_miss_tokens");
            // 两边都没报：OpenAI 的写法把命中的放在 prompt_tokens_details.cached_tokens 里
            if (!hasHit && !hasMiss && u.TryGetProperty("prompt_tokens_details", out var pd) && pd.ValueKind == JsonValueKind.Object && Has(pd, "cached_tokens"))
            {
                usage.CacheHit = Math.Clamp(Int(pd, "cached_tokens"), 0, usage.Prompt);
                hasHit = true;
            }
            if (hasHit && !hasMiss) usage.CacheMiss = Math.Max(0, usage.Prompt - usage.CacheHit);
            else if (hasMiss && !hasHit) usage.CacheHit = Math.Max(0, usage.Prompt - usage.CacheMiss);
            if (u.TryGetProperty("completion_tokens_details", out var d) && d.ValueKind == JsonValueKind.Object)
                usage.Reasoning = Int(d, "reasoning_tokens");
            return usage;
        }

        private static bool Has(JsonElement o, string name) => o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number;

        internal static int Int(JsonElement o, string name) =>
            o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;

        public void Dispose() => _http.Dispose();
    }
}
