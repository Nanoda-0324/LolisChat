using System.Collections.Generic;
using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Companion
{
    /// <summary>proactive.json 里的 morale 节。</summary>
    public sealed class MoraleConfig
    {
        [Setting("心气", Switch = true)]
        public bool Enabled { get; set; } = true;
        [Setting("平常的心气", Level = SettingLevel.Lab, Min = 0, Max = 100, Hint = "心气高于这个数值时，会慢慢降回这里")]
        public double Start { get; set; } = 60;

        /// <summary>冷落的负反馈：好久不说话慢慢掉、主动说的话被晾着扣分并懒得再开口、随口提的小要求过期扣一点。关掉只剩他真的表了态的（凶她、打低分）会让心气往下。</summary>
        [Setting("不理她会失落", Hint = "关闭后，只有凶她和打低分会扣心气")]
        public bool Neglect { get; set; } = true;

        /// <summary>心气低（平常以下）时她是什么样子，见 <see cref="MoraleStyle"/>。</summary>
        [Setting("心气低时的样子", Options = "persona=按人设（表现由她的性格决定）|sad=失落（没精神，话变少）|clingy=撒娇（委屈，更黏你）|angry=生气（闹脾气，会骂你）|sharp=毒舌（说话刻薄，会挖苦你）",
            Hint = "「生气」和「毒舌」会骂人、损人，但不带脏字")]
        public string LowStyle { get; set; } = MoraleStyle.Persona;

        /// <summary>低落时动作包里那些低落的动作做不做（见插件层的 LowArt）。</summary>
        [Setting("低落时的动作", Hint = "捂耳朵、揪衣角、抱着枕头。不想看她难过可以关闭", Keywords = "心情差")]
        public bool LowActions { get; set; } = true;
        /// <summary>连着这么多天他在电脑前却没理过她，才会低落，见 <see cref="Hurt"/>。</summary>
        [Setting("连着几天不理她会低落", Unit = "天", Hint = "你在电脑前满 1 小时却没理她才算一天，0 表示不会低落", Level = SettingLevel.Tune, Min = 0, Max = 30)]
        public int NeglectDays { get; set; } = 5;
        /// <summary>24 小时里凶她这么多次才会低落。</summary>
        [Setting("24 小时内凶她几次会低落", Unit = "次", Hint = "3 分钟内连续凶她只算一次，0 表示不会低落", Level = SettingLevel.Tune, Min = 0, Max = 20, Keywords = "一天里凶她几次会低落")]
        public int ScoldTimes { get; set; } = 5;
        /// <summary>伤了心要哄几下才好，见 <see cref="Hurt.Comforted"/>。</summary>
        [Setting("低落后需要哄几次才恢复", Unit = "下", Hint = "道歉、夸她、摸摸、喂她都算", Level = SettingLevel.Tune, Min = 1, Max = 20, Keywords = "低落了要哄几下才好")]
        public int HealTimes { get; set; } = 3;

        [Setting("主动搭话没有回应时扣除的心气", Level = SettingLevel.Tune, Min = 0, Max = 40, Keywords = "主动说的话被晾着扣")]
        public double IgnoredLoss { get; set; } = 8;
        [Setting("多久没说话开始算冷落", Unit = "小时", Level = SettingLevel.Lab, Min = 0, Max = 48)]
        public double LonelyAfterHours { get; set; } = 3;
        [Setting("算作冷落后，每小时扣除的心气", Level = SettingLevel.Tune, Min = 0, Max = 30, Keywords = "好久没说话，每小时扣")]
        public double LonelyLossPerHour { get; set; } = 4;
        [Setting("被凶时扣除的心气", Level = SettingLevel.Tune, Min = 0, Max = 60, Keywords = "被凶扣")]
        public double AngerLoss { get; set; } = 20;
        [Setting("被打低分时扣除的心气", Level = SettingLevel.Tune, Min = 0, Max = 40, Keywords = "被打低分扣")]
        public double LowScoreLoss { get; set; } = 10;
        [Setting("你和她说话时增加的心气", Level = SettingLevel.Lab, Min = 0, Max = 30, Keywords = "你跟她说话加")]
        public double TalkGain { get; set; } = 3;
        [Setting("说话加分的最短间隔", Unit = "分钟", Level = SettingLevel.Lab, Min = 0, Max = 240, Keywords = "说话加分至少隔")]
        public double TalkGainCooldownMinutes { get; set; } = 10;
        [Setting("回应她主动搭话时增加的心气", Level = SettingLevel.Lab, Min = 0, Max = 40, Keywords = "回了她主动说的话加")]
        public double AnsweredGain { get; set; } = 8;
        [Setting("夸她时增加的心气", Level = SettingLevel.Lab, Min = 0, Max = 40, Keywords = "夸她加")]
        public double PraiseGain { get; set; } = 8;
        [Setting("打高分时增加的心气", Level = SettingLevel.Lab, Min = 0, Max = 40, Keywords = "打高分加")]
        public double HighScoreGain { get; set; } = 8;
        /// <summary>他摸她一下心气 +这个（冷却内只算一次）。</summary>
        [Setting("摸头、摸身体、抱起来时增加的心气", Level = SettingLevel.Lab, Min = 0, Max = 20, Keywords = "摸头、摸身体、抱起来加")]
        public double PetGain { get; set; } = 4;
        [Setting("摸摸加分的最短间隔", Unit = "分钟", Level = SettingLevel.Lab, Min = 0, Max = 240, Keywords = "摸摸加分至少隔")]
        public double PetGainCooldownMinutes { get; set; } = 10;
        /// <summary>吃到心愿单上那件东西时心气 +这个。</summary>
        [Setting("吃到心愿单上的东西时至少增加的心气", Hint = "越难得的东西加得越多", Level = SettingLevel.Lab, Min = 0, Max = 50, Keywords = "吃到心愿单上的东西至少加")]
        public double TreatGain { get; set; } = 15;
        /// <summary>心愿成真以后「心满意足」多久（醒着的小时），越难得越久，最多两倍；0 = 没有这回事。</summary>
        [Setting("实现心愿后，心气不下降的时长", Unit = "小时", Hint = "这段时间只有凶她和打低分会扣心气，0 表示没有这段时间", Level = SettingLevel.Tune, Min = 0, Max = 48, Keywords = "实现心愿后心气稳住")]
        public double ContentHours { get; set; } = 12;
        /// <summary>刚高于平常（Start）时每小时往回落多少，越高越快（见 DecayPerHour）；0 = 不回落（旧行为，会一直顶在高位）。</summary>
        [Setting("心气高于平常时，每小时回落多少", Hint = "0 表示不回落", Level = SettingLevel.Tune, Min = 0, Max = 60, Keywords = "高兴会淡：高于平常时每小时回落")]
        public double HighDecayPerHour { get; set; } = 3.5;
        /// <summary>软扣分（好久没说话、主动说的话没回）的下限：最多掉到这里（「挺失落」）。</summary>
        [Setting("因冷落扣心气时，最低扣到", Level = SettingLevel.Tune, Min = 0, Max = 60, Keywords = "冷落和被晾最多扣到")]
        public double SoftFloor { get; set; } = 25;
        /// <summary>夜里睡着时，低于 <see cref="NightCap"/> 的心气每小时缓回多少；0 = 不缓（以前的样子：低着睡、低着醒）。</summary>
        [Setting("夜间睡觉时，每小时恢复的心气", Hint = "0 表示不恢复", Level = SettingLevel.Tune, Min = 0, Max = 20, Keywords = "夜里睡觉，每小时缓回")]
        public double NightGainPerHour { get; set; } = 3;
        [Setting("夜间睡觉时，心气最多恢复到", Level = SettingLevel.Lab, Min = 0, Max = 60, Keywords = "睡觉最多缓到")]
        public double NightCap { get; set; } = 50;
        /// <summary>他不在电脑前时，冷落扣分只算这个比例。</summary>
        [Setting("你不在时冷落扣分的比例", Level = SettingLevel.Tune, Min = 0, Max = 1, Hint = "0 表示你不在时不扣分", Keywords = "你不在时冷落扣分只算")]
        public double AwayLonelyFactor { get; set; } = 0.2;
        /// <summary>她的样子（开心 / 平常 / 低落各一套动画）按心气定，不按 VPet 的心情，见 <see cref="MoodLook"/>。</summary>
        [Setting("样子跟着心气", Hint = "关闭后，跟着 VPet 自己的心情变化", Level = SettingLevel.Tune)]
        public bool LookByMorale { get; set; } = true;
        [Setting("心气达到多少时，显示开心的样子", Level = SettingLevel.Tune, Min = 50, Max = 100, Keywords = "心气多少以上是开心的样子")]
        public double LookHappyFrom { get; set; } = MoraleBand.NormalTo;
        /// <summary>低落那条线：平常怎么扣都停在这儿，伤了心（<see cref="Hurt"/>）才会掉到下面；哄到比它高一点就好了。</summary>
        [Setting("心气低落的分界线", Hint = "平时最低扣到这里，长期没人理或一直被凶才会更低", Level = SettingLevel.Tune, Min = 10, Max = 50, Keywords = "心气低落的那条线")]
        public double LookLowBelow { get; set; } = 40;
        /// <summary>和 VPet 心情挂钩：她受了委屈，心情也掉一点（只往下带）；心情低时心气跟着慢慢往下。</summary>
        [Setting("和 VPet 心情挂钩", Hint = "她受委屈时，VPet 的心情也会下降一点", Level = SettingLevel.Tune)]
        public bool FeelingLink { get; set; } = true;
        /// <summary>被凶、被晾、低分 → 心情掉这个比例。</summary>
        [Setting("她受委屈时，VPet 心情减少的比例", Level = SettingLevel.Lab, Min = 0, Max = 0.5, Keywords = "坏事让 VPet 心情减（比例）")]
        public double FeelingDown { get; set; } = 0.03;
        /// <summary>VPet 心情低于这个比例时，心气每小时额外 -LowFeelingLossPerHour（软扣分）。</summary>
        [Setting("VPet 心情低于多少算低", Level = SettingLevel.Lab, Min = 0, Max = 1)]
        public double LowFeelingBelow { get; set; } = 0.4;
        [Setting("VPet 心情低时，心气每小时多扣", Level = SettingLevel.Lab, Min = 0, Max = 30, Keywords = "VPet 心情低时心气每小时多掉")]
        public double LowFeelingLossPerHour { get; set; } = 3;
        /// <summary>伤着心时 VPet 的心情最多到上限的这个比例，见 <see cref="FeelingHold"/>。</summary>
        [Setting("低落时 VPet 心情的上限（比例）", Hint = "哄好前喂她也不会超过这个比例，1 表示不限制", Level = SettingLevel.Tune, Min = 0.05, Max = 1, Keywords = "低落时 VPet 心情最多到（比例）")]
        public double LowFeelingCap { get; set; } = 0.3;
        /// <summary>高于平常时加分打折，越接近 100 越难涨。</summary>
        [Setting("越接近 100 越难涨", Level = SettingLevel.Tune)]
        public bool DiminishGains { get; set; } = true;
        /// <summary>打折的下限（100 附近每次加分只算这个比例）。</summary>
        [Setting("接近 100 时，加分最少保留的比例", Level = SettingLevel.Lab, Min = 0, Max = 1, Keywords = "100 附近加分最少还算多少")]
        public double MinGainFactor { get; set; } = 0.15;
        /// <summary>低于平常（&lt;50）时往上加的量乘几倍：黏人，低落时被理一下更容易哄回来。1 = 不加成。</summary>
        [Setting("心气低于 50 时，加分乘以", Hint = "心气低时更容易回升，1 表示不加倍", Level = SettingLevel.Tune, Min = 1, Max = 5, Unit = "倍", Keywords = "低落时被理，加分乘")]
        public double LowGainBoost { get; set; } = 2;

        /// <summary>规矩里加一段，让她回话时顺手标出他是凶她、哄她还是夸她（<see cref="LolisChat.Core.ToneTag"/>）。词表照旧先认。</summary>
        [Setting("让她自己判断你的语气", Hint = "关闭后只按下面几组词判断", Level = SettingLevel.Tune, Keywords = "她自己听你的口气")]
        public bool HearTone { get; set; } = true;

        [Setting("算「凶她」的词", Rows = 3, Level = SettingLevel.Tune, Hint = "一行一个")]
        public List<string> AngerWords { get; set; } = new List<string> { "滚开", "你滚", "闭嘴", "烦死", "别烦", "吵死", "讨厌你", "别说话", "你好烦", "废物", "少说两句", "别吵", "没用的东西", "你真没用", "要你何用", "你去死", "给我滚" };
        [Setting("算「哄她」的词", Rows = 3, Level = SettingLevel.Tune, Hint = "一行一个")]
        public List<string> SootheWords { get; set; } = new List<string> { "对不起", "抱歉", "我错了", "是我不好", "是我不对", "别生气", "别难过", "别哭", "不哭", "消消气", "原谅我", "哄哄", "我陪你", "陪陪你", "想你了", "委屈你" };
        [Setting("算「夸她」的词", Rows = 3, Level = SettingLevel.Tune, Hint = "一行一个")]
        public List<string> PraiseWords { get; set; } = new List<string> { "谢谢", "辛苦了", "可爱", "真乖", "好厉害", "摸摸", "喜欢你", "做得好", "抱抱", "干得漂亮" };
    }
}
