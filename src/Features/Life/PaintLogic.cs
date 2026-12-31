using System;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using LolisChat.Core;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel;

namespace LolisChat.Features.Life
{
    /// <summary>paint.json：桌宠干「学画画」时真的画一张。</summary>
    [SettingsSection("paint", "她的生活", "学画画", Summary = "学画画会完成画作，随手画画会留下涂鸦。", Order = 2)]
    [SettingCard("绘画接口", Page = "连接与花费", Summary = "她画画用的接口。")]
    public sealed class PaintConfig
    {
        private string _source = PaintSource.None;
        /// <summary>她的画从哪来，见 <see cref="PaintSource"/>。</summary>
        [Setting("她的画", Hint = "仓库是现成的图，不产生费用。模型画会产生费用", Options = "none=不产出|own=预设仓库|api=模型画", Costs = true)]
        public string Source { get => _source; set => _source = PaintSource.Of(value); }
        /// <summary>选了「预设仓库」时用哪个，见 <see cref="PaintStock"/>。</summary>
        [Setting("用哪个仓库", Hint = "按文件名顺序逐张使用，用过的不再用", Options = "all=两边都用|mod=模组自带的|mine=自己的")]
        public string Stock { get; set; } = PaintStock.Both;
        /// <summary>自己的仓库；空 = 工作区\画画\仓库。</summary>
        [Setting("自己的仓库文件夹", Hint = "不填时用工作区\\画画\\仓库，涂鸦在「涂鸦」里", Level = SettingLevel.Tune)]
        public string StockDir { get; set; } = "";
        /// <summary>哪些活算画画（活动显示名包含其中一个就算）。</summary>
        [Setting("算作画画的活动", Hint = "一行一个", Rows = 2, Level = SettingLevel.Tune, Keywords = "算画画的活")]
        public List<string> Works { get; set; } = new List<string> { "学画画" };
        /// <summary>开工时问她一句想画什么（对话模型，不出声、不进聊天），填进提示词的 {idea}。</summary>
        [Setting("先问她想画什么", Hint = "选择「模型画」后才生效", Costs = true, Level = SettingLevel.Tune)]
        public bool AskIdea { get; set; } = true;
        /// <summary>true = 干到时间才画；中途被停就不画。</summary>
        [Setting("活动做完才画", Hint = "关闭后，中途停下也会画", Level = SettingLevel.Tune, Keywords = "干完才画")]
        public bool OnlyWhenFinished { get; set; } = true;
        /// <summary>他在聊天里点名要画时，她真的画（工具 draw_picture）。</summary>
        [Setting("你点名就画", Hint = "需要先选择「模型画」", Costs = true)]
        public bool OnRequest { get; set; } = true;
        /// <summary>今天出过这么多张（学画画、试画都算）就不接他点的了；学画画照常。0 = 不限。</summary>
        [Setting("当天画满多少张后，不再接你点的画", Unit = "张", Hint = "0 表示不限制", Min = 0, Max = 100, Level = SettingLevel.Tune, Keywords = "你点名的画，当天满多少张就不接")]
        public int MaxPerDay { get; set; } = 10;
        [Setting("绘画模型", Card = "绘画接口")]
        public string Model { get; set; } = "gpt-image-2.5-flare";
        [Setting("尺寸", Card = "绘画接口", Level = SettingLevel.Tune, Hint = "比如 1024x1024")]
        public string Size { get; set; } = "1024x1024";
        [Setting("成品质量", Card = "绘画接口", Options = "low=低|medium=中|high=高", Costs = true)]
        public string Quality { get; set; } = "low";
        /// <summary>出图接口的地址，写到域名就行（见 PaintLogic.Endpoint）；空 = 跟着模型档案走（见 PaintLogic.Route）。</summary>
        [Setting("出图地址", Card = "绘画接口", Hint = "不填时，使用对话的接口")]
        public string Endpoint { get; set; } = "";
        /// <summary>地址和密钥都没另配时，拿对话那份档案去画。默认不拿：出图比聊天贵得多，要他自己点头。</summary>
        [Setting("未单独配置时，用对话的接口画画", Card = "绘画接口", Costs = true, Level = SettingLevel.Tune, Hint = "会按服务商的价格产生费用", Keywords = "没另配时，用对话的接口画")]
        public bool FollowChat { get; set; }
        /// <summary>画存哪；空 = 数据目录的 作品\画（见 <see cref="OutputFolders"/>）。</summary>
        [Setting("画作保存位置", Hint = "不填时为数据目录里的 作品\\画", Level = SettingLevel.Tune, Keywords = "画存在哪")]
        public string OutputDir { get; set; } = "";
        [Setting("生成图片最多等多久", Card = "绘画接口", Unit = "秒", Min = 30, Max = 900, Level = SettingLevel.Tune, Keywords = "出图最多等")]
        public int TimeoutSeconds { get; set; } = 240;
        /// <summary>价格：每百万输入 token、每百万输出（图像）token、每张另加的固定价；Currency = USD / CNY。按中转站的实际价格改。</summary>
        [Setting("每百万输入 token", Card = "绘画接口", Hint = "只用来记账", Level = SettingLevel.Tune)]
        public double PriceIn { get; set; } = 5;
        [Setting("每百万输出 token", Card = "绘画接口", Level = SettingLevel.Tune)]
        public double PriceOut { get; set; } = 30;
        [Setting("每张另加", Card = "绘画接口", Level = SettingLevel.Tune)]
        public double PricePerImage { get; set; } = 0;
        [Setting("币种", Card = "绘画接口", Options = "USD=美元|CNY=人民币", Level = SettingLevel.Tune)]
        public string Currency { get; set; } = "USD";
        /// <summary>画完后实况里挂「刚画完」多久（分钟）。</summary>
        [Setting("刚画完的画她记多久", Unit = "分钟", Min = 1, Max = 1440, Level = SettingLevel.Tune)]
        public int AnnounceMinutes { get; set; } = 90;

        /// <summary>参考图文件夹（写风格提示词、临摹用）；空 = 工作区\画画\参考图。</summary>
        [Setting("参考图文件夹", Hint = "不填时为工作区\\画画\\参考图", Level = SettingLevel.Tune)]
        public string ReferenceDir { get; set; } = "";
        /// <summary>学画画每几张临摹一次参考图（0 = 不临摹）。接口不支持参考图时自动退回普通画法，一周内不再试。</summary>
        [Setting("每几张临摹一次", Unit = "张", Hint = "0 表示不临摹", Min = 0, Max = 100, Level = SettingLevel.Tune)]
        public int CopyEvery { get; set; } = 5;
        /// <summary>分三步画（默认关，收工时一次画完）：干到三分之一出草稿、三分之二出涂色，收工在涂色稿上画成成品（后两步要接口支持接着画）。</summary>
        [Setting("分三步画", Level = SettingLevel.Tune, Hint = "会多生成两张过程图，也多产生两张的费用", Costs = true)]
        public bool Stages { get; set; }
        /// <summary>草稿、涂色和涂鸦用的质量（成品用 Quality）。</summary>
        [Setting("草稿、涂色和涂鸦的质量", Card = "绘画接口", Options = "low=低|medium=中|high=高", Level = SettingLevel.Tune, Costs = true)]
        public string StageQuality { get; set; } = "low";
        /// <summary>想画什么时先抽一个题材方向；「*0.4」这样的后缀是权重（默认 1）。一周内画过的不抽，都画过了就挑最久的（见 <see cref="PaintTopics"/>）。</summary>
        [Setting("题材方向", Hint = "一行一个，后面加「*2」会更常抽到", Rows = 6, Level = SettingLevel.Tune)]
        public List<string> Themes { get; set; } = new List<string>(PaintTopics.Defaults);

        /// <summary>有今天的事（干的活、听的歌、天气、完成的委托、节日、心气、读的书）时，七成从里面挑题材。</summary>
        [Setting("先从今天的事里挑", Hint = "今天干的活、听的歌、天气都可能入画", Level = SettingLevel.Tune)]
        public bool FromToday { get; set; } = true;

        public static PaintConfig LoadOrCreate(string path) => ConfigFile.LoadOrCreate<PaintConfig>(path);
    }

    /// <summary>出图往哪发、用哪把密钥（<see cref="PaintLogic.Route"/> 算出来的）。Why 不是空的 = 现在画不了，给人看的原因。</summary>
    public sealed record PaintRoute(string Endpoint, string Models, string Key, string Why);

    public static class PaintLogic
    {
        public const string DefaultPrompt =
@"# 绘画提示词：她做完「学画画」时发给绘画模型。以 # 开头的行不会发送。
# 占位符：{idea} 她自己想画的内容（没有开启「先问她想画什么」，或者她没有想出来时，用固定的一句「随手画了桌上看得见的小东西」）；{name} 她的名字（在 VPet 设置里填写的）；{time} 时刻；{season} 季节。
A small finished painting made by {name}, a cheerful anime girl desktop pet who is still learning to draw.
Subject: {idea}
Feel: {season}, {time}. Warm, a little clumsy but sincere; visible brush or pencil texture, soft colors, simple composition.
No text, no watermark, no signature.";

        /// <summary>随手画画用的提示词：几笔就画完的样子，和学画画的成品一眼分得开。不跟着熟练度变。</summary>
        public const string DoodlePrompt =
@"A quick doodle by {name}, a cheerful anime girl desktop pet, scribbled in a few minutes just for fun.
Subject: {idea}
Loose pencil or crayon lines on a plain white page. One small subject, two or three colors at most, no background, lots of empty space. Playful and simple, not a finished painting.
No text, no watermark, no signature.";

        /// <summary>出图的「哪一步」里，随手画画那种：一次画完，用过程质量，不分步、不临摹。</summary>
        public const string DoodleStage = "doodle";

        public const string FallbackIdea = "随手画了桌上看得见的小东西";

        /// <summary>这一张要不要临摹：每 CopyEvery 张一次、有参考图、接口上次不支持临摹已经过了一周。count = 已经画过几张。</summary>
        public static bool ShouldCopy(PaintConfig c, int count, int refCount, DateTime editsFailedAt, DateTime now) =>
            c.CopyEvery > 0 && refCount > 0 && (count + 1) % c.CopyEvery == 0 && (now - editsFailedAt).TotalDays >= 7;

        /// <summary>临摹用的接口：生成接口末尾的 /images/generations 换成 /images/edits。</summary>
        public static string EditsEndpoint(string generations)
        {
            string e = (generations ?? "").TrimEnd('/');
            return e.EndsWith("/images/generations", StringComparison.OrdinalIgnoreCase) ? e.Substring(0, e.Length - "generations".Length) + "edits" : e + "/../edits";
        }

        public static string StageWord(string stage) => stage switch
        {
            "sketch" => "草稿",
            "color" => "涂色",
            "final" => "成型",
            DoodleStage => Hobbies.Doodle,
            _ => stage,
        };

        /// <summary>分步画的那句要求，放在提示词最前面。input = 这一步有没有带上一张图（草稿带的是临摹的参考图）。</summary>
        public static string StageLine(string stage, bool input) => stage switch
        {
            "sketch" => "[Stage 1 of 3, rough draft: a loose pencil sketch only. Monochrome line drawing on white paper, no color, no shading."
                + (input ? " Follow the composition of the attached reference image." : "") + "]",
            "color" => "[Stage 2 of 3, coloring: add flat base colors to the attached sketch. Keep its lines and composition exactly; only simple soft shading, not finished yet.]",
            "final" => "[Final stage: finish the attached work-in-progress painting. Keep its composition and colors; refine the details, add full shading and lighting.]",
            _ => null,
        };

        /// <summary>分步画的完整提示词：要求那句 + 平常的模板。</summary>
        public static string StagePrompt(string template, string idea, DateTime now, string stage, bool input)
        {
            string body = BuildPrompt(template, idea, now);
            string line = StageLine(stage, input);
            return line == null ? body : line + "\n" + body;
        }

        /// <summary>草稿和涂色在开工后第几分钟出（活的三分之一、三分之二；最少 0.2 分钟、最多 120 分钟）。</summary>
        public static (double sketch, double color) StageTimes(double workMinutes)
        {
            double m = Math.Max(0.6, workMinutes);
            return (Math.Clamp(m / 3, 0.2, 120), Math.Clamp(m * 2 / 3, 0.4, 240));
        }

        /// <summary>草稿、涂色时她冒的那句（不调模型）。</summary>
        public static string StageSay(string stage, Random rng)
        {
            var lines = stage == "sketch"
                ? new[] { "草稿打好啦，先给你瞄一眼～", "线稿出来了，还歪歪扭扭的……", "先勾了个大概，别笑哦" }
                : new[] { "上好颜色了，还差最后一步～", "颜色铺上去啦，再修修就好", "涂完色了，你觉得怎么样？" };
            return lines[rng.Next(lines.Length)];
        }

        /// <summary>临摹时填进 {idea} 的那句。</summary>
        public static string CopyIdea(string idea) =>
            "A study copy of the reference image: keep its composition, colors and technique, but repaint it as " + Who.Name + "'s own version. Subject: " + (idea ?? FallbackIdea);

        public static readonly string[] ImageExts = { ".png", ".jpg", ".jpeg", ".webp", ".bmp" };

        /// <summary>文件夹里的图（不进子文件夹）。不存在返回空。</summary>
        public static List<string> ImageFiles(string dir)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return new List<string>();
                return Directory.GetFiles(dir).Where(f => ImageExts.Contains(Path.GetExtension(f).ToLowerInvariant())).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
            }
            catch { return new List<string>(); }
        }

        /// <summary>往「最近」列表前面加一个，只留 keep 个。</summary>
        public static void PushRecent(List<string> list, string item, int keep)
        {
            if (list == null || string.IsNullOrWhiteSpace(item)) return;
            list.Remove(item);
            list.Insert(0, item);
            if (list.Count > keep) list.RemoveRange(keep, list.Count - keep);
        }

        /// <summary>合并两个「最近」列表：新的在前，按原文去重（和 PushRecent 一致），最多留 keep 个。</summary>
        public static List<string> MergeRecent(IEnumerable<string> newer, IEnumerable<string> older, int keep)
        {
            var res = new List<string>();
            if (keep <= 0) return res;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            void AddAll(IEnumerable<string> items)
            {
                if (items == null) return;
                foreach (var x in items)
                {
                    if (string.IsNullOrWhiteSpace(x) || !seen.Add(x)) continue;
                    res.Add(x);
                    if (res.Count >= keep) return;
                }
            }
            AddAll(newer);
            if (res.Count < keep) AddAll(older);
            return res;
        }

        public static bool IsPaintWork(PaintConfig c, string workName) =>
            c != null && !string.IsNullOrWhiteSpace(workName)
            && (workName == Hobbies.Paint || (c.Works ?? new List<string>()).Any(w => !string.IsNullOrWhiteSpace(w) && workName.Contains(w.Trim())));

        public static string Season(DateTime t) => t.Month switch
        {
            3 or 4 or 5 => "spring",
            6 or 7 or 8 => "summer",
            9 or 10 or 11 => "autumn",
            _ => "winter",
        };

        /// <summary>同一件事的中文，写在给她看的话里（上面那个是给画图模型的）。</summary>
        private static string SeasonWord(DateTime t) => Season(t) switch { "spring" => "春天", "summer" => "夏天", "autumn" => "秋天", _ => "冬天" };

        public static string TimeWord(DateTime t) => t.Hour switch
        {
            < 5 => "late night",
            < 8 => "early morning",
            < 11 => "morning",
            < 14 => "noon",
            < 17 => "afternoon",
            < 19 => "evening",
            _ => "night",
        };

        /// <summary>模板 → 发给绘画模型的提示词：去掉 # 注释行、填占位符。</summary>
        public static string BuildPrompt(string template, string idea, DateTime now)
        {
            if (string.IsNullOrWhiteSpace(template)) template = DefaultPrompt;
            var lines = template.Replace("\r", "").Split('\n').Where(l => !l.TrimStart().StartsWith("#"));
            string body = string.Join("\n", lines).Trim();
            if (body.Length == 0) body = string.Join("\n", DefaultPrompt.Split('\n').Where(l => !l.TrimStart().StartsWith("#"))).Trim();
            string i = string.IsNullOrWhiteSpace(idea) ? FallbackIdea : idea.Trim();
            return body.Replace("{idea}", i).Replace("{name}", Who.Name).Replace("{time}", TimeWord(now)).Replace("{season}", Season(now));
        }

        /// <summary>已知不支持 OpenAI 兼容出图接口（/images/generations）的官方域名；中转站不在此表，不受影响。</summary>
        public static readonly string[] NoImageHosts = { "api.deepseek.com" };

        /// <summary>这个地址对应的域名是否已知不支持出图。</summary>
        public static bool IsNoImageHost(string url)
        {
            string u = (url ?? "").Trim();
            if (u.Length == 0) return false;
            if (!u.Contains("://")) u = "https://" + u;
            string host = PrivacyGuard.HostOf(u);
            return host.Length > 0 && NoImageHosts.Any(h => host == h || host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// 出图往哪发、用哪把密钥。地址：单独填的 → 没填就是对话正在用的那家。
        /// 密钥：单独填的（只发给它当初填给的那家，<see cref="OwnKeys"/>）→ 填了地址的，用档案里同一家的 → 没填地址、打开了「用对话的接口画」的，用对话正在用的那份。
        /// 他没指定过的档案不拿来用，哪怕只有它能画：免得不知不觉花了那家的钱、参考图也发了过去。
        /// </summary>
        /// <param name="ownKey">要发给这个地址时能用的绘画密钥；没填过、是给别家的都是空的。</param>
        public static PaintRoute Route(PaintConfig c, LolisConfig chat, IEnumerable<ModelProfile> profiles, Func<string, (string key, string other)> ownKey)
        {
            string endpoint = Endpoint(c, chat.ApiBaseUrl), host = PrivacyGuard.HostPort(endpoint);
            PaintRoute To(string key, string why) => new PaintRoute(endpoint, ModelsBase(c, chat.ApiBaseUrl), key, why);
            bool own = !string.IsNullOrWhiteSpace(c.Endpoint);
            profiles ??= Enumerable.Empty<ModelProfile>();
            if (!own && IsNoImageHost(chat.ApiBaseUrl))
                return To("", $"没有单独填写出图地址，而且当前对话地址（{host}）不支持出图" + (Able(profiles) is ModelProfile p ? $"；想用「{p.Name}」那份档案出图，请把出图地址填成它的地址（{PrivacyGuard.HostOf(p.BaseUrl)}）" : ""));
            var (key, other) = ownKey(endpoint);
            if (!string.IsNullOrWhiteSpace(key)) return To(key.Trim(), null);
            string lent = !own ? (c.FollowChat ? chat.ApiKey : null)
                : profiles.Select(x => (x.BaseUrl, x.ApiKey)).Prepend((chat.ApiBaseUrl, chat.ApiKey)).FirstOrDefault(x => PrivacyGuard.SameHost(endpoint, x.Item1) && !string.IsNullOrWhiteSpace(x.Item2)).Item2;
            if (!string.IsNullOrWhiteSpace(lent)) return To(lent, null);
            return To("", other != null ? $"已保存的绘画密钥是 {other} 的，现在的出图地址是 {host}，请在「绘画接口」里重新填写密钥"
                : own ? "这个接口需要单独填写密钥（模型档案里没有协议、主机和端口都相同的，请在设置 → 连接与花费 → 绘画接口里填写）"
                : c.FollowChat ? "没有密钥（绘画密钥和对话档案里的密钥都没有填写）"
                : "没有单独设置绘画接口（想用对话的接口出图，请开启「绘画接口」里的「未单独配置时，用对话的接口画画」）");
        }

        /// <summary>第一份填好的、不是已知不能画图的档案。</summary>
        private static ModelProfile Able(IEnumerable<ModelProfile> profiles) =>
            profiles?.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x.BaseUrl) && !string.IsNullOrWhiteSpace(x.ApiKey) && !IsNoImageHost(x.BaseUrl));

        /// <summary>
        /// 早先的版本没单独填地址时发给谁：对话那份，它不能画图就换成第一份能画的。现在不这么换了（<see cref="Route"/>），
        /// 只用来认早先单独存的绘画密钥是给谁的。
        /// </summary>
        public static LolisConfig FollowedBefore(LolisConfig chat, IEnumerable<ModelProfile> profiles) =>
            IsNoImageHost(chat.ApiBaseUrl) && Able(profiles) is ModelProfile p ? chat.With(p) : chat;

        /// <summary>出图接口：单独填了就用填的，没填用对话地址。只写到域名、/v1 的补全成 …/v1/images/generations；带别的路径的原样用。</summary>
        public static string Endpoint(PaintConfig c, string chatBaseUrl)
        {
            string own = (c?.Endpoint ?? "").Trim().TrimEnd('/');
            if (own.Length > 0 && !own.Contains("://")) own = "https://" + own;
            string b = own.Length > 0 ? own : (chatBaseUrl ?? "").Trim().TrimEnd('/');
            if (b.EndsWith("/chat/completions")) b = b.Substring(0, b.Length - "/chat/completions".Length);
            if (System.Text.RegularExpressions.Regex.IsMatch(b, @"/v\d+$")) return b + "/images/generations";
            bool full = own.Length > 0 && Uri.TryCreate(b, UriKind.Absolute, out var u) && u.AbsolutePath != "/";
            return full ? b : b + "/v1/images/generations";
        }

        /// <summary>拉模型列表用的根地址：出图地址去掉 /images/generations（ModelApi 再接 /models）。</summary>
        public static string ModelsBase(PaintConfig c, string chatBaseUrl)
        {
            string e = Endpoint(c, chatBaseUrl).TrimEnd('/');
            const string tail = "/images/generations";
            return e.EndsWith(tail, StringComparison.OrdinalIgnoreCase) ? e.Substring(0, e.Length - tail.Length) : e;
        }

        private static readonly string[] ImageHints = { "image", "dall", "flux", "seedream", "imagen", "banana", "midjourney", "mj", "sd3", "stable-diffusion", "kolors", "cogview", "wanx", "recraft", "ideogram" };

        /// <summary>从模型列表里挑出像是画图的；一个都不像就原样返回。</summary>
        public static List<string> ImageModels(IEnumerable<string> ids)
        {
            var all = (ids ?? Enumerable.Empty<string>()).Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
            var hit = all.Where(x => ImageHints.Any(h => x.IndexOf(h, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
            return hit.Count > 0 ? hit : all;
        }

        /// <summary>出图回包里的用量（OpenAI 图像接口：usage.input_tokens / output_tokens）；没有就 0。</summary>
        public static (int input, int output) ParseUsage(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("usage", out var u) || u.ValueKind != JsonValueKind.Object) return (0, 0);
                int I(string a, string b) => u.TryGetProperty(a, out var v) && v.TryGetInt32(out int x) ? x : u.TryGetProperty(b, out var w) && w.TryGetInt32(out int y) ? y : 0;
                return (I("input_tokens", "prompt_tokens"), I("output_tokens", "completion_tokens"));
            }
            catch { return (0, 0); }
        }

        /// <summary>一张图的钱（paint.json 的币种）。</summary>
        public static double Cost(PaintConfig c, int input, int output) =>
            input / 1e6 * Math.Max(0, c.PriceIn) + output / 1e6 * Math.Max(0, c.PriceOut) + Math.Max(0, c.PricePerImage);

        /// <summary>问她想画什么：先给一个题材方向，她在这个方向里想一个具体画面。</summary>
        public static string IdeaSystem(string theme = null, string work = null) =>
            $"你是{Who.Name}，主人电脑上的桌宠，现在开始「{(string.IsNullOrWhiteSpace(work) ? "学画画" : work)}」这件活。"
            + (string.IsNullOrWhiteSpace(theme) ? "这张画什么由你自己定。" : $"这张画的题材方向：{theme}。在这个方向里自己想一个具体的画面。")
            + (work == Hobbies.Paint ? "随手涂几笔就好，画面越简单越好，一两样东西就够。" : "")
            + "只回一句中文，30 字以内，直接写画面本身（画了什么、什么样）。";

        /// <summary>recentChat 只在「聊过的事」题材时给；recentIdeas 是最近画过的，让她别重复。</summary>
        public static string IdeaUser(DateTime now, IEnumerable<string> recentChat, IEnumerable<string> recentIdeas = null)
        {
            var sb = new StringBuilder();
            sb.Append("现在是 ").Append(now.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture)).Append(' ').Append(Txt.WeekDay(now)).Append("，").Append(SeasonWord(now)).Append('。');
            var r = (recentChat ?? Enumerable.Empty<string>()).Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
            if (r.Count > 0)
            {
                sb.Append("\n最近几句：");
                foreach (var x in r) sb.Append('\n').Append(x);
            }
            var ideas = (recentIdeas ?? Enumerable.Empty<string>()).Where(x => !string.IsNullOrWhiteSpace(x)).Take(6).ToList();
            if (ideas.Count > 0) sb.Append("\n最近画过：").Append(string.Join("；", ideas)).Append("。这次画点不一样的。");
            sb.Append("\n这张画什么？");
            return sb.ToString();
        }

        /// <summary>看参考图时问的：只要画风，不要内容。</summary>
        public const string StyleAsk = "This is a reference painting. Describe ONLY its art style in English, 2-4 short sentences: medium and brushwork or line quality, color palette, lighting, composition habits, overall mood. Do not describe what is depicted.";

        /// <summary>把几张参考图的画风描述合成一份提示词模板。</summary>
        public static string StyleWriterUser(IList<string> styles) =>
            "下面是我喜欢的几张参考画的画风描述：\n" + string.Join("\n", styles.Select((x, i) => $"{i + 1}. {x}"))
            + "\n\n请综合它们的共同点，写一份给绘画模型用的英文提示词模板。要求："
            + "\n- 第一行说明这是桌宠 {name}（a cheerful anime girl desktop pet）画的一张画，{name} 原样写（画的时候换成她的名字）；"
            + "\n- 必须保留占位符 {idea}（画什么），可以用 {time}（时刻）和 {season}（季节）；"
            + "\n- 画风部分写具体：媒介和笔触、配色、光线、构图、氛围；"
            + "\n- 最后一行写 No text, no watermark, no signature."
            + "\n只输出模板正文（四到八行），不要解释、不要代码块。";

        /// <summary>写好的模板：去掉代码块围栏；没有 {idea} 的补一行 Subject: {idea}；顶上加两行说明。</summary>
        public static string FinishStyleTemplate(string reply, DateTime now, int refCount)
        {
            string t = (reply ?? "").Replace("\r", "").Trim();
            t = string.Join("\n", t.Split('\n').Where(l => !l.TrimStart().StartsWith("```")));
            if (t.Trim().Length == 0) return null;
            if (!t.Contains("{idea}")) t = t.TrimEnd() + "\nSubject: {idea}";
            return $"# 绘画提示词：{now:MM-dd HH:mm} 看了 {refCount} 张参考图后写的。以 # 开头的行不会发送。\n"
                + "# 占位符：{idea} 她想画的内容；{time} 时刻；{season} 季节。\n" + t.Trim();
        }

        /// <summary>她的回答 → 一句画面；空的、只回省略号的当没想出来。</summary>
        public static string CleanIdea(string reply, int max = 60)
        {
            string s = (reply ?? "").Replace("\r", "").Trim();
            int nl = s.IndexOf('\n');
            if (nl >= 0) s = s.Substring(0, nl).Trim();
            s = s.Trim('"', '“', '”', '「', '」', '\'', ' ');
            if (s.Length == 0 || s.All(ch => ch == '.' || ch == '…' || ch == '。')) return null;
            return s.Length > max ? s.Substring(0, max) : s;
        }

        /// <summary>出图接口的回答 → (base64 图, 图片地址)，二选一；都没有返回 (null, null)。</summary>
        public static (string b64, string url) ParseImage(string json)
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array || data.GetArrayLength() == 0)
                return (null, null);
            var first = data[0];
            string b64 = first.TryGetProperty("b64_json", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() : null;
            string url = first.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
            return (string.IsNullOrEmpty(b64) ? null : b64, string.IsNullOrEmpty(url) ? null : url);
        }

        /// <summary>这个目录里今天出了几张（画_、试画_ 都算）。</summary>
        public static int CountToday(string dir, DateTime now) =>
            Directory.Exists(dir) ? Directory.GetFiles(dir, "*画_" + now.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + "_*.png").Length : 0;

        /// <summary>文件名：画_yyyyMMdd_HHmm.png，同名加 _2、_3（扩展名不同也算同名：旁边那份说明只看主名）。设置页试画的叫「试画_…」。</summary>
        public static string OutputPath(string dir, DateTime now, string prefix = "画_", string extension = ".png")
        {
            string stem = prefix + now.ToString("yyyyMMdd_HHmm", CultureInfo.InvariantCulture), name = stem;
            for (int i = 2; Directory.Exists(dir) && Directory.EnumerateFiles(dir, name + ".*").Any(); i++) name = $"{stem}_{i}";
            return Path.Combine(dir, name + extension);
        }
    }
}
