#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace LolisChat.Features.Expression
{
    /// <summary>从他这几句里听出来的：是不是要她发图、指名要哪几种心情、话里的情绪该配哪几种。</summary>
    public sealed record PicCue(bool Asked, IReadOnlyCollection<string> Named, IReadOnlyCollection<string> Felt)
    {
        public static readonly PicCue None = new PicCue(false, Array.Empty<string>(), Array.Empty<string>());
    }

    /// <summary>
    /// 表情图的识别（纯逻辑，不问模型）：他要不要图、要哪种、这句话配什么心情。给哪几张在 <see cref="ChatPics.Choose"/>。
    /// </summary>
    public static class PicCues
    {
        // ---------------- 要不要 ----------------

        private const RegexOptions Fast = RegexOptions.Compiled | RegexOptions.IgnoreCase;

        /// <summary>明说了要表情图。「整、搞、弄、配」后面要跟量词：「整理表情包」不算。</summary>
        private static readonly Regex Wants = new Regex(string.Join("|",
            "[发来换丢甩要给](?!了|过|的).{0,6}?表情(?!管理)",
            "(?:看看|想看|瞧瞧).{0,6}?(?:表情[包图]|发.{0,3}表情)",
            "[整搞弄配](?:一?[个张点些])(?!的).{0,4}?表情",
            "有没有.{0,3}?表情[包图]|(?<![没我])有(?:什么|啥)?.{0,3}?表情[包图](?:吗|么|嘛|没|[~～]*$)",
            "用表情[包图]?(?:回|答|说|跟我)",
            "表情[包图](?:呢|有吗|有没有|走[一起]|安排|来(?:一?[个张]|[啊呀吧]*[~～]*$))",
            "^(?:表情[包图][啊呀呢吧]*[~～ ]*)+$",
            "[发来换整](?:一?[个张点些]).{0,4}?(?:梗图|沙雕图|搞笑图)",
            "(?:^|来|一起|[跟陪和]我)斗图"), Fast);

        /// <summary>同一小句里有这些，就是不让她发、说别人、说他自己在弄。</summary>
        private static readonly Regex Refuses = new Regex("(?<!特)别(?!的)|不要|不用|不许|不准|不想|少发|(?<!其)他|她|同事|朋友|群里|(?<![给帮替])我(?:在|正在|去|自己)?[发做存找画]", Fast);

        /// <summary>说的是以前那张；同一小句里又说「再来」「换一张」的，还是在要。</summary>
        private static readonly Regex Past = new Regex("刚才|刚刚|上次|那[个张]|这[个张]", Fast), Again = new Regex("再[来发整]|换一?[个张]", Fast);

        /// <summary>刚发过图，接着说的「再来一张」「换一张」「来个开心的」。「再来一局」「换个话题」不算：后面只能跟图、语气词、「……的」。</summary>
        private static readonly Regex More = new Regex("^(?:那|嗯+|哈+|好|行)?[你就]?(?:(?:再|又|快|也|多)?(?:来|发|换|整)(?:我)?(?:一?[个张]|[几两][个张])|还有(?:别的|其他的?|没有)?(?=图|表情))(?:[^的]{1,4}的)?(?:图片?|表情[包图]?)?(?:给我)?(?:看看|试试|呗|吧|嘛|啊|呀|哈|呢|吗|没)*[~～]*$", Fast);

        private static readonly char[] Stops = "，。！？；,.!?;\n".ToCharArray();

        private static IEnumerable<string> Asks(string his, bool just) => his.Split(Stops).Select(s => s.Trim())
            .Where(s => !Refuses.IsMatch(s) && (Wants.IsMatch(s) && (!Past.IsMatch(s) || Again.IsMatch(s)) || just && More.IsMatch(s)));

        /// <summary>他就是要她发一张：「发个表情包」「来张表情」。提到表情包、不让她发的不算。</summary>
        /// <param name="just">刚发过图（她或者他）：「再来一张」也算。</param>
        public static bool Asked(string? his, bool just = false) => his != null && Asks(his, just).Any();

        // ---------------- 要哪种、配哪种 ----------------

        /// <summary>要的时候指名了心情：「发张哭的」「来个搞笑的」。</summary>
        private static readonly (Regex says, string[] moods)[] Names = Table(
            ("哭|难过|伤心|委屈|可怜|悲伤", "sad"),
            ("生气|愤怒|凶|赌气|暴躁|打人", "sulk"),
            ("开心|高兴|快乐|(?<![搞好坏])笑|庆祝|加油", "happy"),
            ("抱|贴贴|爱心|比心|喜欢|撒娇|亲", "love"),
            ("害羞|脸红|羞", "shy"),
            ("可爱|萌", "love shy happy"),
            ("得意|骄傲|帅|酷", "proud"),
            ("搞笑|好笑|坏笑|沙雕|搞怪|好玩|逗", "tease happy"),
            ("疑惑|疑问|问号|不懂|懵", "ask"),
            ("惊讶|震惊|吓", "wow"),
            ("嫌弃|无语|拒绝|沉默", "no"),
            ("累|无聊|瘫|没劲|摆烂", "tired"),
            ("困|睡|晚安", ChatPics.Sleep + " tired"));

        /// <summary>先对上的算数的那张表（她当场做反应用的，在陪伴那边）里的叫法，配哪几种图；没写的不特别挑。</summary>
        private static readonly Dictionary<string, string[]> Heard = new Dictionary<string, string[]>
        {
            ["他回来了"] = Of("happy love"), ["道别"] = Of("love"), ["凶她"] = Of("sad sulk"), ["要抱"] = Of("love shy"), ["说喜欢她"] = Of("shy love"), ["谢她"] = Of("proud happy"),
            ["夸她"] = Of("proud shy"), ["有好事"] = Of("happy"), ["他累了"] = Of("love sad tired"), ["求好运"] = Of("happy"), ["逗乐了"] = Of("tease happy"), ["卖关子"] = Of("ask wow"),
        };

        /// <summary>那张表里认的名字（测试对照用）。</summary>
        public static IEnumerable<string> HeardNames => Heard.Keys;

        /// <summary>那张表没有的、句子长了它不看的情绪。先对上的算数。</summary>
        private static readonly (Regex says, string[] moods)[] Feels = Table(
            ("对不起|抱歉|我错了|原谅我|别生气", "sulk love"),
            ("气死|气炸|烦死|好气|真气人|火大|太过分", "sulk no"),
            ("无语|离谱|(?<!说|佩|信|克|衣|制|舒|征)服了|什么鬼|裂开|麻了|无言以对", "no wow"),
            ("难过|难受|伤心|委屈|想哭|失恋|分手|失眠|挂科|被骂|白干|白费|考砸|没考好|没考过|没过|感冒|发烧|头疼|好疼|生病|不舒服|心累", "love sad"),
            ("天哪|天啊|卧槽|我靠|不会吧|真的假的|竟然|居然|惊了|震惊|^我去[！!~～]*$", "wow"),
            ("哈哈|笑死|笑哭|笑不活|hhh|233|绷不住|好笑", "tease happy"),
            ("开心|高兴|太好了|好耶|搞定|上线了|考过|终于.{0,8}了", "happy proud"));

        /// <summary>紧挨着前面有这些字，意思就反了：「不好笑」「没被骂」。</summary>
        private static readonly Regex Not = new Regex("[不没别未](?:太|很|再|要|想|有|那么|怎么|是)*$", RegexOptions.Compiled);

        /// <summary>比这长的多半在说事、贴东西，不听情绪，话题也不拿来加机会。</summary>
        public const int Brief = 60;

        private static string[] Of(string moods) => moods.Split(' ');
        private static (Regex, string[])[] Table(params (string says, string moods)[] rows) => rows.Select(r => (new Regex(r.says, Fast), Of(r.moods))).ToArray();

        private static bool Says(Regex rule, string s) => rule.Matches(s).Any(m => !Not.IsMatch(s.Substring(0, m.Index)));

        /// <summary>听一遍。</summary>
        /// <param name="his">他打的字，不含他发的图；她自己开口的回合是 null。</param>
        /// <param name="just">刚发过图。</param>
        /// <param name="heard">他一句话属于哪种（「夸她」「逗乐了」），认不出是空的。陪伴领域的表，由插件层接过来。</param>
        public static PicCue Read(string? his, bool just = false, Func<string, string>? heard = null)
        {
            if (string.IsNullOrWhiteSpace(his)) return PicCue.None;
            var asks = Asks(his, just).ToList();
            if (asks.Count > 0) return new PicCue(true, asks.SelectMany(s => Names.Where(n => Says(n.says, s)).SelectMany(n => n.moods)).Distinct().ToList(), Array.Empty<string>());
            if (his.Length > Brief) return PicCue.None;
            foreach (string row in his.Split('\n').Reverse())   // 连着发的几句：最后一句最要紧
            {
                if (heard?.Invoke(row) is { Length: > 0 } kind && Heard.TryGetValue(kind, out var moods)) return PicCue.None with { Felt = moods };
                if (Feels.FirstOrDefault(f => Says(f.says, row)).moods is { } felt) return PicCue.None with { Felt = felt };
            }
            return PicCue.None;
        }

        // ---------------- 机会 ----------------

        /// <summary>这一轮给不给她挑，百分之几：对得上话题、情绪的比设的高，对不上的比设的低。0 和 100 不变。</summary>
        public static double Chance(double set, bool fits)
        {
            double p = Math.Clamp(set, 0, 100) / 100;
            return 100 * (fits ? 1 - Math.Pow(1 - p, 3) : Math.Pow(p, 1.5));
        }
    }
}
