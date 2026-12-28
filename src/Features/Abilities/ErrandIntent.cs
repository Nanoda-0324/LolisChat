#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace LolisChat.Features.Abilities
{
    /// <summary>
    /// 从他自己打的一句话里看他是不是在让她办事：打开什么、要不要到点叫他、是不是说不用了。
    /// 宁可认得窄：漏认只是多点一下卡片，认错了会自己开东西。
    /// </summary>
    public static class ErrandIntent
    {
        /// <summary>请她做事时动词前面会有的话。「我刚打开」「怎么打开」「已经打开」都不在里面，所以不算。</summary>
        private const string Lead = @"(?:^|[，,。！!？?；;～~\s]|喵|嘛|吧|啊|呀)(?:那|就|再|先|快|去|来|请|麻烦|劳烦|你|您|帮我|帮忙|帮|给我|替我|顺便|现在|能不能|可不可以|可以|能|一下|\s)*";
        private const string Verb = "(?:打开一下|打开下|打开|点开|弄开|开一下|开下|启动一下|启动下|启动)";
        /// <summary>句子末尾的客气话、语气词。</summary>
        private static readonly Regex Tail = new Regex(@"(?:一下|好不好|行不行|可以吗|好吗|行吗|谢谢你?|多谢|拜托了?|吧|呗|啊|呀|嘛|吗|喔|哦|噢|啦|喵)+$", RegexOptions.Compiled);
        private static readonly Regex Kind = new Regex(@"(?:这个|那个)?\s*(?:程序|软件|应用|文件夹|目录|项目|游戏)$", RegexOptions.Compiled);

        private static readonly Regex Open = new Regex(Lead + Verb + @"\s*(?<what>[^，,。！!？?；;\n]+)", RegexOptions.Compiled);
        private static readonly Regex OpenBa = new Regex(Lead + @"把\s*(?<what>[^，,。！!？?；;\n]+?)\s*" + Verb + @"(?!了|过|的)", RegexOptions.Compiled);
        private static readonly Regex No = new Regex(@"(?:^|[，,。！!？?；;～~\s]|吧|了|要不|要不然)(?:还是|那|就)?(?:算了|不用|不要(?!忘)|不必|别(?!的|人|家|忘|让)|先别|不开|甭)", RegexOptions.Compiled);
        private static readonly Regex Remind = new Regex(@"叫我|喊我|提醒|闹钟|计时|倒计时|定个时|定时|设个.{0,6}(?:钟|时)|告诉我一声|叫一?下我|催我|吱一?声|提个醒|提一?下?我|[吼呼戳]我|拉我起|remind", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        /// <summary>「别叫我」「不用提醒了」；「别忘了提醒我」是要提醒。</summary>
        private static readonly Regex NoRemind = new Regex(@"(?:别(?!忘)|不用|不要(?!忘)|不必|甭|取消)[^，,。！!？?；;]{0,6}(?:叫我|喊我|提醒|闹钟|计时|定时|叫了)", RegexOptions.Compiled);
        private static readonly Regex Undo = new Regex(@"取消|撤(?:掉|了|销)|不用|不要(?!忘)|别(?!忘|的|人|家)|算了|[去拿移清]掉|移除|删(?:掉|了|除)?|停(?:掉|了)?|关(?:掉|了)", RegexOptions.Compiled);

        /// <summary>他屏幕上会有的东西。</summary>
        private const string OnScreen = "屏幕|桌面|画面|界面|窗口|弹窗|报错|错误|截图|红字|网页|图";
        private static readonly Regex Look = new Regex(
            // 「看看这个」「帮我看下」「给你看个好玩的」
            @"[看瞧瞅瞄扫盯](?:看|瞧|瞅|一?下|一?眼)(?!书|电影|剧|番|小说|来|起来)|帮我[看瞧瞅]|给你[看瞧]|你[看瞧](?!起来|来|上去|着办|书)"
            // 「看这个报错」「看得到我的屏幕吗」；「这段代码你看」
            + "|[看瞧瞅瞄](?!来|起来)[^，。！？,!?]{0,6}(?:这|那|" + OnScreen + ")|(?:这|" + OnScreen + ")[^，。！？,!?]{0,8}[看瞧瞅瞄](?!来|起来)"
            // 「这个报错什么意思」「我屏幕上这个窗口怎么关不掉」
            + "|(?:这|我)[^，。！？,!?]{0,6}(?:" + OnScreen + ")[^，。！？,!?]{0,10}(?:什么|啥|怎么|咋|哪|吗|[？?])", RegexOptions.Compiled);
        private static readonly Regex NoLook = new Regex(@"(?:别|不用|(?<!要)不要|不许|不准|不必|没让你|甭)[^，,。！!？?；;]{0,5}[看瞧瞅瞄]|好[看瞧]", RegexOptions.Compiled);
        /// <summary>开头就答应了。单个字的后面要跟语气词、标点或者没有了：「好冷啊」「对了」「要睡了」「行李」都不是。</summary>
        private const string Ends = @"[，,。.!！~～…\s的呀啊嘞啦哒滴吧呗嘛哦噢喔哈哇耶]|$";
        private static readonly Regex Yes = new Regex(@"^\s*(?:[嗯恩昂哦噢啊那]+[，,\s]*)?(?:好{1,4}(?=" + Ends + "|就|记|加|帮|来|行|可以)|[嗯恩昂]+(?=" + Ends + "|对|是|就|好|行|可以|没错|记)"
            + "|行{1,3}(?=" + Ends + "|就|可以|记|加|你)|可以(?!不)|要(?=" + Ends + "|记|加)|对{1,4}(?=" + Ends + "|就|是|没|头|记|加)|是(?=" + Ends + "|它|这|那|他|她|就|第)"
            + "|当然(?!不)|(?:那)?必须|肯定(?=[的要是对啊呀])|没问题|没毛病|准了|妥(?=[妥了]|" + Ends + ")|安排(?=[上吧！!，,\\s]|$)|整(?:吧|呗|起|上|$)|搞(?:吧|呗|起)|弄吧|来(?:吧|嘛|呗)|看(?:吧|呗)|随你|听你的|冲(?=[冲鸭]|" + Ends + ")|(?:ok|okay|yes|yep|sure)(?![a-z]))", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        /// <summary>话里在犹豫、在反问：不算答应。</summary>
        private static readonly Regex Unsure = new Regex(@"[?？]|可能|也许|不确定|不清楚|不知道|不记得|不太|不认识|还是(?!看|记|要|来)|再说|再看|回头|等等|等会|等下|等一下|想想|(?:吗|么|嘛？)\s*$", RegexOptions.Compiled);

        /// <summary>他要打开的东西（每处一个，去掉语气词）；没让打开是空的。</summary>
        public static List<string> OpenTargets(string? line)
        {
            string s = line ?? "";
            return OpenBa.Matches(s).Concat(Open.Matches(s)).Select(m => Clean(m.Groups["what"].Value)).Where(t => t.Length > 0).Distinct().ToList();
        }

        /// <summary>去掉「一下」「好吗」和「这个软件」「项目」这类话；整个名字就叫「项目」时不动它。</summary>
        public static string Clean(string what)
        {
            string t = Tail.Replace(what.Trim(), "").Trim(' ', '「', '」', '“', '”', '"', '《', '》', '『', '』');
            string bare = Kind.Replace(t, "").Trim(' ', '「', '」', '“', '”', '"', '的');
            return bare.Length > 0 ? bare : t;
        }

        /// <summary>他说不用了（「算了」「不用打开了」「先别」）。</summary>
        public static bool SaysNo(string? line) => No.IsMatch(line ?? "");

        private static readonly Regex Back = new Regex(@"(?:[，,。！!？?；;～~\s]|吧|了|要不|要不然)(?:还是|那|就|我)*(?:算了|不用|不要|不必|先别|别|不开|甭)(?:打开|开|弄|麻烦)?它?(?:了|吧|啦|喵|呀|啊|哈|[，,。.！!～~…\s])*$", RegexOptions.Compiled);

        /// <summary>同一句里先让打开、后半句又收回了（「打开记事本，还是算了」）。「打开这个，不用打开那个」不算。</summary>
        public static bool TakesBack(string? line)
        {
            string s = line ?? "";
            int from = OpenBa.Matches(s).Select(m => m.Index + m.Length).Concat(Open.Matches(s).Select(m => m.Groups["what"].Index)).DefaultIfEmpty(-1).Max();
            return from >= 0 && Back.IsMatch(s, from);
        }

        /// <summary>他要她到点叫他。</summary>
        public static bool WantsReminder(string? line) => Remind.IsMatch(line ?? "") && !NoRemind.IsMatch(line ?? "");

        /// <summary>他要她看屏幕上的东西。认宽一点没关系：看哪块由他自己框，不想给看按 Esc 就行。</summary>
        public static bool WantsLook(string? line) => Look.IsMatch(line ?? "") && !NoLook.IsMatch(line ?? "");

        /// <summary>他答应了（「好」「嗯」「可以」）。</summary>
        public static bool SaysYes(string? line) => Yes.IsMatch(line ?? "") && !Unsure.IsMatch(line ?? "") && !SaysNo(line);

        private static readonly Regex Pick = new Regex(@"就是(?=[它他她这那你]|\s*$)|就它|就这|是它|是这个|正是|没错|对的|对头|没毛病|bingo|^\s*(?:是|就|选|要|那就)?第[一二三四五六1-6][个条](?=[，,。.!！~～\s吧呀啊呗]|$)|(?:记|加)(?:吧|下|上|住|进|到)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Wrong = new Regex(@"不是|不对|错了|错啦|搞错|弄错|认错(?<!没认错)|别(?:记|加)|不(?:记|加)|没(?:有)?让|哪(?:个|里|儿)|什么", RegexOptions.Compiled);

        /// <summary>他说刚才弄错了（「不对」「不是这个」「记错了」）。</summary>
        public static bool SaysWrong(string? line) => Wrong.IsMatch(line ?? "");

        /// <summary>她问「是不是这个网站」，他点头了（「对」「就是它」「记下吧」）。name：那个网站的名字，他说「某某那个」也算。</summary>
        public static bool Agrees(string? line, string? name = null) =>
            (SaysYes(line) || Pick.IsMatch(line ?? "") || name is { Length: > 1 } && Regex.IsMatch(line ?? "", Regex.Escape(name) + @"\s*(?:那个|这个|吧|呀|啦|的)*\s*$", RegexOptions.IgnoreCase)) && !Unsure.IsMatch(line ?? "") && !SaysNo(line) && !Wrong.IsMatch(line ?? "");

        /// <summary>他要取消一个提醒：话里有取消的意思就行，取消哪个由名字和编号对。</summary>
        public static bool WantsUndo(string? line) => Undo.IsMatch(line ?? "");
    }
}
