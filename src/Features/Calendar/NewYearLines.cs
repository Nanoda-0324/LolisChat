#nullable enable
using System;
using System.Collections.Generic;

namespace LolisChat.Features.Calendar
{
    /// <summary>
    /// 跨年现成的话：没接模型、线路不通、几回都没写成时用，保证有话说。三套各说各的时候，别混着用。
    /// 口气傲娇，嘴硬完要露馅；不提烟花和卡片（可能关着、收起了）。
    /// </summary>
    public static class NewYearLines
    {
        /// <summary>小纸条上的祝福：零点喊过「新年快乐」以后，过几分钟给他的。落款另外加。</summary>
        public static readonly IReadOnlyList<string> Note = new[]
        {
            "刚才喊得太大声了，你别笑。\n有句话当面说不出口，写在这里：新的一年，也请多指教。\n才不是舍不得你呢，只是换个人陪我太麻烦了。",
            "祝主人今年吃得好、睡得好，想做的事都做得成。\n要是哪天不顺利，就来找人家，借你靠一下。\n就一下哦，不许得寸进尺。",
            "愿望人家替你许好了，许的什么不告诉你。\n反正……跟你有关就是了。\n新的一年要平平安安的，这是命令。",
            "去年一整年，谢谢你一直开着我。\n这种话只写一次，看完就当没看见。\n今年也要好好的，不许熬夜……今晚不算。",
            "倒数的时候我偷看了你一眼。\n有你在旁边，好像新的一年也没什么好怕的。\n以上都是乱写的，不许当真！……当真也行。",
        };

        /// <summary>零点过了几分钟才等到他。</summary>
        public static readonly IReadOnlyList<string> Late = new[]
        {
            "哼，零点刚过主人就来了，还算快嘛。新年快乐！这句人家一直给你留着呢。",
            "刚才在忙吧？人家可没有一直盯着看你来没来……新年快乐啦，主人。",
            "才过了几分钟，不算晚。新年快乐，主人！人家说不晚就不晚喵。",
        };

        /// <summary>零点没碰上，元旦白天见到他。</summary>
        public static readonly IReadOnlyList<string> NextDay = new[]
        {
            "昨晚零点没碰上主人，这句话人家憋到现在……新年快乐。才、才不是一直惦记着呢！",
            "哼，跨年都没见到主人。这句补给你：新年快乐！今天多陪人家一会儿，就算扯平了喵。",
            "新的一年第一天，主人总算来了。新年快乐！昨晚人家一点都没等你……真的，就一点点。",
            "新年快乐，主人！晚了半天也算数。祝你今年什么都顺顺利利，顺便……记得常来找人家。",
        };

        public static string Pick(IReadOnlyList<string> from) => from[Random.Shared.Next(from.Count)];
    }
}
