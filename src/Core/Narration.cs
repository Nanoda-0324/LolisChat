using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace LolisChat.Core
{
    /// <summary>
    /// 旁白：她说话时顺手写在小括号里的小动作，「（歪了歪头）主人在看什么？」。默认关，关着时这里什么都不做。
    ///   气泡和聊天记录：照原样显示。
    ///   身体：开头的标签是动作就照标签；不是，就看括号里写的和哪个动作对得上（<see cref="MoodAction.Cues"/>），播那个。
    ///   读出声：语音 mod 拿到的是去掉括号的那份（<see cref="Aloud"/>）。
    /// 只管神态和小动作。「（把命令递进去了）」这种说自己办了事的，归假动作检查管。
    /// </summary>
    public static class Narration
    {
        /// <summary>开关（插件按设置「旁白」设）。</summary>
        public static bool On { get; set; }

        /// <summary>开着时接在标签说明后面的那段。</summary>
        public const string Rule = "\n【小动作】闲聊时偶尔可以写一处你自己的神态或小动作，放进小括号，两到八个字，写在标签后面、要说的话前面。"
            + "先看你上一句：上一句写过，这一句就不写；正经回答问题时也不写。"
            + "只写神态和身体，拿东西、开文件这类没真做的事不写；开头的标签要是动作，就写同一个。小括号只用来写这个，别的话直接说。";

        /// <summary>说话表情在旁白里的写法（动作的写在 <see cref="MoodActions"/> 那张表里）。</summary>
        private static readonly (string tag, string cues)[] MoodCues =
        {
            ("害羞", "害羞|脸.{0,4}红|红[着了]脸|耳.{0,4}红|发烫|低.{0,2}头|小声|扭捏|对手指|衣角"),
            ("认真", "认真|严肃|正色|坐(直|正)|清.{0,3}嗓"),
            ("闪亮", "(?<!开玩|搞|好|可)笑"),
        };

        /// <summary>可能是小动作的括号：1～16 个字，没有数字、英文和句读（逗号除外）。长的、带数字的是补充说明，不动它。</summary>
        private static readonly Regex Paren = new Regex(@"[（(]([^（）()\n0-9A-Za-z。？！；：.?!;:]{1,16})[）)]", RegexOptions.Compiled);

        private static readonly (string tag, Regex cues, bool lowOnly, bool face)[] Table =
            MoodActions.All.Where(a => a.LowOnly).Select(a => (a.Tag, new Regex(a.Cues, RegexOptions.Compiled), true, false))
            .Concat(MoodActions.All.Where(a => a.LowCues.Length > 0).Select(a => (a.Tag, new Regex(a.LowCues, RegexOptions.Compiled), true, false)))
            .Concat(MoodActions.All.Where(a => !a.LowOnly).Select(a => (a.Tag, new Regex(a.Cues, RegexOptions.Compiled), false, false)))
            .Concat(MoodCues.Select(c => (c.tag, new Regex(c.cues, RegexOptions.Compiled), false, true))).ToArray();

        /// <summary>前面有这些字，就是没做、或者说的是他：「（忍住没笑）」「（看你打了个哈欠）」「（主人伸出小拇指）」。</summary>
        private static readonly Regex NotHers = new Regex("^(你|他|主人)|(没有?(真的|去|伸手|往.{0,4}|把.{0,3}|给.{0,2})?|没.{1,3}再|忍住|差点(就要?)?|不(敢|想|肯|再|愿)|(看|等|见|听|发现|注意)(着|见|到)?(你|他|主人)(.{0,3}|(在|正|刚).{0,6}))$", RegexOptions.Compiled);

        /// <summary>括号里说的是一样东西：「（画圈的那题）」「（捂脸表情包）」。</summary>
        private static readonly Regex Thing = new Regex("那一?[张段期件瓶条部首题道款档只]|表情包|头像|风扇|加油站|演出|说明书|版(?=，|$)|(?<!(你|他|主人)的)(网页|页面|软件|相册|站牌|电脑|图标|成就|预算表|教程|视频|按钮)$|(信|书)里的|^(顺便)?(提|聊|谈|说|讲|想|关于).{0,16}的.{0,3}(事|事情|桥段|片段|情节|去向|下落|条|题|话题|问题)$", RegexOptions.Compiled);

        /// <summary>紧挨着前面有这些字，就是想做没做成：「（想跺脚却没力气）」「（刚要鼓脸又憋回去）」。</summary>
        private static readonly Regex NotYet = new Regex("(想|刚要|正要|差点就)$", RegexOptions.Compiled);

        /// <summary>「（先愣了一下，又点点头）」：后一个才是要做的。</summary>
        private static readonly Regex Then = new Regex("^先.{1,9}?(再|又|接着|然后|才|却)(.+)$", RegexOptions.Compiled);

        /// <summary>「感兴趣」只是眼睛一亮：同一处后面还写了别的动作，就做后面的（「（眼睛一亮，招了招手）」是招手）；这几个也只是神情，不让。</summary>
        private const string Slight = "感兴趣";
        private static readonly string[] Looks = { Slight, "惊讶", "眼巴巴", "盯着看", "思考" };

        /// <summary>是小动作：一个短语就算；带逗号的要认得出写了什么动作，免得把「（下午有雨，带伞）」也去掉。</summary>
        private static bool IsGesture(Match paren)
        {
            string said = paren.Groups[1].Value;
            return said.IndexOfAny(Commas) < 0 ? said.Length <= 12 : Table.Any(t => t.cues.IsMatch(said) && (!t.lowOnly || MoodTag.Can(t.tag) && Sulking(MoodTag.Actions.Where(MoodTag.Suits))));
        }

        /// <summary>她正低落着：低落专用的动作这会儿做得出来。只在低落时才算数的写法（<see cref="MoodAction.LowCues"/>）看这个。</summary>
        private static bool Sulking(IEnumerable<string> able) => able.Any(t => MoodActions.Find(t) is { LowOnly: true });

        private static readonly char[] Commas = { '，', ',', '、' };

        /// <summary>要播的动作和要读出声的字。她自己标了动作、这会儿也做得出来，就信她的（同样是「凑过去」，她知道是探头还是贴贴）；关着就原样还回去。</summary>
        public static (string mood, string aloud) Show(string text, string mood)
        {
            if (!On) return (mood, text);
            bool tagged = MoodTag.IsAction(mood) && MoodTag.Can(mood);
            return (tagged ? mood : ActionOf(text, MoodTag.Actions.Where(MoodTag.Suits)) ?? mood, Aloud(text));
        }

        /// <summary>第一处对得上的小动作对应哪个标签（actions 是她这会儿做得出来的动作；说话表情总能用）；都对不上返回 null。</summary>
        public static string ActionOf(string text, IEnumerable<string> actions)
        {
            if (string.IsNullOrEmpty(text) || actions == null) return null;
            var can = new HashSet<string>(actions.Concat(MoodTag.Moods));
            bool low = Sulking(can);
            foreach (var g in Paren.Matches(text).Where(IsGesture))
            {
                string said = g.Groups[1].Value;
                if (Thing.IsMatch(said)) continue;
                if ((Then.Match(said) is { Success: true } then ? Best(then.Groups[2].Value) : null) is string last) return last;
                if (Best(said) is string best) return best;
            }
            return null;

            string Best(string said)
            {
                // 同一处括号里对上好几个：动作比神态优先（「认真地点头」是点头）；都是动作，先写的优先；一起开头的，认得更具体（更长）的优先
                var hits = Table.Where(t => can.Contains(t.tag) && (!t.lowOnly || low))
                    .Select(t => (t.tag, t.face, hit: t.cues.Match(said)))
                    .Where(x => x.hit.Success && !x.hit.Value.Contains("没有") && !(x.face && said.Substring(0, x.hit.Index).Contains('没')) && !NotYet.IsMatch(said.Substring(0, x.hit.Index)) && !NotHers.IsMatch(said.Substring(0, x.hit.Index)))
                    .OrderBy(x => x.face).ThenBy(x => x.hit.Index).ThenByDescending(x => x.hit.Length)
                    .Select(x => (x.tag, x.face)).ToList();
                string first = hits.FirstOrDefault().tag;
                return first == Slight && hits.FirstOrDefault(x => !x.face && !Looks.Contains(x.tag)).tag is string act ? act : first;
            }
        }

        /// <summary>读出声的那份：去掉小动作，去掉后空了的行也不留。整句只有小动作就是空串（不出声）。</summary>
        public static string Aloud(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            string bare = Paren.Replace(text, m => IsGesture(m) ? "" : m.Value);
            if (bare == text) return text;
            return string.Join("\n", bare.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));
        }
    }
}
