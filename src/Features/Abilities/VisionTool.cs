using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Abilities
{
    /// <summary>
    /// 看图：开关、图最大多少字节放在「能力与安全」；走哪个接口（地址、模型、回复最多多少 token）放在「连接与花费 · 看图接口」，密钥是 vision.key。
    /// 都不填 = 让对话模型自己看（模型得带视觉）；填了就改用填的，见 <see cref="SeeImageTool.Route(LolisConfig, VisionConfig, string, IEnumerable{ModelProfile})"/>。
    /// </summary>
    [SettingsSection("vision", "能力与安全", "看图与联网", Summary = "聊天时让她自己看图、上网，需要先开启「小助手」。", Order = 2)]
    [SettingCard("看图接口", Page = "连接与花费", Order = 2.2, Summary = "不填时，由对话模型直接看图。")]
    public sealed class VisionConfig
    {
        [Setting("看图", Hint = "关闭后她无法看图")]
        public bool Enabled { get; set; } = true;
        /// <summary>单独的看图接口地址；空 = 跟着对话的模型档案走。</summary>
        [Setting("看图地址", Card = "看图接口", Hint = "不填时，使用对话的接口")]
        public string Endpoint { get; set; } = "";
        /// <summary>看图用的模型，空 = 当前对话的模型。没填地址时：填的模型在某份档案里，就走那份档案的地址和密钥。</summary>
        [Setting("看图模型", Card = "看图接口", Hint = "不填时，使用对话的模型")]
        public string Model { get; set; } = "";
        [Setting("图片大小上限", Unit = "字节", Min = 100000, Max = 50000000, Level = SettingLevel.Tune, Hint = "单位是字节，1048576 是 1 MB", Keywords = "图最大")]
        public long MaxBytes { get; set; } = 10L * 1024 * 1024;
        /// <summary>给小了会被 thinking 吃光、正文变空。</summary>
        [Setting("看图回复的长度上限", Card = "看图接口", Unit = "token", Hint = "数值太小时，她可能无法回复", Min = 200, Max = 16000, Level = SettingLevel.Tune, Keywords = "看图回复最多")]
        public int MaxTokens { get; set; } = 2000;

        public static VisionConfig LoadOrCreate(string path) => ConfigFile.LoadOrCreate<VisionConfig>(path, Normalize);

        /// <summary>读进来以后的修正（越界的拉回来、空的补上）。从 settings.json 读也走这一步，所以要能反复调。</summary>
        public static void Normalize(VisionConfig c)
        {
            if (c.MaxBytes <= 0) c.MaxBytes = 10L * 1024 * 1024;
            if (c.MaxTokens <= 0) c.MaxTokens = 2000;
            c.Endpoint = (c.Endpoint ?? "").Trim();
            c.Model = (c.Model ?? "").Trim();
        }

        /// <summary>
        /// 填的地址 → 接口的根（拼 /chat/completions 用）：没写 https:// 补上，写到 /chat/completions 的去掉；
        /// 只写到域名的补 /v1，写了路径（/v1、/api/v3……）的照用。空的返回空。
        /// </summary>
        public static string BaseUrl(string endpoint)
        {
            string b = (endpoint ?? "").Trim().TrimEnd('/');
            if (b.Length == 0) return "";
            if (!b.Contains("://")) b = "https://" + b;
            const string tail = "/chat/completions";
            if (b.EndsWith(tail, StringComparison.OrdinalIgnoreCase)) b = b.Substring(0, b.Length - tail.Length).TrimEnd('/');
            return Uri.TryCreate(b, UriKind.Absolute, out var u) && u.AbsolutePath.Trim('/').Length > 0 ? b : b + "/v1";
        }
    }

    /// <summary>
    /// see_image：读本地图片 → base64 → 单独发一次请求给带视觉的模型 → 把文字描述还给她。
    /// 图片本身不进对话历史（只进这一次旁路请求），历史里只留描述，缓存不受影响。
    /// 走哪条线路看模型名：在某份档案里有它（deepseek-flash → DeepSeek 官方）就用那份的地址和密钥。
    /// </summary>
    public sealed class SeeImageTool : ITool
    {
        private readonly HttpClient _http;
        private readonly Func<LolisConfig> _cfg;
        private readonly Func<VisionConfig> _vision;
        private readonly Func<string> _workDir;

        private readonly UsageLedger _ledger;
        private readonly Func<IEnumerable<ModelProfile>> _profiles;

        private readonly Func<string, string> _ownKey;
        private readonly Func<IEnumerable<string>> _allowed;

        /// <param name="ownKey">「看图接口」单独填的密钥（vision.key），给的是要发去的地址；没填且同协议、主机和端口时用对话那份。</param>
        /// <param name="allowed">允许模型通过工具调用读取的目录列表；null 表示不限制（工作台模式）。直接调 SeeAsync（用户手选截图/参考图）不走此限制。</param>
        public SeeImageTool(HttpClient http, Func<LolisConfig> cfg, Func<VisionConfig> vision, Func<string> workDir, UsageLedger ledger = null, Func<IEnumerable<ModelProfile>> profiles = null, Func<string, string> ownKey = null, Func<IEnumerable<string>> allowed = null)
        { _http = http; _cfg = cfg; _vision = vision; _workDir = workDir; _ledger = ledger; _profiles = profiles; _ownKey = ownKey; _allowed = allowed; }

        /// <summary>
        /// 看图走哪条线路：填了「看图地址」→ 那个地址（密钥用单独填的；没填且与对话线路同协议、主机和端口时才用对话那份，否则留空要求单独填；模型没填用对话的模型）；
        /// 没填地址 → 按模型名找（见下面那个重载）。
        /// </summary>
        public static LolisConfig Route(LolisConfig cur, VisionConfig v, string ownKey, IEnumerable<ModelProfile> profiles)
        {
            string baseUrl = VisionConfig.BaseUrl(v?.Endpoint);
            if (baseUrl.Length == 0) return Route(cur, v?.Model, profiles);
            var c = cur.Copy();
            c.ApiBaseUrl = baseUrl;
            if (!string.IsNullOrWhiteSpace(ownKey)) c.ApiKey = ownKey.Trim();
            else if (!PrivacyGuard.SameHost(baseUrl, cur.ApiBaseUrl)) c.ApiKey = "";
            if (!string.IsNullOrWhiteSpace(v.Model)) c.Model = v.Model.Trim();
            c.Profile = "看图接口";
            return c;
        }

        /// <summary>
        /// 看图走哪条线路：没填模型（或就是当前对话的模型）→ 当前线路；填的模型在某份档案里 → 那份档案；
        /// 都对不上 → 拿这个模型名去问当前接口。
        /// </summary>
        public static LolisConfig Route(LolisConfig cur, string model, IEnumerable<ModelProfile> profiles)
        {
            string m = (model ?? "").Trim();
            if (m.Length == 0 || string.Equals(m, cur.Model, StringComparison.OrdinalIgnoreCase)) return cur;
            foreach (var p in profiles ?? Array.Empty<ModelProfile>())
                if (string.Equals(p.Model, m, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(p.ApiKey) && !string.IsNullOrWhiteSpace(p.BaseUrl)) return cur.With(p);
            return cur.WithModel(m);
        }

        public string Name => "see_image";
        public string Description => "看图。你自己看不到图片，谈图片内容前必须先用它：给本地图片路径（png/jpg/gif/webp/bmp），返回图里的文字和画面描述。";
        public string ParametersSchema =>
@"{""type"":""object"",""properties"":{
""path"":{""type"":""string"",""description"":""图片路径，可相对工作目录""},
""question"":{""type"":""string"",""description"":""想重点看什么，可省""}},""required"":[""path""]}";

        public static string MimeOf(string ext) => (ext ?? "").ToLowerInvariant() switch
        {
            ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".gif" => "image/gif",
            ".webp" => "image/webp", ".bmp" => "image/bmp", _ => null,
        };

        public async Task<string> ExecuteAsync(JsonElement args, CancellationToken ct)
        {
            string full = PathUtil.Resolve(_workDir, ToolRegistry.Str(args, "path") ?? ToolRegistry.Str(args, "file"));
            string denied = PathUtil.CheckAllowed(full, _allowed);
            if (denied != null) return denied;
            string question = ToolRegistry.Str(args, "question");
            var (ok, text) = await SeeAsync(full, string.IsNullOrWhiteSpace(question)
                ? "请用中文描述这张图片：先如实照抄图中可见的文字，再描述画面、界面元素或报错信息。普通照片或插画简要说明画了什么即可。"
                : "请用中文看这张图并回答：" + question.Trim() + "\n图中没有相关信息就直说没有。", ct).ConfigureAwait(false);
            return ok ? $"图片：{Path.GetFileName(full)}（{new FileInfo(full).Length / 1024} KB）\n\n{text}" : text;
        }

        /// <summary>现在看不了图的原因（开关关着、没密钥、中转站不让传图）；看得了返回 null。请他框屏幕之前先问一下，免得白框。</summary>
        public string WhyNot() => Ready(_vision()).why;

        private (LolisConfig cfg, string why) Ready(VisionConfig v)
        {
            if (!v.Enabled) return (null, Who.T("看图功能已关闭（设置 → 能力与安全 → 看图与联网）。"));
            var cur = _cfg();
            string baseUrl = VisionConfig.BaseUrl(v.Endpoint);
            var cfg = Route(cur, v, _ownKey?.Invoke(baseUrl), _profiles?.Invoke());
            if (string.IsNullOrWhiteSpace(cfg.ApiKey))
                return (null, Who.T(baseUrl.Length > 0 && !PrivacyGuard.SameHost(baseUrl, cur.ApiBaseUrl)
                    ? "这个接口需要单独填写密钥（看图地址和对话线路的协议、主机或端口不同，在设置 → 连接与花费 → 看图接口里填写）。"
                    : "没有 API 密钥：需要在设置 → 连接与花费里填写对话线路或看图接口的密钥。"));
            if (DeepSeekClient.Privacy?.BlockImagesFor(cfg.ChatEndpoint) == true)
                return (null, Who.T("隐私防护不允许向这个接口传图。要看图，需要在设置 → 能力与安全 → 隐私防护里关闭「禁止传图」。"));
            return (cfg, null);
        }

        /// <summary>把图和 ask 发给看图模型。ok = 看成了，text 是它说的；没看成时 text 是原因。</summary>
        public async Task<(bool ok, string text)> SeeAsync(string full, string ask, CancellationToken ct)
        {
            var v = _vision();
            if (!v.Enabled) return (false, Who.T("看图功能已关闭（设置 → 能力与安全 → 看图与联网）。"));
            if (Directory.Exists(full)) return (false, "这是文件夹，不是图片：" + full);
            if (!File.Exists(full)) return (false, "找不到文件：" + full);
            string mime = MimeOf(Path.GetExtension(full));
            if (mime == null) return (false, "不支持这个格式，只支持 png/jpg/jpeg/gif/webp/bmp。");
            long len = new FileInfo(full).Length;
            if (len == 0) return (false, "文件是空的：" + full);
            if (len > v.MaxBytes) return (false, $"图片太大（{len / 1048576.0:0.#} MB），上限 {v.MaxBytes / 1048576.0:0.#} MB。");

            var (cfg, why) = Ready(v);
            if (why != null) return (false, why);
            // 只有单独设置的接口不走档案。当前档案和按模型选出的其他档案都要记价。
            var rate = VisionConfig.BaseUrl(v.Endpoint).Length == 0 ? _ledger?.AtSend(cfg) : null;
            if (DeepSeekClient.Privacy is { } guard && guard.ActiveFor(cfg.ChatEndpoint)) ask = PrivacyGuard.Scrub(ask, guard.Config);   // 问的话和聊天一样要遮
            byte[] bytes = await File.ReadAllBytesAsync(full, ct).ConfigureAwait(false);

            var body = new JsonObject
            {
                ["model"] = cfg.Model,
                ["max_tokens"] = v.MaxTokens,
                ["messages"] = new JsonArray(new JsonObject
                {
                    ["role"] = "user",
                    ["content"] = new JsonArray(
                        new JsonObject { ["type"] = "text", ["text"] = ask },
                        new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = "data:" + mime + ";base64," + Convert.ToBase64String(bytes) } }),
                }),
            };
            using var req = new HttpRequestMessage(HttpMethod.Post, cfg.ChatEndpoint) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
            req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + cfg.ApiKey);
            HttpResponseMessage resp = null; string text;
            try
            {
                resp = await ToolRun.SendAsync(_http, req, ct).ConfigureAwait(false);
                text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            }
            // 看图接口自己超时：当成没看成告诉她。往外抛会被当成他按了停，这一轮前面做完的都不记
            catch (Exception ex)
            {
                resp?.Dispose();
                if (ex is OperationCanceledException && !ct.IsCancellationRequested) return (false, "看图失败：接口太久没有回应。");
                throw;
            }
            using var _ = resp;
            if (!resp.IsSuccessStatusCode)
                return (false, $"看图失败：接口 {(int)resp.StatusCode} " + Txt.Brief(ModelApi.ErrorMessage(text), 300));

            var res = DeepSeekClient.ParseResponse(text);
            res.Profile = cfg.Profile;
            res.SentRate = rate;
            res.Model ??= cfg.Model;
            _ledger?.Record(res, "vision");
            string answer = string.IsNullOrWhiteSpace(res.Message.Content) ? res.Message.Reasoning : res.Message.Content;
            if (string.IsNullOrWhiteSpace(answer)) return (false, "模型没有返回内容（可能是「看图回复的长度上限」设得太小，都用在思考上了）。");
            Log.Write($"see_image：{Path.GetFileName(full)}（{bytes.Length / 1024} KB），tokens 入 {res.Usage.Prompt} / 出 {res.Usage.Completion}");
            return (true, answer.Trim());
        }
    }
}
