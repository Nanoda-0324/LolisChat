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
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException($"超时，{waitSeconds} 秒没有响应"); }
        }

        private static async Task<List<string>> ReadModels(HttpRequestMessage req, CancellationToken ct)
        {
            using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
            string text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            string why = resp.IsSuccessStatusCode ? "" : Txt.Brief(ErrorMessage(text), 120);
            if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)resp.StatusCode}" + (why.Length > 0 ? "：" + why : ""), null, resp.StatusCode);
            try { return ParseModelIds(text); }
            catch (JsonException) { throw new InvalidOperationException("返回的不是接口数据，地址可能填错了"); }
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
        /// 空着才替他挑，而且只在挑哪个都差不多的那几家（<see cref="ModelPresets.Preset.MayPickForHim"/>）：各模型价钱差得多的那几家，挑错了会花他的钱。
        /// </summary>
        /// <param name="preset">这个地址是哪一家（<see cref="ModelPresets.ByAddress"/>）；不认识的是 null。</param>
        public static (string model, string say, bool bad) AfterFetch(IReadOnlyList<string> ids, string current, ModelPresets.Preset preset)
        {
            string now = (current ?? "").Trim();
            if (ids.Count == 0) return (now, "接口已连通，但未返回模型列表，请手动填写模型名", true);
            string got = $"已获取 {ids.Count} 个模型";
            if (now.Length > 0)
            {
                if (ids.Contains(now, StringComparer.OrdinalIgnoreCase)) return (now, got, false);
                return preset is { MayPickForHim: false } && now == preset.Model
                    ? (now, $"{got}，列表中没有预填的「{now}」，不代表不可用：可先点「连通测试」确认；其他模型的费用以官网价格页为准", false)
                    : (now, $"{got}，列表中没有「{now}」，已保留；如无法连通，请另选模型", true);
            }
            if (preset is { MayPickForHim: false }) return ("", $"{got}，请选择一个。{preset.CostNote}", false);
            string pick = PickDefault(ids);
            return (pick, $"{got}，已预选 {pick}", false);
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
                string head = $"已连通：{sw.ElapsedMilliseconds} ms，";
                if (ids.Count == 0) return (true, head + "但接口没有返回模型列表，请试画一张，确认模型是否可用");
                return ids.Contains(model, StringComparer.OrdinalIgnoreCase) ? (true, head + $"模型列表里有「{model}」")
                    : (false, $"已连接，但模型列表里没有「{model}」（共 {ids.Count} 个），请点「抓取模型」重新选择");
            }
            catch (HttpRequestException ex) when (ex.StatusCode != null)
            {
                string what = (int)ex.StatusCode switch { 401 or 403 => "地址已连通，但密钥没有通过验证", 404 or 405 => "已连接，但获取不到模型列表，地址可能填错了", _ => "已连接，但接口出错" };
                return (false, what + "：" + ex.Message);
            }
            catch (Exception ex) when (ex is OperationCanceledException or TimeoutException) { return (false, $"测试未通过：超时（{sw.ElapsedMilliseconds} ms）"); }
            catch (Exception ex) { return (false, "测试未通过：" + LineGuard.Reason(ex)); }
        }

        /// <summary>连通测试：发一句「ping」，最多回 8 个 token。返回给人看的一行结果。</summary>
        public static async Task<(bool ok, string text)> PingAsync(ModelProfile p, CancellationToken ct)
        {
            var r = await PingAsync(p, ThinkingSwitch.Of(p), ct).ConfigureAwait(false);
            return (r.Ok, r.Text);
        }

        /// <summary>
        /// 连通测试，顺手试出这个模型的思考开关怎么写（<see cref="ThinkingSwitch"/>）。档案里记着的写法管用就只发一句；
        /// 接口不认（400、422），或者叫它别想它还是想，才换一种再发，最多五句。别的错（密钥、限流、断网）换写法也没用，马上停。
        /// 都试过还在想的就是关不掉：再问一句认不认最低一档，认就记下（<see cref="ThinkingSwitch.Always"/>）。
        /// </summary>
        /// <returns>found：该记进档案的写法；没通就是原来那种。</returns>
        public static async Task<(bool ok, string text, ThinkingSwitch found)> FindSwitchAsync(ModelProfile p, CancellationToken ct, int moreSeconds = 60)
        {
            var now = ThinkingSwitch.Of(p);
            (Pong pong, ThinkingSwitch how)? passes = null;   // 通是通了，但还是先想再答
            Pong failed = null;
            bool triedAll = true;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            foreach (var how in ThinkingSwitch.ToTry(now))
            {
                var pong = await PingAsync(p, how, limit.Token).ConfigureAwait(false);
                if (pong.Ok && !pong.Thought) return (true, pong.Text, how);
                if (pong.Ok) { if (passes == null) { passes = (pong, how); limit.CancelAfter(TimeSpan.FromSeconds(moreSeconds)); } continue; }   // 已经能用了：别为了找开关让他一直等（免费的线路一句要五到十秒）
                failed = pong;
                if (!pong.Refused) { triedAll = false; break; }
            }
            if (passes is not var (first, works)) return (false, failed.Text, now);
            if (!triedAll) return (true, first.Text, works with { Always = now.Always });   // 没试完，说不准：以前记着的照旧
            var least = works with { Always = true };
            bool low = (await PingAsync(p, least, limit.Token).ConfigureAwait(false)).Ok;
            return (true, first.Text + "。该模型无法关闭思考，" + (low ? "已改用最低档，" : "") + "回复较慢、费用较高", low ? least : works);
        }

        /// <param name="Refused">接口说请求写得不对（400、422）：可能是不认这种写法。</param>
        /// <param name="Thought">叫它别想，它还是先想了。</param>
        private sealed record Pong(bool Ok, string Text, bool Refused = false, bool Thought = false);

        private static async Task<Pong> PingAsync(ModelProfile p, ThinkingSwitch how, CancellationToken ct)
        {
            var body = new JsonObject
            {
                ["model"] = p.Model,
                ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = "ping，回一个字就行" }),
                ["max_tokens"] = 8,
            };
            how.Write(body, "off");
            var sw = Stopwatch.StartNew();
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, p.ChatEndpoint) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
                req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + p.ApiKey);
                using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
                string text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                sw.Stop();
                if (!resp.IsSuccessStatusCode)
                {
                    string message = ErrorMessage(text);
                    var cause = ConnectTrouble.Explain(message)?.kind;
                    bool retry = (int)resp.StatusCode is 400 or 422
                        && cause is not (ConnectTrouble.BadKey or ConnectTrouble.NoMoney or ConnectTrouble.TooOften or ConnectTrouble.NoNet);
                    return new Pong(false, $"测试未通过：HTTP {(int)resp.StatusCode} {Txt.Brief(message, 120)}（{sw.ElapsedMilliseconds} ms）", Refused: retry);
                }
                var r = DeepSeekClient.ParseResponse(text);
                string said = (r.Message.Content ?? "").Trim();
                // 有的不说自己想了：字数用光了、一个字没答，就是都拿去想了
                bool thought = r.Usage.Reasoning > 0 || !string.IsNullOrWhiteSpace(r.Message.Reasoning) || said.StartsWith("<think>", StringComparison.OrdinalIgnoreCase) || (said.Length == 0 && r.FinishReason == "length");
                return new Pong(true, $"测试通过：{sw.ElapsedMilliseconds} ms，模型 {r.Model ?? p.Model}" + (thought || said.Length == 0 ? "" : $"，回复「{Txt.Brief(said, 20)}」"), Thought: thought);
            }
            catch (TaskCanceledException) { return new Pong(false, $"测试未通过：超时（{sw.ElapsedMilliseconds} ms）"); }
            catch (Exception ex) { return new Pong(false, "测试未通过：" + Txt.Brief(ex.Message, 120)); }
        }

        /// <summary>报错回包里的说明；不是 JSON 就给原文，网页就不给了。</summary>
        public static string ErrorMessage(string body)
        {
            try { using var doc = JsonDocument.Parse(body); string m = DeepSeekClient.ErrorOf(doc.RootElement); if (m.Length > 0) return m.TrimStart('：'); } catch (JsonException) { }
            return body.TrimStart().StartsWith("<") ? "" : body;
        }
    }
}
