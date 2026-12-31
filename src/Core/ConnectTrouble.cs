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
        public const string NoModel = "还没有接入模型", OverBudget = "今天的预算已用完", BadKey = "密钥无效", NoMoney = "余额或额度不足",
            TooOften = "请求太频繁", BadModel = "地址或模型不正确", NoNet = "无法连接网络", Silent = "她这次没有回复", Unknown = "打招呼失败";

        /// <summary>这句报错是哪一类、为什么；认不出来是 null（把原话给他看）。</summary>
        public static (string kind, string why)? Explain(string? error)
        {
            string e = Regex.Replace(error ?? "", @"\d+\s*ms", "");   // 「（401 ms）」是耗时，不是错误码
            bool Says(params string[] words) => words.Any(w => e.Contains(w, StringComparison.OrdinalIgnoreCase));
            bool Code(string codes) => Regex.IsMatch(e, @"(?<![\da-zA-Z])(?:" + codes + @")(?![\da-zA-Z])");

            if (Says(StayHome.Turned))
                return (BadModel, "接口跳转到了其他网址，密钥不能随之发送。请检查地址是否有变动，或服务商是否正在维护");
            if (Code("401|403") || Says("unauthorized", "invalid_api_key", "invalid key", "authentication", "密钥", "令牌"))
                return (BadKey, "接口已连接，但密钥没有通过验证。请检查是否复制有误、多了空格，或者已经过期、停用");
            if (Code("402") || Says("balance", "quota", "insufficient", "余额", "额度"))
                return (NoMoney, "接口已连接，但账号的余额或额度不足，请到服务商的控制台查看");
            if (Code("429") || Says("rate limit", "rate_limit", "too many requests", "限流", "频繁"))
                return (TooOften, "接口已连接，但暂时被限流，请稍后再试");
            if (Code("404|400") || Says("model_not_found", "模型"))
                return (BadModel, "接口地址、模型名或参数可能不正确（报错里提到 thinking 或 reasoning 时，请在「对话线路」点一次「连通测试」，重新识别）");
            if (Says("超时", "断网", "连不上", "连接", "不是接口数据", "timeout", "socket", "ssl", "tls", "host") || Code("500|502|503|504|408"))
                return (NoNet, "可能是断网、超时、代理设置有误，或者服务商暂时故障");
            return null;
        }

        /// <summary>新手引导最后一步，招呼没打成：哪一步不通、去哪改。</summary>
        public static (string kind, string where) Greeting(bool modelReady, bool overBudget, string? error, bool silent)
        {
            const string Later = "（以后可以在主面板「设置 → 连接与花费 → 对话线路」里修改）";
            string e = (error ?? "").Trim();
            if (!modelReady || e.Contains("还没填密钥") || e.Contains("没有 API 密钥"))
                return (NoModel, $"当前档案还没有填写密钥。点「去接模型」回到第 2 步，填好密钥并点「保存并使用」{Later}。");
            if (overBudget)
                return (OverBudget, "后台小请求的每日预算已用完，不影响正常聊天。需要调高时，请到主面板「设置 → 连接与花费 → 预算」。");
            if (Explain(e) is var (kind, why))
                return (kind, why + "。" + kind switch
                {
                    BadKey => $"点「去接模型」修改{Later}。",
                    NoMoney => "也可以点「去接模型」换一份档案。",
                    TooOften => "请再点一次「重试打招呼」。",
                    BadModel => $"点「去接模型」核对地址，再点「抓取模型」重新选择{Later}。",
                    _ => "去主面板「设置 → 连接与花费 → 网络代理」检查代理，或点「去接模型」核对地址后点「连通测试」。",
                });
            if (silent) return (Silent, "模型已连通，只是她这次没有回复。可以点「重试打招呼」，或者先进入主面板开始聊天。");
            return (Unknown, "点「去接模型」运行一次「连通测试」排查，或者到主面板「设置 → 连接与花费 → 对话线路」里检查。");
        }
    }
}
