using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Kernel.Time;

namespace LolisChat.Core
{
    /// <summary>她能做的一个动作：她写的标签、什么情绪下用（写进给她的规矩里）、VPet 里对应的动画名（几个候选，按顺序找）。</summary>
    public sealed record MoodAction(string Tag, string Meaning, params string[] Graphs)
    {
        /// <summary>旁白里写成什么样算这个动作（正则）：「（点了点头）」→ 点头。宁可认不出，别把不像的凑上去。</summary>
        public string Cues { get; init; } = "";
        /// <summary>动画是 VPet 自带的，但装了动作包（里面有这个动画）才列给她：没装时她会的和以前一样。</summary>
        public string With { get; init; } = "";
        /// <summary>她低落着才算数的写法（正则）：平时写「（叹了口气）」多半不是真难过。</summary>
        public string LowCues { get; init; } = "";
        /// <summary>动画是 VPet 自带的，装着动作包也单列进规矩里：以前动作包画过意思一样的，并进来了。别的自带动作合成一个「VPet 原版」。</summary>
        public bool Kept { get; init; }
        /// <summary>跟着动作包来的：受设置「低落时的动作」管，动作库里能单独关。画多半是我们自己的，也有几个改放官方的（<see cref="LolisChat.Features.Expression.OfficialCuts"/>）。</summary>
        public bool Packed { get; init; }
        /// <summary>只有她低落时才做（动作包里专门为低落画的）。不进给她的规矩，低落时在实况里另说（<see cref="MoodActions.LowNote"/>）。</summary>
        public bool LowOnly { get; init; }
        /// <summary>画的末尾回到站好的有几格（开心、平常、低落的画各几格）：做完马上要躺下的，播到这之前就躺，免得又站直一下。</summary>
        public (int Happy, int Normal, int Low) Upright { get; init; }
    }

    /// <summary>
    /// 她说话时能顺手做的动作（和 [害羞] 这类说话表情一样写在开头的标签里，一句最多一个）。
    /// 动画名是 VPet 按文件夹起的名字（IDEL\yawning → yawning、IDEL\happy_like520 → like520、Switch\Hunger → switch_hunger……），
    /// 换了形象包没有的就不列给她。加一个动作：这里登记一行（动画名用调试命令「动作表」查）。
    /// 注意 VPet 只认文件夹名按下划线切开的最后一截（wave_hi 会变成 hi），自己做动作包时文件夹名别带下划线。
    /// 什么时候用尽量写短：装了动作包有三十多个，全都要写进给她的规矩里。
    /// 点子来自官方 ChatVPet 的「播放动作」工具，这里做成她按情绪自己挑的标签。
    /// （插件层另有一个 PetActions，是给聊天工具开活、停活用的，和这里无关。）
    /// </summary>
    public static class MoodActions
    {
        /// <summary>低落专用的排最前：旁白里同样长的说法，低落时先认它们。</summary>
        public static readonly IReadOnlyList<MoodAction> All =
            Low().Select(a => a with { Packed = true, LowOnly = true }).Concat(Native()).Concat(Pack().Select(a => a with { Packed = true })).ToArray();

        /// <summary>只在低落时做的，都在动作包里。</summary>
        private static MoodAction[] Low() => new[]
        {
            new MoodAction("抹眼泪", "难过得掉眼泪", "tears") { Cues = "(抹|擦|揉|掉).{0,3}(眼泪|泪)|眼泪|抽(泣|噎)|哽咽|吸.{0,3}鼻子" },
            new MoodAction("背过身去", "生他的气、不想看他", "turnback") { Cues = "(背|转).{0,2}过.{0,2}身(?!.{0,2}来)|背对" },
            new MoodAction("捂耳朵", "不想听他说教", "coverears") { Cues = "(捂|盖|塞|堵|按|压|蒙|贴|扣).{0,6}耳|耳(朵|孔|洞)?.{0,3}(捂|堵|蒙|扣)" },
            new MoodAction("抱着抱枕", "一个人闷着、想有人陪", "pillow") { Cues = "(抱|搂|环|圈|揽|搁|缩).{0,8}(枕|靠垫|软垫)|抱枕|把.{0,3}枕头.{0,3}(抱|搂)" },
            new MoodAction("揪衣角", "想和好又开不了口", "tugsleeve") { Cues = "(揪|拽|扯|捏|攥|抓|绕|拧|勾|牵|拉|摩挲).{0,6}(衣|袖|裙摆|裙角|下摆|外套)" },
            new MoodAction("小声嘟囔", "小声抱怨", "mumble") { Cues = "((小声|低声|细声|闷声|压低.{0,3}).{0,3})?(嘟囔|嘟哝|嘀咕|咕哝|咕噜|咕叽|念叨|唠叨|碎碎念|碎念)|自言自语|(小声|闷声|含糊).{0,3}(抱怨|念)" },
            new MoodAction("摆手赶人", "嘴上说别管她", "shoo") { Cues = "摆[了着摆一下小]{0,4}手(?!指|机|势)|赶(你|人|他|走)|(把|将).{0,5}(赶|轰|推|拨)|(挥|甩|抬|推|摆).{0,8}(赶|走开|示意走|往外|外(挥|推|摆))|(朝|往)外.{0,3}(摆|挥)|(拨|推|甩)开" },
        };

        /// <summary>动画是 VPet 自带的。</summary>
        private static MoodAction[] Native() => new[]
        {
            new MoodAction("打哈欠", "困了、犯懒、坐久了伸个懒腰", "yawning") { Kept = true, Cues = "(困.{0,6})?(打.{0,5})?(哈|呵)欠|(揉|搓|擦|蹭).{0,5}(眼(?!泪|眶)|双目|双眸)|揉.{0,6}眼眶|眼(角|皮|睛).{0,3}揉|睡眼|迷迷糊糊|眼皮.{0,3}(打架|沉)|懒腰|舒展|伸展|伸.{0,2}腰|拉拉?(筋|背|伸)|(胳膊|双臂|手臂|背|身子).{0,6}(拉长|拉直|拉伸|拉拉)|过头顶|(弓|拱)起?背|抻|舒活|活动.{0,3}(筋骨|手脚|肩膀|脖子)", Upright = (2, 2, 2) },
            new MoodAction("无聊", "闲得发慌", "boring") { Cues = "无聊|百无聊赖|(托.{0,2}腮.{0,3})?发呆|无所事事|闲得|没劲|消磨时间|(望|盯|看).{0,3}天花板" },
            new MoodAction("蹲下", "委屈、闹别扭", "squat") { Kept = true, LowCues = "((蹲|抱膝|缩).{0,8})?((画|戳|划|绕).{0,4}圈|一圈.{0,3}(画|划))|(蹲|地上).{0,6}(画|划).{0,3}(圆|弧)", Cues = "蹲|抱.{0,3}(膝|双腿)|缩(成|起)|缩.{0,3}(一团|角落)|矮下身|埋.{0,4}膝" },
            new MoodAction("撇头", "傲娇、不好意思别过脸", "aside") { Cues = "((撇|扭|偏|侧).{0,3}(头|脸|脑袋|视线|目光)|撇(开|过)|别.{0,2}(过|开|向).{0,3}(脸|头|脑袋|视线|目光)|转开.{0,3}(脸|头|脑袋|视线)|移开.{0,2}(视线|目光)|(头|脸|脑袋|视线|目光).{0,3}(撇|别|扭|偏|转|移)(到|向|开|过|去|走))(?!来|[^不]{0,3}(看|望|瞧|盯)(着|向|了)?(你|他|主人))|不看(你|他|主人)|(轻|冷|了一)哼" },
            new MoodAction("喵", "撒娇、卖萌", "meow") { Cues = "喵|猫爪(?!.{0,6}(扑|拍|球|挥))|猫叫|咪呜" },
            new MoodAction("盯着看", "好奇、盯着他等他回答", "meowlook") { Cues = "盯|目不转睛|凝视|注视|定睛|直勾勾|锁定|(看|望|瞧)着(你|他|主人)|眨.{0,2}不眨|眼睛一动不动" },
            new MoodAction("吹泡泡", "悠闲、放空、心情轻松", "bubbles") { Cues = "(嘟.{0,3}嘴.{0,3})?(吹|呼).{0,6}泡|泡泡" },
            new MoodAction("乐", "被逗乐了、开心得不行", "chuckle", "amusement") { Cues = "大笑|哈哈|咯咯|笑出声|笑弯|噗嗤|乐(得|了|呵|开)|眉开眼笑|捧腹|乐(疯|出)|笑.{0,4}(不停|直抖|仰后合|肚子|打滚|合不拢)|捂.{0,2}肚子.{0,3}笑" },
            new MoodAction("贴贴", "想凑过去贴着他、很喜欢他", "nestle", "like520") { Cues = "蹭|扑|(抱|搂|挽)(住|紧|着)?(你|他|主人)|贴(了|贴|过|近|上|到|在|你)|贴着(?!.{0,2}(眼|墙|耳|门|额))|挨(着|近|紧|过)|靠.{0,3}(你|他|主人|肩)|凑.{0,8}(贴|蹭|抱|靠|挨)|(往|向).{0,4}(身边|怀里|旁边).{0,4}(挤|靠|凑|挪|钻|缩)|依偎|偎" },
            new MoodAction("思考", "想事情、拿不准", "think") { Cues = "想了(想|半天|一会|好久)|思考|思索|沉思|若有所思|琢磨|沉吟|斟酌|盘算|权衡|动脑|(歪|低|偏).{0,4}(头|脑袋).{0,4}(想|思)|托.{0,2}(腮|下巴)|(点|敲|叩).{0,3}(下巴|太阳穴)|挠.{0,2}头" },
            new MoodAction("鼓脸", "生气、不满、气鼓鼓", "puff", "pinch") { Kept = true, LowCues = "(气.{0,3})?((跺|顿).{0,3}脚|(踏|踩|蹬).{0,4}(脚|地)|脚.{0,6}(跺|踩|踏|砸|敲))", Cues = "气鼓鼓|气呼呼|(鼓|胀).{0,3}(脸|腮|嘴|颊)|(脸|腮|颊|嘴).{0,6}鼓(?!掌|励|劲|足|起勇)|腮.{0,6}圆|(嘟|撅|噘).{0,3}嘴|嘴.{0,3}(嘟|撅|噘)|跺.{0,2}脚" },
            new MoodAction("转圈", "高兴得转个圈", "turn") { Cues = "(?<!(指尖|头发|发尾|发梢).{0,6})(转|旋).{0,4}圈|(?<!(泪|眼).{0,8})打.{0,3}转|旋.{0,3}身|原地.{0,4}(转|旋)" },
            new MoodAction("跳舞", "开心得想跳一小段", "music") { Cues = "(挥.{0,6})?(跳.{0,4}舞|起舞|舞步|舞动)|(踩|跟|随|打).{0,3}(节拍|节奏|拍子|音乐)|扭来扭去|摇摆|跳.{0,2}一(段|小段|曲|支)|哼.{0,3}(歌|曲|调)" },
            new MoodAction("饿了", "饿了、想要吃的", "switch_hunger") { Cues = "(?<!不|没)饿|(肚子|胃).{0,4}(叫|咕)|(摸|捂|按|揉).{0,6}(肚子|胃)(?!.{0,3}(笑|疼|痛))|(咽|流).{0,3}口水(?!.{0,4}(渴|喝))" },
            new MoodAction("渴了", "渴了、想喝东西", "switch_thirsty") { Cues = "(?<!不)渴(?!望|求)|舔.{0,7}唇|口干|干.{0,2}唇|(嗓子|喉咙).{0,3}(干|冒烟)|干.{0,3}(嗓子|喉咙)|空.{0,2}杯|(张嘴|讨|要).{0,2}水(?!汪)|喝水" },
            new MoodAction("玩球", "精神十足、想活动活动", "tennis") { Cues = "(扑|跃|追|踢|抛|接|抱|玩|挥).{0,8}球|球" },
            new MoodAction("泄气", "没劲了、失望", "letdown", "switch_down") { Kept = true, LowCues = "(叹|吐|呼).{0,5}(气|息)|长叹|轻叹|叹了?(一)?声", Cues = "(泄|漏).{0,4}[气劲]|软趴|垂头|垂下.{0,3}(肩|头)|(耳.{0,3}耷拉.{0,5})?蔫|(肩|身子|身体).{0,5}(垮|塌|耷拉)|(垮|塌).{0,3}(肩|身)|整个人.{0,3}(垮|塌)|没了?(精神|力气|劲)|无精打采|提不起(劲|精神)", With = "sittalk" },
        };

        /// <summary>VPet 本体没有，装了动作包「LolisActions」才做得出来。</summary>
        private static MoodAction[] Pack() => new[]
        {
            new MoodAction("点头", "答应、赞同", "nod") { Cues = "(?<!差)点[了着点一下几两个]{0,4}小?(头|脑袋)|颔首|捣蒜" },
            new MoodAction("摇头", "不同意、不要", "shake") { Cues = "[摇晃].{0,2}(头|脑袋)|(头|脑袋).{0,4}(摇|左右)|摆[了着摆]?头|摆了摆头" },
            new MoodAction("招手", "打招呼、他回来了", "wavehi") { Cues = "(招|挥|摇晃).{0,3}(手|爪)|朝(你|他|主人).{0,3}摆.{0,2}手|扬.{0,3}手|(举|抬).{0,3}手.{0,3}(挥|晃|摇|招呼)|(?<!没)打.{0,2}招呼" },
            new MoodAction("告别", "他要走了", "wavebye") { Cues = "(挥|摆|招).{0,3}手.{0,3}(道别|告别|送别|送|再见|拜拜)|(背影|不舍).{0,5}((挥|摆|招).{0,3}手|拜拜)|道别|道[了个声]{1,2}别|(拜拜|再见).{0,4}(挥|摆|招)|告别|送别|目送" },
            new MoodAction("欢呼", "高兴得举起双手", "cheer") { Cues = "(举.{0,6})?(万岁|好耶)|欢呼|蹦(?!出|.{0,4}舞)|跳(起|了起)|一跃而起|举起双手(?!比|呐喊)|猛跳|雀跃" },
            new MoodAction("鼓掌", "夸他做得好", "clap") { Cues = "鼓.{0,2}掌|拍(?!掉|开|.{0,2}(你|他|主人)).{0,2}(手|掌)(?!心)|(手|掌).{0,4}啪.{0,2}(响|拍)|手.{0,3}拍得(?!.{0,4}(红|疼))" },
            new MoodAction("加油", "给他鼓劲", "fighton") { Cues = "(蹦.{0,6}|挺.{0,4}胸.{0,4})?(加油|打气|鼓劲|助威)|挺.{0,2}胸.{0,3}挥拳|(握|挥|攥).{0,4}拳(?!.{0,6}眼)|拳.{0,3}(挥|晃)|呐喊" },
            new MoodAction("敬礼", "接下他交代的事", "salute") { Cues = "敬.{0,4}礼|行.{0,5}礼|军礼|手.{0,5}眉.{0,3}敬|贴.{0,2}眉" },
            new MoodAction("双手比心", "特别喜欢他，少用", "heartdouble") { Cues = "比(?!.{0,5}(担|开|小|放|安|用|伤|耐)心).{0,6}心|(画|凑成|弯成|摆成).{0,4}(爱心|心形)" },
            new MoodAction("捂脸", "害羞得不敢看他", "blushhide") { Cues = "(捂|遮|蒙|挡|埋|盖|藏|贴住).{0,5}(脸|(?<!刺)眼|颊)|(往|朝).{0,3}(掌心|手心).{0,3}(钻|埋|藏)|脸.{0,4}(埋|藏|遮|捂)" },
            new MoodAction("偷笑", "憋着笑", "giggle") { Cues = "(悄悄.{0,6})?偷.{0,3}(笑|乐)|窃笑|暗.{0,3}(笑|乐)|憋.{0,2}笑|忍(住|着|不住)?笑|(抿|捂|掩).{0,3}嘴.{0,4}笑|偷偷.{0,4}嘴角|嘴角.{0,3}偷偷" },
            new MoodAction("调侃", "坏笑着打趣他", "smug") { Cues = "(托.{0,5})?坏笑|挑.{0,3}眉|扬.{0,4}眉|狡黠|促狭|戏谑|打趣|调侃|揶揄|不怀好意" },
            new MoodAction("骄傲", "叉腰求夸", "proud") { Cues = "叉.{0,3}腰|挺.{0,4}胸|拍.{0,3}胸|(抬|扬).{0,4}下巴|鼻孔朝天|得意|骄傲|神气" },
            new MoodAction("委屈", "委屈巴巴地撒娇", "pout") { Cues = "委屈|哭腔|控诉|眼泪|泪(汪汪|花|眼|水)|(眼眶|眼圈|眼睛|眼角).{0,3}(红|湿)|红.{0,2}(眼眶|眼圈)|(瘪|扁).{0,2}嘴|(吸|抽).{0,3}鼻子|咬.{0,3}唇|耷拉|垂下.{0,3}耳" },
            new MoodAction("祈祷", "许愿、盼他顺利", "pray") { Cues = "合十|合起.{0,2}手|保佑|祈(祷|福|愿)|许.{0,2}愿|双手.{0,3}(合|交握)|(合|交握).{0,3}(双手|双掌|掌)(?!.{0,4}拍)|十指紧扣|闭.{0,3}(眼|目).{0,3}(合|祝|愿)" },
            new MoodAction("眼巴巴", "求他、讨东西", "desire") { Cues = "巴巴地|眼巴巴|可怜(巴巴|兮兮)|水汪汪|(满怀|满眼|满脸)期待|(眼|睁|瞪|眨|仰|望|看|渴).{0,8}(哀求|讨要|渴望|可怜)|渴望" },
            new MoodAction("惊讶", "吓一跳", "surprised") { Cues = "吓|愣|惊|(瞪|睁).{0,2}(大|圆)|呆住|倒吸|炸毛|瞳孔|耳.{0,2}(刷|唰|噌).{0,2}(竖|立)|(猛地|浑身|整个人).{0,4}(哆嗦|一颤|一抖|往后缩)" },
            new MoodAction("感兴趣", "听得眼睛发亮", "intrigued") { Cues = "歪.{0,3}(头|脑袋)|好奇(?!地.{0,5}(探|凑))|(眼睛|两眼|双眼|双眸|眼中|眼里).{0,5}(亮|光)|竖起.{0,2}耳|耳.{0,3}(前倾|竖直)|来了?兴[趣致]|来了精神|眉飞色舞" },
            new MoodAction("灵机一动", "有主意了", "idea") { Cues = "灵机|灵光|(冒|蹦|想)出.{0,3}(主意|点子|想法|办法)|(眼睛一亮.{0,4})?响指|拍(?!.{0,3}(你|他|主人)).{0,3}(脑袋|脑门|额头)|竖起.{0,3}手指|食指.{0,2}(扬|竖)|灯泡|突然想(到|起)|计上心|恍然|醍醐|击.{0,3}掌心|猛地一?拍.{0,2}掌" },
            new MoodAction("摊手", "拿他没办法", "shrug") { Cues = "摊.{0,4}(手(?!臂)|掌)|(手|掌).{0,6}摊|(手|掌)心?(向|朝)上|耸.{0,2}肩|无可奈何|(张开.{0,6})?没辙" },
            new MoodAction("无语", "没话说", "speechless") { Cues = "无语|白眼|扶.{0,3}额|叹.{0,3}气|黑线|哑口无言|不知.{0,2}说(啥|什么|点什么)|说不出话|无言以对|嘴角.{0,4}抽|冒汗|无话可说|懒得(开口|说话|接话)|不想接话|沉默|面无表情" },
            new MoodAction("探头", "凑过来看他在干嘛", "peek") { Cues = "探.{0,3}(头|脑袋|身)|凑.{0,2}(近|过)(?!.{0,6}(拍|摸|揉|蹭|耳|书|页))|踮.{0,3}脚(?!.{0,8}(转|旋|舞|挥|跳|亲|抱|耳))|伸长.{0,2}脖子|张望|(扒|趴|伏|藏).{0,8}(瞅|瞄|瞧|露出)|(冒|露)出.{0,4}(头|脑袋|眼睛|耳)|偷(瞧|看|瞄)" },
            new MoodAction("记笔记", "边听边记（只是样子，不算记住了）", "note") { Cues = "记.{0,3}(本子|笔记|下)|做.{0,2}笔记|笔录|速记|(本|便签|笔记).{0,8}(记|写|抄|落笔)|抄(下|写)|写下|记录|小本|便签|便利贴|(掏|提|握|拿).{0,4}(笔|本子)|本.{0,3}划拉" },
            new MoodAction("查资料", "翻书找答案（只是样子，不算查过了）", "search") { Cues = "(翻|查).{0,5}(书|资料|词典|字典|手册|图鉴|文献|百科)|(书|资料|词典|字典|手册|图鉴|文献|百科).{0,8}(翻|查|找|扫|比对)|翻阅|查阅|检索" },
            new MoodAction("喝茶", "歇口气", "tea") { Cues = "茶|品茗|喝了|(抿|啜|喝).{0,3}一.{0,2}口|小口.{0,3}(抿|啜|喝)|(捧|端)(?!.{0,3}空).{0,4}杯" },
            new MoodAction("吃零食", "嘴馋了", "snack") { Cues = "嚼|啃|咬.{0,3}[一小大]?口|(塞|丢|含|送).{0,4}嘴|嘴里.{0,3}(塞|丢|含|送)|(吃|叼|抱|拆|撕).{0,5}(零食|饼干|薯片|鱼干|点心|糖|包装)|(零食|饼干|薯片|鱼干|点心|糖).{0,2}吃|咔嚓" },
            // 第二批（悄悄话是边说边做的姿势，播法见插件层的 PoseTalk）
            new MoodAction("击掌", "一起办成了事", "highfive") { Cues = "(扬.{0,3}手.{0,5})?(击|对).{0,2}掌(?!心)|(举|抬).{0,3}掌|(举|伸|抬).{0,4}(手|掌|爪|肉垫)(?!.{0,4}球).{0,6}(拍|击|碰)|拍掌|拍响" },
            new MoodAction("抱抱", "张开手要他抱", "hug") { Cues = "(张|伸|展|敞|摊)开.{0,4}(手(?!掌|心)|胳膊|双臂|怀)|伸出.{0,2}双臂|(张|伸|抬|手).{0,6}(要|求|迎|讨).{0,4}(抱|主人)|(?<!不)要抱|(求|讨).{0,3}抱|张手.{0,3}[抱搂]|扎进.{0,3}怀|(搂|环)住?.{0,3}(腰|脖子)" },
            new MoodAction("安慰", "他难过、累了", "headpat") { Cues = "安抚|宽慰|轻声.{0,2}哄|拍.{0,4}肩头|安慰(?!自己|奖)|顺.{0,2}毛|拍背|(摸|揉|拍|抚|揽)[摸揉拍抚了着住轻一下]{0,4}(你|他|主人).{0,3}(头|脑袋|背|肩|胳膊|手)|(替|给|帮)(你|他|主人).{0,3}顺.{0,4}背" },
            new MoodAction("拉钩", "说定一件事", "pinky") { Cues = "拉.{0,2}钩|勾.{0,3}(小指|手指|尾指)|(小(拇)?|尾)指" },
            new MoodAction("悄悄话", "小声说秘密", "talkwhisper") { Cues = "悄悄(话|说|告诉|地说|.{0,2}凑)|(压|放)低.{0,3}(声|音量|嗓)|耳(语|畔)|耳(边|侧)(?!.{0,3}发)|(贴|凑).{0,5}耳|(挡|拢|捂).{0,4}(嘴|唇).{0,3}(说|轻|小声|悄)" },
        };

        /// <summary>
        /// 并掉的旧标签 → 现在用哪个。她的聊天记录里还有旧的写法，他以前在规矩里也可能选过，别的 mod 也会照旧名字来叫。
        /// </summary>
        public static readonly IReadOnlyDictionary<string, string> Merged = new Dictionary<string, string>
        {
            ["叹气"] = "泄气", ["跺脚"] = "鼓脸", ["蹲着画圈"] = "蹲下", ["揉眼睛"] = "打哈欠", ["伸懒腰"] = "打哈欠",
        };

        /// <summary>这个标签现在叫什么；没并过的就是它自己。</summary>
        public static string Now(string tag) => tag != null && Merged.TryGetValue(tag, out string now) ? now : tag;

        public static MoodAction Find(string tag) => Now(tag) is string now ? All.FirstOrDefault(a => a.Tag == now) : null;

        public static bool IsAction(string tag) => Find(tag) != null;

        /// <summary>做完动作接着说话、或者这个动作这会儿不做，张嘴时用哪个说话表情（<see cref="MoodTag.Moods"/>）：别刚委屈完就两眼放光地说。</summary>
        private static readonly Dictionary<string, string> Faces = new (string face, string tags)[]
        {
            ("闪亮", "乐 转圈 跳舞 玩球 欢呼 鼓掌 骄傲 招手 灵机一动 感兴趣 惊讶 击掌 吃零食"),
            ("害羞", "喵 贴贴 双手比心 捂脸 偷笑 委屈 眼巴巴 抱抱 安慰 拉钩 悄悄话 揪衣角 抱着抱枕 蹲下 撇头"),
            ("认真", "思考 盯着看 加油 敬礼 记笔记 查资料 祈祷 摇头 鼓脸"),
        }.SelectMany(f => f.tags.Split(' ').Select(t => (t, f.face))).ToDictionary(x => x.t, x => x.face);

        /// <summary>这个标签张嘴说话时的表情：说话表情就是它自己，动作挑个合得来的，没写的是「自若」。</summary>
        public static string FaceOf(string tag) => !IsAction(tag) ? tag : Faces.TryGetValue(tag, out var face) ? face : "自若";

        /// <summary>她现在的心情做不做这个动作。低落时只做有低落那份画的：没有的话 VPet 会拿平常的顶上，低落的人忽然笑着转圈。不认识的（说话表情）不拦。</summary>
        /// <param name="low">她现在是低落的样子（伤了心，或者饿久了、病了身体差）。</param>
        /// <param name="drawn">动画里有为低落画的那一份。</param>
        /// <param name="sad">她真的伤了心：低落专用的动作（揪衣角、捂耳朵……）只有这时做，饿着、病着不做。</param>
        public static bool Fits(string tag, bool low, bool drawn, bool sad = true) =>
            Find(tag) is not { } a || (low ? drawn && (sad || !a.LowOnly) : !a.LowOnly);

        /// <summary>
        /// 她低落着时写进实况的一句：动作标签这会儿做得出哪些。规矩里列的三十多个大半没有低落的画，不说她会一直挑空；
        /// 不改规矩是因为那样整段对话的缓存都要重来。没装动作包返回 null（和以前一样）。
        /// </summary>
        /// <param name="actions">形象里有的动作。</param>
        /// <param name="suits">这会儿做不做得出来。</param>
        public static string LowNote(IEnumerable<string> actions, Func<string, bool> suits)
        {
            var have = (actions ?? Enumerable.Empty<string>()).Select(Find).Where(a => a != null).ToList();
            if (!have.Any(a => a.Packed)) return null;
            var able = have.Where(a => suits(a.Tag)).ToLookup(a => a.LowOnly);
            return "你低落着，动作标签这会儿只做得出 " + string.Join(" ", able[false].Select(a => $"[{a.Tag}]"))
                + (able[true].Any() ? "，另外多了 " + string.Join(" ", able[true].Select(a => $"[{a.Tag}]{a.Meaning}")) : "");
        }

        /// <summary>防重复：和之前那个动作一样、而且隔得不到 windowMinutes，算重复了（连着两句都鼓脸就太机械了）。</summary>
        public static bool Repeats(string tag, string lastTag, DateTime lastAt, DateTime now, double windowMinutes = 5) =>
            !string.IsNullOrEmpty(tag) && tag == lastTag && Later.Within(lastAt, now, TimeSpan.FromMinutes(windowMinutes));

        /// <summary>按形象里实际有的动画名，对出每个动作用哪个（候选按顺序、不分大小写）；没有的不在结果里。</summary>
        public static Dictionary<string, string> Resolve(IEnumerable<string> graphNames)
        {
            var have = new HashSet<string>(graphNames ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            var map = new Dictionary<string, string>();
            foreach (var a in All)
            {
                if (a.With.Length > 0 && !have.Contains(a.With)) continue;
                string hit = a.Graphs.FirstOrDefault(have.Contains);
                if (hit != null) map[a.Tag] = hit;
            }
            return map;
        }
    }
}
