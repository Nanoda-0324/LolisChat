using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;

namespace LolisChat.Features.Abilities
{
    /// <summary>
    /// search_web：走哪家看 <see cref="SearchTarget"/>（设置「连接与花费 · 搜索服务」，见 <see cref="SearchProviders"/>）：
    /// 没填 = 扒 Bing 的结果页；填了 Tavily / 博查 / Brave / SearXNG 就用它，连不上、报错时退回 Bing（结果前面写一句为什么）。
    /// 密钥只放进请求头，不进日志、不进结果。每次搜索现算一遍去哪（改了设置马上生效）。
    /// </summary>
    public sealed class SearchWebTool : ITool
    {
        public const string TavilyDefault = "https://api.tavily.com/search";
        private readonly HttpClient _http;
        private readonly Func<SearchTarget> _target;

        public SearchWebTool(HttpClient http, Func<SearchTarget> target) { _http = http; _target = target; }

        // 接口可能回显不符合常见格式的独立密钥。错误内容要在截短前遮一次，解析出的文字再遮一次。
        private static string HideKey(string text, string key) => string.IsNullOrEmpty(key) ? text : text.Replace(key, "***");

        public string Name => "search_web";
        public string Description => "联网搜索，返回标题、链接、摘要。要看某条全文再用 read_webpage。";
        public string ParametersSchema => @"{""type"":""object"",""properties"":{""query"":{""type"":""string"",""description"":""搜索词""}},""required"":[""query""]}";

        public async Task<string> ExecuteAsync(JsonElement args, CancellationToken ct)
        {
            string q = (ToolRegistry.Str(args, "query") ?? "").Trim();
            if (q.Length == 0) return "缺少 query。";
            if (q.Length > 200) q = q.Substring(0, 200);
            var t = _target?.Invoke() ?? new SearchTarget();
            if (t.MissingAddress is string problem) return "搜索失败：" + problem;
            if (t.Fallback != null) Log.Write("search_web：" + t.Fallback + "，这次用网页搜索");
            string note = null;
            if (t.Provider != SearchProviders.Web)
            {
                string why;
                try
                {
                    var (ok, text) = t.Provider == SearchProviders.Tavily ? await TavilyAsync(q, t.Key, t.Url, ct).ConfigureAwait(false) : await ServiceAsync(t, q, ct).ConfigureAwait(false);
                    if (ok) return HideKey(text, t.Key);
                    why = text;
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { why = "超时"; }
                catch (HttpRequestException ex) { why = ex.Message; }
                catch (JsonException) { why = "返回的不是认得的格式"; }
                catch (Exception ex) when (!(ex is OperationCanceledException && ct.IsCancellationRequested)) { why = ex.Message; }
                Log.Write($"search_web：{SearchProviders.Label(t.Provider)} 没成，改用网页搜索");
                note = $"（{SearchProviders.Label(t.Provider)} 没连上：{Log.Redact(HideKey(why, t.Key))}；这次用的网页搜索）";
            }
            try
            {
                string r = await BingAsync(q, ct).ConfigureAwait(false);
                return note == null ? r : note + "\n" + r;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return "搜索超时。"; }
            catch (HttpRequestException ex) { return "搜索失败：" + ex.Message; }
        }

        /// <summary>博查、Brave、SearXNG：请求和解析在 <see cref="SearchProviders"/>。</summary>
        private async Task<(bool ok, string text)> ServiceAsync(SearchTarget t, string q, CancellationToken ct)
        {
            using var req = SearchProviders.Request(t, q);
            req.Headers.TryAddWithoutValidation("User-Agent", Html.UserAgent);
            using var resp = await ToolRun.SendAsync(_http, req, ct).ConfigureAwait(false);
            string text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return (false, $"{(int)resp.StatusCode} {SearchProviders.ErrorOf(HideKey(text, t.Key))}");
            return (true, SearchProviders.Format(t.Provider, q, text));
        }

        /// <summary>读密钥和可选接口。文件优先，环境变量兜底。</summary>
        public static void LoadKey(IEnumerable<string> files, out string key, out string endpoint)
        {
            key = null; endpoint = null;
            foreach (string f in files ?? Array.Empty<string>())
            {
                try
                {
                    if (string.IsNullOrEmpty(f) || !File.Exists(f)) continue;
                    string text = Secret.ReadFile(f);
                    if (key == null) key = ParseKey(text);
                    if (endpoint == null)
                    {
                        var e = Regex.Match(text, @"(?im)^\s*endpoint\s*[=:]\s*(https?://\S+)");
                        if (e.Success) endpoint = e.Groups[1].Value;
                    }
                }
                catch { }
            }
            if (key == null)
            {
                string env = Environment.GetEnvironmentVariable("TAVILY_API_KEY");
                if (!string.IsNullOrWhiteSpace(env)) key = ParseKey(env);
            }
            if (endpoint == null)
            {
                string env = Environment.GetEnvironmentVariable("TAVILY_ENDPOINT");
                if (!string.IsNullOrWhiteSpace(env)) endpoint = env.Trim();
            }
        }

        public static string ParseKey(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var m = Regex.Match(text, @"tvly-[A-Za-z0-9_\-]{15,}");
            if (m.Success) return m.Value;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim().Trim('"', '\'', '﻿', '​', ' ');
                if (line.Length == 0 || line.StartsWith("#") || line.IndexOf('=') > 0 || line.IndexOf(':') > 0) continue;
                return line;
            }
            return null;
        }

        private async Task<(bool ok, string text)> TavilyAsync(string q, string key, string url, CancellationToken ct)
        {
            var body = JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["query"] = q, ["search_depth"] = "basic", ["chunks_per_source"] = 3, ["max_results"] = 6,
                ["topic"] = "general", ["include_answer"] = true, ["include_usage"] = true, ["auto_parameters"] = false,
            });
            using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
            using var resp = await ToolRun.SendAsync(_http, req, ct).ConfigureAwait(false);
            string text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return (false, $"{(int)resp.StatusCode} {TavilyError(HideKey(text, key))}");
            return (true, FormatTavily(q, text));
        }

        public static string FormatTavily(string q, string json)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var sb = new StringBuilder("搜索：").AppendLine(q);
            string answer = JStr(root, "answer");
            if (!string.IsNullOrWhiteSpace(answer)) sb.Append("概览：").AppendLine(answer.Trim());
            int i = 0;
            if (root.TryGetProperty("results", out var rs) && rs.ValueKind == JsonValueKind.Array)
                foreach (var r in rs.EnumerateArray())
                {
                    i++;
                    sb.AppendLine().Append(i).Append(". ").AppendLine(JStr(r, "title"));
                    string link = JStr(r, "url");
                    if (link.Length > 0) sb.Append("   ").AppendLine(link);
                    string c = Txt.Brief(JStr(r, "content"), 400);
                    if (c.Length > 0) sb.Append("   ").AppendLine(c);
                }
            if (i == 0) sb.AppendLine("（没有结果）");
            if (root.TryGetProperty("usage", out var u) && u.ValueKind == JsonValueKind.Object && u.TryGetProperty("credits", out var cr) && cr.ValueKind == JsonValueKind.Number)
                Log.Write($"search_web：Tavily 消耗 {cr} credits");
            return sb.ToString().TrimEnd();
        }

        private static string TavilyError(string body)
        {
            try
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("detail", out var d))
                    return d.ValueKind == JsonValueKind.Object && d.TryGetProperty("error", out var e) ? e.ToString() : d.ToString();
            }
            catch { }
            return string.IsNullOrEmpty(body) ? "无响应内容" : body.Length > 300 ? body.Substring(0, 300) : body;
        }

        private async Task<string> BingAsync(string q, CancellationToken ct)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://www.bing.com/search?q=" + WebUtility.UrlEncode(q) + "&mkt=zh-CN&setlang=zh-CN");
            req.Headers.TryAddWithoutValidation("User-Agent", Html.UserAgent);
            req.Headers.TryAddWithoutValidation("Accept-Language", "zh-CN,zh;q=0.9,en;q=0.8");
            using var resp = await ToolRun.SendAsync(_http, req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return "搜索失败：Bing " + (int)resp.StatusCode;
            return FormatBing(q, await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        }

        public static string FormatBing(string q, string html)
        {
            var sb = new StringBuilder("搜索：").AppendLine(q);
            int i = 0;
            foreach (Match m in Regex.Matches(html, "<li[^>]*class=\"[^\"]*b_algo[^\"]*\"[\\s\\S]*?</li>", RegexOptions.IgnoreCase))
            {
                string title = Html.ToText(Regex.Match(m.Value, "<h2[^>]*>[\\s\\S]*?</h2>", RegexOptions.IgnoreCase).Value);
                if (title.Length == 0) continue;
                var hm = Regex.Match(m.Value, "<a[^>]*href=\"(https?://[^\"]+)\"", RegexOptions.IgnoreCase);
                string snippet = Html.ToText(Regex.Match(m.Value, "<p[^>]*>[\\s\\S]*?</p>", RegexOptions.IgnoreCase).Value);
                i++;
                sb.AppendLine().Append(i).Append(". ").AppendLine(title);
                if (hm.Success) sb.Append("   ").AppendLine(WebUtility.HtmlDecode(hm.Groups[1].Value));
                if (snippet.Length > 0) sb.Append("   ").AppendLine(snippet);
                if (i >= 8) break;
            }
            if (i == 0) sb.AppendLine("（没解析出结果，多半是搜索被拦了。别换着词反复试，直说现在搜不到）");
            return sb.ToString().TrimEnd();
        }

        private static string JStr(JsonElement o, string n) =>
            o.ValueKind == JsonValueKind.Object && o.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    }

    /// <summary>
    /// read_webpage：抓一个 http(s) 网页转成纯文本（去掉脚本、样式、标签）。
    /// 只读外网：本机和局域网的地址不打开（见 <see cref="LocalAddress"/>）；跳转自己跟（最多 5 跳），每一跳照查。
    /// HttpClient 用 <see cref="NewClient"/> 建：关掉自动跳转（不然中间那几跳查不到），连上去之前再查一次地址
    /// （查的时候是外网、连的时候换成了内网的，也连不上）。正文边收边数，最多读 <see cref="MaxBytes"/>。
    /// </summary>
    public sealed class ReadWebpageTool : ITool
    {
        public const int MaxChars = 12000;
        public const int MaxRedirects = 5;
        public const int MaxBytes = 4 * 1024 * 1024;
        private readonly HttpClient _http;
        private readonly Func<string, CancellationToken, Task<IPAddress[]>> _resolve;

        /// <param name="resolve">主机名 → 地址（测试里换成假的）；不给就查 DNS。</param>
        public ReadWebpageTool(HttpClient http, Func<string, CancellationToken, Task<IPAddress[]>> resolve = null)
        {
            _http = http;
            _resolve = resolve ?? ((host, ct) => Dns.GetHostAddressesAsync(host, ct));
        }

        public static HttpClient NewClient()
        {
            var handler = NetProxy.Sockets();
            handler.ConnectCallback = async (c, ct) => await ConnectAsync(c.DnsEndPoint, c.InitialRequestMessage.RequestUri, (host, t) => Dns.GetHostAddressesAsync(host, t), ct).ConfigureAwait(false);
            return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25) };
        }

        /// <summary>
        /// 直连网页时：现查地址，有一个是本机、局域网的就不连；连的就是刚查过的这几个。
        /// 走代理时 to 是代理软件的地址（多半就在本机），照常连，网页那头由代理去找。
        /// </summary>
        internal static async Task<Stream> ConnectAsync(DnsEndPoint to, Uri page, Func<string, CancellationToken, Task<IPAddress[]>> resolve, CancellationToken ct)
        {
            string host = to.Host.Trim('[', ']');
            bool direct = page != null && page.Port == to.Port && host.Equals(page.IdnHost.Trim('[', ']'), StringComparison.OrdinalIgnoreCase);
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                if (!direct) await socket.ConnectAsync(to, ct).ConfigureAwait(false);
                else
                {
                    var all = IPAddress.TryParse(host, out var literal) ? new[] { literal } : await resolve(host, ct).ConfigureAwait(false);
                    if (all.Length == 0 || all.Any(LocalAddress.IsLocal)) throw new HttpRequestException($"{host} 解析到本机或局域网的地址，没连");
                    await socket.ConnectAsync(all, to.Port, ct).ConfigureAwait(false);
                }
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch { socket.Dispose(); throw; }
        }

        public string Name => "read_webpage";
        public string Description => "你自己读一个网页：返回正文纯文本，长页面会截断；不会在他那边打开。只支持 http/https。";
        public string ParametersSchema => @"{""type"":""object"",""properties"":{""url"":{""type"":""string""}},""required"":[""url""]}";

        public async Task<string> ExecuteAsync(JsonElement args, CancellationToken ct)
        {
            string url = (ToolRegistry.Str(args, "url") ?? "").Trim();
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https"))
                return "只能打开 http/https 链接：" + url;
            // 只先收头（ResponseHeadersRead），HttpClient 自己的超时就管不到正文了：整件事用一个表
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            if (_http.Timeout > TimeSpan.Zero) limit.CancelAfter(_http.Timeout);
            try
            {
                HttpResponseMessage resp = null;
                for (int hop = 0; ; hop++)
                {
                    string why = await LocalAddress.WhyBlocked(u, _resolve, limit.Token).ConfigureAwait(false);
                    if (why != null)
                    {
                        Log.Write($"read_webpage：没打开 {u.Host}（{why}）");
                        return $"没打开：{u.Host} 是{why}。只读外网的网页。";
                    }
                    using var req = new HttpRequestMessage(HttpMethod.Get, u);
                    req.Headers.TryAddWithoutValidation("User-Agent", Html.UserAgent);
                    req.Headers.TryAddWithoutValidation("Accept-Language", "zh-CN,zh;q=0.9,en;q=0.8");
                    resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
                    int code = (int)resp.StatusCode;
                    if (code < 300 || code >= 400 || resp.Headers.Location == null) break;
                    var next = resp.Headers.Location.IsAbsoluteUri ? resp.Headers.Location : new Uri(u, resp.Headers.Location);
                    resp.Dispose();
                    if (next.Scheme != "http" && next.Scheme != "https") return "跳到了不是网页的地址，没打开：" + next;
                    if (hop >= MaxRedirects) return "跳转太多次，没打开：" + url;
                    u = next;
                }
                using var _ = resp;
                if (!resp.IsSuccessStatusCode) return $"打不开：HTTP {(int)resp.StatusCode}";
                string type = resp.Content.Headers.ContentType?.MediaType ?? "";
                if (type.Length > 0 && !type.StartsWith("text/") && !type.Contains("html") && !type.Contains("json") && !type.Contains("xml"))
                    return "不是网页（" + type + "），没读。";
                string raw = Html.Decode(await ReadAsync(resp.Content, limit.Token).ConfigureAwait(false), resp.Content.Headers.ContentType?.CharSet);
                string title = Html.ToText(Regex.Match(raw, "<title[^>]*>[\\s\\S]*?</title>", RegexOptions.IgnoreCase).Value);
                string text = type.Contains("html") || raw.TrimStart().StartsWith("<") ? Html.ToText(raw) : raw.Trim();
                if (text.Length > MaxChars) text = text.Substring(0, MaxChars) + "…（后面截掉了）";
                return (title.Length > 0 ? title + "\n" : "") + u + "\n\n" + text;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return "打开超时：" + url; }
            catch (HttpRequestException ex) { return "打不开：" + ex.Message; }
            catch (IOException ex) { return "打不开：" + ex.Message; }   // 收到一半断了
        }

        /// <summary>收正文，够 <see cref="MaxBytes"/> 就停：有的「网页」是没完没了的流，全收下来会把内存占满。</summary>
        private static async Task<byte[]> ReadAsync(HttpContent content, CancellationToken ct)
        {
            using var body = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var all = new MemoryStream();
            var buffer = new byte[64 * 1024];
            int n;
            while (all.Length < MaxBytes && (n = await body.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, MaxBytes - all.Length)), ct).ConfigureAwait(false)) > 0)
                all.Write(buffer, 0, n);
            return all.ToArray();
        }
    }

    /// <summary>
    /// 本机和局域网的地址（路由器后台、本机开着的服务、NAS……）。read_webpage 不打开它们：
    /// 她要开哪个网址是模型定的，网页和搜索结果里的文字也可能诱导她去开这类地址，读到的内容又会发给模型接口。
    /// </summary>
    public static class LocalAddress
    {
        private static readonly string[] LocalSuffixes = { ".localhost", ".local", ".lan", ".internal", ".home.arpa", ".intranet", ".corp" };

        /// <summary>为什么不能开（「本机或局域网的地址」）；能开返回 null。主机名先看字面，再看解析出来的每个地址；解析失败交给请求自己报错。</summary>
        public static async Task<string> WhyBlocked(Uri u, Func<string, CancellationToken, Task<IPAddress[]>> resolve, CancellationToken ct)
        {
            string host = (u.IdnHost ?? "").Trim('[', ']').TrimEnd('.');
            string named = ByName(host);
            if (named != null || IPAddress.TryParse(host, out _)) return named;
            IPAddress[] all;
            try { all = await resolve(host, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { throw; }
            catch { return null; }
            return all != null && all.Any(IsLocal) ? "解析到本机或局域网的地址" : null;
        }

        /// <summary>只看主机名的字面，不解析：是本机或局域网的就说是什么，看不出来返回 null。</summary>
        public static string ByName(string host)
        {
            host = (host ?? "").Trim('[', ']').TrimEnd('.');
            if (host.Length == 0) return "空的地址";
            if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || LocalSuffixes.Any(s => host.EndsWith(s, StringComparison.OrdinalIgnoreCase)))
                return "本机或局域网的地址";
            if (IPAddress.TryParse(host, out var literal)) return IsLocal(literal) ? "本机或局域网的地址" : null;
            return host.Contains('.') ? null : "局域网里的机器名";
        }

        /// <summary>回环、内网段（10/8、172.16/12、192.168/16）、链路本地、运营商级 NAT（100.64/10）、IPv6 的唯一本地和链路本地。</summary>
        public static bool IsLocal(IPAddress ip)
        {
            if (ip == null) return true;
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any)) return true;
            byte[] b = ip.GetAddressBytes();
            if (ip.AddressFamily == AddressFamily.InterNetworkV6)
                return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || (b[0] & 0xFE) == 0xFC;
            return b[0] == 10 || b[0] == 127 || b[0] == 0
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 169 && b[1] == 254)
                || (b[0] == 100 && b[1] >= 64 && b[1] <= 127);
        }
    }

    public static class Html
    {
        public const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/122.0.0.0 Safari/537.36";

        private static readonly Regex MetaCharset = new Regex("<meta[^>]+charset\\s*=\\s*[\"']?([\\w-]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>网页字节 → 文字：按响应头写的编码；没写就看网页开头的 meta（老的中文站是 gb2312）；都没有当 UTF-8。</summary>
        public static string Decode(byte[] bytes, string charset)
        {
            Encoding enc = Named(charset) ?? Named(MetaCharset.Match(Encoding.Latin1.GetString(bytes, 0, Math.Min(bytes.Length, 2048))).Groups[1].Value) ?? Encoding.UTF8;
            using var reader = new StreamReader(new MemoryStream(bytes), enc, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }

        private static Encoding Named(string name)
        {
            name = (name ?? "").Trim('"', '\'', ' ');
            if (name.Length == 0) return null;
            try { return CodePagesEncodingProvider.Instance.GetEncoding(name) ?? Encoding.GetEncoding(name); }
            catch (ArgumentException) { return null; }
        }

        public static string ToText(string html)
        {
            if (string.IsNullOrWhiteSpace(html)) return "";
            html = Regex.Replace(html, "<(script|style|noscript)[\\s\\S]*?</\\1>", " ", RegexOptions.IgnoreCase);
            html = Regex.Replace(html, "<!--[\\s\\S]*?-->", " ");
            html = Regex.Replace(html, "<(br|/p|/div|/li|/h[1-6]|/tr)[^>]*>", "\n", RegexOptions.IgnoreCase);
            html = Regex.Replace(html, "<[^>]+>", " ");
            html = WebUtility.HtmlDecode(html);
            html = Regex.Replace(html, "[ \\t\\u00A0]+", " ");
            html = Regex.Replace(html, "\\s*\\n\\s*", "\n");
            return Regex.Replace(html, "\\n{3,}", "\n\n").Trim();
        }
    }
}
