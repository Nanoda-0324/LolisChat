#nullable enable
namespace LolisChat.Core
{
    /// <summary>
    /// 她自己想要点什么时怎么开口：委托、讨吃的、小纸条、平常聊天用的都是这几句，口气只在这里改。
    /// 只管「露多少」；想要的是什么、几点来、来几次，各功能自己定。
    /// </summary>
    public static class Asking
    {
        /// <summary>露一点就好。接在「你想要什么」后面，前后自己加标点。</summary>
        public const string Softly = "别直接开口要，也别催他：只说你自己这会儿怎么样、在想什么，他听得出来就好；只说眼前的，以前聊过的那份、他答应过什么、是不是忘了，都不提";

        /// <summary>平常聊天的那一条：说过的不反复提。</summary>
        public const string Rule = "你自己想要什么，露一句就够；他没接就放下，别追着要，也别拿以前的事催他。\n";
    }
}
