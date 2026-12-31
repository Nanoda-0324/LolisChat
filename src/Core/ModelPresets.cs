using System;
using System.Collections.Generic;
using System.Linq;

namespace LolisChat.Core
{
    /// <summary>
    /// 常见服务商的预设：设置「连接与花费 · 对话线路」里挑一个，接口地址、思考参数的写法、币种先填好，
    /// 再填密钥、点「抓取模型」挑模型。模型名和价格各家常变，大多不预填：价格留 0（不算钱），要算就自己填。
    /// 本地跑的（Ollama、LM Studio）不认密钥，预填一个占位的，模型客户端没密钥不发请求。
    /// 去哪拿密钥、要不要钱也写在这张表里，给没接过模型的人看；各家随时会变，所以只写有没有，不写送多少，并注明哪天查的（<see cref="Checked"/>）。
    /// </summary>
    public static class ModelPresets
    {
        /// <summary>用它要不要钱。</summary>
        public enum Cost
        {
            /// <summary>先充值再用。</summary>
            Paid,
            /// <summary>有一直免费的模型（别的照样收费）。</summary>
            Free,
            /// <summary>新用户有试用额度，用完收费。</summary>
            Trial,
            /// <summary>在自己电脑上跑。</summary>
            Local,
        }

        /// <summary>下面各家的 <see cref="Preset.KeyUrl"/>、<see cref="Preset.CostNote"/> 是哪天查的。改了哪家就重新查一遍再改日期。</summary>
        public const string Checked = "2026-12-23";

        public sealed class Preset
        {
            public string Name { get; init; } = "";
            public string BaseUrl { get; init; } = "";
            public string Model { get; init; } = "";
            public bool ThinkingParam { get; init; }
            public string EffortStyle { get; init; } = "none";
            public string Currency { get; init; } = "CNY";
            /// <summary>本地服务不认密钥：预填这个占位的。</summary>
            public string PlaceholderKey { get; init; } = "";
            /// <summary>选了以后再教一句：要他自己动手的（自己填、本机跑的）才有。</summary>
            public string Tip { get; init; } = "";
            public Cost Cost { get; init; }
            /// <summary>要不要钱，一句话。不写数字：额度、价格各家随时改。</summary>
            public string CostNote { get; init; } = "";
            /// <summary>官网上拿密钥的那一页（本机跑的是下载页）。他点了按钮才用浏览器开，不拼参数。</summary>
            public string KeyUrl { get; init; } = "";

            /// <summary>替他自动挑一个模型稳不稳妥：有的免费、有的收费的那几家，挑到哪个说不准，让他自己选。</summary>
            public bool MayPickForHim => Cost is Cost.Paid or Cost.Local;

            /// <summary>照预设建一份档案（名字另起，价格 DeepSeek 以外都是 0）。</summary>
            public ModelProfile ToProfile(string name)
            {
                if (BaseUrl == "https://api.deepseek.com") { var d = ModelProfiles.DeepSeekDefault(BaseUrl, "", Model); d.Name = name; return d; }
                return new ModelProfile
                {
                    Name = name, BaseUrl = BaseUrl, Model = Model, ApiKey = PlaceholderKey, ThinkingParam = ThinkingParam,
                    EffortStyle = EffortStyle, Currency = Currency, OffPeakFactor = 1,
                };
            }
        }

        /// <summary>不在下面这张表里的：别家、中转站，地址自己填。只当一份空白的底子，不认地址（<see cref="ByAddress"/> 找不到它），密钥也不会替他自动发。</summary>
        public static readonly Preset Own = new Preset { Name = "新档案", EffortStyle = "openai", Tip = "请填写接口地址和密钥，再点「抓取模型」" };

        /// <summary>
        /// 最近有免费额度可领的一家、免费的是哪个模型（用户亲自试过才写，换一家就连日期、模型一起改）。只给网页，不替他填地址：说不准能领多久。
        /// </summary>
        public static readonly (string Name, string Url, string Date, string Model) FreeNow = ("SCNet", "https://www.scnet.cn/home/subject/maas/index.html", "2026-12-31", "GLM-5.3-Flash");

        /// <summary>
        /// 选了预设以后，当前这份档案该填成什么样（纯函数）：换掉地址、模型、参数、价格，不另建一份。
        /// 原来的密钥不带过来：那是上一家的（<see cref="SameOrigin"/> 管着它只发给原来的地址）。名称是默认名或预设名的跟着换，他自己起的不动。
        /// </summary>
        public static ModelProfile ApplyPreset(Preset preset, ModelProfile current, IEnumerable<string> existingNames)
        {
            string old = current?.Name ?? "";
            if (!string.IsNullOrWhiteSpace(old) && !IsDefaultOrPresetName(old)) return preset.ToProfile(old);
            var taken = new HashSet<string>((existingNames ?? Enumerable.Empty<string>()).Where(n => !string.IsNullOrWhiteSpace(n) && n != old));
            return preset.ToProfile(FreeName(preset.Name, taken));
        }

        /// <summary>两个地址是不是同一处（协议、域名、端口都一样）；有一个不是网址就不算。</summary>
        public static bool SameOrigin(string a, string b) => OriginOf(a).Length > 0 && OriginOf(a) == OriginOf(b);

        /// <summary>自动抓模型时地址是否与所选预设一致（按协议+域名+端口比对，可区分本机 Ollama/LM Studio）；preset 为 null 时不拦。</summary>
        public static bool HostMatchesPreset(Preset preset, string currentBaseUrl)
        {
            if (preset == null) return true;
            string want = OriginOf(preset.BaseUrl), got = OriginOf(currentBaseUrl);
            return want.Length > 0 && string.Equals(want, got, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 这个地址是哪一家；不认识的是 null。只拿来显示、决定要不要替他挑模型：
        /// 密钥能不能发，看的是他亲手选的那个预设（<see cref="MayAutoSend"/>），两件事别混。
        /// </summary>
        public static Preset ByAddress(string baseUrl) => All.FirstOrDefault(p => HostMatchesPreset(p, baseUrl));

        /// <summary>
        /// 能不能自动把密钥发出去抓模型列表（纯函数）。地址还在打字、不完整时不发，打到一半的地址可能是别人的域名。
        /// 存着的密钥只发给存着的那个地址；他刚填的密钥只发给他刚选的那家预设。其余的（自己填的地址、换过的地址、
        /// 刚填的密钥配没动过的旧地址）等他自己点「抓取模型」。
        /// </summary>
        /// <param name="typing">光标还在地址框里。</param>
        /// <param name="typedKey">密钥是他刚在框里填的（不是档案里存着的）。</param>
        /// <param name="picked">刚选的预设；没选过、已经换了档案就是 null。</param>
        /// <param name="savedAddress">这份档案存着的地址。</param>
        public static bool MayAutoSend(string address, bool typing, bool typedKey, Preset picked, string savedAddress)
        {
            string to = OriginOf(address);
            if (typing || to.Length == 0) return false;
            return typedKey ? picked != null && HostMatchesPreset(picked, address) : to == OriginOf(savedAddress);
        }

        /// <summary>
        /// 离开这一页时，改过的地址、密钥能不能不问就存下（存下以后，下一句话、下次打开这一页就会照着发）：
        /// 没有密钥（什么也发不出去）、两样都没动、或者他已经用这一对点过「抓取模型」「连通测试」、或者是刚选的预设配刚填的密钥，才行。别的先问他一声。
        /// </summary>
        /// <param name="confirmed">他亲手发过一次的那一对（<see cref="PairOf"/>）；没有是 null。</param>
        /// <param name="saved">档案里存着的那一对。</param>
        public static bool MayKeepQuietly(string address, string key, bool typedKey, Preset picked, string saved, string confirmed)
        {
            string pair = PairOf(address, key);
            return string.IsNullOrWhiteSpace(key) || pair == saved || pair == confirmed || (typedKey && picked != null && HostMatchesPreset(picked, address));
        }

        /// <summary>刚选的预设还算不算数：地址改到别家去了就作废，再改回来也不恢复——那时框里的密钥可能已经是别家的了。</summary>
        public static Preset StillPicked(Preset picked, string address) => picked != null && HostMatchesPreset(picked, address) ? picked : null;

        /// <summary>地址和密钥是一对：密钥发给谁，两样一起才说得清。</summary>
        public static string PairOf(string address, string key) => (address ?? "").Trim().TrimEnd('/') + "\n" + (key ?? "").Trim();

        /// <summary>协议、域名、端口（账号、路径、参数都不带）；不是网址就是空。</summary>
        internal static string OriginOf(string url) =>
            Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out var u) && (u.Scheme == "https" || u.Scheme == "http")
                ? $"{u.Scheme}://{u.Authority}".ToLowerInvariant()
                : "";

        internal static bool IsDefaultOrPresetName(string name) =>
            name == "新档案" || name.StartsWith("新档案 ", StringComparison.Ordinal)
            || All.Any(p => name == p.Name || name.StartsWith(p.Name + " ", StringComparison.Ordinal));

        private static string FreeName(string baseName, HashSet<string> taken)
        {
            string n = baseName;
            for (int i = 2; taken.Contains(n); i++) n = baseName + " " + i;
            return n;
        }

        /// <summary>下拉里的顺序：能不花钱先试的、作者自己在用的排前面，本机跑的最后。</summary>
        public static readonly IReadOnlyList<Preset> All = new List<Preset>
        {
            new Preset { Name = "智谱", BaseUrl = "https://open.bigmodel.cn/api/paas/v4", Model = "glm-4.7-flash", ThinkingParam = true, Cost = Cost.Free,   // 它默认先想再答；不带这个参数就关不掉，短的一句会被想光字数
                KeyUrl = "https://bigmodel.cn/usercenter/proj-mgmt/apikeys", CostNote = "已预填 glm-4.7-flash，近期可能限流；其他模型按量计费，以官网价格页为准" },
            new Preset { Name = "DeepSeek 官方", BaseUrl = "https://api.deepseek.com", ThinkingParam = true, EffortStyle = "deepseek", Currency = "USD",
                KeyUrl = "https://platform.deepseek.com/api_keys", CostNote = "需先充值。LolisChat 主要按它调试，价格已预填，可查看花费" },
            new Preset { Name = "硅基流动", BaseUrl = "https://api.siliconflow.cn/v1", Cost = Cost.Free,
                KeyUrl = "https://cloud.siliconflow.cn/account/ak", CostNote = "需先实名认证；各模型计费不同，以官网价格页为准" },
            new Preset { Name = "阿里云百炼", BaseUrl = "https://dashscope.aliyuncs.com/compatible-mode/v1", Model = "qwen-plus", Cost = Cost.Trial,
                KeyUrl = "https://bailian.console.aliyun.com/", CostNote = "新用户有限期试用额度，用完后自动按量计费；如需避免扣费，请在控制台开启用完即停" },
            new Preset { Name = "Kimi", BaseUrl = "https://api.moonshot.cn/v1", KeyUrl = "https://platform.kimi.com/console/api-keys", CostNote = "需先充值" },
            new Preset { Name = "OpenAI", BaseUrl = "https://api.openai.com/v1", EffortStyle = "openai", Currency = "USD",
                KeyUrl = "https://platform.openai.com/api-keys", CostNote = "需先充值，ChatGPT 会员不含 API 额度；国内通常需要设置网络代理" },
            new Preset { Name = "OpenRouter", BaseUrl = "https://openrouter.ai/api/v1", EffortStyle = "openai", Currency = "USD", Cost = Cost.Free,
                KeyUrl = "https://openrouter.ai/settings/keys", CostNote = "各模型计费不同，以官网价格页为准；国内通常需要设置网络代理" },
            new Preset { Name = "本地 Ollama", BaseUrl = "http://localhost:11434/v1", PlaceholderKey = "ollama", Cost = Cost.Local,
                KeyUrl = "https://ollama.com/download", CostNote = "在本机运行，无需密钥，对显卡有要求；初次使用建议选择在线服务商",
                Tip = "请先在本机安装 Ollama 并下载模型，再点「抓取模型」；密钥为占位内容，无需修改" },
            new Preset { Name = "本地 LM Studio", BaseUrl = "http://localhost:1234/v1", PlaceholderKey = "lm-studio", Cost = Cost.Local,
                KeyUrl = "https://lmstudio.ai/download", CostNote = "在本机运行，无需密钥，对显卡有要求；初次使用建议选择在线服务商",
                Tip = "请先在 LM Studio 中开启本地服务器，再点「抓取模型」；密钥为占位内容，无需修改" },
        };
    }
}
