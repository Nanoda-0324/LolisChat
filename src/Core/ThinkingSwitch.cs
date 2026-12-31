#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace LolisChat.Core
{
    /// <summary>
    /// 「想不想、想多深」怎么告诉接口。各家写法不一样，写错了有的不理（照样想，慢、多花钱），有的直接报错。
    /// 写法记在档案里（<see cref="ModelProfile.ThinkingParam"/>、<see cref="ModelProfile.EffortStyle"/>），界面上不摆：
    /// 「连通测试」「保存并使用」发那一句时顺手试出来（<see cref="ModelApi.FindSwitchAsync"/>），他不用懂这些。
    /// </summary>
    /// <param name="Param">带 thinking 参数（DeepSeek、智谱、Kimi）。</param>
    /// <param name="Effort">深浅怎么写：deepseek / openai = reasoning_effort；<see cref="Enable"/>；none = 不发。</param>
    public readonly record struct ThinkingSwitch(bool Param, string Effort)
    {
        /// <summary>百炼、硅基流动的写法：enable_thinking 开或关，没有深浅。</summary>
        public const string Enable = "enable_thinking";

        /// <summary>什么都不带。</summary>
        public static readonly ThinkingSwitch Plain = new(false, "none");

        public static ThinkingSwitch Of(ModelProfile p) => new(p.ThinkingParam, p.EffortStyle ?? "none");

        /// <summary>把这个档位填进请求里。</summary>
        public void Write(JsonObject body, string level)
        {
            if (Param) body["thinking"] = new JsonObject { ["type"] = level != "off" ? "enabled" : "disabled" };
            if (Effort == Enable) body["enable_thinking"] = level != "off";
            else if (LolisConfig.EffortValue(Effort, level) is { } effort) body["reasoning_effort"] = effort;
        }

        /// <summary>挨个试的顺序：先试现在记着的，最后是什么都不带。关着思考时发出去一样的，只试一次。</summary>
        public static IReadOnlyList<ThinkingSwitch> ToTry(ThinkingSwitch now)
        {
            static string Off(ThinkingSwitch s) { var b = new JsonObject(); s.Write(b, "off"); return b.ToJsonString(); }
            return new[] { now, new(true, "none"), new(false, "openai"), new(false, Enable), Plain }.GroupBy(Off).Select(g => g.First()).ToList();
        }
    }
}
