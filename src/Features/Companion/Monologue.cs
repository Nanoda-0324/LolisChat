using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;
using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Companion
{
    /// <summary>
    /// 自言自语：开口欲摇中时，按心气再摇一次，决定这次是对他说还是自己嘀咕。
    /// 心气越高越常自言自语（自己哼哼、得意）；越低越想直接找他。
    /// 自言自语不等他回、不算被晾着、不扣心气；开口欲只降一部分（MonologueConfig.Keep）。
    /// </summary>
    public static class Monologue
    {
        public const string TurnTag = "monologue";

        /// <summary>这次开口变成自言自语的概率：按心气在三个锚点间线性插值，两端外取端点值。</summary>
        public static double Chance(double morale, MonologueConfig c, bool away = false)
        {
            if (c == null || !c.Enabled) return 0;
            if (away) return Math.Clamp(Chance(morale, c) + c.AwayBonus, 0, 0.95);
            double p;
            if (morale <= c.LowMorale) p = c.ChanceLow;
            else if (morale <= c.MidMorale) p = Lerp(c.ChanceLow, c.ChanceMid, (morale - c.LowMorale) / Math.Max(1e-9, c.MidMorale - c.LowMorale));
            else if (morale <= c.HighMorale) p = Lerp(c.ChanceMid, c.ChanceHigh, (morale - c.MidMorale) / Math.Max(1e-9, c.HighMorale - c.MidMorale));
            else p = c.ChanceHigh;
            return Math.Clamp(p, 0, 1);
        }

        /// <summary>填进 {mood}：心气越高越轻快；越低越蔫（或者按「心气低时的样子」：照人设、委屈、气鼓鼓、阴阳怪气）。不写样子 = 失落那套。</summary>
        public static string Mood(double morale, string style = MoraleStyle.Sad) => MoraleBand.Of(morale, style).Mutter;

        /// <summary>拼在嘀咕提示后面的一句：最近用过的开头，这次换一个。没有就返回空。</summary>
        public static string AvoidHint(IEnumerable<string> recentOpeners)
        {
            var list = (recentOpeners ?? Enumerable.Empty<string>()).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToList();
            if (list.Count == 0) return "";
            return "最近几句嘀咕是用" + string.Join("", list.Select(x => "「" + x + "」")) + "开头的，这次换个开头。";
        }

        /// <summary>记下这次的开头，只留最近 keep 个。</summary>
        public static void Remember(List<string> recent, string reply, int keep = 4)
        {
            string o = Speech.Opener(reply);
            if (recent == null || o == null) return;
            recent.Add(o);
            while (recent.Count > keep) recent.RemoveAt(0);
        }

        private static double Lerp(double a, double b, double t) => a + (b - a) * Math.Clamp(t, 0, 1);
    }

    /// <summary>proactive.json 里的 monologue 节。</summary>
    public sealed class MonologueConfig
    {
        [Setting("自言自语", Hint = "她说给自己听的话，不需要你回复")]
        public bool Enabled { get; set; } = true;
        /// <summary>三个锚点：心气 LowMorale / MidMorale / HighMorale 时自言自语的概率。</summary>
        [Setting("「心气低」的参考值", Level = SettingLevel.Lab, Min = 0, Max = 100, Hint = "只影响自言自语的概率", Keywords = "「心气低」按多少算")]
        public double LowMorale { get; set; } = 20;
        [Setting("「心气平常」的参考值", Level = SettingLevel.Lab, Min = 0, Max = 100, Keywords = "「心气平常」按多少算")]
        public double MidMorale { get; set; } = 60;
        [Setting("「心气高」的参考值", Level = SettingLevel.Lab, Min = 0, Max = 100, Keywords = "「心气高」按多少算")]
        public double HighMorale { get; set; } = 90;
        [Setting("心气低时自言自语的概率", Hint = "填 0 到 1，比如 0.5 表示 50%", Level = SettingLevel.Tune, Min = 0, Max = 1, Keywords = "心气低时嘀咕的几率")]
        public double ChanceLow { get; set; } = 0.15;
        [Setting("心气平常时自言自语的概率", Level = SettingLevel.Tune, Min = 0, Max = 1, Keywords = "心气平常时嘀咕的几率")]
        public double ChanceMid { get; set; } = 0.40;
        [Setting("心气高时自言自语的概率", Level = SettingLevel.Tune, Min = 0, Max = 1, Keywords = "心气高时嘀咕的几率")]
        public double ChanceHigh { get; set; } = 0.65;
        /// <summary>嘀咕完开口欲留下几成（对他说话是清零）。</summary>
        [Setting("自言自语后保留的开口欲比例", Hint = "0 表示清零，1 表示不变", Level = SettingLevel.Tune, Min = 0, Max = 1, Keywords = "嘀咕完开口欲还剩多少")]
        public double Keep { get; set; } = 0.4;
        /// <summary>两次自言自语之间至少隔几分钟。</summary>
        [Setting("两次自言自语的最短间隔", Unit = "分钟", Level = SettingLevel.Tune, Min = 0, Max = 240, Keywords = "两次嘀咕至少隔")]
        public double MinGapMinutes { get; set; } = 10;
        /// <summary>他不在电脑前时嘀咕几率加多少（上限 0.95）：人不在还对着他说话本来就怪。</summary>
        [Setting("你不在时，自言自语的概率增加多少", Hint = "在原来的概率上直接相加，最高 95%", Level = SettingLevel.Tune, Min = 0, Max = 0.9, Keywords = "你不在时嘀咕几率加")]
        public double AwayBonus { get; set; } = 0.30;

        /// <summary>抄一份，两次之间至少隔几分钟换成这个（分时段设置）。</summary>
        internal MonologueConfig Every(double minutes)
        {
            var c = (MonologueConfig)MemberwiseClone();
            c.MinGapMinutes = minutes;
            return c;
        }
    }
}
