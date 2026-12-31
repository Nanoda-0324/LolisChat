#nullable enable
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using LolisChat.Core;
using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Abilities
{
    /// <summary>
    /// 联网搜索用哪家（「连接与花费 · 搜索服务」）。不填 = 免费的网页搜索（扒 Bing 的结果页，不用密钥）；
    /// 填了就改用这里的服务，密钥是 search.key（Tavily 也认早先的 tavily.key）。
    /// </summary>
    [SettingsSection("search", "连接与花费", "搜索服务", Summary = "不填时，使用免费的网页搜索。", Order = 2.4)]
    public sealed class SearchConfig
    {
        [Setting("搜索服务", Options = "web=默认（免费的网页搜索）|tavily=Tavily|bocha=博查（国内直连）|brave=Brave Search|searxng=SearXNG（自建服务）",
            Hint = "SearXNG 填写网址，其他服务填写密钥")]
        public string Provider { get; set; } = SearchProviders.Web;

        [Setting("搜索网址", Hint = "SearXNG 必填，其他服务可留空用官方地址", Level = SettingLevel.Tune)]
        public string Endpoint { get; set; } = "";

        public static void Normalize(SearchConfig c)
        {
            c.Provider = SearchProviders.Normalize(c.Provider);
            c.Endpoint = (c.Endpoint ?? "").Trim();
        }
    }

    /// <summary>这一次搜索走哪家、哪个地址、什么密钥（<see cref="SearchProviders.Target"/> 算出来的）。</summary>
    public sealed class SearchTarget
    {
        public string Provider { get; init; } = SearchProviders.Web;
        public string Url { get; init; } = "";
        public string Key { get; init; } = "";
        /// <summary>需要密钥但没有可用密钥时，说明改用网页搜索的原因。</summary>
        public string? Fallback { get; init; }
        internal string? MissingAddress => Provider == SearchProviders.SearXNG && string.IsNullOrWhiteSpace(Url)
            ? "请先在「连接与花费 · 搜索服务」填写 SearXNG 搜索网址。" : null;
    }

    /// <summary>
    /// 几家搜索服务：官方地址、怎么发请求、怎么把结果写成「标题 / 链接 / 摘要」一条条给她。纯逻辑（发请求由 <see cref="SearchWebTool"/> 做）。
    /// 加一家：在这里加一个常量、默认地址、请求和解析，再在 <see cref="SearchConfig.Provider"/> 的选项里加一行。
    /// </summary>
    public static class SearchProviders
    {
        public const string Web = "web", Tavily = "tavily", Bocha = "bocha", Brave = "brave", SearXNG = "searxng";

        public static string Normalize(string? p)
        {
            string v = (p ?? "").Trim().ToLowerInvariant();
            return v is Tavily or Bocha or Brave or SearXNG ? v : Web;
        }

        public static string Label(string p) => Normalize(p) switch
        {
            Tavily => "Tavily",
            Bocha => "博查",
            Brave => "Brave Search",
            SearXNG => "SearXNG",
            _ => "免费的网页搜索（Bing）",
        };

        public static bool NeedsKey(string p) => Normalize(p) is Tavily or Bocha or Brave;

        public static string DefaultUrl(string p) => Normalize(p) switch
        {
            Tavily => SearchWebTool.TavilyDefault,
            Bocha => "https://api.bochaai.com/v1/web-search",
            Brave => "https://api.search.brave.com/res/v1/web/search",
            _ => "",
        };

        /// <summary>
        /// 这一次怎么搜：选的服务能用就用它；缺密钥时退回网页搜索，SearXNG 没填网址时保留原选择并停下。
        /// savedKey 是 search.key 里的；Tavily 还认早先的 tavily.key（legacyTavily，可以带 endpoint= 一行）。
        /// </summary>
        /// <param name="other">存着的密钥是给别家的（<see cref="OwnKeys"/>），那家的域名。</param>
        public static SearchTarget Target(SearchConfig c, string? savedKey, string? legacyTavilyKey = null, string? legacyTavilyEndpoint = null, string? other = null)
        {
            string p = Normalize(c?.Provider);
            string own = (c?.Endpoint ?? "").Trim();
            string key = (savedKey ?? "").Trim();
            if (p == Web) return new SearchTarget();
            string url = UrlOf(c);
            if (p == Tavily && key.Length == 0)
            {
                string legacyUrl = string.IsNullOrWhiteSpace(legacyTavilyEndpoint) ? DefaultUrl(Tavily) : WithScheme(legacyTavilyEndpoint.Trim());
                string targetUrl = own.Length > 0 ? WithScheme(own) : legacyUrl;
                string lk = (legacyTavilyKey ?? "").Trim();
                if (lk.Length > 0)
                {
                    if (!PrivacyGuard.SameHost(targetUrl, legacyUrl))
                        return new SearchTarget { Fallback = "这个接口需要单独填写密钥（搜索地址和 tavily.key 来源的协议、主机或端口不同）" };
                    key = lk;
                    url = targetUrl;
                }
            }
            if (NeedsKey(p) && key.Length == 0) return new SearchTarget { Fallback = Label(p) + (other == null ? " 没有填写密钥" : $" 需要重新填写密钥（已保存的是 {other} 的）") };
            return new SearchTarget { Provider = p, Url = url, Key = key };
        }

        /// <summary>照设置要把搜索词发去哪个网址；用免费的网页搜索、SearXNG 没填网址时是空的。</summary>
        public static string UrlOf(SearchConfig? c)
        {
            string p = Normalize(c?.Provider), own = (c?.Endpoint ?? "").Trim();
            return p == SearXNG ? (own.Length == 0 ? "" : SearxUrl(own)) : own.Length > 0 && p != Web ? WithScheme(own) : DefaultUrl(p);
        }

        private static string WithScheme(string url) => url.Contains("://") ? url : "https://" + url;

        /// <summary>SearXNG 写到域名就行：补上 /search。</summary>
        public static string SearxUrl(string own)
        {
            string b = WithScheme(own.Trim()).TrimEnd('/');
            return b.EndsWith("/search", StringComparison.OrdinalIgnoreCase) ? b : b + "/search";
        }

        /// <summary>除 Tavily（<see cref="SearchWebTool"/> 原来那套）以外几家的请求。</summary>
        public static HttpRequestMessage Request(SearchTarget t, string query)
        {
            switch (t.Provider)
            {
                case Bocha:
                {
                    var body = JsonSerializer.Serialize(new Dictionary<string, object> { ["query"] = query, ["summary"] = true, ["count"] = 8, ["freshness"] = "noLimit" });
                    var req = new HttpRequestMessage(HttpMethod.Post, t.Url) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
                    req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + t.Key);
                    return req;
                }
                case Brave:
                {
                    var req = new HttpRequestMessage(HttpMethod.Get, t.Url + (t.Url.Contains('?') ? "&" : "?") + "q=" + WebUtility.UrlEncode(query) + "&count=8");
                    req.Headers.TryAddWithoutValidation("Accept", "application/json");
                    req.Headers.TryAddWithoutValidation("X-Subscription-Token", t.Key);
                    return req;
                }
                case SearXNG:
                {
                    var req = new HttpRequestMessage(HttpMethod.Get, t.Url + (t.Url.Contains('?') ? "&" : "?") + "q=" + WebUtility.UrlEncode(query) + "&format=json");
                    req.Headers.TryAddWithoutValidation("Accept", "application/json");
                    if (t.Key.Length > 0) req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + t.Key);
                    return req;
                }
                default:
                    throw new ArgumentException("这一家不走通用请求：" + t.Provider);
            }
        }

        /// <summary>
        /// 几家的结果 → 「搜索：…」加一条条「标题 / 链接 / 摘要」（和 Tavily、Bing 的写法一样）。
        /// 博查：data.webPages.value[]（name、url、summary 或 snippet）；Brave：web.results[]（title、url、description）；SearXNG：results[]（title、url、content）。
        /// 认不出的写「（没有结果）」。
        /// </summary>
        public static string Format(string provider, string query, string json)
        {
            var sb = new StringBuilder("搜索：").AppendLine(query);
            int i = 0;
            using (var doc = JsonDocument.Parse(json))
            {
                var root = doc.RootElement;
                JsonElement list = default;
                bool found = Normalize(provider) switch
                {
                    Bocha => (root.TryGetProperty("data", out var d) ? d : root).TryGetProperty("webPages", out var wp) && wp.TryGetProperty("value", out list),
                    Brave => root.TryGetProperty("web", out var w) && w.TryGetProperty("results", out list),
                    _ => root.TryGetProperty("results", out list),
                };
                if (found && list.ValueKind == JsonValueKind.Array)
                    foreach (var r in list.EnumerateArray())
                    {
                        string title = First(r, "title", "name");
                        string url = First(r, "url", "link");
                        string text = Txt.Brief(StripTags(First(r, "summary", "content", "description", "snippet")), 400);
                        if (title.Length == 0 && url.Length == 0) continue;
                        i++;
                        sb.AppendLine().Append(i).Append(". ").AppendLine(title.Length > 0 ? StripTags(title) : url);
                        if (url.Length > 0) sb.Append("   ").AppendLine(url);
                        if (text.Length > 0) sb.Append("   ").AppendLine(text);
                        if (i >= 8) break;
                    }
            }
            if (i == 0) sb.AppendLine("（没有结果）");
            return sb.ToString().TrimEnd();
        }

        /// <summary>接口报错时的那句（各家写法不一样：message、msg、error、detail）。</summary>
        public static string ErrorOf(string body)
        {
            try
            {
                using var doc = JsonDocument.Parse(body);
                var r = doc.RootElement;
                foreach (var n in new[] { "message", "msg", "error", "detail" })
                    if (r.ValueKind == JsonValueKind.Object && r.TryGetProperty(n, out var v) && v.ValueKind != JsonValueKind.Null)
                        return Txt.Brief(v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ToString(), 200);
            }
            catch (JsonException) { }
            return string.IsNullOrEmpty(body) ? "无响应内容" : Txt.Brief(body, 200);
        }

        private static string First(JsonElement o, params string[] names)
        {
            if (o.ValueKind != JsonValueKind.Object) return "";
            foreach (var n in names)
                if (o.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString())) return v.GetString()!.Trim();
            return "";
        }

        /// <summary>Brave 的摘要里带 &lt;strong&gt; 这类高亮标签。</summary>
        private static string StripTags(string s) => WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(s ?? "", "<[^>]+>", "")).Trim();
    }
}
