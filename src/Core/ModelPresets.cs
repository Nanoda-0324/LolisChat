using System;
using System.Collections.Generic;
using System.Linq;

namespace LolisChat.Core
{
    /// <summary>
    /// 常见服务商的预设：设置「连接与花费 · 对话线路」新建档案时挑一个，接口地址、思考参数的写法、币种先填好，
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
            /// <summary>选了以后状态栏那一句。</summary>
            public string Tip { get; init; } = "";
            public Cost Cost { get; init; }
            /// <summary>要不要钱，一句话。不写数字：额度、价格各家随时改。</summary>
            public string CostNote { get; init; } = "";
            /// <summary>官网上拿密钥的那一页（本机跑的是下载页）。他点了按钮才用浏览器开，不拼参数。</summary>
            public string KeyUrl { get; init; } = "";

            /// <summary>下拉里跟在名字后面的短标。</summary>
            public string CostTag => Cost switch { Cost.Free => "有免费模型", Cost.Trial => "新用户有试用额度", Cost.Local => "在自己电脑上跑", _ => "先充值" };
            /// <summary>要不要钱那句话。说「已经填好免费的那个」的，只在模型真的是那个时才这么说。</summary>
            public string NoteFor(string model) => Cost != Cost.Free || Model.Length == 0 || string.Equals((model ?? "").Trim(), Model, StringComparison.OrdinalIgnoreCase)
                ? CostNote : $"免费的是 {Model}；换成别的模型多半要收费，以它的价格页为准";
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

        /// <summary>选了一个服务商预设后的结果：Profile 是要填进表单（或新建）的内容，CreateNew 为 true 表示应新建一份而不是覆盖当前已有密钥的档案。</summary>
        public sealed record PresetApplyResult(ModelProfile Profile, bool CreateNew);

        /// <summary>
        /// 选了预设之后决定是直接填进当前表单还是新建一份（纯函数）：
        /// 当前档案已经有密钥时不覆盖它（避免把旧密钥发到新地址或弄丢旧档案），而是新建一份；
        /// 当前档案没密钥时直接填地址、模型、参数、价格（名称若为默认名或预设名则换成不重名的预设名）。
        /// </summary>
        public static PresetApplyResult ApplyPreset(Preset preset, ModelProfile current, IEnumerable<string> existingNames)
        {
            if (preset == null) return null;
            bool createNew = current != null && !string.IsNullOrWhiteSpace(current.ApiKey);
            var taken = new HashSet<string>((existingNames ?? Enumerable.Empty<string>()).Where(n => !string.IsNullOrWhiteSpace(n)));
            if (!createNew && current != null && !string.IsNullOrWhiteSpace(current.Name)) taken.Remove(current.Name);
            string name = !createNew && current != null && !string.IsNullOrWhiteSpace(current.Name) && !IsDefaultOrPresetName(current.Name)
                ? current.Name
                : FreeName(preset.Name, taken);
            return new PresetApplyResult(preset.ToProfile(name), createNew);
        }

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
        /// 两样都没动、或者他已经用这一对点过「抓取模型」「连通测试」、或者是刚选的预设配刚填的密钥，才行。别的先问他一声。
        /// </summary>
        /// <param name="confirmed">他亲手发过一次的那一对（<see cref="PairOf"/>）；没有是 null。</param>
        /// <param name="saved">档案里存着的那一对。</param>
        public static bool MayKeepQuietly(string address, string key, bool typedKey, Preset picked, string saved, string confirmed)
        {
            string pair = PairOf(address, key);
            return pair == saved || pair == confirmed || (typedKey && picked != null && HostMatchesPreset(picked, address));
        }

        /// <summary>刚选的预设还算不算数：地址改到别家去了就作废，再改回来也不恢复——那时框里的密钥可能已经是别家的了。</summary>
        public static Preset StillPicked(Preset picked, string address) => picked != null && HostMatchesPreset(picked, address) ? picked : null;

        /// <summary>地址和密钥是一对：密钥发给谁，两样一起才说得清。</summary>
        public static string PairOf(string address, string key) => (address ?? "").Trim().TrimEnd('/') + "\n" + (key ?? "").Trim();

        private static string OriginOf(string url) =>
            Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out var u) && (u.Scheme == "https" || u.Scheme == "http")
                ? $"{u.Scheme}://{u.Authority}".ToLowerInvariant()
                : "";

        private static bool IsDefaultOrPresetName(string name) =>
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
                KeyUrl = "https://bigmodel.cn/usercenter/proj-mgmt/apikeys", CostNote = "模型名已经填好免费的那个（GLM-4.7-Flash），注册后拿一把密钥就能聊；换成别的模型要收费",
                Tip = "填密钥就能用，模型填的是免费的 glm-4.7-flash" },
            new Preset { Name = "DeepSeek 官方", BaseUrl = "https://api.deepseek.com", ThinkingParam = true, EffortStyle = "deepseek", Currency = "USD",
                KeyUrl = "https://platform.deepseek.com/api_keys", CostNote = "要先充值再用。LolisChat 主要照着它调的，价格也填好了，花了多少能看见",
                Tip = "填密钥就能用；价格已经按牌价填好" },
            new Preset { Name = "硅基流动", BaseUrl = "https://api.siliconflow.cn/v1", Cost = Cost.Free,
                KeyUrl = "https://cloud.siliconflow.cn/account/ak", CostNote = "有几个小模型免费，要先实名；哪几个免费看它的价格页，别的要收费",
                Tip = "填密钥后点「抓取模型」挑一个；价格没预填" },
            new Preset { Name = "阿里云百炼", BaseUrl = "https://dashscope.aliyuncs.com/compatible-mode/v1", Model = "qwen-plus", Cost = Cost.Trial,
                KeyUrl = "https://bailian.console.aliyun.com/", CostNote = "新用户有一份会过期的试用额度，用完自动按量收费。不想被扣钱，先在它的控制台打开「免费额度用完即停」",
                Tip = "填密钥就能用（通义千问）；价格没预填" },
            new Preset { Name = "Kimi", BaseUrl = "https://api.moonshot.cn/v1", KeyUrl = "https://platform.kimi.com/console/api-keys", CostNote = "要先充值再用",
                Tip = "填密钥后点「抓取模型」挑一个；价格没预填" },
            new Preset { Name = "OpenAI", BaseUrl = "https://api.openai.com/v1", EffortStyle = "openai", Currency = "USD",
                KeyUrl = "https://platform.openai.com/api-keys", CostNote = "要先充值再用（ChatGPT 的会员不算），国内多半要设代理",
                Tip = "填密钥后点「抓取模型」挑一个；国内多半要在「网络代理」里设代理" },
            new Preset { Name = "OpenRouter", BaseUrl = "https://openrouter.ai/api/v1", EffortStyle = "openai", Currency = "USD", Cost = Cost.Free,
                KeyUrl = "https://openrouter.ai/settings/keys", CostNote = "名字后面带 :free 的模型免费，一天能用的次数有限；别的要收费。国内多半要设代理",
                Tip = "填密钥后点「抓取模型」挑一个；国内多半要设代理" },
            new Preset { Name = "本地 Ollama", BaseUrl = "http://localhost:11434/v1", PlaceholderKey = "ollama", Cost = Cost.Local,
                KeyUrl = "https://ollama.com/download", CostNote = "不花钱、也不用密钥，但要显卡带得动；第一次用建议先选别家",
                Tip = "先在本机装好 Ollama 并拉一个模型，再点「抓取模型」；密钥填的是占位的，不用改" },
            new Preset { Name = "本地 LM Studio", BaseUrl = "http://localhost:1234/v1", PlaceholderKey = "lm-studio", Cost = Cost.Local,
                KeyUrl = "https://lmstudio.ai/download", CostNote = "不花钱、也不用密钥，但要显卡带得动；第一次用建议先选别家",
                Tip = "先在 LM Studio 里开启本地服务器，再点「抓取模型」；密钥填的是占位的，不用改" },
        };
    }
}
