using System.Text.RegularExpressions;
using LolisChat.Core;

namespace LolisChat.Features.Abilities
{
    /// <summary>
    /// 「嘴上说做了、其实没调工具」的检测：这一轮一次工具都没调，回复里却写了动作已经发生，
    /// 比如「（把那条命令原样递进去了）」「已经帮你改好了」「弹窗应该在等你」。
    /// 只认操作类动词，情绪/神态类的小括号（（叹气）（学习））不算。
    /// </summary>
    public static class FakeAction
    {
        // 「点了点头」「发出叹息声」「停下手里的笔」是神态，不是点了按钮、发出去了、停掉了活
        private const string Verbs = "递|发出(?!.{0,8}(声|叹|笑))|发过去|执行|运行|跑了|跑起|改了|改好|改完|删了|删掉|写进|写好|保存|存好|打开了|关掉|装好|安装|重启|点了(?!点)|点开|按下|输入了|提交|切换|开始了|停下(?!.{0,4}(笔|手|脚))|停掉|下载|上传|复制|粘贴|移动|新建|创建";
        private static readonly Regex Paren = new Regex(@"[（(]([^）)\n]{2,40})[）)]", RegexOptions.Compiled);
        private static readonly Regex VerbRx = new Regex("(" + Verbs + ")", RegexOptions.Compiled);
        private static readonly Regex Claim = new Regex(@"(已经|这就|已)(帮你|给你|替你)?(把.{0,12})?(" + Verbs + ")|弹窗(应该|已经)?(已经)?在等|弹出来你", RegexOptions.Compiled);

        /// <summary>有嫌疑就返回那一小段原话，否则 null。用了工具的轮一律不查。</summary>
        public static string Detect(string reply, int toolCalls)
        {
            if (toolCalls > 0 || string.IsNullOrWhiteSpace(reply)) return null;
            foreach (Match m in Paren.Matches(reply))
                if (VerbRx.IsMatch(m.Groups[1].Value)) return m.Value;
            var c = Claim.Match(reply);
            return c.Success ? c.Value : null;
        }

        private static readonly Regex Opened = new Regex(@"(?<![没别不]|没有|还没|点.{0,8}|(?:下次|下回|以后).{0,16}|[能会].{0,4}|可以.{0,4})(?:打开|启动|开好)[了啦咯](?!吗|没|之后|以后|的话|就)|(?:已经|这就)[^，。！？]{0,6}(?:打开|启动)(?!不)", RegexOptions.Compiled);

        /// <summary>话里说东西已经打开了（东西其实没打开、还等着他点卡片时用来查）；没说返回 null。</summary>
        public static string ClaimsOpened(string reply)
        {
            var m = Opened.Match(reply ?? "");
            return m.Success ? m.Value : null;
        }

        private static readonly Regex Kept = new Regex(@"(?<!没有?|还没|要不要|[能会想要]|可以)(?:加|记|放|存|收)(?:到|进|在|入|好|下)?[^，。！？\n]{0,8}收藏(?:夹)?(?:里面?|中)?(?:去)?[了啦咯](?!吗|没|之后|以后|的话)|(?<!没有?|还没|[能会想要]|可以)收藏(?:好|起来|下来)?[了啦咯](?!吗|没|之后|以后|的话)", RegexOptions.Compiled);

        /// <summary>话里说已经记进收藏了（其实没记时用来查）；没说返回 null。</summary>
        public static string ClaimsKept(string reply)
        {
            var m = Kept.Match(reply ?? "");
            return m.Success ? m.Value : null;
        }

        public static string Note(string quote) =>
            $"你上一句写了「{quote}」，可那一轮你一个工具都没调，那件事没有真的发生。要做就调工具；做不了就直说，别再用动作描写带过去";
    }
}
