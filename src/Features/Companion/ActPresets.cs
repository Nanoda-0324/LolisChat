#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace LolisChat.Features.Companion
{
    /// <summary>一条规矩的一套现成配法：叫什么，做哪几样（空的就是这时候什么都不做）。</summary>
    public sealed record ActPreset(string Name, IReadOnlyList<string> Acts)
    {
        // 听到一句话时从头往后试，试做也按顺序轮，换序就不是原配法。
        internal bool Matches(IReadOnlyList<string> chosen) => Acts.SequenceEqual(chosen);
    }

    /// <summary>
    /// 每条规矩（<see cref="ActBook"/>）的几套现成配法，设置里点一下就换。「默认」不用写，就是总表里的那几样，总排在头一个。
    /// 加一条规矩就在这里也给它配两套；能照 VPet 原版来的，最后留一套「VPet 原版」。
    /// </summary>
    public static class ActPresets
    {
        public const string Usual = "默认", Stock = "VPet 原版";

        private static readonly Dictionary<string, ActPreset[]> Table = new (string key, string sets)[]
        {
            (ActBook.Touch + "/摸头", "撒娇：喵 贴贴 双手比心 眼巴巴 抱抱|害羞：捂脸 偷笑 撇头|活泼：乐 转圈 欢呼 骄傲|VPet 原版：原生"),
            (ActBook.Touch + "/摸身体", "害羞：捂脸 撇头 原生|嘴硬：鼓脸 摇头 撇头 无语|活泼：惊讶 偷笑 转圈|VPet 原版：原生"),
            (ActBook.Touch + "/收到礼物", "热闹：欢呼 转圈 鼓掌|害羞：捂脸 双手比心 偷笑|VPet 原版：原生"),
            (ActBook.Touch + "/喂她", "吃完乐一下：乐 点头 偷笑|还想要：眼巴巴 喵 感兴趣"),
            (ActBook.Touch + "/心气低时摸她，撒娇", "要抱：抱抱 揪衣角|只委屈：委屈|VPet 原版：原生"),
            (ActBook.Touch + "/心气低时摸她，生气", "别过脸：撇头 背过身去|赶人：摆手赶人 捂耳朵 鼓脸|VPet 原版：原生"),
            (ActBook.Touch + "/心气低时摸她，失落", "闷着：抱着抱枕 小声嘟囔|想和好：揪衣角 委屈 抱抱|VPet 原版：原生"),

            (ActBook.Idle + "/很开心", "热闹：转圈 玩球 欢呼 双手比心 乐|文静：吹泡泡 偷笑 喝茶 探头|VPet 原版：原生"),
            (ActBook.Idle + "/开心", "热闹：玩球 乐 转圈 双手比心|文静：吹泡泡 偷笑 探头 盯着看|VPet 原版：原生"),
            (ActBook.Idle + "/平常", "找事做：记笔记 查资料 玩球 灵机一动|文静：吹泡泡 伸懒腰 喵|VPet 原版：原生"),
            (ActBook.Idle + "/你在忙", "给你鼓劲：加油 鼓掌 祈祷|不打扰：盯着看 喝茶"),
            (ActBook.Idle + "/早上", "没睡醒：揉眼睛 打哈欠|精神：伸懒腰 加油 招手"),
            (ActBook.Idle + "/中午", "嘴馋：吃零食 眼巴巴|犯懒：无聊 打哈欠 吹泡泡"),
            (ActBook.Idle + "/下午", "茶点：喝茶 吃零食|活动一下：伸懒腰 玩球 转圈"),
            (ActBook.Idle + "/晚上", "安静：喝茶 记笔记 吹泡泡|犯懒：无聊 打哈欠 伸懒腰"),
            (ActBook.Idle + "/深夜", "VPet 原版：打哈欠|催你睡：揉眼睛 盯着看 眼巴巴"),
            (ActBook.Idle + "/饿了", "讨吃的：眼巴巴|VPet 原版：饿了"),
            (ActBook.Idle + "/渴了", "讨喝的：眼巴巴|VPet 原版：渴了"),
            (ActBook.Idle + "/干活歇一下", "茶点：喝茶 吃零食|打起精神：伸懒腰 加油 灵机一动|VPet 原版：原生"),
            (ActBook.Idle + "/晚上干活歇一下", "犯困：打哈欠 揉眼睛|打起精神：伸懒腰 喝茶 加油|VPet 原版：原生"),
            (ActBook.Idle + "/" + ActBook.Bed, "揉眼睛：揉眼睛|VPet 原版：打哈欠|直接躺下："),
            (ActBook.Idle + "/心气低，撒娇", "黏人：喵 眼巴巴 揪衣角|只委屈：委屈|VPet 原版：原生"),
            (ActBook.Idle + "/心气低，生气", "闷气：鼓脸 撇头 背过身去|发脾气：跺脚 鼓脸 摆手赶人|VPet 原版：原生"),
            (ActBook.Idle + "/心气低，毒舌", "不理人：撇头 背过身去|没好气：无语 叹气 摊手|VPet 原版：原生"),
            (ActBook.Idle + "/心气低，失落", "闷着：抱着抱枕 蹲着画圈 蹲下|想和好：揪衣角 委屈|VPet 原版：原生"),
            (ActBook.Idle + "/心气很低，失落", "闷着：抱着抱枕 蹲着画圈 蹲下|不哭：叹气 抱着抱枕 蹲下|VPet 原版：原生"),

            (ActBook.Heard + "/他回来了", "热情：欢呼 抱抱 招手|淡淡的：招手 点头"),
            (ActBook.Heard + "/打招呼", "热情：招手 欢呼|淡淡的：点头 探头"),
            (ActBook.Heard + "/道别", "舍不得：眼巴巴 揪衣角 告别|淡淡的：告别 点头"),
            (ActBook.Heard + "/凶她", "委屈：委屈 揪衣角|顶回去：鼓脸 撇头 无语"),
            (ActBook.Heard + "/要抱", "大方：抱抱 贴贴|害羞：捂脸 撇头 抱抱"),
            (ActBook.Heard + "/说喜欢她", "害羞：捂脸 撇头|大方：双手比心 贴贴 抱抱"),
            (ActBook.Heard + "/谢她", "得意：骄傲 调侃|乖乖的：点头 喵"),
            (ActBook.Heard + "/夸她", "得意：骄傲 调侃 乐|害羞：捂脸 偷笑 撇头"),
            (ActBook.Heard + "/约定", "说定了：拉钩 敬礼|随和：点头"),
            (ActBook.Heard + "/求好运", "陪你许愿：祈祷|打气：加油 欢呼"),
            (ActBook.Heard + "/有好事", "热闹：欢呼 转圈 击掌 鼓掌|稳重：鼓掌 点头"),
            (ActBook.Heard + "/他累了", "哄你：安慰 抱抱 贴贴|打气：加油 祈祷"),
            (ActBook.Heard + "/交代她事", "认真：敬礼 记笔记|随和：点头 拉钩"),
            (ActBook.Heard + "/逗乐了", "得意：骄傲 调侃 乐|装没听见：无语 撇头"),
            (ActBook.Heard + "/卖关子", "好奇：感兴趣 探头 盯着看|着急：眼巴巴 惊讶"),

            (ActBook.Cue + "/到了里程碑", "热闹：欢呼 转圈 鼓掌|温柔：双手比心 抱抱"),
            (ActBook.Cue + "/他好久才回来", "扑过来：抱抱 贴贴|嘴硬：撇头 鼓脸 背过身去"),
            (ActBook.Cue + "/他回来了", "热情：招手 欢呼 转圈|悄悄看：探头 盯着看"),
            (ActBook.Cue + "/他从全屏里出来", "凑过来：探头 盯着看|问好：招手"),
            (ActBook.Cue + "/干完活", "得意：骄傲 欢呼|歇口气：伸懒腰 喝茶"),
            (ActBook.Cue + "/委托过期", "委屈：委屈|不在意：摊手 叹气"),
            (ActBook.Cue + "/查东西", "想到了：查资料 灵机一动"),
            (ActBook.Cue + "/记下来", "记好了：记笔记 敬礼"),
        }.ToDictionary(x => x.key, x => x.sets.Split('|').Select(Parse).ToArray());

        private static ActPreset Parse(string set)
        {
            var kv = set.Split('：', 2);
            return new ActPreset(kv[0], kv[1].Split(' ', StringSplitOptions.RemoveEmptyEntries));
        }

        /// <summary>这一条的几套配法，头一套是「默认」。</summary>
        public static IReadOnlyList<ActPreset> Of(ActOccasion o)
        {
            var list = new List<ActPreset> { new ActPreset(Usual, o.Acts) };
            foreach (var set in Table.TryGetValue(o.Key, out var sets) ? sets : Array.Empty<ActPreset>())
            {
                var acts = o.Fit(set.Acts);   // 装着动作 mod 时只剩我们的：剩不下、和前面哪套一样了的就不列
                if (acts.Count == 0 && set.Acts.Count > 0 || list.Any(x => x.Acts.ToHashSet().SetEquals(acts))) continue;
                list.Add(set with { Acts = acts });
            }
            return list;
        }

        /// <summary>表里写了配法的那几条（测试对照用）。</summary>
        public static IEnumerable<string> Keys => Table.Keys;
    }
}
