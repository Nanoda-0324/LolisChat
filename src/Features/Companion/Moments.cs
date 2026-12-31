using System;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.Time;

namespace LolisChat.Features.Companion
{
    /// <summary>
    /// 心气的几件小事（settings.json 的「moments」节，和心气在同一张卡）。点子来自创意工坊「情绪对话」，按 LolisChat 的方式重写：
    /// 台词不用固定的词库，交给模型按人设和「心气低时的样子」写。
    /// </summary>
    [SettingsSection("moments", "陪伴", "心气", Order = 1.5)]
    public sealed class MomentsConfig
    {
        /// <summary>他在电脑前时她吃到东西：算理她，心气小涨（礼物、零食多一点）。</summary>
        [Setting("喂她也算理她", Hint = "喂她会增加心气，也不算冷落她", Level = SettingLevel.Tune)]
        public bool Feed { get; set; } = true;
        [Setting("每次投喂增加的心气", Hint = "零食、礼物加得更多", Level = SettingLevel.Lab, Min = 0, Max = 20, Keywords = "喂一次加")]
        public double FeedGain { get; set; } = 2;
        [Setting("投喂加分的最短间隔", Unit = "分钟", Level = SettingLevel.Lab, Min = 0, Max = 240, Keywords = "喂食加分至少隔")]
        public double FeedCooldownMinutes { get; set; } = 10;
        /// <summary>VPet 没说是谁喂的时候（别的 mod 喂的）：吃到东西前多少秒内他动过键鼠，才算他喂的。</summary>
        [Setting("投喂前多少秒内用过键盘鼠标，算你喂的", Unit = "秒", Level = SettingLevel.Lab, Min = 1, Max = 600, Hint = "VPet 没有记录是谁喂的时，按这个判断", Keywords = "算你喂的：之前多少秒内动过键鼠")]
        public double FedWithinSeconds { get; set; } = 20;

        /// <summary>心气掉进更低的一档（平常以下）时，她嘀咕一句（「情绪对话」里的「入口台词」）。</summary>
        [Setting("心气降档时自言自语一句", Level = SettingLevel.Tune, Costs = true, Keywords = "心气掉档时嘀咕一句")]
        public bool BandLine { get; set; } = true;
        [Setting("心气降档时自言自语的最短间隔", Unit = "分钟", Level = SettingLevel.Lab, Min = 0, Max = 1440, Keywords = "掉档嘀咕至少隔")]
        public double BandLineGapMinutes { get; set; } = 120;
    }

    /// <summary>喂食、掉档这两件事的规矩（纯逻辑，陪伴模块每分钟问一次）。线程：只在一个线程上调。</summary>
    public sealed class Moments
    {
        private DateTime _lastBandLine = DateTime.MinValue;
        private double _lastBandFrom = double.NaN;

        /// <summary>按吃的种类给的倍数（VPet 的 FoodType：Meal、Snack、Drink、Functional、Drug、Gift……）。</summary>
        public static double FoodFactor(string type) => (type ?? "") switch
        {
            "Gift" => 2.5,
            "Snack" => 1.5,
            "Drug" => 0.5,
            _ => 1,
        };

        /// <summary>
        /// 这一口是不是他喂的。VPet 报了来源就按来源：他在商店里买、用的（betterbuy）算；VPet 饿了渴了自己买的（autoitem、autofeel）、
        /// 联机好友喂的（friend）不算。别的来源（别的 mod 喂的、没报来源的）退回老办法：吃到之前 withinSeconds 秒内他动过键鼠。
        /// 光看键鼠不够：他在打游戏、打字时键鼠一直在动，VPet 自己买的也会被算成他喂的。
        /// </summary>
        public static bool ByHim(string source, double idleSeconds, double withinSeconds)
        {
            string s = (source ?? "").Trim().ToLowerInvariant();
            if (s == "betterbuy") return true;
            if (s.StartsWith("auto") || s == "friend") return false;
            return idleSeconds >= 0 && idleSeconds <= withinSeconds;
        }

        /// <summary>喂这一口算不算理她（心气小涨、被喂的反应）：「喂她也算理她」开着，而且是他喂的（<see cref="ByHim"/>）。</summary>
        public static bool FedByHim(string source, double idleSeconds, MomentsConfig c) => c.Feed && ByHim(source, idleSeconds, c.FedWithinSeconds);

        /// <summary>
        /// 心气刚掉进更低的一档（而且是平常以下）：返回那一档，要嘀咕一句；没掉、往上走、隔得不够都返回 null。
        /// 第一拍只记下现在在哪档，不算掉。
        /// </summary>
        /// <param name="canSay">这会儿能不能说（她睡着、安静时段、他在写代码不行）；不能说的不占冷却。</param>
        public MoraleBand BandDropped(DateTime now, double morale, string style, MomentsConfig c, Func<bool> canSay = null)
        {
            var band = MoraleBand.Of(morale, style);
            double was = _lastBandFrom;
            _lastBandFrom = band.From;
            if (double.IsNaN(was) || band.From >= was || band.From >= MoraleBand.NormalFrom) return null;
            if (!c.BandLine || Later.Within(_lastBandLine, now, TimeSpan.FromMinutes(c.BandLineGapMinutes))) return null;
            if (canSay?.Invoke() == false) return null;
            _lastBandLine = now;
            return band;
        }

        /// <summary>掉档那一句给模型的说明（自己嘀咕，不是对他说）。</summary>
        public static string BandInstruction(MoraleBand band, string reason) =>
            "你心情刚差了一截" + (string.IsNullOrWhiteSpace(reason) ? "" : $"（{reason}）") + $"：{band.Mutter}。带着这股情绪自己嘀咕一句，十几个字。不想出声只回「…」。";
    }
}
