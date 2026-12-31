#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace LolisChat.Features.Companion
{
    /// <summary>
    /// 他一句话说出口，她不等想好怎么回，当场先有个反应：打招呼就招手，夸她就捂脸，说累了就摸摸头。
    /// 只认短的、意思明摆着的话，认不准就不动（接着去想怎么回）；不问模型，不花钱。
    /// 哪种话做什么都在这张表里，先对上的算数，加一种就加一行。纯逻辑，她做不做得出来、怎么播在插件层（ThinkPose）。
    /// </summary>
    public static class HeardCues
    {
        /// <summary>比这长的多半在说事，不看。</summary>
        public const int MaxLength = 24;

        /// <param name="Name">哪种话（日志里用）。</param>
        /// <param name="Like">举两个例子，给他看的。</param>
        /// <param name="Says">写成什么样算。</param>
        /// <param name="Acts">做哪个：靠前的先挑，做不出来、刚做过的往后让。</param>
        private sealed record Heard(string Name, string Like, string Says, params string[] Acts)
        {
            /// <summary>问句也算（「在吗？」「能抱抱吗」）；别的问句是在问事，不算。</summary>
            public bool Asking { get; init; }
            public Regex Rule { get; } = new Regex(Says, RegexOptions.Compiled | RegexOptions.IgnoreCase);
        }

        /// <summary>句首可有可无的那点：语气词、叫她一声。</summary>
        private const string Head = "^(哇|哦|噢|啊|嗯|诶|欸|呜|唉|哎呀?|哈+)?[，,。!！~～… ]*";

        private static readonly Heard[] All =
        {
            new Heard("他回来了", "我回来啦", Head + "(我|主人)?(刚|终于)?(回来|到家|下班|放学)(啦|了|咯|喽)", "招手", "欢呼", "探头"),
            new Heard("打招呼", "早上好、在吗", Head + "(早(上好|安)?|[上中下]午好|晚上好|[你您]好|嗨+|哈[喽啰罗]|hi|hello|在吗|在不在|在嘛)[呀啊哇呢喵]*([，,。！!？?~～… ]|$)", "招手", "探头") { Asking = true },
            new Heard("道别", "晚安、我先走了", "晚安|拜拜|再见|(明天|回头|待会儿?|一会儿?)见|^88$|我(先|要|得|该)?(走|睡|出门|下线|撤|上班|上课)(去)?(了|啦|咯)|(去|要)睡(觉)?(了|啦)", "告别", "招手"),
            new Heard("凶她", "笨蛋、别烦我", "(讨厌|烦|不理|不要|不喜欢)(死)?你|闭嘴|走开|滚(开|蛋)?$|你(?:(?!不|没(?!用)|未).){0,4}(笨|傻|蠢|坏(?!掉|了)|丑|没用|烦人)|^(笨|傻|坏)(蛋|瓜|猫|子)", "委屈", "鼓脸", "撇头", "摇头"),
            new Heard("要抱", "抱抱、贴贴", "抱抱|抱一?下|抱个|(来|要|求|想)抱|贴贴|蹭蹭", "贴贴", "抱抱", "双手比心") { Asking = true },
            new Heard("说喜欢她", "喜欢你、么么", "(喜欢|最?爱|想)(死)?你(?!.{0,2}(的|说|写|画|做|怎|去|来|帮|给))|么么|亲亲|比心|❤|♥|💕", "捂脸", "双手比心", "贴贴"),
            new Heard("谢她", "谢谢、辛苦啦", "谢谢|多谢|感谢|谢啦|(?<!我)辛苦(你|啦|了)|^thx|^thanks", "点头", "偷笑"),
            new Heard("夸她", "真棒、你好可爱", Head + "(你|我家|咱家|小)?.{0,3}((真|好|太|很|最|超|这么|越来越)(棒|可爱|厉害|聪明|乖|好看|漂亮|贴心|能干)(?!的)|干得(好|漂亮|不错)|画得(真|很|太)?(好|棒|不错|漂亮)|不愧是你|真乖|^乖)", "捂脸", "骄傲", "偷笑"),
            new Heard("有好事", "搞定了、太好了", "(搞定|成功|通过|考过|赢|完成|中奖|升职|放假)(了|啦|咯|喽)|(写|做|弄|改|修|交)(完|好).{0,5}(了|啦)|太好了|好耶|^耶", "欢呼", "鼓掌", "转圈", "击掌"),
            new Heard("他累了", "好累、难过", "(?<!你.{0,3})((好|很|太|真|有点|累)(累|难过|难受|伤心|郁闷|心累|头疼|烦|沮丧|委屈)|(?<!积)累(死|坏|瘫|趴|了)|想哭|崩溃|emo|撑不住|不想(上班|干了|动))", "安慰", "贴贴", "抱抱"),
            new Heard("约定", "说好了、一言为定", "说好(了|啦|喽)|一言为定|拉[钩勾]|约好(了|啦)|答应我|不许(反悔|赖)|说话算(话|数)", "拉钩", "点头"),
            new Heard("求好运", "明天考试、祝我好运", "祝我|保佑|好运|许(个|了)?愿|(明天|待会儿?|马上|要|快)(就)?(要)?(考试|面试|答辩|开奖|比赛|上场)", "祈祷", "加油"),
            new Heard("交代她事", "帮我、提醒我", Head + "(帮|替|给)我|提醒我|^记(一下|住|下)|麻烦你|交给你", "敬礼", "点头"),
            new Heard("逗乐了", "哈哈、笑死", "哈哈|嘿嘿|hhh|233|笑死|笑哭", "偷笑", "乐", "调侃"),
            new Heard("卖关子", "你猜、给你看这个", "你猜|告诉你(个|一)|(有|带了?).{0,3}(好消息|礼物|惊喜|好吃的)|(给你|快)看(这个|个|看)", "感兴趣", "惊讶", "探头"),
        };

        /// <summary>问句：是在问事，先别忙着反应。</summary>
        private static readonly Regex Question = new Regex("[?？]|(吗|么|呢|没有?)[。~～… ]*$|怎么|什么|为啥|多少|几(点|个|天)|哪", RegexOptions.Compiled);

        /// <summary>紧挨着前面有这些字，意思就反了：「不累了」「没搞定」「别抱」。</summary>
        private static readonly Regex Not = new Regex("[不没别未]([太很再要想]|有)?$", RegexOptions.Compiled);

        /// <summary>认得的各种话，和平时做哪几样（<see cref="ActBook"/> 并进总表）。</summary>
        public static IEnumerable<(string Name, string Like, string[] Acts)> Kinds => All.Select(h => (h.Name, h.Like, h.Acts));

        /// <summary>听见这句，当场做哪几样里的一个（靠前的先挑）。没什么好反应的、他关掉的是空的。</summary>
        public static (string Name, IReadOnlyList<string> Acts) Of(string? said, ActRules? rules = null)
        {
            string s = (said ?? "").Trim();
            if (s.Length == 0 || s.Length > MaxLength || s[0] == '/' || s.Contains('\n')) return ("", Array.Empty<string>());
            bool asks = Question.IsMatch(s);
            foreach (var h in All.Where(h => h.Asking || !asks))
                if (h.Rule.Match(s) is { Success: true } hit && !Not.IsMatch(s.Substring(0, hit.Index))) return (h.Name, (rules ?? ActRules.Usual).Acts(ActBook.Heard, h.Name));
            return ("", Array.Empty<string>());
        }

        /// <summary>表里用到的动作（测试对照用）。</summary>
        public static IEnumerable<string> Tags => All.SelectMany(h => h.Acts).Distinct();
    }
}
