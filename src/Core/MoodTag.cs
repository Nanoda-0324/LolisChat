using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace LolisChat.Core
{
    /// <summary>
    /// 表情 / 动作标签：她在回复开头加一个 [自若] [认真] [闪亮] [害羞] [比心]（说话表情），或者 [打哈欠] [撇头] 这类动作（<see cref="MoodActions"/>），
    /// 显示前去掉，换成 VPet 对应的动画。只认开头那一个；中间出现的不动（那是正文）。
    /// 聊天历史里存的是带标签的原文，所以她看得到自己上一句做了什么。
    /// </summary>
    public static class MoodTag
    {
        public static readonly string[] Moods = { "自若", "认真", "闪亮", "害羞", "比心" };

        /// <summary>开头的标签：表情和动作都认（没对上动画的也认出来去掉，免得原样显示给他看）。</summary>
        private static readonly Regex Head = new Regex(
            @"^\s*[\[［【](" + string.Join("|", Moods.Concat(MoodActions.All.Select(a => a.Tag)).Concat(MoodActions.Merged.Keys).Select(Regex.Escape)) + @")[\]］】]\s*", RegexOptions.Compiled);

        /// <summary>她自己编的标签（「[不服气]人家才不是懒」）：表里没有，配不上动作，但也别原样念给他看。只认开头方括号里一到四个汉字、后面还有话的；【】多半是标题，「[注意]」「[结论]」这种小标题也不动。</summary>
        private static readonly Regex MadeUp = new Regex(@"^\s*[\[［](?!(?:注意|提示|提醒|警告|重要|结论|总结|小结|步骤|第.步|原因|方案|建议|备注|补充|结果|问题|回答|答案|示例|例子|说明|要点|重点|更新|待办|完成|已完成|未完成|图片|链接|文件|代码)[\]］])[\u4e00-\u9fff]{1,4}[\]］]\s*(?=\S)", RegexOptions.Compiled);

        public const string RuleWithHeart = "回复开头可以加一个表情标签：[自若] [认真] [闪亮] [害羞] [比心] 选最贴这句心情的一个（不想加就不加），系统会换成动作，不会显示出来。[比心] 是对他比个心，特别开心、想跟他示好时才用，别常用。";
        public const string RuleNoHeart = "回复开头可以加一个表情标签：[自若] [认真] [闪亮] [害羞] 选最贴这句心情的一个（不想加就不加），系统会换成动作，不会显示出来。";

        /// <summary>比心的动作在不在（「比心心」的说话动作，或者形象自带的「凑凑的爱」）：插件查过 VPet 的动画后设；没查之前当在。</summary>
        public static bool HeartAvailable { get; set; } = true;

        /// <summary>现在这个形象里做得出来的动作（插件查过动画后设；设置里动作关着就是空的，单独关掉的不在里面）。</summary>
        public static IReadOnlyList<string> Actions { get; set; } = Array.Empty<string>();

        /// <summary><see cref="Actions"/> 里只有低落时才做的：平常那一份他关了，低落那份还开着。平时的规矩里不提。</summary>
        public static IReadOnlyCollection<string> OnlyLow { get; set; } = Array.Empty<string>();

        /// <summary>说话时带不带动作（设置「说话时带动作」）：关着就不跟她提动作标签，她自己做的那些照做。</summary>
        public static bool WhileTalking { get; set; } = true;

        /// <summary>有动画的动作，照她现在的心情合不合适（插件设，见 <see cref="MoodActions.Fits"/>；没设时当她没低落）。任意线程会问。</summary>
        public static Func<string, bool> Suits { get; set; } = tag => MoodActions.Fits(tag, low: false, drawn: false);

        /// <summary>这个动作她这会儿做得出来：形象里有，心情也合适。</summary>
        public static bool Can(string tag) => Actions.Contains(tag) && Suits(tag);

        /// <summary>给模型看的标签说明：没有比心动作就不列 [比心]；有做得出来的动作就一并列上，各带一句什么时候用。自言自语、固定格式的用这份。</summary>
        public static string Rule => RuleFor(false);

        /// <summary>对他说话时用的标签说明：开着旁白就多一段怎么写小动作（<see cref="Narration"/>），关着和 <see cref="Rule"/> 一样。</summary>
        public static string TalkRule => RuleFor(Narration.On);

        private static string RuleFor(bool narrate) =>
            (HeartAvailable ? RuleWithHeart : RuleNoHeart) + ActionRule(WhileTalking ? Actions.Where(t => !OnlyLow.Contains(t)) : Array.Empty<string>(), narrate) + (narrate ? Narration.Rule : "");

        /// <summary>动作那段说明；没有动作返回空串。低落专用的不列（低落时实况里会说）。narrate：旁白开着，小动作可以写出来，就不说「别再描写」。</summary>
        public static string ActionRule(IEnumerable<string> actions, bool narrate = false)
        {
            var list = (actions ?? Array.Empty<string>()).Select(MoodActions.Find).Where(a => a is { LowOnly: false }).ToList();
            if (list.Count == 0) return "";
            return "也可以换成一个动作标签（身体真会做出来）：" + string.Join(" ", list.Select(a => $"[{a.Tag}]{a.Meaning}"))
                + "。表情和动作加起来最多一个，写在正文前面；打招呼、答应、撒娇、吐槽、心情变了的时候用动作，挑最贴这句的，换着来；平常的话用表情或者不加" + (narrate ? "。" : "；做了动作就别在正文里再描写一遍。");
        }

        /// <summary>拆出开头的标签：返回（标签，去掉标签后的正文）；没有标签返回（null，原文）。</summary>
        /// <remarks>口气记号（<see cref="ToneTag"/>）只在回他的话时有用；她自己开口、写小报时也冒出来一个的话，在这里顺手去掉，免得念给他听。</remarks>
        public static (string mood, string text) Parse(string reply)
        {
            var (_, mood, text) = ToneTag.Split(reply);
            return (mood, text);
        }

        /// <summary>只拆表情标签。</summary>
        internal static (string mood, string text) Cut(string reply)
        {
            if (string.IsNullOrEmpty(reply)) return (null, reply);
            var m = Head.Match(reply);
            if (m.Success) return (MoodActions.Now(m.Groups[1].Value), reply.Substring(m.Length));
            m = MadeUp.Match(reply);
            if (!m.Success) return (null, reply);
            string rest = reply.Substring(m.Length);
            m = Head.Match(rest);   // 「[不服气][害羞]……」：编的后面跟着一个真的
            return m.Success ? (MoodActions.Now(m.Groups[1].Value), rest.Substring(m.Length)) : (null, rest);
        }

        /// <summary>是动作（不是说话表情）。</summary>
        public static bool IsAction(string mood) => !string.IsNullOrEmpty(mood) && MoodActions.IsAction(mood);

        /// <summary>标签 → VPet 说话动画名里的关键片段（运行时在实际动画名里找包含它的）。</summary>
        public static string GraphHint(string mood) => mood switch
        {
            "自若" => "self",
            "认真" => "serious",
            "闪亮" => "shining",
            "害羞" => "shy",
            "比心" => "takecover",   // 创意工坊「原版动画扩展-比心心」的说话动作；没装就用形象自带的「凑凑的爱」（like520）
            _ => null,
        };
    }
}
