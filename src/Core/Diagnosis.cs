using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace LolisChat.Core
{
    /// <summary>
    /// 诊断报告的脱敏：报告是要贴进公开反馈里的，宁可多遮。
    /// 一行日志先过 <see cref="Log.Redact"/>（密钥，共用 <see cref="PrivacyGuard"/> 的规则），
    /// 再遮掉工作台任务名/项目名/目录和命令、全部网址（只留协议占位）、两种斜杠的用户目录、联系方式（复用 <see cref="PrivacyGuard.Scrub"/>）、
    /// 裸 IPv4/IPv6、私有域名、引号书名号里的长句子、一长串数字。
    /// 设置值只写类型能看出问题的部分：开关、数字、选项照写，路径、网址、大段文字只写「是什么」。
    /// </summary>
    public static class Diagnosis
    {
        /// <summary>接口地址是哪一类：认得的官方接口写出名字，别的只说是中转站或自己搭的（地址不写）。</summary>
        public static string EndpointKind(string baseUrl)
        {
            string host = PrivacyGuard.HostOf(baseUrl ?? "");
            if (string.IsNullOrEmpty(host)) return "还没有填写接口地址";
            if (host is "localhost" or "127.0.0.1") return "本机接口";
            return KnownHosts.Any(h => string.Equals(h, host, StringComparison.OrdinalIgnoreCase)) ? "官方接口 " + host : "中转站或自建接口（地址已隐藏）";
        }

        /// <summary>认得的官方接口与搜索域名（仅用于诊断报告「对话线路」行的类别说明，报告日志正文里的网址一律只留协议占位）。</summary>
        public static readonly IReadOnlyList<string> KnownHosts = new List<string>(new PrivacyConfig().TrustedHosts) { "api.tavily.com", "www.bing.com" };

        private static readonly PrivacyConfig ReportContactsConfig = new PrivacyConfig { Secrets = false, Contacts = true, PublicIp = false };
        private static readonly Regex Url = new Regex(
            @"\b(https?|wss?|ftp|socks5h?|file)://(?:\[[0-9A-Fa-f:.%]+\](?::\d{1,5})?[^\s""'<>()\[\],;，。；、！？：（）「」《》【】]*|[^\s""'<>()\[\],;，。；、！？：（）「」《》【】]+)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex UserDir = new Regex(@"(?:[A-Za-z]:[\\/]{1,2}Users[\\/]{1,2}|(?<![A-Za-z0-9])/(?:Users|home)/)[^\\/\s""'*:?<>|,;，。；、！？：（）()「」《》【】\[\]]+", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex PrivateDomain = new Regex(
            @"(?<![A-Za-z0-9.\-])(?:[A-Za-z0-9](?:[A-Za-z0-9\-]*[A-Za-z0-9])?\.)+(?:localhost|local|lan|internal|home\.arpa|intranet|corp|localdomain|ts\.net)(?::\d{1,5})?(?![A-Za-z0-9.\-])",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex Ipv6Candidate = new Regex(
            @"(?<![A-Za-z0-9])(?:\[[0-9A-Fa-f:.]{2,45}(?:%[A-Za-z0-9_\-]+)?\](?::\d{1,5})?|(?=[0-9A-Fa-f]|::)(?:[0-9A-Fa-f]{0,4}:){2,7}[0-9A-Fa-f]{0,4}(?:\.\d{1,3}){0,3}(?:%[A-Za-z0-9_\-]+)?)(?![A-Za-z0-9:])",
            RegexOptions.Compiled);
        private static readonly Regex RunCmdAsk = new Regex(@"(run_command：命中「[^」]*」，问他)。命令：[^\r\n]*", RegexOptions.Compiled);
        private static readonly Regex RunCmdDone = new Regex(@"(run_command：(超时|退出码\s*-?\d+))，[^\r\n]*", RegexOptions.Compiled);
        private static readonly Regex SlashCmd = new Regex(@"(斜杠指令：危险命令没让跑)\s+[^\r\n]*", RegexOptions.Compiled);
        private static readonly Regex SlashRun = new Regex(@"(斜杠指令：[^\r\n]*?(?:跑|执行)命令)\s+[^\r\n]*", RegexOptions.Compiled);
        private static readonly Regex WorkbenchTask = new Regex(@"(工作台：(一轮结束|她从聊天打开了工作台))（[^\r\n]*）", RegexOptions.Compiled);
        private static readonly Regex WorkbenchProject = new Regex(@"(工作台：(项目列表暂时读不到，先不切到|没切到|切到项目|清空))「[^」]*」", RegexOptions.Compiled);
        private static readonly Regex WorkbenchSwitchDir = new Regex(@"(工作台：切到项目「…」)（[^\r\n]*(，记录\s*\d+\s*条)）", RegexOptions.Compiled);
        private static readonly Regex Quoted = new Regex(@"「([^」]{13,})」", RegexOptions.Compiled);
        private static readonly Regex Title = new Regex(@"《([^》]+)》", RegexOptions.Compiled);
        private static readonly Regex LongNumber = new Regex(@"(?<!\d)\d{9,}(?!\d)", RegexOptions.Compiled);

        private static readonly Regex Trouble = new Regex("失败|出错|异常|Exception|超时|挂不上|没挂上|找不到|错误|停用", RegexOptions.Compiled);
        private static readonly Regex ZeroCount = new Regex(@"(出错|失败|错误)\s*0\s*(块|个|条|次|项)|0\s*个(错误|警告)", RegexOptions.Compiled);
        private static readonly Regex QuestComment = new Regex(@"^(?:\[[^\]]*\]\s*)?小委托：(她判定完成|报喜)", RegexOptions.Compiled);
        // 这些操作曾把接口回显或用户输入写进日志。诊断只保留固定的操作名和已知结果。
        private static readonly Regex PrivateAction = new(
            @"^(?:(?:成果(?:就绪)?|画画(?:就绪)?|小书架就绪|放歌识别|熟练度|日程|小计划(?:就绪)?|游记|回顾|来找他|想去干活|快下雨提醒" +
            @"|掉档嘀咕|自言自语调用失败|专心计时|装扮|小游戏|特殊日子|跨年)：|小委托：开口失败|search_web：|小助手：|MCP(?=「)|模型档案：连通测试|斜杠指令(?:失败|就绪)?：" +
            @"|设置页：(?:测试看图接口|试搜|[拉抓]取绘画模型|测试绘画接口|试画一张，一般几十秒)，" +
            @"|设置页：(?=撤销「|[^\r\n]* → )" +
            @"|给她看图：|框屏幕没成：|see_image：|打开项目：|陪写代码：|套路嗅探：|假动作检查（(?:聊天|工作台)）：" +
            @"|工作台：(?:(?=「|没切到「)|(?:新建文件|覆盖文件|修?改文件|执行命令|修?改长期记忆|用外来工具|使用外部工具)要先问他|确认窗口出错)" +
            @"|线路：(?=.*起(?:连不上|无法连接)（)|(?:工作台)?这一轮失败：)", RegexOptions.Compiled);
        private static readonly Regex Stamp = new Regex(@"^\[[^\]]*\]\s*", RegexOptions.Compiled);

        /// <summary>
        /// 只是记事、而且常常整句带着她说的话（或他说的话、活的名字）的日志类别，外加调试命令的回显：诊断报告里整行不要。
        /// 比如她有个活叫「删错误」，她的话里也会有「出错」「失败」这些字，不能因此把她的话当成问题贴出去。类别本身写着失败的（「开口失败」）照样算。
        /// </summary>
        private static readonly HashSet<string> ChatterCategories = new HashSet<string>
        {
            "调试", "开口", "仲裁", "气泡补看", "主动搭话", "嘀咕", "自言自语", "小纸条", "回信", "日记", "梦", "晨间小报",
            "闪回", "记忆", "小惦记", "见识", "发言本", "聊天", "对话", "活动结算", "自理", "write_file", "edit_file",
        };

        /// <summary>状态文件恢复可读是正常消息，其他通知是读写错误。</summary>
        public static string StateMessage(string category, string message) =>
            category + (message.EndsWith("这次读到了", StringComparison.Ordinal) ? "：" : "失败：") + message;

        // 只采集带日志时间戳的首行，正文里的换行不能另算作一条错误。
        public static bool IsProblemEntry(string line) =>
            Regex.IsMatch(line, @"^\[\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\] ") && IsTrouble(line);

        /// <summary>这一行日志算不算「出了问题」、该不该放进诊断报告的「最近的问题」。</summary>
        public static bool IsTrouble(string line)
        {
            if (string.IsNullOrEmpty(line) || !Trouble.IsMatch(line) || ZeroCount.IsMatch(line) || QuestComment.IsMatch(line)) return false;
            string body = Stamp.Replace(line, "");
            int colon = body.IndexOf('：');
            string category = colon > 0 && colon <= 12 ? body.Substring(0, colon) : "";
            return !(ChatterCategories.Contains(category) && !Trouble.IsMatch(category));
        }

        // 接口错误的正文可能包含请求原文。只把阶段和状态码交给日志，界面另取原异常。
        internal static string WorkFailure(Exception error) => "工作台这一轮失败：" + TurnFailure(error);

        internal static string TurnFailure(Exception error)
        {
            for (var ex = error; ex != null; ex = ex.InnerException)
                if (ex is System.Net.Http.HttpRequestException { StatusCode: { } status })
                    return "接口请求 HTTP " + (int)status;
            return error is System.Net.Http.HttpRequestException or OperationCanceledException or TimeoutException
                ? "接口请求" : "任务处理";
        }

        private static string TurnSummary(string detail)
        {
            var code = Regex.Match(detail, @"^(?:System\.Net\.Http\.HttpRequestException: API |接口请求 HTTP )([1-5]\d\d)\b");
            if (code.Success) return "接口请求 HTTP " + code.Groups[1].Value;
            return detail == "接口请求" ? detail : "任务处理";
        }

        /// <summary>一行日志（或别的文字）脱敏。</summary>
        public static string Scrub(string line)
        {
            if (string.IsNullOrEmpty(line)) return line ?? "";
            string stamp = Stamp.Match(line).Value, body = line.Substring(stamp.Length);
            var action = PrivateAction.Match(body);
            if (action.Success)
            {
                string detail = body.Substring(action.Length);
                string result = action.Value switch
                {
                    "MCP" when detail.Contains("启动失败") => " 启动失败",
                    "线路：" => "连接失败",
                    "小助手：" => "操作记录（详情已省略）",
                    "工作台：" when detail.StartsWith("没切到「", StringComparison.Ordinal) => "没切到「…」（详情已省略）",
                    "这一轮失败：" or "工作台这一轮失败：" => TurnSummary(detail),
                    "斜杠指令：" when detail.StartsWith("危险命令没让跑", StringComparison.Ordinal) => "危险命令没让跑（命令已遮）",
                    "斜杠指令：" when detail.Contains("跑命令") || detail.Contains("执行命令") => "执行命令（命令已遮）",
                    _ => Regex.IsMatch(detail, @"^(?:通过|失败(?:：(?:接口请求(?: HTTP [1-5]\d\d)?|任务处理))?)\z") ? detail : "（详情已省略）",
                };
                return stamp + action.Value + result;
            }
            var quest = QuestComment.Match(line);
            if (quest.Success) return quest.Value;
            // 模型报错可能回显请求正文。三类私密记录只导出错误类别，不复制自由文本。
            var failure = Regex.Match(body, @"^(日记|梦|记忆)失败：");
            if (failure.Success)
            {
                string detail = body.Substring(failure.Length);
                var status = Regex.Match(detail, @"(?<!\d)[45]\d{2}(?!\d)");
                string reason = detail.Contains("密钥") ? "密钥配置问题"
                    : detail.Contains("dream.json") ? "dream.json " + (detail.Contains("存不进去") ? "写入失败" : "读取失败")
                    : detail.Contains("memory.json") ? "memory.json 读写失败"
                    : detail.Contains("归档") ? "聊天归档读取失败"
                    : detail.Contains("超时") ? "请求超时"
                    : status.Success ? "HTTP " + status.Value : "处理失败";
                return stamp + failure.Value + reason;
            }
            string s = Log.Redact(line);
            s = RunCmdAsk.Replace(s, "$1（命令已遮）");
            s = RunCmdDone.Replace(s, "$1（命令已遮）");
            s = SlashCmd.Replace(s, "$1（命令已遮）");
            s = SlashRun.Replace(s, "$1（命令已遮）");
            s = WorkbenchTask.Replace(s, "$1（任务已遮）");
            s = WorkbenchProject.Replace(s, "$1「…」");
            s = WorkbenchSwitchDir.Replace(s, "$1（目录已遮$2）");
            s = Url.Replace(s, m => m.Groups[1].Value.ToLowerInvariant() + "://…");
            s = UserDir.Replace(s, "%USERPROFILE%");
            s = PrivacyGuard.Scrub(s, ReportContactsConfig);
            s = Ipv6Candidate.Replace(s, m => IsIpv6(m.Value) ? "（IP）" : m.Value);
            s = PrivacyGuard.Ipv4.Replace(s, m => PrivacyGuard.TryParseIpv4(m, out _) ? "（IP）" : m.Value);
            s = PrivateDomain.Replace(s, "（私有域名）");
            s = Quoted.Replace(s, m => $"「…{m.Groups[1].Value.Length} 字」");
            s = Title.Replace(s, "《…》");
            s = LongNumber.Replace(s, "（一串数字）");
            return s;
        }

        private static bool IsIpv6(string raw)
        {
            if (raw == "::") return false;
            string addr = raw;
            bool bracketed = raw.StartsWith("[");
            if (bracketed)
            {
                int close = raw.IndexOf(']');
                if (close <= 1) return false;
                addr = raw.Substring(1, close - 1);
            }
            int zone = addr.IndexOf('%');
            if (zone > 0) addr = addr.Substring(0, zone);
            if (!bracketed && !addr.Contains("::") && addr.Count(c => c == ':') < 7) return false;
            return IPAddress.TryParse(addr, out var ip) && ip.AddressFamily == AddressFamily.InterNetworkV6;
        }

        /// <summary>
        /// 一个设置值在报告里怎么写：开关、数字、枚举照写；短的选项字（on、平衡、23:00）照写；
        /// 路径、网址、长文字、列表只写是什么（「（路径）」「（3 项）」）。
        /// </summary>
        public static string Describe(object value)
        {
            switch (value)
            {
                case null: return "（空）";
                case bool b: return b ? "开" : "关";
                case string s:
                    s = s.Trim();
                    if (s.Length == 0) return "（空）";
                    if (s.Contains("://")) return "（网址）";
                    if (s.Contains(":\\") || s.StartsWith("\\\\") || s.StartsWith("%") || s.Contains('/') || s.Contains('\\')) return "（路径）";
                    bool identifier = s.Length <= 40 && s.All(c => c < 128 && (char.IsLetterOrDigit(c) || c == '-' || c == '.' || c == '_'));   // 模型名这类
                    if (s.Contains('\n') || (s.Length > 16 && !identifier)) return $"（文字，{s.Length} 字）";
                    return Scrub(s);
                case Enum e: return e.ToString();
                case IFormattable f: return f.ToString(null, CultureInfo.InvariantCulture);
                case IEnumerable list: return $"（{list.Cast<object>().Count()} 项）";
                default: return "（" + value.GetType().Name + "）";
            }
        }
    }
}
