#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;

namespace LolisChat.Features.Companion
{
    /// <summary>一处固定用的动作。</summary>
    /// <param name="When">什么时候用，给他看的一句。</param>
    /// <param name="Graphs">动画名。</param>
    public sealed record ActPlace(string Name, string When, params string[] Graphs);

    /// <summary>
    /// 固定用在一处的动作：到了那时候就是它，不从几样里挑，所以不在总表（<see cref="ActBook"/>）里。设置「姿势」那张卡照这里列。
    /// 我们的每个动作，总表和这里至少有一处用到（测试里对）。
    /// </summary>
    public static class ActPlaces
    {
        public static readonly IReadOnlyList<ActPlace> All = new[]
        {
            new ActPlace("坐着说话", "她坐着、躺着发呆时跟你说话", "sittalk"),
            new ActPlace("听你打字", "你在输入框里打字", "listen"),
            new ActPlace("小声说话", "她跟你说悄悄话", "talkwhisper"),
            new ActPlace("被窝里说话", "躺下以后开口、睡着说梦话", "sleeptalk", "dreamtalk"),
            new ActPlace("给你看东西", "给你看画和笔记", "showcard"),
            new ActPlace("等你回应", "想击掌、抱抱、拉钩，等你点一下", "highfivereach", "highfivegot", "hugreach", "huggot", "pinkyreach", "pinkygot"),
            new ActPlace("和她玩", "猜拳、掷骰子", "rpsready", "rpsrock", "rpsscissors", "rpspaper", "dice"),
            new ActPlace("被你哄好", "低落时你哄好了她", "cheerup"),
            new ActPlace("蹲着不走", "低落时画圈，几分钟不起来", "drawcirclestay"),
        };

        /// <summary>这段动画固定用在哪；没有是 null。</summary>
        public static ActPlace? Of(string graph) => All.FirstOrDefault(p => p.Graphs.Contains(graph, StringComparer.OrdinalIgnoreCase));
    }
}
