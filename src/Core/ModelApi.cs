using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace LolisChat.Core
{
    /// <summary>抓模型列表、连通测试。只用 OpenAI 兼容的 /models 和 /chat/completions。</summary>
    public static class ModelApi
    {
        private const int WaitSeconds = 30;
        private static readonly HttpClient Http = new HttpClient(NetProxy.Handler()) { Timeout = TimeSpan.FromSeconds(WaitSeconds) };

        /// <summary>
        /// GET {base}/models，返回模型 id（排好序）。抓得到只说明地址通：有的接口不看密钥就给列表，有的给了列表也不让聊。
        /// ct 叫停抛 <see cref="OperationCanceledException"/>；等太久抛 <see cref="TimeoutException"/>，两种别混：一种是他不要了，一种得告诉他。
        /// </summary>
        public static async Task<List<string>> FetchModelsAsync(string baseUrl, string key, CancellationToken ct, int waitSeconds = WaitSeconds)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(waitSeconds));
            using var req = new HttpRequestMessage(HttpMethod.Get, (baseUrl ?? "").TrimEnd('/') + "/models");
            req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
            try { return await ReadModels(req, limit.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException($"超时，{waitSeconds} 秒没有回音"); }
        }

        private static async Task<List<string>> ReadModels(HttpRequestMessage req, CancellationToken ct)
        {
            using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
            string text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            string why = resp.IsSuccessStatusCode ? "" : Txt.Brief(ErrorMessage(text), 120);
            if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)resp.StatusCode}" + (why.Length > 0 ? "：" + why : ""), null, resp.StatusCode);
            try { return ParseModelIds(text); }
            catch (JsonException) { throw new InvalidOperationException("回的不是接口数据，地址可能填错了"); }
        }

        public static List<string> ParseModelIds(string json)
        {
            var list = new List<string>();
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            JsonElement data = root.ValueKind == JsonValueKind.Array ? root
                : root.TryGetProperty("data", out var d) ? d : root.TryGetProperty("models", out var m) ? m : default;
            if (data.ValueKind != JsonValueKind.Array) return list;
            foreach (var e in data.EnumerateArray())
            {
                string id = e.ValueKind == JsonValueKind.String ? e.GetString()
                    : e.TryGetProperty("id", out var i) ? i.GetString() : e.TryGetProperty("name", out var n) ? n.GetString() : null;
                if (!string.IsNullOrWhiteSpace(id) && !list.Contains(id)) list.Add(id);
            }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        /// <summary>他没填模型时替他挑一个：优先 flash、chat（便宜、能聊天的多半叫这个），再不行取第一个。</summary>
        public static string PickDefault(IReadOnlyList<string> ids) =>
            ids.FirstOrDefault(i => i.Contains("flash", StringComparison.OrdinalIgnoreCase))
            ?? ids.FirstOrDefault(i => i.Contains("chat", StringComparison.OrdinalIgnoreCase))
            ?? ids.FirstOrDefault() ?? "";

        /// <summary>
        /// 抓到列表以后，模型框里填什么、跟他说什么。框里已经有字的（他挑的、存着的、预设写好的）一律不替他换，列表里没有就说出来；
        /// 空着才替他挑，而且只在挑哪个都差不多的那几家（<see cref="ModelPresets.Preset.MayPickForHim"/>）：有免费模型的那几家，挑错了会花他的钱。
        /// </summary>
        /// <param name="preset">这个地址是哪一家（<see cref="ModelPresets.ByAddress"/>）；不认识的是 null。</param>
        public static (string model, string say, bool bad) AfterFetch(IReadOnlyList<string> ids, string current, ModelPresets.Preset preset)
        {
            string now = (current ?? "").Trim();
            if (ids.Count == 0) return (now, "接口通了，但没返回模型列表，手打模型名吧", true);
            string got = $"已抓到 {ids.Count} 个模型";
            if (now.Length > 0)
            {
                if (ids.Contains(now, StringComparer.OrdinalIgnoreCase)) return (now, got, false);
                return preset is { MayPickForHim: false } && now == preset.Model
                    ? (now, $"{got}，但里面没有{(preset.Cost == ModelPresets.Cost.Free ? "免费的" : "预先填好的")}「{now}」了。别的可能要收费，看过它的价格页再自己挑一个", true)
                    : (now, $"{got}，里面没有「{now}」：先照你填的留着，聊不通就另挑一个", true);
            }
            if (preset is { MayPickForHim: false }) return ("", $"{got}，自己挑一个：{preset.CostNote}", false);
            string pick = PickDefault(ids);
            return (pick, $"{got}，先选了 {pick}", false);
        }

        /// <summary>
        /// 绘画接口的连通测试：只拉模型列表，不出图、不花钱。看地址通不通、密钥认不认、这个模型在不在里面。
        /// </summary>
        public static async Task<(bool ok, string text)> CheckModelAsync(string baseUrl, string key, string model, CancellationToken ct)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var ids = await FetchModelsAsync(baseUrl, key, ct).ConfigureAwait(false);
                string head = $"通了：{sw.ElapsedMilliseconds} ms，";
                if (ids.Count == 0) return (true, head + "但接口没给模型列表，模型对不对得试画一张才知道");
                return ids.Contains(model, StringComparer.OrdinalIgnoreCase) ? (true, head + $"模型列表里有「{model}」")
                    : (false, $"连上了，但模型列表里没有「{model}」（共 {ids.Count} 个），点「拉取模型」另挑一个");
            }
            catch (HttpRequestException ex) when (ex.StatusCode != null)
            {
                string what = (int)ex.StatusCode switch { 401 or 403 => "地址通了，密钥没通过", 404 or 405 => "连上了，但这里查不到模型列表，地址可能填错了", _ => "连上了，但接口出错" };
                return (false, what + "：" + ex.Message);
            }
            catch (Exception ex) when (ex is OperationCanceledException or TimeoutException) { return (false, $"不通：超时（{sw.ElapsedMilliseconds} ms）"); }
            catch (Exception ex) { return (false, "不通：" + LineGuard.Reason(ex)); }
        }

        /// <summary>连通测试：发一句「ping」，最多回 8 个 token。返回给人看的一行结果。</summary>
        public static async Task<(bool ok, string text)> PingAsync(ModelProfile p, CancellationToken ct)
        {
            var body = new JsonObject
            {
                ["model"] = p.Model,
                ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = "ping，回一个字就行" }),
                ["max_tokens"] = 8,
            };
            if (p.ThinkingParam) body["thinking"] = new JsonObject { ["type"] = "disabled" };
            var sw = Stopwatch.StartNew();
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, p.ChatEndpoint) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
                req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + p.ApiKey);
                using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
                string text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                sw.Stop();
                if (!resp.IsSuccessStatusCode) return (false, $"不通：HTTP {(int)resp.StatusCode} {Txt.Brief(ErrorMessage(text), 120)}（{sw.ElapsedMilliseconds} ms）");
                var r = DeepSeekClient.ParseResponse(text);
                return (true, $"通了：{sw.ElapsedMilliseconds} ms，模型 {r.Model ?? p.Model}，回了「{Txt.Brief(r.Message.Content, 20)}」");
            }
            catch (TaskCanceledException) { return (false, $"不通：超时（{sw.ElapsedMilliseconds} ms）"); }
            catch (Exception ex) { return (false, "不通：" + Txt.Brief(ex.Message, 120)); }
        }

        /// <summary>报错回包里的说明；不是 JSON 就给原文，网页就不给了。</summary>
        public static string ErrorMessage(string body)
        {
            try { using var doc = JsonDocument.Parse(body); string m = DeepSeekClient.ErrorOf(doc.RootElement); if (m.Length > 0) return m.TrimStart('：'); } catch (JsonException) { }
            return body.TrimStart().StartsWith("<") ? "" : body;
        }
    }
}
