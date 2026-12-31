using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Bond
{
    /// <summary>quests.json：开关和节奏。</summary>
    [SettingsSection("quests", "我们之间", "小委托", Summary = "她提出的小请求，完成后会增加心气和贴纸。", Order = 1)]
    [SettingPreset("委托频率", "很少|少|适中|多|很多", "quickMinGapMinutes=360,240,180,120,60; quickChancePerHour=0.2,0.3,0.35,0.5,0.7; quickMaxPerDay=1,2,3,5,8", Hint = "调整「随口一句」的间隔、概率和每日上限")]
    [SettingCard("心愿簿", Summary = "贴纸、小纸条、小约定和谢礼。")]
    public sealed class QuestConfig
    {
        [Setting("小委托", Hint = "她会提出摸头、投喂、陪聊等小请求", Switch = true)]
        public bool Enabled { get; set; } = true;
        /// <summary>每天一个今日委托。</summary>
        [Setting("今日委托", Hint = "一天一个，奖励多")]
        public bool Daily { get; set; } = true;
        /// <summary>不定时的随口一句。</summary>
        [Setting("随口一句（限时小委托）", Hint = "大多限时 10 到 40 分钟，过期她会有点失落", Level = SettingLevel.Tune)]
        public bool Quick { get; set; } = true;
        /// <summary>今日委托最早几点出（他那天第一次在电脑前、且过了这个点）。</summary>
        [Setting("今日委托最早几点出现", Unit = "点", Min = 0, Max = 23, Level = SettingLevel.Tune, Keywords = "今日委托最早几点出")]
        public int DailyFromHour { get; set; } = 10;
        /// <summary>两次随口一句至少隔多久（分钟）。设置页「委托频率」五档：360 / 240 / 180 / 120 / 60。</summary>
        [Setting("两次随口一句的最短间隔", Unit = "分钟", Min = 15, Max = 1440, Level = SettingLevel.Tune, Keywords = "两次随口一句至少隔")]
        public double QuickMinGapMinutes { get; set; } = 180;
        /// <summary>过了间隔之后，每小时出一句的几率（0~1）。五档：0.2 / 0.3 / 0.35 / 0.5 / 0.7。</summary>
        [Setting("过了间隔后，每小时随口说一句的概率", Hint = "填 0 到 1，比如 0.35 表示 35%", Min = 0, Max = 1, Level = SettingLevel.Tune, Keywords = "过了间隔后每小时出一句的几率")]
        public double QuickChancePerHour { get; set; } = 0.35;
        /// <summary>一天最多几句随口一句（0 = 不限）。五档：1 / 2 / 3 / 5 / 8。</summary>
        [Setting("随口一句每天最多", Unit = "句", Hint = "0 表示不限制", Min = 0, Max = 50, Level = SettingLevel.Tune, Keywords = "随口一句一天最多")]
        public int QuickMaxPerDay { get; set; } = 3;
        /// <summary>今日委托完成后，她报喜时要贴贴（几分钟内摸头算贴贴成功）。</summary>
        [Setting("报喜时要贴贴", Hint = "做完今日委托，她会凑过来等你摸头", Level = SettingLevel.Tune)]
        public bool Cuddle { get; set; } = true;
        [Setting("贴贴等待时长", Unit = "分钟", Min = 0.5, Max = 30, Level = SettingLevel.Tune, Keywords = "贴贴等多久")]
        public double CuddleMinutes { get; set; } = 3;
        /// <summary>她管你的委托：喝水、起来走走、早点睡。</summary>
        [Setting("她提醒你照顾自己", Hint = "提醒你喝水、起身活动、早点睡觉", Keywords = "她管你")]
        public bool Care { get; set; } = true;
        /// <summary>连着在电脑前坐多久（分钟）她才会让你起来走走。</summary>
        [Setting("连续用电脑多久，提醒你起来走走", Unit = "分钟", Min = 30, Max = 480, Level = SettingLevel.Tune, Keywords = "连着坐多久让你起来走走")]
        public double WalkAfterMinutes { get; set; } = 120;
        /// <summary>第一次完成某类、今日委托连续几天时，她写一张小纸条（要调一次对话模型）。</summary>
        [Setting("小纸条", Card = "心愿簿", Hint = "特别的时候，她会写张纸条给你", Costs = true)]
        public bool Notes { get; set; } = true;
        /// <summary>贴纸攒到 10 / 30 / 60 / 100… 解锁小约定（专属称呼、口头禅、小话题），她自己想（要调一次对话模型）。</summary>
        [Setting("攒贴纸解锁小约定", Card = "心愿簿", Hint = "攒够贴纸，她会想一个你们之间的约定", Costs = true)]
        public bool Unlocks { get; set; } = true;
        /// <summary>做委托、实现心愿得星糖，在主面板「小铺」里换样子（<see cref="Stars"/>）。不花钱，不调模型。</summary>
        [Setting("星糖和小铺", Card = "心愿簿", Hint = "完成委托可获得星糖，用来在「小铺」换皮肤和装扮", Level = SettingLevel.Tune)]
        public bool Shop { get; set; } = true;
        /// <summary>今日委托连续满 7 天（7、14、21…）画一张谢礼。出图要花钱，默认关；还要画画那边配好接口。</summary>
        [Setting("今日委托连做 7 天，画一张谢礼", Card = "心愿簿", Hint = "生成图片会产生费用，需先在「她的画」中选择「模型画」", Costs = true, Level = SettingLevel.Tune, Keywords = "连续 7 天画一张谢礼")]
        public bool ThanksPainting { get; set; } = false;
        /// <summary>不想要的委托种类（pat / hold / feed / chat / music / sleep / ask / water / walk）。</summary>
        [Setting("不要的委托", Hint = "一行一个：pat 摸头、hold 抱起、feed 投喂、chat 陪聊、music 听歌、sleep 早睡、ask 聊点特别的、water 喝水、walk 走走", Rows = 3, Level = SettingLevel.Tune)]
        public List<string> Disabled { get; set; } = new List<string>();

        /// <summary>时段内（分时段设置）用的那份：随口一句的间隔换成时段内的。不在时段里、没填就是自己。</summary>
        public QuestConfig During(HourProfile h)
        {
            if (h?.QuestGapMinutes is not { } gap) return this;
            var c = (QuestConfig)MemberwiseClone();
            c.QuickMinGapMinutes = gap;
            return c;
        }

        public bool Allows(QuestKind k)
        {
            if (!Care && (k == QuestKind.Water || k == QuestKind.Walk || k == QuestKind.Sleep)) return false;
            return Disabled == null || !Disabled.Any(d => string.Equals(d?.Trim(), k.ToString(), StringComparison.OrdinalIgnoreCase));
        }
    }
}
