#nullable enable
using System;
using System.Linq;
using System.Text.RegularExpressions;
using LolisChat.Core;

namespace LolisChat.Features.Play
{
    /// <summary>
    /// 听他是不是在叫她玩、是不是在答她。分两档：
    ///   <see cref="Read"/> 认得窄，**整句**就是这个意思才算（「来猜拳」）：直接开一局，这句不发给模型；
    ///   <see cref="Overhear"/> 认得宽，长句子里带着叫她玩的口气（「输的人学猫叫，猜拳！」）：开一局，这句照样说给她听，赌注、玩笑她都接得住。
    /// 认错的代价不一样：窄的认错了，他的话就没到她那儿；宽的认错了，只是多出来一张卡片。
    /// </summary>
    public static class PlayInvite
    {
        private const string Before = "(?:来|快来|过来|陪我|陪陪我|跟我|和我|我们|我俩|咱们|咱俩|咱|一起|一块儿?|要不要|要不|敢不敢|想不想|我想|我要|想|要|再|玩|玩个|来玩|来个|来一?[局把盘次]|一[局把盘次]|去|吧)";
        private const string After = "(?:一?[局把盘次下]|玩|吗|嘛|吧|啊|呀|呗|哦|喵|啦|咯|怎么样|好不好|好吗|行不行|不)";
        private static readonly (Game game, Regex ask)[] Asks =
            Games.All.Select(g => (g, new Regex($"^{Before}*(?:{g.Heard}){After}*$", RegexOptions.CultureInvariant))).ToArray();
        private static readonly (Game game, Regex said)[] Talked =
            Games.All.Where(g => g.Mentioned.Length > 0).Select(g => (g, new Regex(g.Mentioned, RegexOptions.CultureInvariant))).ToArray();
        /// <summary>「我们去掷骰子啦」：是说他要走了，不是叫她。</summary>
        private static readonly Regex Leaving = new Regex("去.*[啦咯]$", RegexOptions.CultureInvariant);
        // 「走啦」「行啦」「好啦」多半是告别、是嫌烦，不算答应
        private static readonly Regex Yes = new Regex("^(?:(?:来+|好+|行|可以|玩|嗯+|开始|来玩|当然|没问题|ok|okay|yes)(?:吧|啊|呀|的|哒|嘛|呗|喵|来|就来|一局|一把)*|走吧?|走起|来啦)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        private static readonly Regex No = new Regex("^(?:不|不了|不要|不玩|不来|不行|不想|不想玩|先不|先不了|先不玩|算了|下次|下次吧|改天|改天吧|没空|在忙|我?在?忙着呢?|等会儿?|待会儿?|no)(?:吧|啊|呀|了|哦|啦|喵|再说|再玩)*$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        /// <summary>他叫她玩哪种；不是在叫她玩是 null。</summary>
        public static Game? Read(string? text)
        {
            string t = Bare(text);
            if (t.Length == 0 || t.Length > 20 || Leaving.IsMatch(t)) return null;
            return Asks.FirstOrDefault(a => a.ask.IsMatch(t)).game;
        }

        /// <summary>叫她玩的口气：冲着她说的、马上就要玩的。</summary>
        private static readonly Regex Calling = new Regex(
            "陪(我|人家)|(跟|和|找)(我|你)|咱|敢不敢|现在|直接开|玩(个|一?[局把盘])|(?<!起|出)来(吧|呀|来|一[局把盘次下]|玩|比|个|决|猜|掷|摇|丢|扔|不来)|再来|再猜|重新|开局|走起|走一?个|决胜|定(输赢|胜负)|[三五]局|比(大小|点数|一?比|拼)|看谁|快|试试|测测|接招|准备好|开始|伸手|起来(猜|掷|摇|丢|玩)|(输了?|赢了?)的|谁(输|赢)|(拳|锤|布|骰子)[吧呗啦！!~～]", RegexOptions.CultureInvariant);
        /// <summary>不是现在要玩：说以前、以后、别人、不想玩，或者在聊这个游戏、让她写程序。</summary>
        private static readonly Regex NotNow = new Regex(
            "昨|前天|上次|上周|上回|以前|小时候|记得|听说|那局|明天|后天|改天|下次|下周|下星期|过几天|周末|以后|晚上再|再陪你|等(我|你|会|有空)|每次|每天|总是|总不能"
            + "|不(想|玩|要|跟|和|能|用)|别.{0,4}(猜|石头|剪|骰|掷|摇|丢|扔)|没空|没意思|讨厌|停停|算了"
            + "|程序|代码|函数|公式|网页|算法|写(一|个|段|出)|实现|规则|概率|为什么|怎么(用|写|算|玩|实现|回事)|就?[是像]掷|像|命运|人生"
            + "|朋友|同学|同桌|同事|室友|宿舍|主播|部门|公司|我(妈|爸|哥|姐|弟|妹)|他们?|她们?|漫画|电影|桌游", RegexOptions.CultureInvariant);

        /// <summary>长一点的话里在叫她玩哪种（<see cref="Read"/> 认不出的再问这个）；不是在叫她玩是 null。</summary>
        public static Game? Overhear(string? text)
        {
            string t = (text ?? "").Trim();
            if (t.Length == 0 || t.Length > 40 || !Calling.IsMatch(t) || NotNow.IsMatch(t)) return null;
            return Talked.FirstOrDefault(a => a.said.IsMatch(t)).game;
        }

        /// <summary>她刚问完「玩不玩」时，他这句是答应（true）、不玩（false）、还是在说别的（null）。</summary>
        public static bool? Answer(string? text)
        {
            string t = Bare(text);
            return t.Length == 0 || t.Length > 8 ? null : Yes.IsMatch(t) ? true : No.IsMatch(t) ? false : null;
        }

        /// <summary>去掉标点、空白、表情，开头叫她名字的也去掉。</summary>
        private static string Bare(string? text)
        {
            string t = new string((text ?? "").Where(c => char.IsLetterOrDigit(c)).ToArray());
            string name = new string(Who.Name.Where(char.IsLetterOrDigit).ToArray());
            return name.Length > 0 && t.Length > name.Length && t.StartsWith(name, StringComparison.OrdinalIgnoreCase) ? t.Substring(name.Length) : t;
        }
    }
}
