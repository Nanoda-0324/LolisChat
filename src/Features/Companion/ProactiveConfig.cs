using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using LolisChat.Core;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Companion
{
    /// <summary>
    /// 陪伴的设置：她什么时候主动找你说话、心气怎么涨落、什么时候安静。
    /// 存在 proactive.json（2.0 数据迁移后并进 settings.json 的 companion 节，键名不变）。每次检查都重读，改完 30 秒内生效。
    /// </summary>
    [SettingsSection("companion", "陪伴", "主动搭话", Summary = "她攒够了想说的话，就会主动搭话。", Order = 1)]
    [SettingCard("主动搭话", When = "talk=Both", Otherwise = "「被动应答」时不生效")]
    [SettingPreset("黏人程度", "很独立|有点独立|平常|黏人|超黏人", "drive.threshold=55,42,30,22,15; drive.coldMinutes=120,90,60,40,20", Hint = "越黏人，主动搭话越频繁")]
    [SettingPreset("敏感程度", "大大咧咧|不太在意|平常|敏感|玻璃心", "morale.ignoredLoss=3,5,8,12,18; morale.lonelyLossPerHour=1,2.5,4,6,9; morale.angerLoss=8,14,20,26,34; morale.lowScoreLoss=4,7,10,13,16; morale.softFloor=40,32,25,18,10; morale.neglectDays=9,7,5,4,3; morale.scoldTimes=9,7,5,4,3", Hint = "越敏感，心气掉得越多，也越容易低落", Card = "心气")]
    public sealed class ProactiveConfig
    {
        [Setting("对话模式", Order = -1, Options = "Both=主动互动|Asked=被动应答", Notes = "她会主动搭话，也会发布小委托|只有你找她时她才说话，不理她也不扣心气", Keywords = "原版 主动 被动 不打扰 有来有往 找她才说")]
        public TalkStyle Talk { get; set; } = TalkStyle.Both;
        /// <summary>选了「被动应答」：她不起头。</summary>
        [JsonIgnore] public bool OnlyAsked => Talk == TalkStyle.Asked;
        /// <summary>不理她算不算数（心气会不会掉、会不会伤心）：「不理她会失落」开着，也没选「被动应答」。</summary>
        [JsonIgnore] public bool Minds => Morale.Neglect && !OnlyAsked;
        [Setting("主动搭话", Switch = true, Keywords = "主动找你说话")]
        public bool Enabled { get; set; } = true;
        /// <summary>桌宠在工作时也允许普通/活动搭话。</summary>
        [Setting("她工作时也能开口", Hint = "关闭后等她工作结束再说", Level = SettingLevel.Tune, Keywords = "她干活时也能开口")]
        public bool AllowWhenWorking { get; set; }
        /// <summary>静默多少分钟后才可能开口。</summary>
        [Setting("多久没说话才主动搭话", Unit = "分钟", Level = SettingLevel.Tune, Min = 1, Max = 1440, Hint = "「开口欲」选「接管」时不生效", Keywords = "多久没说话才找你")]
        public double IdleMinutes { get; set; } = 30;
        /// <summary>两次普通搭话之间的冷却。</summary>
        [Setting("两次主动搭话的最短间隔", Unit = "分钟", Level = SettingLevel.Tune, Min = 0, Max = 1440, Hint = "「开口欲」选「接管」时不生效", Keywords = "两次之间至少隔")]
        public double CooldownMinutes { get; set; } = 60;
        /// <summary>达标后再随机等 0~N 分钟；0 = 够线就说。</summary>
        [Setting("到时间后再随机多等", Unit = "分钟", Hint = "「开口欲」选「接管」时不生效", Level = SettingLevel.Tune, Min = 0, Max = 600)]
        public double JitterMinutes { get; set; } = 45;
        /// <summary>普通搭话每日上限；≤0 = 不限。</summary>
        [Setting("每天最多几次", Hint = "0 表示不限制", Level = SettingLevel.Tune, Min = 0, Max = 100)]
        public int DailyCap { get; set; } = 0;
        /// <summary>定点时刻 HH:mm；空 = 关。不受安静时段、静默、睡觉限制（睡着时迷迷糊糊说一句、接着睡），不占每日上限。</summary>
        [Setting("每天定点说一句", Card = "作息", Hint = "比如 22:30，不填就不说", Format = SettingFormat.OptionalTime, Keywords = "定点那句 晚安")]
        public string ScheduledTime { get; set; } = "";
        /// <summary>干完活就叫她开口。默认关：结算只给开口欲加分、挂在实况里，提不提等她自己想开口时再说。</summary>
        [Setting("工作完成后主动搭话", Hint = "「开口欲」选「接管」时不生效", Level = SettingLevel.Tune, Keywords = "干完活就叫她开口")]
        public bool ActivityNudge { get; set; } = false;
        [Setting("工作完成后搭话的最短间隔", Unit = "分钟", Level = SettingLevel.Tune, Min = 0, Max = 600, Keywords = "干完活开口：至少隔")]
        public double ActivityNudgeCooldownMinutes { get; set; } = 45;
        [Setting("工作完成后搭话每天最多", Level = SettingLevel.Lab, Min = 0, Max = 50, Unit = "次", Hint = "0 表示不限制", Keywords = "干完活开口：每天最多")]
        public int ActivityNudgeDailyCap { get; set; } = 2;
        [Setting("刚完成的工作她记多久", Unit = "分钟", Level = SettingLevel.Lab, Min = 0, Max = 600, Keywords = "刚干完的活她记多久")]
        public double ActivityEventLifeMinutes { get; set; } = 45;
        /// <summary>任何两次主动开口（三条线共用）之间的最小间隔；0 = 不限。</summary>
        [Setting("各种主动搭话共用的最短间隔", Hint = "平时、工作完成后、定时说的都算在内", Unit = "分钟", Level = SettingLevel.Tune, Min = 0, Max = 600, Keywords = "主动开口，任意两次最少隔")]
        public double ProactiveMinGapMinutes { get; set; } = 15;
        /// <summary>开口欲（见 SpeakDrive）。</summary>
        [SettingGroup]
        public DriveConfig Drive { get; set; } = new DriveConfig();
        /// <summary>心气（见 Morale）。</summary>
        [SettingGroup(Card = "心气", Summary = "她这几天的整体心情，理她会上升，冷落她会下降。")]
        public MoraleConfig Morale { get; set; } = new MoraleConfig();
        /// <summary>自言自语（见 Monologue）。</summary>
        [SettingGroup]
        public MonologueConfig Monologue { get; set; } = new MonologueConfig();

        /// <summary>文件不在就写一份默认的；解析失败抛出，由调用方决定沿用旧值。</summary>
        public static ProactiveConfig LoadOrCreate(string path) => ConfigFile.LoadOrCreate<ProactiveConfig>(path, Normalize);

        /// <summary>时段内（分时段设置）用的那份：两个间隔换成时段内的。不在时段里、没填就是自己。</summary>
        public ProactiveConfig During(HourProfile h)
        {
            if (h == null || h.TalkGapMinutes == null && h.MutterGapMinutes == null) return this;
            var c = (ProactiveConfig)MemberwiseClone();
            c._scheduledGap = ScheduledGapMinutes;
            c.ProactiveMinGapMinutes = h.TalkGapMinutes ?? ProactiveMinGapMinutes;
            c.Monologue = Monologue.Every(h.MutterGapMinutes ?? Monologue.MinGapMinutes);
            return c;
        }

        /// <summary>定点那句前面至少隔多久：他自己定的时间，不跟着时段变。</summary>
        internal double ScheduledGapMinutes => _scheduledGap ?? ProactiveMinGapMinutes;
        private double? _scheduledGap;

        /// <summary>读进来以后的修正（越界的拉回来、空的补上）。从 settings.json 读也走这一步，所以要能反复调。</summary>
        public static void Normalize(ProactiveConfig c)
        {
            c.JitterMinutes = Math.Max(0, c.JitterMinutes);
            c.ActivityNudgeCooldownMinutes = Math.Max(0, c.ActivityNudgeCooldownMinutes);
            c.ActivityEventLifeMinutes = Math.Max(1, c.ActivityEventLifeMinutes);
            c.ProactiveMinGapMinutes = Math.Max(0, c.ProactiveMinGapMinutes);
            c.Drive ??= new DriveConfig();
            c.Morale ??= new MoraleConfig();
            c.Monologue ??= new MonologueConfig();
            c.Monologue.Keep = Math.Clamp(c.Monologue.Keep, 0, 1);
            c.Monologue.MinGapMinutes = Math.Max(0, c.Monologue.MinGapMinutes);
            c.Morale.AngerWords ??= new System.Collections.Generic.List<string>();
            c.Morale.PraiseWords ??= new System.Collections.Generic.List<string>();
            c.Morale.SootheWords ??= new System.Collections.Generic.List<string>();
        }

        /// <summary>解析 ScheduledTime；格式不对或为空返回 false（= 关闭）。</summary>
        public bool TryScheduled(out int hour, out int minute)
        {
            hour = minute = -1;
            var parts = (ScheduledTime ?? "").Trim().Split(':');
            return parts.Length == 2
                && int.TryParse(parts[0].Trim(), out hour) && int.TryParse(parts[1].Trim(), out minute)
                && hour is >= 0 and <= 23 && minute is >= 0 and <= 59;
        }
    }
}
