using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel;

namespace LolisChat.Core
{
    /// <summary>
    /// config.json：对话线路（接口、密钥、模型）和对话参数。缺字段用默认值，文件不存在就按默认值写一份。
    /// 这一节不在 settings.json 里：设置页通过 ConfigFileSource 读写 config.json（键名是属性名原样，大写开头）。
    /// </summary>
    [SettingsSection("config", "连接与花费", "对话线路", Summary = "选择服务商，填写密钥，点「保存并使用」。", Order = 1)]
    [SettingCard("工作台", Page = "能力与安全", Order = 2.5, Summary = "帮你做任务的窗口。")]
    public sealed class LolisConfig
    {
        public string ApiBaseUrl { get; set; } = "https://api.deepseek.com";
        [JsonConverter(typeof(Secret.Json))]
        public string ApiKey { get; set; } = "";
        public string Model { get; set; } = "deepseek-flash";
        /// <summary>当前用的模型档案名（models.json）；账本记它，算钱按它的价格。</summary>
        public string Profile { get; set; } = "";
        /// <summary>备用线路用哪份档案：主线路实在连不上时改走它（见 LineGuard）。"" = 不用；null = 还没定过（启动时有 DeepSeek 官方就默认用它）。</summary>
        public string BackupProfile { get; set; }
        /// <summary>请求里带 thinking 参数（跟着档案走，见 <see cref="ThinkingSwitch"/>）。</summary>
        public bool ThinkingParam { get; set; } = true;
        /// <summary>档位参数的写法（跟着档案走）：deepseek = reasoning_effort low/high/max；openai = low/medium/high（关 = none）；enable_thinking = 只有开和关；none = 不发。</summary>
        public string EffortStyle { get; set; } = "deepseek";
        /// <summary>这个模型关不掉思考（跟着档案走）：「关」发成最低一档，见 <see cref="ThinkRoom"/>。</summary>
        public bool AlwaysThinks { get; set; }
        [Setting("单次最多输出", Unit = "token", Min = 256, Max = 65536, Level = SettingLevel.Lab, Hint = "数值太小时，较长的回复会中途断开")]
        public int MaxTokens { get; set; } = 8192;
        /// <summary>思考档位：off / low / medium / high / max；写错或空着按「关」。</summary>
        [Setting("思考档位", Options = "off=关|low=低|medium=中|high=高|max=最高", Keywords = "thinking 推理 effort",
            Hint = "档位越高，回复越慢，费用越高")]
        public string ThinkingLevel { get; set; } = "off";
        [Setting("一轮最多几步", Min = 1, Max = 200, Level = SettingLevel.Lab, Hint = "她回一句话前，最多使用几次工具", Keywords = "工具 次数")]
        public int MaxSteps { get; set; } = 40;
        /// <summary>工作台的思考档位（写法同 <see cref="ThinkingLevel"/>）。</summary>
        [Setting("思考档位", Card = "工作台", Options = "off=关|low=低|medium=中|high=高|max=最高", Keywords = "thinking 推理 effort", Hint = "档位越高，思考越充分，回复越慢，费用越高")]
        public string WorkThinkingLevel { get; set; } = "off";
        /// <summary>工作台一轮最多调几次工具。</summary>
        [Setting("一轮最多几步", Card = "工作台", Min = 1, Max = 500, Level = SettingLevel.Tune, Hint = "交代一件事，她最多做几步")]
        public int WorkMaxSteps { get; set; } = 80;

        public static readonly string[] Levels = { "off", "low", "medium", "high", "max" };

        /// <summary>这一份实际用的档位。</summary>
        [JsonIgnore]
        public string EffectiveThinkingLevel =>
            Array.IndexOf(Levels, (ThinkingLevel ?? "").Trim().ToLowerInvariant()) >= 0 ? ThinkingLevel.Trim().ToLowerInvariant() : "off";

        /// <summary>工作台用的那份：在聊天配置上换掉思考档位和步数。</summary>
        public LolisConfig ForWork()
        {
            var c = (LolisConfig)MemberwiseClone();
            c.ThinkingLevel = WorkThinkingLevel;
            c.MaxSteps = WorkMaxSteps;
            return c;
        }

        /// <summary>原样复制一份（改了不影响聊天用的那份）。</summary>
        public LolisConfig Copy() => (LolisConfig)MemberwiseClone();

        /// <summary>一份关掉思考的配置（挑活这种小请求用）。</summary>
        public LolisConfig NoThinking()
        {
            var c = (LolisConfig)MemberwiseClone();
            c.ThinkingLevel = "off";
            return c;
        }

        /// <summary>同样的参数，换成另一份档案的接口（备用线路、看图用）。</summary>
        public LolisConfig With(ModelProfile p)
        {
            var c = (LolisConfig)MemberwiseClone();
            c.ApiBaseUrl = p.BaseUrl ?? ""; c.ApiKey = p.ApiKey ?? ""; c.Model = p.Model ?? "";
            c.ThinkingParam = p.ThinkingParam; c.EffortStyle = p.EffortStyle ?? "none"; c.AlwaysThinks = p.AlwaysThinks; c.Profile = p.Name;
            return c;
        }

        /// <summary>同一个接口，换个模型名。</summary>
        public LolisConfig WithModel(string model)
        {
            var c = (LolisConfig)MemberwiseClone();
            c.Model = model;
            return c;
        }

        /// <summary>档位 → reasoning_effort 的值；null = 不发这个参数。</summary>
        public static string EffortValue(string style, string level)
        {
            switch ((style ?? "").Trim().ToLowerInvariant())
            {
                case "deepseek":
                    // DeepSeek：关思考靠 thinking=disabled；档位只有 low / high / max，「中」靠近 high
                    return level switch { "low" => "low", "medium" => "high", "high" => "high", "max" => "max", _ => null };
                case "openai":
                    return level switch { "off" => "none", "low" => "low", "medium" => "medium", "high" => "high", "max" => "high", _ => null };
                default:
                    return null;
            }
        }
        [Setting("请求超时", Unit = "秒", Min = 10, Max = 600, Level = SettingLevel.Lab)]
        public int RequestTimeoutSeconds { get; set; } = 120;

        /// <summary>历史超过这么多字才裁；一次裁到 Budget*KeepRatio，减少裁剪次数（每裁一次缓存失效一次）。</summary>
        [Setting("发给她的旧对话字数上限", Unit = "字", Min = 4000, Max = 400000, Level = SettingLevel.Lab, Hint = "每次回复附带的旧对话上限，字数越多费用越高", Keywords = "历史上限 上下文 裁剪 发给她的聊天最多留")]
        public int HistoryBudgetChars { get; set; } = 40000;
        [Setting("裁剪旧对话时保留的比例", Hint = "超过字数上限时，裁剪到上限的几成", Min = 0.1, Max = 0.95, Level = SettingLevel.Lab, Keywords = "裁掉以后留下多少")]
        public double HistoryKeepRatio { get; set; } = 0.6;
        /// <summary>工具结果写入历史前就截断，之后不再回头改旧消息。</summary>
        [Setting("工具结果字数上限", Unit = "字", Min = 500, Max = 100000, Level = SettingLevel.Lab, Hint = "她查到的内容太长时，最多保留多少字", Keywords = "工具结果最多留")]
        public int ToolResultLimit { get; set; } = 6000;
        /// <summary>
        /// 精简上下文（没缓存的线路用）：发请求时旧消息的实况行缩成时间、以前轮次的工具结果截到 LeanToolChars。
        /// 只改发出去的副本，存的历史和聊天记录不动。有缓存的线路别开：每轮前缀都变，缓存会全失效。
        /// </summary>
        [Setting("精简上下文", Level = SettingLevel.Tune, Keywords = "省钱 缓存",
            Hint = "服务商没有缓存折扣时才需要开启，不确定请保持关闭")]
        public bool LeanContext { get; set; }
        [Setting("精简时，旧工具结果保留多少字", Unit = "字", Min = 0, Max = 5000, Level = SettingLevel.Lab, Hint = "开启「精简上下文」后才生效", Keywords = "精简时旧工具结果留")]
        public int LeanToolChars { get; set; } = 300;
        /// <summary>工具按需挂载（没缓存的线路用）：平时只挂常用的几个，其余按关键词或她调 more_tools 挂上。只管聊天，工作台照旧全挂。</summary>
        [Setting("默认只附带常用工具", Level = SettingLevel.Tune, Keywords = "省钱 缓存 工具按需挂载 常用工具才带上",
            Hint = "服务商没有缓存折扣时才需要开启，不确定请保持关闭")]
        public bool LeanTools { get; set; }

        [Setting("工作目录", Card = "工作台", Hint = "聊天时她只能读这里和自己的作品，工作台没有这个限制。不填时用桌面", Level = SettingLevel.Tune)]
        public string WorkingDirectory { get; set; } = "";

        /// <summary>
        /// 档位写错、空着的规整成「关」（设置页的下拉只认那五档，不规整会显示成没选）。只改内存里这一份，实际用的档位不变。
        /// </summary>
        public static void Normalize(LolisConfig c)
        {
            c.ThinkingLevel = c.EffectiveThinkingLevel;
            c.WorkThinkingLevel = c.ForWork().EffectiveThinkingLevel;
        }

        public static LolisConfig LoadOrCreate(string path)
        {
            if (File.Exists(path))
            {
                // 与设置页共用顶层校验。整份 null 不是空对象，不能悄悄切回默认档案。
                return JsonFile.Read(path).Deserialize<LolisConfig>(JsonOptions.Data)
                    ?? throw new JsonException("config.json 最外层不是对象");
            }
            var fresh = new LolisConfig();
            fresh.Save(path);
            return fresh;
        }

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            AtomicFile.Write(path, JsonSerializer.Serialize(this, JsonOptions.Data));
        }

        [JsonIgnore]
        public string ChatEndpoint => (ApiBaseUrl ?? "").TrimEnd('/') + "/chat/completions";
    }
}
