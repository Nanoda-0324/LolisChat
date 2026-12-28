using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Dialogue;
using LolisChat.Features.Expression;
using LolisChat.Kernel.Settings;

/// <summary>旁白：括号里的小动作认得出、对得上动画、读出声时去掉；关着时一个字都不变。</summary>
internal static partial class Program
{
    private static void NarrationTests()
    {
        Console.WriteLine("[旁白] 认小动作、对动画、读出声的那份、给她的规矩、关着不变");
        var (onBefore, actionsBefore, suitsBefore) = (Narration.On, MoodTag.Actions, MoodTag.Suits);
        var all = MoodActions.All.Where(a => !a.LowOnly).Select(a => a.Tag).ToList();   // 平时做得出来的
        try
        {
            // 默认关；关着时规矩和以前一字不差
            Check(!new BubbleConfig().Narration, "旁白默认关");
            MoodTag.Actions = all;
            Narration.On = false;
            string plain = MoodTag.Rule;
            Check(MoodTag.TalkRule == plain && PromptAssembler.RulesFor(errands: false).EndsWith(plain) && plain.Contains("做了动作就别在正文里再描写一遍"), "关着：给她的规矩一字不差");
            Check(Narration.Show("（点点头）好呀", "害羞") == ("害羞", "（点点头）好呀"), "关着：不对动作，读出声的也是原文");

            // 开着：对他说话的规矩加一段，不再和「别描写」打架；自言自语的不加
            Narration.On = true;
            Check(MoodTag.TalkRule.Contains("小括号") && !MoodTag.TalkRule.Contains("别在正文里再描写") && PromptAssembler.RulesFor(errands: false).EndsWith(MoodTag.TalkRule), "开着：对他说话的规矩多一段");
            Check(MoodTag.Rule == plain, "开着：自言自语、固定格式用的规矩不变");
            Check(MoodTag.TalkRule.Length - plain.Length < 260, $"多出来的不超过 260 字（现在 {MoodTag.TalkRule.Length - plain.Length}）");

            // 对动作：每行一个常见写法
            foreach (var (said, want) in new[]
            {
                ("（歪了歪头）主人在看什么喵？", "感兴趣"), ("好呀（点了点头）", "点头"), ("（用力点点头）嗯！", "点头"), ("（摇摇头）不要", "摇头"),
                ("（别过脸去）才没有等你", "撇头"), ("哼（撇过头）", "撇头"), ("（打了个大大的哈欠）好困", "打哈欠"), ("（鼓起脸颊）你又忘了", "鼓脸"),
                ("（嘟起嘴）", "鼓脸"), ("（伸了个懒腰）", "伸懒腰"), ("（揉揉眼睛）几点了", "揉眼睛"), ("（挥挥手）回来啦", "招手"), ("（挥挥手道别）", "告别"),
                ("（双手叉腰）怎么样", "骄傲"), ("（摊了摊手）", "摊手"), ("（叹了口气）", "无语"), ("（捂住脸）别说了", "捂脸"), ("（抿着嘴偷笑）", "偷笑"),
                ("（蹭了蹭你的手）", "贴贴"), ("（转了一圈）好看吗", "转圈"), ("（蹲下来缩成一团）", "蹲下"), ("（拍手）好厉害", "鼓掌"), ("（握紧小拳头）加油", "加油"),
                ("（眼睛一亮）真的？", "感兴趣"), ("（托着下巴想了想）", "思考"), ("（探出脑袋）在忙什么", "探头"), ("（凑过去轻轻贴着）", "贴贴"), ("（凑过来）", "探头"), ("（捧着茶杯喝了一口）", "喝茶"),
                ("（脸一下子红了）", "害羞"), ("（小声）其实有点想你", "害羞"), ("（坐直身子）说正事", "认真"), ("（弯起眼睛笑了）", "闪亮"),
                // 模型换着花样写的（helium 出的八百句里挑的）
                ("（掩嘴轻轻打了个呵欠）", "打哈欠"), ("（把脸别向另一边）", "撇头"), ("（小脸唰地转向侧面）", "撇头"), ("（奶声奶气地咪呜一声）", "喵"), ("（眨都不眨地望着他）", "盯着看"), ("（咯咯咯地笑个不停）", "乐"),
                ("（一点点挪过来挨紧）", "贴贴"), ("（歪着脑袋苦思冥想）", "思考"), ("（腮帮子气得圆滚滚）", "鼓脸"), ("（嗖地飞快旋了个身）", "转圈"), ("（踮起脚尖转了一圈）", "转圈"), ("（踩着节拍跳一小段）", "跳舞"),
                ("（挥爪扑向滚来的球）", "玩球"), ("（像漏了气的气球）", "泄气"), ("（小脑袋点得像捣蒜）", "点头"), ("（脑袋摇得像拨浪鼓）", "摇头"), ("（依依不舍地告别）", "告别"), ("（举着拳头喊万岁）", "欢呼"),
                ("（立正行了个礼）", "敬礼"), ("（指尖凑成一颗爱心）", "双手比心"), ("（把脸深深藏进掌心）", "捂脸"), ("（强忍住笑意抿了抿嘴）", "偷笑"), ("（托着下巴坏笑）", "调侃"), ("（眼眶泛起泪花）", "委屈"), ("（双手合并放在下巴下）", "祈祷"),
                ("（倒吸一口凉气）", "惊讶"), ("（眼睛一亮打了个响指）", "灵机一动"), ("（张开两手表示没辙）", "摊手"), ("（默默扶住了额头）", "无语"), ("（趴桌上一笔一划记录）", "记笔记"), ("（捧起厚词典一页页翻）", "查资料"),
                ("（双手交叠举过头顶伸）", "伸懒腰"), ("（高举小手等主人拍掌）", "击掌"), ("（迈步上前伸手讨拥抱）", "抱抱"), ("（凑近拍拍他的手背）", "安慰"), ("（弯腰凑近耳畔低语）", "悄悄话"),
                ("（扭头看着你）嗯？", "盯着看"), ("（好奇地从旁边探出身子）", "探头"), ("（委屈地扁了扁嘴）", "委屈"), ("（别过脸不去看主人）", "撇头"), ("（认真低头做着笔记）", "记笔记"), ("（灵光一闪举起食指）", "灵机一动"), ("（举起双手比出爱心）", "双手比心"),
                ("（害羞地用小手挡脸）", "捂脸"), ("（认真地重重一颔首）", "点头"), ("（悄悄把头撇向一旁）", "撇头"), ("（笑着拍了拍手）", "鼓掌"),   // 动作比神态优先
                ("（先愣了一下，又点点头）", "点头"), ("（先往前凑半步，再张手要抱）", "抱抱"), ("（先咬咬唇，再气得鼓起脸）", "鼓脸"),   // 先…再…：做后一个
                ("（眼睛一亮开心招手）", "招手"), ("（满脸好奇地睁大眼）", "感兴趣"), ("（眼睛一亮）", "感兴趣"),   // 眼睛一亮，后面写了动作就做动作
                ("（托腮发呆）", "无聊"), ("（笑得肩膀直抖）", "乐"), ("（猫耳竖直仔细听）", "感兴趣"), ("（掌心向上一脸无奈）", "摊手"), ("（冒出半截猫耳偷瞧）", "探头"), ("（像小猫一样拱背伸长身子）", "伸懒腰"), ("（摸摸脑袋细声宽慰你）", "安慰"), ("（四下看看压低了嗓音）", "悄悄话"), ("（猫爪啪地扑向小皮球）", "玩球"), ("（一头扎进怀里搂住腰）", "抱抱"),
            })
                Check(Narration.ActionOf(said, all) == want, $"{said} → {want}（现在 {Narration.ActionOf(said, all) ?? "没对上"}）");

            // 对不上的不硬凑
            foreach (var said in new[] { "好呀", "（理了理头发）", "（眨了眨眼）", "（忍住没笑）", "（差点点头）", "（看你打了个哈欠）困了？", "（不肯点头）", "点点头就好啦", "（学习）背会了", "",
                "（主人伸出小拇指）", "（硬生生忍住没打哈欠）", "（刚要鼓脸又憋回去）", "（没有真的撇过头）", "（才没有偷笑）", "（想跺脚又忍住）", "（摇头扇那一档）", "（捂脸表情包）", "（鼓起勇气）", "（理了理耳边的碎发）", "（发现主人正在喝茶）", "（点头像就能看简介）",
                "（忍住没把头撇开）", "（强忍住没给你鼓掌）", "（差点就要点头答应了）", "（注意到主人刚伸完懒腰）", "（看主人在那认真记笔记）", "（提到蹲点抢票的事）", "（谈起电影里的告别桥段）", "（开玩笑的啦）", "（小声版，怕吵到邻居）", "（挡了挡窗外刺眼的光）", "（安慰奖那包纸巾）", "（并没有伸手揉眼睛）", "（没有点头也没有摇头）", "（招手即停的公交站牌）", "（双手比心图标）", "（指尖绕着发尾转了一圈）" })
                Check(Narration.ActionOf(said, all) == null, $"不硬凑：{said}（现在 {Narration.ActionOf(said, all) ?? "没对上"}）");
            Check(Narration.ActionOf(null, all) == null && Narration.ActionOf("（点点头）", null) == null, "空的不出错");
            Check(Narration.ActionOf("（点点头）好", new[] { "喵" }) == null && Narration.ActionOf("（脸红）", Array.Empty<string>()) == "害羞", "形象里做不出来的动作不挑；说话表情不靠动作包");
            Check(Narration.ActionOf("（理了理头发）嗯（点点头）", all) == "点头" && Narration.ActionOf("（点点头）好（挥挥手）", all) == "点头", "两处括号：取第一处对得上的");
            Check(MoodActions.All.All(a => a.Cues.Length > 0), "每个动作都写了怎么认，新加的别漏");

            // 低落时：同样的写法先认低落专用的；动作包里没为低落画过的不挑
            var drawn = new HashSet<string> { "撇头", "鼓脸", "蹲下", "委屈", "无语", "抹眼泪", "背过身去", "跺脚", "捂耳朵", "叹气", "抱着抱枕", "揪衣角", "小声嘟囔", "蹲着画圈", "摆手赶人" };
            var low = MoodActions.All.Select(a => a.Tag).Where(t => MoodActions.Fits(t, low: true, drawn.Contains(t))).ToList();
            foreach (var (said, want) in new[]
            {
                ("（叹了口气）随便你", "叹气"), ("（擦了擦眼泪）没事", "抹眼泪"), ("（吸了吸鼻子）", "抹眼泪"), ("（背过身去）", "背过身去"), ("（转过身不看你）", "背过身去"), ("（气得直跺脚）", "跺脚"),
                ("（捂住耳朵）不听不听", "捂耳朵"), ("（抱紧抱枕）", "抱着抱枕"), ("（揪着衣角）那个……", "揪衣角"), ("（扯了扯你的袖子）", "揪衣角"), ("（小声嘟囔）", "小声嘟囔"),
                ("（在地上画圈圈）", "蹲着画圈"), ("（摆摆手）别管我", "摆手赶人"), ("（不耐烦地摆了一下手）", "摆手赶人"), ("（把你往外推）", "摆手赶人"), ("（委屈巴巴）", "委屈"), ("（别过脸去）", "撇头"),
                ("（小脚狠狠踩地）", "跺脚"), ("（气冲冲连踏数脚）", "跺脚"), ("（指尖堵住耳洞）", "捂耳朵"), ("（长长吐出一口气）", "叹气"), ("（双臂圈住大抱枕）", "抱着抱枕"), ("（小心勾住他衣摆）", "揪衣角"), ("（含含糊糊念叨）", "小声嘟囔"),
                ("（蹲着用指尖绕圈）", "蹲着画圈"), ("（抱膝蹲地画圈圈）", "蹲着画圈"), ("（手背朝外挥两下）", "摆手赶人"), ("（把他的手拨开了）", "摆手赶人"),
            })
                Check(Narration.ActionOf(said, low) == want, $"低落时 {said} → {want}（现在 {Narration.ActionOf(said, low) ?? "没对上"}）");
            Check(new[] { "（点点头）嗯", "（欢呼一声）", "（伸了个懒腰）" }.All(s => Narration.ActionOf(s, low) == null), "低落时：包里没有低落画的，写了也不做");
            Check(new[] { "（转过身来）嗯", "（摆弄手指）", "（赶紧看你一眼）", "（摆手势）" }.All(s => Narration.ActionOf(s, low) == null), "低落时：字面像、意思不是的不认（转过身来不是背过身去）");

            // 她自己标了动作就信她的；标的是说话表情、没标，才按括号里写的来
            Check(Narration.Show("（凑过去看看）辛苦啦", "贴贴") == ("贴贴", "辛苦啦") && Narration.Show("（挥了挥手）早点回来", "告别").mood == "告别", "她标的动作优先");
            Check(Narration.Show("（点点头）好呀", "闪亮") == ("点头", "好呀") && Narration.Show("（点点头）好呀", null).mood == "点头" && Narration.Show("（理了理头发）好呀", "害羞") == ("害羞", "好呀") && Narration.Show("好呀", null) == (null, "好呀"),
                "没标动作：按括号里写的；对不上照开头的表情");
            MoodTag.Actions = new[] { "点头" };
            Check(Narration.Show("（点点头）好呀", "转圈").mood == "点头", "她标的动作现在做不出来：按括号里写的");
            MoodTag.Actions = all;
            MoodTag.Suits = t => t != "欢呼";
            Check(Narration.Show("（点点头）好呀", "欢呼").mood == "点头" && Narration.Show("好呀", "欢呼").mood == "欢呼", "她标的动作和这会儿的心情不合：按括号里写的；括号里也没有就原样交下去（改播说话动作）");
            MoodTag.Suits = suitsBefore;

            // 低落专用的写法不碍着平时：带逗号的括号照读；她低落、又做得出来时才当小动作
            string sulk = "（背过身去，不理你）哼";
            Check(Narration.Aloud(sulk) == sulk && Narration.Aloud("（画圈的那题，明天交）记得哦") == "（画圈的那题，明天交）记得哦" && Narration.ActionOf("（你昨天买的抱枕）", low) == null, "低落专用的写法：平时带逗号的照读，说东西的不当动作");
            MoodTag.Suits = t => MoodActions.Fits(t, low: true, drawn.Contains(t)); MoodTag.Actions = MoodActions.All.Select(a => a.Tag).ToList();
            Check(Narration.Show(sulk, null) == ("背过身去", "哼") && Narration.Show("（叹了口气）随便你", "欢呼").mood == "叹气", "她低落着：认得出低落专用的，读出声时去掉");
            (MoodTag.Actions, MoodTag.Suits) = (all, suitsBefore);

            // 读出声的那份
            Check(Narration.Aloud("（歪了歪头）主人在看什么？") == "主人在看什么？" && Narration.Aloud("嗯(点头)好\n（小声）想你了") == "嗯好\n想你了" && Narration.Aloud("第一行\n（叹气）\n第二行") == "第一行\n第二行",
                "读出声：小动作去掉，换行留着，空行不留");
            Check(Narration.Aloud("（歪了歪头，眨眨眼）早") == "早", "两个动作写在一处也去掉");
            Check(Narration.Aloud("（点点头）") == "", "整句只有小动作：不出声");
            string aside = "今天有雨（下午三点以后，带伞），路上慢点；装 VPet(1.1) 和（3 个）都行";
            Check(Narration.Aloud(aside) == aside, "补充说明、数字、英文的括号照读");
            Check(Narration.Aloud("好呀") == "好呀" && Narration.Aloud(null) == null, "没有括号的原样");

            // 「点了点头」是神态，不是「点了按钮」
            foreach (var ok in new[] { "（点了点头）好", "（停下手里的笔）嗯？", "（发出满足的叹息声）" })
                Check(FakeAction.Detect(ok, 0) == null, "神态不算假动作：" + ok);
            Check(FakeAction.Detect("（点了确定）", 0) != null && FakeAction.Detect("（停下了那个任务）", 0) != null && FakeAction.Detect("（点了点头，把命令递进去了）", 0) != null, "真写了操作的照样提醒");
        }
        finally { (Narration.On, MoodTag.Actions, MoodTag.Suits) = (onBefore, actionsBefore, suitsBefore); }
    }
}
