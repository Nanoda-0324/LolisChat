using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LolisChat.Kernel.Settings;

namespace LolisChat.Core
{
    /// <summary>发给模型前的脱敏。默认覆盖所有接口，用户可改为只对中转站生效。</summary>
    [SettingsSection("privacy", "能力与安全", "隐私防护", Summary = "默认先隐去文字里的隐私信息，再发送给所有模型接口。", Order = 5)]
    public sealed class PrivacyConfig
    {
        [Setting("隐私防护", Hint = "发给模型前，抹掉密钥、公网 IP 和联系方式", Switch = true)]
        public bool Enabled { get; set; } = true;
        /// <summary>true = 只对不在 TrustedHosts 里的接口生效；false = 发给谁都脱敏。</summary>
        [Setting("只对中转站生效", Hint = "开启后，受信任的接口会收到未隐去隐私的原文和窗口标题", Level = SettingLevel.Tune)]
        public bool RelayOnly { get; set; }
        [Setting("受信任的接口", Hint = "一行一个域名，比如 api.deepseek.com", Rows = 4, Level = SettingLevel.Tune, Keywords = "信得过的接口")]
        public List<string> TrustedHosts { get; set; } = new List<string>
        {
            "api.deepseek.com", "api.openai.com", "api.anthropic.com", "generativelanguage.googleapis.com",
            "open.bigmodel.cn", "dashscope.aliyuncs.com", "api.moonshot.cn", "localhost", "127.0.0.1",
        };
        /// <summary>密钥、令牌、密码、私钥。</summary>
        [Setting("隐去密钥、令牌、密码", Level = SettingLevel.Tune)]
        public bool Secrets { get; set; } = true;
        /// <summary>公网 IPv4、IPv6（局域网和本机地址不动）。</summary>
        [Setting("隐去公网 IP", Level = SettingLevel.Tune)]
        public bool PublicIp { get; set; } = true;
        /// <summary>邮箱、手机号、身份证号、银行卡号。</summary>
        [Setting("隐去邮箱、手机号、身份证、银行卡", Level = SettingLevel.Tune)]
        public bool Contacts { get; set; } = true;
        /// <summary>实况里的前台窗口只报进程名，不报标题。</summary>
        [Setting("前台窗口只报程序名", Hint = "隐私防护生效时隐藏标题，默认对所有接口生效", Level = SettingLevel.Tune, Card = "她能感知什么")]
        public bool HideWindowTitle { get; set; } = true;
        /// <summary>不向隐私防护覆盖的接口传图片（see_image 直接拒绝；画画不临摹、不分步，只发文字）。</summary>
        [Setting("禁止传图", Hint = "对隐私防护生效的接口禁止传图，画画也不带参考图", Level = SettingLevel.Tune)]
        public bool BlockImages { get; set; } = false;
        /// <summary>自定义要隐去的词（真名、学校、住址……），一行一个。</summary>
        [Setting("自己要隐去的词", Hint = "真名、学校、住址这些，一行一个", Rows = 4, Level = SettingLevel.Tune)]
        public List<string> Words { get; set; } = new List<string>();

        public static PrivacyConfig LoadOrCreate(string path) => ConfigFile.LoadOrCreate<PrivacyConfig>(path);
    }

    /// <summary>
    /// 发送前把消息复制一份再脱敏，本地历史不动。替换是确定的（同样的输入永远得到同样的输出），所以不破坏前缀缓存。
    /// 只能挡住"格式明显"的敏感信息；聊天内容本身中转站照样看得到。
    /// </summary>
    public sealed class PrivacyGuard
    {
        private readonly Func<PrivacyConfig> _cfg;
        public PrivacyGuard(Func<PrivacyConfig> cfg) { _cfg = cfg ?? (() => new PrivacyConfig()); }

        public PrivacyConfig Config => _cfg() ?? new PrivacyConfig();

        public static string HostOf(string url)
        {
            try { return new Uri(url).Host.ToLowerInvariant(); } catch { return ""; }
        }

        internal static string HostPort(string url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Authority.ToLowerInvariant() : "";

        /// <summary>密钥只给同协议、同主机名、同有效端口的接口。默认端口写不写都一样。</summary>
        public static bool SameHost(string a, string b)
        {
            if (!Uri.TryCreate(a, UriKind.Absolute, out var ua) || !Uri.TryCreate(b, UriKind.Absolute, out var ub)) return false;
            return ua.Host.Length > 0 && string.Equals(ua.Scheme, ub.Scheme, StringComparison.OrdinalIgnoreCase)
                && ua.Port == ub.Port && string.Equals(ua.Host, ub.Host, StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsTrusted(PrivacyConfig c, string endpoint)
        {
            string host = HostOf(endpoint);
            if (host.Length == 0) return false;
            foreach (var t in c.TrustedHosts ?? new List<string>())
            {
                string h = (t ?? "").Trim().ToLowerInvariant();
                if (h.Length == 0) continue;
                if (host == h || host.EndsWith("." + h)) return true;
            }
            return false;
        }

        /// <summary>对这个接口要不要脱敏。</summary>
        public bool ActiveFor(string endpoint)
        {
            var c = Config;
            if (!c.Enabled) return false;
            return !c.RelayOnly || !IsTrusted(c, endpoint);
        }

        public bool HideTitleFor(string endpoint) => ActiveFor(endpoint) && Config.HideWindowTitle;
        public bool BlockImagesFor(string endpoint) => ActiveFor(endpoint) && Config.BlockImages;

        /// <summary>要脱敏就返回脱敏后的副本，否则原样返回。</summary>
        public IReadOnlyList<Msg> Filter(IReadOnlyList<Msg> messages, string endpoint)
        {
            if (messages == null || !ActiveFor(endpoint)) return messages;
            var c = Config;
            bool noTitle = HideTitleFor(endpoint);
            var res = new List<Msg>(messages.Count);
            foreach (var m in messages)
            {
                if (m == null) { res.Add(m); continue; }
                var copy = new Msg
                {
                    Role = m.Role, ToolCallId = m.ToolCallId, At = m.At, Mood = m.Mood, Tone = m.Tone, Pic = m.Pic,
                    Content = Scrub(noTitle ? ForegroundNote.Untitled(m.Content) : m.Content, c), Reasoning = Scrub(m.Reasoning, c),
                    ToolCalls = m.ToolCalls?.Select(t => new ToolCall { Id = t.Id, Name = t.Name, Arguments = ScrubJson(t.Arguments, c) }).ToList(),
                };
                res.Add(copy);
            }
            return res;
        }

        // 只改待发送的副本。字段名、枚举、常量和默认值参与工具协议，不能当说明替换。
        internal void FilterToolText(JsonArray tools, string endpoint)
        {
            if (tools == null || !ActiveFor(endpoint)) return;
            var c = Config;
            MapToolText(tools, value => Scrub(value, c), includeExamples: true);
        }

        internal static void MapToolText(JsonArray tools, Func<string, string> map, bool includeExamples)
        {
            foreach (var tool in tools) Walk(tool?["function"], false);

            void Walk(JsonNode node, bool text, bool fields = false)
            {
                if (node is JsonArray a)
                {
                    foreach (var child in a.ToArray()) Walk(child, text);
                }
                else if (node is JsonObject o)
                {
                    foreach (var (key, child) in o.ToArray())
                    {
                        if (!text && fields) { Walk(child, false); continue; }
                        if (!text && key is "enum" or "const" or "default") continue;
                        if (!includeExamples && key is "examples" or "example") continue;
                        Walk(child, text || key is "description" or "title" or "examples" or "example" or "$comment" or "markdownDescription",
                            key is "properties" or "patternProperties" or "$defs" or "definitions" or "dependentSchemas");
                    }
                }
                else if (text && node is JsonValue v && v.TryGetValue<string>(out var value))
                {
                    string clean = map(value);
                    if (clean != value) v.ReplaceWith(clean);
                }
            }
        }

        // ---------------- 规则 ----------------
        // 开头一律用 (?<![A-Za-z0-9])，不用 \b：汉字和下划线也算「字」，「密钥是sk-…」这样紧挨着写的，\b 认不出来

        private static readonly Regex PemKey = new Regex(@"-----BEGIN [A-Z ]*PRIVATE KEY(?: BLOCK)?-----[\s\S]*?-----END [A-Z ]*PRIVATE KEY(?: BLOCK)?-----", RegexOptions.Compiled);
        // 常见前缀的密钥：sk-xxx、tvly-xxx、ghp_xxx、github_pat_xxx、xoxb-xxx、AKIA…、AIza…
        private static readonly Regex PrefixedKey = new Regex(
            @"(?<![A-Za-z0-9])(?:(sk-(?:proj-|ant-)?|tvly-)[A-Za-z0-9_\-]{12,}|(gh[pousr]_)[A-Za-z0-9]{20,}|(github_pat_)[A-Za-z0-9_]{20,}|(xox[abpr]-)[A-Za-z0-9\-]{10,}|(AKIA)[0-9A-Z]{16}|(AIza)[0-9A-Za-z_\-]{30,})",
            RegexOptions.Compiled);
        private static readonly Regex Bearer = new Regex(@"(?i)(?<![A-Za-z0-9])(Bearer|Basic|Authorization[""']?\s*[:=]\s*[""']?Token)\s+[A-Za-z0-9._~+/\-=]{12,}", RegexOptions.Compiled);
        // 登录令牌（JWT）：三段，前两段都以 eyJ 开头
        private static readonly Regex Jwt = new Regex(@"(?<![A-Za-z0-9])eyJ[A-Za-z0-9_\-]{6,}\.eyJ[A-Za-z0-9_\-]{6,}\.[A-Za-z0-9_\-]{10,}", RegexOptions.Compiled);
        // Windows 数据保护加密串
        private static readonly Regex Dpapi = new Regex(@"(?<![A-Za-z0-9])(dpapi):[A-Za-z0-9+/=]{16,}", RegexOptions.Compiled);
        // 网址查询串里的 key=…
        private static readonly Regex UrlKey = new Regex(@"(?<![A-Za-z0-9_])(key=)[A-Za-z0-9_\-]{16,}", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        // key=xxx / "password": "xxx" / 密码：xxx 这类"名字后面跟着值"的；名字前面可以带前缀（OPENAI_API_KEY、dbPassword）
        private static readonly Regex NamedSecret = new Regex(
            @"(?i)((?:api[_\-]?key|apikey|access[_\-]?token|secret|token|access[_\-]?key|passwd|password|pwd|密码|口令|密钥|令牌)[""']?\s*[:=：]\s*[""']?)([^\s""',;，。]{3,}[^\s""',;，。}])",
            RegexOptions.Compiled);
        // URL 里的账号密码：scheme://user:pass@host
        private static readonly Regex UrlCred = new Regex(@"(?i)(?<![A-Za-z0-9])([a-z][a-z0-9+.\-]*://)[^\s/:@]*:[^\s/@]+@", RegexOptions.Compiled);
        // 很长的一串随机字符（>=32 位、中间没有分隔符、字母数字混排）；带下划线/横线的多半是文件名，不动
        private static readonly Regex LongToken = new Regex(@"(?<![A-Za-z0-9_\-])(?=[A-Za-z0-9]*\d)(?=[A-Za-z0-9]*[A-Za-z])[A-Za-z0-9]{32,}(?![A-Za-z0-9_\-])", RegexOptions.Compiled);

        // 版本号也是四段数字：Chrome/122.0.0.0、v1.2.3.4、「版本 1.2.3.4」不算
        internal static readonly Regex Ipv4 = new Regex(@"(?<![\d.])(?<![A-Za-z]/)(?<!(?<![A-Za-z])[vV])(?<!(?:版本号?|[Vv]ersion|[Vv]er\.?)\s?[:：]?\s?)(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})(?!\d|\.\d)", RegexOptions.Compiled);
        private static readonly Regex Ipv6 = new Regex(@"(?<![0-9A-Za-z:.])(?:[0-9A-Fa-f]{0,4}:){2,7}[0-9A-Fa-f]{0,4}(?![0-9A-Za-z:])", RegexOptions.Compiled);
        // 「token：1500」是用了多少，不是令牌：叫 token 的后面跟着五位以内的数、或者带逗号、带「个/k/万」的数
        private static readonly Regex TokenCount = new Regex(@"^(?:\d{1,5}|\d{1,3}(?:,\d{3})+|\d+(?:\.\d+)?(?:k|K|w|W|M|千|万|百万|个|左右)+)$", RegexOptions.Compiled);
        private static readonly Regex TokenName = new Regex(@"(?i)(?<!access[_\-]?)token[""']?\s*[:=：]\s*[""']?$", RegexOptions.Compiled);
        private static readonly Regex Email = new Regex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}", RegexOptions.Compiled);
        private static readonly Regex CnPhone = new Regex(@"(?<!\d)(?:(?:\+|00)?86[\- ]?)?1[3-9]\d(?:\d{8}|([\- ])\d{4}\1\d{4})(?!\d)", RegexOptions.Compiled);
        private static readonly Regex IdCard = new Regex(@"(?<!\d)\d{17}[\dXx](?!\d)", RegexOptions.Compiled);
        private static readonly Regex BankCard = new Regex(@"(?<!\d)(?:\d[ \-]?){15,18}\d(?!\d)", RegexOptions.Compiled);

        private static readonly Regex SecretName = new Regex(@"(?i)(api[_\-]?key|secret|token|access[_\-]?key|passwd|password|pwd|密码|口令|密钥|令牌)$", RegexOptions.Compiled);

        /// <summary>
        /// 工具参数是一段 JSON：拆开逐个字符串脱敏再拼回去。直接拿整段文本替换会把转义的引号一起吃掉，参数就不是合法 JSON 了。
        /// 没有要隐去的就原样返回（一个字节都不变）；本来就不是 JSON 的按普通文本处理。
        /// </summary>
        public static string ScrubJson(string json, PrivacyConfig c)
        {
            if (string.IsNullOrWhiteSpace(json) || c == null) return json;
            JsonNode root;
            try { root = JsonNode.Parse(json); } catch (JsonException) { return Scrub(json, c); }
            bool changed = false;
            // 返回 null = 这个节点不用换；否则是换上去的新值
            JsonNode Walk(JsonNode n, string name)
            {
                if (n is JsonObject o)
                {
                    foreach (var k in o.Select(x => x.Key).ToList()) { var v = Walk(o[k], k); if (v != null) o[k] = v; }
                }
                else if (n is JsonArray a)
                {
                    for (int i = 0; i < a.Count; i++) { var v = Walk(a[i], name); if (v != null) a[i] = v; }
                }
                else if (n != null && n.GetValueKind() == JsonValueKind.String)
                {
                    string s = n.GetValue<string>();
                    string t = c.Secrets && name != null && s.Length >= 4 && SecretName.IsMatch(name) ? "[已隐去]" : Scrub(s, c);
                    if (t != s) { changed = true; return JsonValue.Create(t); }
                }
                return null;
            }
            root = Walk(root, null) ?? root;
            return changed ? root.ToJsonString(JsonOptions.Compact) : json;
        }

        /// <summary>共用的密钥脱敏规则（<see cref="Scrub"/> 和 <see cref="Log.Redact"/> 都走这里）。logStyle=true 时保留前缀并用「…」占位。</summary>
        internal static string ScrubSecrets(string s, bool logStyle)
        {
            if (string.IsNullOrEmpty(s)) return s ?? "";
            s = PemKey.Replace(s, "[已隐去:私钥]");
            s = UrlCred.Replace(s, logStyle ? "$1…@" : "$1[已隐去:账号密码]@");
            s = Bearer.Replace(s, logStyle ? "$1 …" : "$1 [已隐去:令牌]");
            s = Jwt.Replace(s, logStyle ? "eyJ…" : "[已隐去:令牌]");
            s = PrefixedKey.Replace(s, logStyle
                ? m =>
                {
                    for (int i = 1; i < m.Groups.Count; i++)
                        if (m.Groups[i].Success) return m.Groups[i].Value + "…";
                    return "…";
                }
                : _ => "[已隐去:密钥]");
            s = Dpapi.Replace(s, logStyle ? "$1:…" : "[已隐去:密钥]");
            s = UrlKey.Replace(s, logStyle ? "$1…" : "$1[已隐去]");
            s = NamedSecret.Replace(s, m =>
            {
                string val = m.Groups[2].Value;
                if (val == "…" || val.StartsWith("[已隐去")) return m.Value;
                if (TokenName.IsMatch(m.Groups[1].Value) && TokenCount.IsMatch(val)) return m.Value;
                return m.Groups[1].Value + (logStyle ? "…" : "[已隐去]");
            });
            s = LongToken.Replace(s, logStyle ? "…" : "[已隐去:长串]");
            return s;
        }

        public static string Scrub(string s, PrivacyConfig c)
        {
            if (string.IsNullOrEmpty(s) || c == null) return s;
            if (c.Secrets) s = ScrubSecrets(s, logStyle: false);
            if (c.Contacts)
            {
                s = Email.Replace(s, "[已隐去:邮箱]");
                s = IdCard.Replace(s, "[已隐去:证件号]");
                s = BankCard.Replace(s, m => LuhnOk(m.Value) ? "[已隐去:卡号]" : m.Value);
                s = CnPhone.Replace(s, "[已隐去:手机号]");
            }
            if (c.PublicIp)
            {
                s = Ipv4.Replace(s, m => IsPublic(m) ? "[已隐去:IP]" : m.Value);
                s = Ipv6.Replace(s, m => IsPublicV6(m.Value) ? "[已隐去:IP]" : m.Value);
            }
            if (c.Words != null)
                foreach (var w in c.Words)
                {
                    string t = (w ?? "").Trim();
                    if (t.Length >= 2) s = s.Replace(t, "[已隐去]");
                }
            return s;
        }

        internal static bool TryParseIpv4(Match m, out int[] b)
        {
            b = new int[4];
            for (int i = 0; i < 4; i++)
            {
                if (!int.TryParse(m.Groups[i + 1].Value, out b[i]) || b[i] > 255) return false;
            }
            return true;
        }

        private static bool IsPublic(Match m)
        {
            if (!TryParseIpv4(m, out var b)) return false;
            if (b[0] == 10 || b[0] == 127 || b[0] == 0 || b[0] >= 224) return false;
            if (b[0] == 192 && b[1] == 168) return false;
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return false;
            if (b[0] == 169 && b[1] == 254) return false;
            if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return false;   // CGNAT / Tailscale
            if (b[0] == 198 && (b[1] == 18 || b[1] == 19)) return false;  // Clash fake-ip
            return true;
        }

        /// <summary>公网 IPv6：现在分出去的都在 2000::/3。时间（12:30:45）、网卡地址读不成 IPv6，本机、局域网的不在这一段。</summary>
        private static bool IsPublicV6(string s) =>
            System.Net.IPAddress.TryParse(s, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 && (ip.GetAddressBytes()[0] & 0xE0) == 0x20;

        private static bool LuhnOk(string raw)
        {
            var d = raw.Where(char.IsDigit).Select(ch => ch - '0').ToArray();
            if (d.Length < 16 || d.Length > 19) return false;
            int sum = 0; bool dbl = false;
            for (int i = d.Length - 1; i >= 0; i--)
            {
                int x = d[i];
                if (dbl) { x *= 2; if (x > 9) x -= 9; }
                sum += x; dbl = !dbl;
            }
            return sum % 10 == 0;
        }
    }
}
