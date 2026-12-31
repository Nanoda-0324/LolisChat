#nullable enable
using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace LolisChat.Core
{
    /// <summary>
    /// 接不上模型时，把接口报的错翻成人话。「哪一类、为什么」各处共用（<see cref="Explain"/>）；「点哪儿改」跟着地方走：
    /// 引导里有「去接模型」「重试打招呼」这些按钮，设置页里没有，所以各说各的。
    /// </summary>
    public static class ConnectTrouble
    {
        public const string NoModel = "没接模型", OverBudget = "今天预算用完了", BadKey = "密钥不对", NoMoney = "余额或额度不足",
            TooOften = "请求太频繁", BadModel = "地址或模型不对", NoNet = "网络连不上", Silent = "她这次没出声", Unknown = "打招呼失败";

        /// <summary>这句报错是哪一类、为什么；认不出来是 null（把原话给他看）。</summary>
        public static (string kind, string why)? Explain(string? error)
        {
            string e = Regex.Replace(error ?? "", @"\d+\s*ms", "");   // 「（401 ms）」是耗时，不是错误码
            bool Says(params string[] words) => words.Any(w => e.Contains(w, StringComparison.OrdinalIgnoreCase));
            bool Code(string codes) => Regex.IsMatch(e, @"(?<![\da-zA-Z])(?:" + codes + @")(?![\da-zA-Z])");

            if (Says(StayHome.Turned))
                return (BadModel, "接口让转到别的网址去，密钥不能跟着发过去：看看地址是不是换了，或者服务商正在维护");
            if (Code("401|403") || Says("unauthorized", "invalid_api_key", "invalid key", "authentication", "密钥", "令牌"))
                return (BadKey, "接口连上了，但密钥没通过：看看有没有复制错、多了空格，或者已经过期、停用");
            if (Code("402") || Says("balance", "quota", "insufficient", "余额", "额度"))
                return (NoMoney, "接口连上了，但账号里的余额或额度不够，去它的控制台看看");
            if (Code("429") || Says("rate limit", "rate_limit", "too many requests", "限流", "频繁"))
                return (TooOften, "接口连上了，但暂时被限流，等一会儿再试");
            if (Code("404|400") || Says("model_not_found", "模型"))
                return (BadModel, "接口地址、模型名或参数可能不对（报错里提到 thinking 或 reasoning 的话，在「对话线路」点一次「连通测试」，会重新认一遍）");
            if (Says("超时", "断网", "连不上", "连接", "不是接口数据", "timeout", "socket", "ssl", "tls", "host") || Code("500|502|503|504|408"))
                return (NoNet, "可能是断网、超时、代理不对，或者服务商暂时故障");
            return null;
        }

        /// <summary>新手引导最后一步，招呼没打成：哪一步不通、去哪改。</summary>
        public static (string kind, string where) Greeting(bool modelReady, bool overBudget, string? error, bool silent)
        {
            const string Later = "（以后在主面板「设置 → 连接与花费 → 对话线路」里改）";
            string e = (error ?? "").Trim();
            if (!modelReady || e.Contains("还没填密钥") || e.Contains("没有 API 密钥"))
                return (NoModel, $"当前档案还没填密钥。点「去接模型」回到第 2 步，填好密钥并点「保存并使用」{Later}。");
            if (overBudget)
                return (OverBudget, "后台小请求的每日预算已用完，不影响正常聊天；想调高去主面板「设置 → 连接与花费 → 预算」。");
            if (Explain(e) is var (kind, why))
                return (kind, why + "。" + kind switch
                {
                    BadKey => $"点「去接模型」改{Later}。",
                    NoMoney => "也可以点「去接模型」换一份档案。",
                    TooOften => "再点「重试打招呼」就行。",
                    BadModel => $"点「去接模型」核对地址，重新点「抓取模型」挑一个{Later}。",
                    _ => "去主面板「设置 → 连接与花费 → 网络代理」检查代理，或点「去接模型」核对地址后点「连通测试」。",
                });
            if (silent) return (Silent, "模型已经通了，只是这次没说出话。可以点「重试打招呼」，或先进入主面板开始聊天。");
            return (Unknown, "点「去接模型」跑一次「连通测试」排查，或去主面板「设置 → 连接与花费 → 对话线路」里检查。");
        }
    }
}
