using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;
using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Expression
{
    /// <summary>
    /// 表现的设置（bubble.json；2.0 数据迁移后并进 settings.json 的 expression 节，键名不变）：
    /// 她身边（气泡停留、动作、飘字、忙时表情）、聊天记录里显示什么、角落的补看卡片。
    /// </summary>
    [SettingsSection("expression", "表现", "她身边", Summary = "她开口时的动作、气泡和飘字。", Order = 1)]
    [SettingCard("她的动作", Page = SettingsPages.Acts, Order = 1, Summary = "关闭后只显示说话表情。")]
    [SettingCard("姿势", Page = SettingsPages.Acts, Order = 9, Fold = true, Summary = "说话和等你时的姿势，前五项需要安装动作模组。")]
    [SettingCard("发表情", Order = 1.05, Summary = "聊天时，她会在回复后附带一张表情图。")]
    [SettingPreset("发表情的频率", "很少|少|适中|多|很多", "chatPicChance=10,20,30,60,100; chatPicGap=6,4,2,1,0", Card = "发表情", Hint = "话题或情绪合适时更常发，你要求时直接发")]
    [SettingCard("桌面表情", Order = 1.06, Summary = "她会不时在头边显示一张表情图，在桌面聊天时附带的图也显示在这里。")]
    [SettingPreset("出现频率", "很少|少|适中|多|很多", "deskPicMinutes=90,45,20,8,3", Card = "桌面表情", Hint = "她主动显示的平均间隔：90、45、20、8、3 分钟")]
    [SettingCard("聊天记录", Order = 1.1, Summary = "除了对话，还显示什么。")]
    [SettingCard("角落卡片", Order = 1.2, Summary = "你不在时她说的话，回来后补给你看。")]
    public sealed class BubbleConfig
    {
        [Setting("补看卡片", Card = "角落卡片", Hint = "你不在时她说的话，回来后弹给你看", Switch = true)]
        public bool Enabled { get; set; } = true;
        /// <summary>空闲（无键鼠输入）超过这么多秒，说的话记为未读。最少 10。</summary>
        [Setting("多久没动键盘鼠标，算你不在", Card = "角落卡片", Unit = "秒", Level = SettingLevel.Tune, Min = 10, Max = 3600, Keywords = "多久没动算不在")]
        public double AwaySeconds { get; set; } = 90;
        /// <summary>人在电脑前时，两次弹窗至少隔多少分钟。</summary>
        [Setting("你在电脑前时，两次弹出的最短间隔", Card = "角落卡片", Unit = "分钟", Level = SettingLevel.Tune, Min = 0, Max = 1440, Keywords = "人在时最少隔")]
        public double CooldownMinutes { get; set; } = 15;
        /// <summary>人在电脑前也按冷却弹（不只是离开→回来时）。</summary>
        [Setting("你在电脑前时也偶尔弹出", Card = "角落卡片", Level = SettingLevel.Tune, Hint = "你没有离开时，也会弹出漏看的话", Keywords = "人在电脑前也偶尔弹")]
        public bool NotifyWhileActive { get; set; } = true;
        /// <summary>桌宠本体的原生台词（不是 LolisChat 生成的）告诉她自己：下一轮实况里带上"你刚才自己念叨过…"。</summary>
        [Setting("VPet 自带的台词也让她知道", Card = "角落卡片", Level = SettingLevel.Lab, Keywords = "原生台词")]
        public bool NativeToHistory { get; set; } = true;
        /// <summary>前台是全屏应用时只记不弹，退出全屏再补。</summary>
        [Setting("全屏时只记录，不弹出", Card = "角落卡片", Level = SettingLevel.Tune, Keywords = "全屏时只记不弹")]
        public bool PauseOnFullscreen { get; set; } = true;
        /// <summary>额外过滤词：含这些字样的气泡当系统提示丢掉。</summary>
        [Setting("不补看的气泡", Card = "角落卡片", Hint = "一行一个，包含这些字的话不再弹出", Rows = 3, Level = SettingLevel.Tune)]
        public List<string> IgnoreKeywords { get; set; } = new List<string>();
        /// <summary>她说的话（LolisChat 发出的气泡）字打完后至少停多少秒；0 = 照 VPet 原样（标点数×2 秒 + 4 秒）。</summary>
        [Setting("她的气泡至少停留", Unit = "秒", Hint = "0 表示和 VPet 相同", Min = 0, Max = 600, Level = SettingLevel.Tune)]
        public double HoldSeconds { get; set; } = 60;

        // ---- 表现 ----
        /// <summary>心气加减时在她身边飘字（摸头 ♥ +2、被晾着 −12……）。</summary>
        [Setting("心气飘字", Hint = "她身边飘出「♥ 摸摸头 · 心气 +2」")]
        public bool FloatText { get; set; } = true;
        /// <summary>体力、饱食这些数值真变了时飘字，和心气飘在一处（见 <see cref="PetValues"/>）。下面七个各管一种。</summary>
        [Setting("数值飘字", Hint = "她身边飘出「体力 −6　心情 +3」", Level = SettingLevel.Tune)]
        public bool FloatValues { get; set; } = true;
        [Setting("飘：体力", Level = SettingLevel.Tune)]
        public bool FloatStrength { get; set; } = true;
        [Setting("飘：饱食", Level = SettingLevel.Tune)]
        public bool FloatFood { get; set; } = true;
        [Setting("飘：口渴", Level = SettingLevel.Tune)]
        public bool FloatDrink { get; set; } = true;
        [Setting("飘：心情", Level = SettingLevel.Tune)]
        public bool FloatFeeling { get; set; } = true;
        [Setting("飘：经验", Level = SettingLevel.Tune)]
        public bool FloatExp { get; set; } = true;
        [Setting("飘：金钱", Level = SettingLevel.Tune)]
        public bool FloatMoney { get; set; } = true;
        [Setting("飘：好感", Level = SettingLevel.Tune)]
        public bool FloatLikability { get; set; } = true;
        /// <summary>聊天记录里插小事（心气变化、去干活、读书、画画、心愿）和「她在想…」。</summary>
        [Setting("插入小事", Card = "聊天记录", Hint = "用灰色小标签显示心气变化、读书、画画等小事", Level = SettingLevel.Tune)]
        public bool ChatChips { get; set; } = true;
        /// <summary>气泡里冒过、没进对话历史的话（VPet 的升级、结算、节日问候、原版随机台词，别的 mod 的提示，她玩小游戏时说的，括号里的提示）也记进聊天记录：灰色小标签。</summary>
        [Setting("气泡里的其他话", Card = "聊天记录", Hint = "升级、结算和 VPet 自带的台词", Level = SettingLevel.Tune)]
        public bool ChatSystemLines { get; set; } = true;
        /// <summary>她开口没带表情标签时，照 VPet 自己的规矩随机挑一个说话动作（她在忙时 VPet 本来就不播）。</summary>
        [Setting("开口时的说话动作", Card = "姿势", Order = 1, Hint = "她没有指定表情时，按 VPet 的规则随机选")]
        public bool AutoMotion { get; set; } = true;
        /// <summary>她说的话放进自己的气泡（头顶，放不下就头旁边），不用 VPet 原版的。默认关（他先用原版）。</summary>
        [Setting("气泡样式：LolisChat 自绘", Hint = "关闭后使用 VPet 原来的气泡", Level = SettingLevel.Lab)]
        public bool OwnBubble { get; set; }
        /// <summary>脚边一条小状态：心气小心 + 她在做的事（作画、读书）。默认收起（样式还没定）。</summary>
        [Setting("脚边状态条", Hint = "一颗心，加上她在做的事", Level = SettingLevel.Lab)]
        public bool StatusStrip { get; set; }
        /// <summary>聊天记录顶栏：心气条 + 「委托与心愿」按钮。</summary>
        [Setting("顶栏", Card = "聊天记录", Hint = "心气、委托与心愿", Level = SettingLevel.Tune)]
        public bool ChatTopBar { get; set; } = true;
        /// <summary>聊天记录输入框上面那行数值：开口欲、心气、心情、他在不在。</summary>
        [Setting("底部数值", Card = "聊天记录", Level = SettingLevel.Tune, Hint = "开口欲、心气和心情")]
        public bool ChatNumbers { get; set; } = true;
        /// <summary>她在忙（干活、睡觉）时开口，VPet 不播说话动作：头顶冒个小表情代替。</summary>
        [Setting("忙时冒小表情", Card = "姿势", Order = 1, Hint = "她忙着时，用 ♪ ✦ 代替动作")]
        public bool BusyEmote { get; set; } = true;
        /// <summary>摸头、摸身体的动画播着时连点，每一下都算进 VPet 的摸头 / 摸身体次数（「疯狂摸摸摸」的简版）。装了疯狂摸摸摸时由它算，这里自动让开。</summary>
        [Setting("连点摸摸也算次数", Hint = "每摸一次都计入 VPet 的摸头成就", Level = SettingLevel.Tune)]
        public bool RapidPatStats { get; set; } = true;
        /// <summary>VPet 自己的状态面板（菜单「面板」）最下面加一行「心气」。</summary>
        [Setting("状态面板里的心气条", Hint = "在 VPet 菜单的「面板」里", Level = SettingLevel.Tune)]
        public bool MoraleBar { get; set; } = true;
        /// <summary>他发了话、她在想怎么回时，播 VPet 自带的「思考」动画；回复到了先收尾再说话。</summary>
        [Setting("等回复时做思考动作", Card = "姿势", Order = 1)]
        public bool ThinkPose { get; set; } = true;
        /// <summary>她说话时偶尔带一张表情图：VPet 照片图库里解锁了的（见 <see cref="ChatPics"/>）。</summary>
        [Setting("她会发表情", Card = "发表情", Switch = true, Hint = "用你在 VPet 图库里解锁过的图", Keywords = "表情图 表情包 贴图 斗图")]
        public bool ChatPics { get; set; } = true;
        /// <summary>一轮里给她几张、由她决定发不发的机会，百分之几。对得上话题、情绪时比这高，对不上时比这低（<see cref="PicCues.Chance"/>）。</summary>
        [Setting("每句话的机会", Card = "发表情", Unit = "%", Hint = "合适时更高，不合适时更低，由她决定发不发", Min = 0, Max = 100, Level = SettingLevel.Tune)]
        public double ChatPicChance { get; set; } = 30;
        /// <summary>发过一张，她至少再说这么多句才又给她挑；0 = 可以连着发。</summary>
        [Setting("发过一张后，至少隔几句再发", Card = "发表情", Unit = "句", Hint = "0 表示可以连续发送", Min = 0, Max = 50, Level = SettingLevel.Tune, Keywords = "发过一张后至少隔")]
        public int ChatPicGap { get; set; } = 2;
        /// <summary>桌面上也冒表情（见 <see cref="LolisChat.Features.Expression.DeskPics"/>）：隔一阵自己来一张；没开着聊天页时，跟她聊天带的那张也摆在她头边。默认关。</summary>
        [Setting("在桌面上发表情", Card = "桌面表情", Switch = true, Hint = "无需接入模型，不产生费用", Keywords = "表情包 贴图 桌面 弹出 自定义")]
        public bool DeskPics { get; set; }
        /// <summary>small / medium / large，跟着她的头走（<see cref="LolisChat.Features.Expression.DeskPics.Side"/>）。</summary>
        [Setting("图片大小", Card = "桌面表情", Options = "small=小|medium=中|large=大", Level = SettingLevel.Tune)]
        public string DeskPicSize { get; set; } = "medium";
        [Setting("平均间隔", Card = "桌面表情", Unit = "分钟", Hint = "0 表示不主动出现，只在聊天时发送", Min = 0, Max = 1440, Level = SettingLevel.Tune)]
        public double DeskPicMinutes { get; set; } = 20;
        [Setting("显示时长", Card = "桌面表情", Unit = "秒", Min = 3, Max = 120, Level = SettingLevel.Tune)]
        public double DeskPicSeconds { get; set; } = 8;
        // ---- 姿势（装了动作包才有，见 Poses） ----
        [Setting("坐着也能聊", Card = "姿势")]
        public bool SitTalk { get; set; } = true;
        [Setting("你打字时她在听", Card = "姿势", Hint = "只看有没有在打字，不看内容")]
        public bool ListenPose { get; set; } = true;
        [Setting("躺在被窝里也说话", Card = "姿势", Hint = "从被窝里探出头说")]
        public bool DreamTalk { get; set; } = true;
        [Setting("给你看东西时举牌子", Card = "姿势")]
        public bool ShowBoard { get; set; } = true;
        /// <summary>击掌、抱抱、拉钩：她伸着手等他点一下。关着就自己一口气演完。</summary>
        [Setting("伸手等你回应", Card = "姿势", Hint = "想击掌、抱抱时等你点一下")]
        public bool ReachHand { get; set; } = true;
        /// <summary>动作的总开关：说话时带的、她自己做的都归它（[打哈欠] [撇头]……）；关掉就只有说话表情。哪时候做、做哪个在 body 节。</summary>
        [Setting("她会做动作", Card = "她的动作", Switch = true, Keywords = "说话时也做动作 动作包")]
        public bool Actions { get; set; } = true;
        /// <summary>旁白：她说话时在小括号里写一点小动作，气泡照样显示，对得上的同时做出来，读出声时跳过（<see cref="Narration"/> 类）。默认关。</summary>
        [Setting("旁白", Hint = "比如（歪了歪头）")]
        public bool Narration { get; set; }

        public static BubbleConfig LoadOrCreate(string path) => ConfigFile.LoadOrCreate<BubbleConfig>(path, Normalize);

        /// <summary>读进来以后的修正（越界的拉回来、空的补上）。从 settings.json 读也走这一步，所以要能反复调。</summary>
        public static void Normalize(BubbleConfig c)
        {
            if (c.AwaySeconds < 10) c.AwaySeconds = 90;
            if (c.CooldownMinutes < 0) c.CooldownMinutes = 15;
            if (c.HoldSeconds < 0) c.HoldSeconds = 0;
            if (c.DeskPicMinutes < 0) c.DeskPicMinutes = 20;
            if (c.DeskPicSeconds < 3) c.DeskPicSeconds = 8;
            c.IgnoreKeywords = (c.IgnoreKeywords ?? new List<string>()).Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k.Trim()).ToList();
        }
    }
}
