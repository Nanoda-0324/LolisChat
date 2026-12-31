using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Kernel;

namespace LolisChat.Core
{
    /// <summary>
    /// 一份模型档案：接口地址、密钥、模型名、价格放在一起。切到哪份，config.json 的 ApiBaseUrl/ApiKey/Model 就换成哪份的；
    /// 账本每条记下当时用的档案名，算钱时按那份档案的价格。
    /// </summary>
    public sealed class ModelProfile
    {
        public string Name { get; set; } = "";
        public string BaseUrl { get; set; } = "";
        private string _apiKey = "";
        private string _lockedKey;

        // 请求和界面只能拿到可用的密钥。换了 Windows 账户时，单独留住无法还原的原文。
        [JsonIgnore]
        public string ApiKey
        {
            get => _apiKey;
            set { _apiKey = value ?? ""; _lockedKey = null; }
        }

        [JsonInclude, JsonPropertyName("apiKey")]
        internal string StoredKey
        {
            get => _lockedKey ?? Secret.Protect(ApiKey);
            set
            {
                ApiKey = Secret.Reveal(value);
                if (ApiKey.Length == 0 && value?.TrimStart().StartsWith(Secret.Mark, StringComparison.Ordinal) == true)
                    _lockedKey = value;
            }
        }

        internal void KeepLockedKey(ModelProfile old)
        {
            if (ApiKey.Length != 0 || old._lockedKey == null) return;
            // 换了地址绝不能把旧密钥一起带过去，哪怕本机此刻解不开。
            if (BaseUrl?.TrimEnd('/') != old.BaseUrl?.TrimEnd('/')) throw new InvalidOperationException("更换地址前请重填密钥");
            _lockedKey = old._lockedKey;
        }
        public string Model { get; set; } = "";
        /// <summary>请求里带 thinking 参数。和下面那项合起来是「思考开关怎么写」，连通测试时认出来的（<see cref="ThinkingSwitch"/>），界面上不摆，想自己定就改 models.json。</summary>
        public bool ThinkingParam { get; set; } = true;
        /// <summary>思考档位的写法：deepseek（reasoning_effort low/high/max）/ openai（low/medium/high，关 = none）/ enable_thinking（只有开和关）/ none（不发）。</summary>
        public string EffortStyle { get; set; } = "openai";
        /// <summary>关不掉思考的模型（连通测试时怎么写都还在想）：叫它别想的请求改发最低一档，上限也多留。</summary>
        public bool AlwaysThinks { get; set; }
        /// <summary>每百万 token 的价格：缓存命中输入 / 未命中输入 / 输出。全 0 = 不算钱。</summary>
        public double PriceHit { get; set; }
        public double PriceMiss { get; set; }
        public double PriceOut { get; set; }
        /// <summary>价格的币种：USD 或 CNY。</summary>
        public string Currency { get; set; } = "CNY";
        /// <summary>闲时（非峰时：工作日 9–12、14–18 以外、周末、节假日）乘的折扣；1 = 不打折。</summary>
        public double OffPeakFactor { get; set; } = 1;

        /// <summary>存着密钥（换过电脑、这会儿解不开的也算）。</summary>
        [JsonIgnore] public bool HasKey => !string.IsNullOrEmpty(ApiKey) || _lockedKey != null;
        [JsonIgnore] public bool HasPrice => PriceHit > 0 || PriceMiss > 0 || PriceOut > 0;
        [JsonIgnore] public string ChatEndpoint => (BaseUrl ?? "").TrimEnd('/') + "/chat/completions";

        public ModelProfile Clone() => (ModelProfile)MemberwiseClone();

        internal bool SameAs(ModelProfile p) => p != null && Name == p.Name && BaseUrl == p.BaseUrl &&
            ApiKey == p.ApiKey && _lockedKey == p._lockedKey && Model == p.Model && ThinkingParam == p.ThinkingParam &&
            EffortStyle == p.EffortStyle && AlwaysThinks == p.AlwaysThinks && PriceHit == p.PriceHit && PriceMiss == p.PriceMiss && PriceOut == p.PriceOut &&
            Currency == p.Currency && OffPeakFactor == p.OffPeakFactor;

        /// <summary>价格的一行说明，如「命中 0.006 / 未命中 0.30 / 输出 1.20 USD 每百万，闲时 ×0.5」。</summary>
        public string PriceText() => !HasPrice ? "没有设置价格（不计入花费）"
            : Num.Format($"命中 {PriceHit:0.###} / 未命中 {PriceMiss:0.###} / 输出 {PriceOut:0.###} {Currency} 每百万 token")
                + (OffPeakFactor < 1 ? Num.Format($"，闲时 ×{OffPeakFactor:0.##}") : "");
    }

    /// <summary>models.json：档案列表 + 当前用哪份。</summary>
    public sealed class ModelProfiles
    {
        public List<ModelProfile> Items { get; set; } = new List<ModelProfile>();
        public string Current { get; set; }

        /// <summary>DeepSeek 官方 flash 的牌价（与原来写死的一样：USD，闲时半价）。</summary>
        public static ModelProfile DeepSeekDefault(string baseUrl, string key, string model) => new ModelProfile
        {
            Name = "DeepSeek 官方", BaseUrl = string.IsNullOrWhiteSpace(baseUrl) ? "https://api.deepseek.com" : baseUrl, ApiKey = key ?? "",
            Model = string.IsNullOrWhiteSpace(model) ? "deepseek-flash" : model, ThinkingParam = true, EffortStyle = "deepseek",
            PriceHit = 0.006, PriceMiss = 0.30, PriceOut = 1.20, Currency = "USD", OffPeakFactor = 0.5,
        };

        /// <summary>
        /// 第一次的档案：config.json 现在用的那个接口一份（是 DeepSeek 官方就带牌价；别家按域名起名、价格留 0 等他填），
        /// 不是 DeepSeek 官方的话再附一份空密钥的「DeepSeek 官方」模板。
        /// </summary>
        public static List<ModelProfile> Seed(LolisConfig cfg)
        {
            string baseUrl = (cfg?.ApiBaseUrl ?? "").Trim();
            string host = PrivacyGuard.HostOf(baseUrl);
            bool official = baseUrl.Length == 0 || host == "api.deepseek.com";
            if (official) return new List<ModelProfile> { DeepSeekDefault(baseUrl, cfg?.ApiKey, cfg?.Model) };
            if (host.Length == 0) host = "当前接口";
            if (host.StartsWith("api.", StringComparison.OrdinalIgnoreCase)) host = host.Substring(4);
            var current = new ModelProfile
            {
                Name = host + " · " + (cfg?.Model ?? ""), BaseUrl = baseUrl.TrimEnd('/'), ApiKey = cfg?.ApiKey ?? "", Model = cfg?.Model ?? "",
                ThinkingParam = cfg?.ThinkingParam ?? true, EffortStyle = "openai", Currency = "CNY", OffPeakFactor = 1,
            };
            var template = DeepSeekDefault("https://api.deepseek.com", "", "deepseek-flash");
            return new List<ModelProfile> { current, template };
        }

        /// <summary>每个路径上次读成功的原文。</summary>
        private static readonly Dictionary<string, string> LastGood = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>每个路径上次说过的「读不出来」：设置页会反复读，同一个毛病只记一次日志。</summary>
        private static readonly Dictionary<string, string> LastTrouble = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 读 models.json；没有就按 config.json 现在的接口建（见 Seed）。
        /// 文件在但读不出来（含 null、空对象 {}、没有有效档案）时绝不重建存盘：坏的另存、试上一版 .bak 都交给 AtomicFile，
        /// 还不成就退回上次读成功的那份或 config.json 里的接口顶着（只读，不写盘）。
        /// </summary>
        public static ModelProfiles Load(string path, LolisConfig seed)
        {
            var r = AtomicFile.ReadChecked(path, text =>
            {
                var good = ParseValid(text);
                lock (LastGood) LastGood[path] = text;
                return good;
            });
            // 坏了、又没有能用的备份：密钥丢不起，不按空的重建，先顶着让他自己看看
            bool canSave = r.State is ReadState.Missing or ReadState.Ok or ReadState.FromBackup;
            ModelProfiles p = r.Value;
            if (p == null && !canSave) p = FromLastGood(path);
            Report(path, r.State switch
            {
                ReadState.FromBackup => "models.json 已损坏，改用上一版备份（.bak）：" + r.Error,
                ReadState.Unavailable => "models.json 暂时无法读取，" + FallbackText(p != null) + "，文件没有改动：" + r.Error,
                ReadState.Damaged => "models.json 已损坏，" + FallbackText(p != null) + "，文件没有改动：" + r.Error,
                _ => null,
            });
            if (p == null)
            {
                p = new ModelProfiles();
                p.Items.AddRange(Seed(seed));
                p.Current = p.Items[0].Name;
                if (canSave) try { p.Save(path); } catch { }
            }
            p._readOnly = !canSave;
            p.Sure = r.State is ReadState.Missing or ReadState.Ok;
            // 实际在用的是 config.json 里那份（切档案先写它）：两边对不上时以它为准，界面不会把没生效的那份标成当前
            p.ResolveCurrent(seed?.Profile);
            return p;
        }

        private static ModelProfiles ParseValid(string text)
        {
            var p = JsonSerializer.Deserialize<ModelProfiles>(text ?? "", JsonOptions.Config)
                ?? throw new JsonException("整份内容是 null");
            p.Items ??= new List<ModelProfile>();
            p.Items.RemoveAll(i => i == null || string.IsNullOrWhiteSpace(i.Name));
            if (p.Items.Count == 0) throw new JsonException("里面没有档案");
            return p;
        }

        private static void Report(string path, string trouble)
        {
            lock (LastTrouble)
            {
                LastTrouble.TryGetValue(path, out var was);
                LastTrouble[path] = trouble;
                if (trouble == null || trouble == was) return;
            }
            Log.Write(trouble);
        }

        private static ModelProfiles FromLastGood(string path)
        {
            string good;
            lock (LastGood) LastGood.TryGetValue(path, out good);
            return good == null ? null : ParseValid(good);
        }

        private static string FallbackText(bool hasGood) => hasGood ? "先使用上次读取到的内容" : "先使用 config.json 里的接口";

        // 临时视图可以继续对话，但不能把过期或不完整的列表写回去。
        private bool _readOnly;

        internal bool IsReadOnly => _readOnly;
        /// <summary>手上这份就是 models.json 里写的；读不到、坏了在用备份或临时那份时是假。</summary>
        internal bool Sure { get; private set; }
        internal const string ReadOnlyHint = "当前显示的是临时模型档案，请确认文件可读并重新打开设置后再修改";

        internal void EnsureWritable()
        {
            if (_readOnly) throw new IOException(ReadOnlyHint);
        }

        /// <summary>
        /// 改一处再存：拿盘上最新的那份改，不拿打开界面时的旧样子整份盖回去（中间可能在别处切过模型、改过名）。
        /// edit 里抛异常就什么都不写。写成功了再更新手上这份。
        /// </summary>
        internal void SaveChange(string path, Action<ModelProfiles> edit)
        {
            EnsureWritable();
            ModelProfiles next;
            lock (AtomicFile.LockOf(path))
            {
                var latest = AtomicFile.ReadChecked(path, ParseValid);
                if (latest.State is not (ReadState.Missing or ReadState.Ok or ReadState.FromBackup)) throw new IOException(ReadOnlyHint);
                next = latest.Value ?? new ModelProfiles { Current = Current, Items = Items.Select(p => p.Clone()).ToList() };
                edit(next);
                next.Save(path);
            }
            Current = next.Current;
            Items = next.Items;
        }

        private void ResolveCurrent(string active)
        {
            if (!string.IsNullOrWhiteSpace(active) && Find(active) != null) Current = active;
            if (Find(Current) == null) Current = Items[0].Name;
        }

        // 在 SaveChange 的锁里比对整份档案。只比地址和密钥会盖掉另一扇窗口刚改的模型或价格。
        private int CheckEntry(ModelProfile before, string active)
        {
            ResolveCurrent(active);
            int i = Items.FindIndex(p => p.Name == before?.Name);
            if (i < 0 || !Items[i].SameAs(before) || Items.FindLastIndex(p => p.Name == before.Name) != i)
                throw new InvalidOperationException("档案已变或重名，请重新打开这一页核对");
            return i;
        }

        /// <summary>返回是否还应同步到当前线路。别处已切走时，不替他切回来。</summary>
        internal bool ReplaceEntry(ModelProfile before, ModelProfile updated, string active, string shownCurrent)
        {
            int i = CheckEntry(before, active);
            if (updated.Name != before.Name && Find(updated.Name) != null)
                throw new InvalidOperationException($"已经有叫「{updated.Name}」的档案了");
            bool current = Current == before.Name;
            // 第一次接通：他只点了保存，原来那份仍然没密钥，就替他用填好的这份。
            bool first = Current == shownCurrent && string.IsNullOrWhiteSpace(CurrentProfile.ApiKey) &&
                !string.IsNullOrWhiteSpace(updated.ApiKey) && !string.IsNullOrWhiteSpace(updated.Model);
            updated.KeepLockedKey(Items[i]);
            Items[i] = updated;
            if (current) Current = updated.Name;
            return current || first;
        }

        internal void RemoveEntry(ModelProfile before, string active)
        {
            int i = CheckEntry(before, active);
            if (Items.Count <= 1) throw new InvalidOperationException("至少要保留一份档案");
            if (Current == before.Name) throw new InvalidOperationException("正在使用的档案不能删除，请先切换到别的档案");
            Items.RemoveAt(i);
        }

        public void Save(string path)
        {
            EnsureWritable();
            AtomicFile.Write(path, JsonSerializer.Serialize(this, JsonOptions.Config), keepBackup: true);
        }

        public ModelProfile Find(string name) => Items.FirstOrDefault(i => i.Name == name);
        [JsonIgnore] public ModelProfile CurrentProfile => Find(Current) ?? Items.FirstOrDefault();

        /// <summary>不重名的新名字（「新档案」「新档案 2」…）。</summary>
        public string FreeName(string baseName)
        {
            string n = baseName;
            for (int i = 2; Find(n) != null; i++) n = baseName + " " + i;
            return n;
        }

        /// <summary>切到这份时要写进 config.json 的键。</summary>
        public static Dictionary<string, object> ConfigPatch(ModelProfile p) => new Dictionary<string, object>
        {
            ["ApiBaseUrl"] = p.BaseUrl ?? "", ["ApiKey"] = p.StoredKey, ["Model"] = p.Model ?? "",
            ["ThinkingParam"] = p.ThinkingParam, ["EffortStyle"] = p.EffortStyle ?? "none", ["AlwaysThinks"] = p.AlwaysThinks, ["Profile"] = p.Name,
        };
    }
}
