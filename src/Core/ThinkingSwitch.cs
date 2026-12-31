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
    /// <param name="Always">这个模型关不掉思考（<see cref="ModelProfile.AlwaysThinks"/>）：叫它别想时改发最低一档。</param>
    public readonly record struct ThinkingSwitch(bool Param, string Effort, bool Always = false)
    {
        /// <summary>百炼、硅基流动的写法：enable_thinking 开或关，没有深浅。</summary>
        public const string Enable = "enable_thinking";

        /// <summary>什么都不带。</summary>
        public static readonly ThinkingSwitch Plain = new(false, "none");

        public static ThinkingSwitch Of(ModelProfile p) => new(p.ThinkingParam, p.EffortStyle ?? "none", p.AlwaysThinks);
        public static ThinkingSwitch Of(LolisConfig c) => new(c.ThinkingParam, c.EffortStyle, c.AlwaysThinks);

        /// <summary>把这个档位填进请求里。</summary>
        public void Write(JsonObject body, string level)
        {
            bool least = Always && level == "off", on = least || level != "off";
            if (Param) body["thinking"] = new JsonObject { ["type"] = on ? "enabled" : "disabled" };
            if (Effort == Enable) body["enable_thinking"] = on;
            if ((least ? "low" : LolisConfig.EffortValue(Effort, level)) is { } effort) body["reasoning_effort"] = effort;
        }

        /// <summary>挨个试的顺序：先试现在记着的，最后是什么都不带。关着思考时发出去一样的，只试一次。记着「关不掉」的也从真的关掉试起：服务商可能改了。</summary>
        public static IReadOnlyList<ThinkingSwitch> ToTry(ThinkingSwitch now)
        {
            static string Off(ThinkingSwitch s) { var b = new JsonObject(); s.Write(b, "off"); return b.ToJsonString(); }
            return new[] { now with { Always = false }, new(true, "none"), new(false, "openai"), new(false, Enable), Plain }.GroupBy(Off).Select(g => g.First()).ToList();
        }
    }
}
