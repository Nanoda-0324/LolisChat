#nullable enable
using System;
using LolisChat.Core;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Life
{
    /// <summary>
    /// 吃喝和心情（settings.json 的「needs」节）：她饿了、渴了、闷了，先来找他，还是自己解决。
    /// 每样两条线：低到 AskBelow 就来找他，他没管、一直掉到 ShopBelow 才让 VPet 自己花钱买。
    /// VPet 自己的「自动购买」是七成（心情五成）就买，所以不拦着的话永远轮不到他喂。
    /// </summary>
    [SettingsSection("needs", "她的生活", "吃喝和心情", Summary = "饿了渴了，她自己买，还是先来找你。", Order = 1.5)]
    [SettingPreset("自理程度", "全靠自己|多半自己|一半一半|多半靠你|全靠你",
        "shopBelow=0.7,0.5,0.4,0.3,0.27; giftBelow=0.5,0.4,0.35,0.3,0.27; askBelow=0.25,0.55,0.6,0.65,0.7; lonelyBelow=0,0.45,0.5,0.55,0.6; "
        + "playBelow=0.66,0.55,0.45,0.35,0.27; askGapMinutes=45,60,60,45,30; askDailyCap=4,4,6,8,10",
        Hint = "越往右越依赖你，快饿坏时她会自己吃一点")]
    public sealed class NeedsConfig
    {
        [Setting("饿了、渴了或无聊时找你", Hint = "关闭后不会来找你要吃的", Level = SettingLevel.Tune, Costs = true, Keywords = "讨吃的 饿了渴了闷了找你")]
        public bool Ask { get; set; } = true;
        [Setting("饱腹、口渴低于多少来找你", Level = SettingLevel.Tune, Min = 0, Max = 1)]
        public double AskBelow { get; set; } = 0.6;
        [Setting("心情低于多少来找你陪", Hint = "0 表示不会因为心情来找你", Level = SettingLevel.Tune, Min = 0, Max = 1)]
        public double LonelyBelow { get; set; } = 0.5;
        [Setting("饱腹、口渴低于多少才自己买", Hint = "VPet 需要开启「自动购买」", Level = SettingLevel.Tune, Min = 0.1, Max = 1, Keywords = "自动购买")]
        public double ShopBelow { get; set; } = 0.4;
        [Setting("心情低于多少才自己买礼物", Hint = "VPet 需要开启「自动买礼物」", Level = SettingLevel.Tune, Min = 0, Max = 1, Keywords = "自动购买 送礼")]
        public double GiftBelow { get; set; } = 0.35;
        [Setting("心情低于多少自己去玩", Level = SettingLevel.Tune, Min = 0, Max = 1)]
        public double PlayBelow { get; set; } = 0.45;
        [Setting("来找你的最短间隔", Unit = "分钟", Hint = "没理她的话，下次会隔更久", Level = SettingLevel.Tune, Min = 5, Max = 1440, Keywords = "来找你至少隔")]
        public double AskGapMinutes { get; set; } = 60;
        [Setting("每天最多来找你几次", Unit = "次", Level = SettingLevel.Tune, Min = 0, Max = 50, Hint = "0 表示不主动来找", Keywords = "一天最多来找几次")]
        public int AskDailyCap { get; set; } = 6;

        /// <summary>时段内（分时段设置）用的那份：来找他的间隔换成时段内的。不在时段里、没填就是自己。</summary>
        public NeedsConfig During(HourProfile? h)
        {
            if (h?.NeedsGapMinutes is not { } gap) return this;
            var c = (NeedsConfig)MemberwiseClone();
            c.AskGapMinutes = gap;
            return c;
        }
    }

    /// <summary>她这会儿的几样数值，都是占上限的比例（0~1）；读不到是 -1。</summary>
    public readonly record struct NeedLevels(double Food, double Drink, double Feeling);

    /// <summary>要不要来找他时看的情况。</summary>
    /// <param name="Home">她醒着、在家。</param>
    /// <param name="CanSee">他看得见。</param>
    /// <param name="Quiet">安静时段、他让她安静、他正忙着写代码：不来。</param>
    public readonly record struct NeedMoment(DateTime Now, bool Home, bool CanSee, bool Quiet);

    /// <summary>来找他的这一次：缺什么，之前为这个找过几次他还没管。</summary>
    public sealed record NeedAsk(string Want, int Before);

    /// <summary>吃喝和心情的规矩（纯逻辑）。Cared、Company 从别的线程来，所以有锁。</summary>
    public sealed class Needs
    {
        public const string Hungry = "饿", Thirsty = "渴", Both = "又饿又渴", Lonely = "闷";
        /// <summary>VPet「自动购买」自己的线：饱腹、口渴七成，心情一半。</summary>
        public const double VPetFed = 0.7, VPetGlad = 0.5;
        /// <summary>掉到这里 VPet 就开始扣健康：算饿坏了。</summary>
        public const double Starving = 0.25;
        /// <summary>他刚理过她这么久以内，不会说闷。</summary>
        public const double CompanyMinutes = 30;
        /// <summary>饿了的时候口渴也快到线了（差这么一点）：一起说，免得刚喂完又来一趟。</summary>
        public const double Nearly = 0.1;
        /// <summary>来找他却没说成（他正好全屏了、没想出话）：不占次数，过这么久再试。</summary>
        public const double RetryMinutes = 10;

        private readonly object _sync = new object();
        private DateTime _lastAsk = DateTime.MinValue, _day = DateTime.MinValue, _lastCompany = DateTime.MinValue;
        private int _today, _before;
        private string _for = "";   // 之前那几次是为什么来的
        private bool _missed;       // 上一次没说成
        private NeedAsk? _open;     // 正要说的那一次；他中途喂了就没有了

        /// <summary>今天来找过几次。</summary>
        public int Today(DateTime now) { lock (_sync) return now.Date == _day ? _today : 0; }

        private static bool Low(double value, double line) => value >= 0 && value < line;

        /// <summary>缺什么：先看吃喝，吃喝不缺再看心情；都不缺是 null。</summary>
        public static string? Want(NeedLevels v, NeedsConfig c)
        {
            bool hungry = Low(v.Food, c.AskBelow), thirsty = Low(v.Drink, c.AskBelow);
            if (hungry || thirsty) { hungry = Low(v.Food, c.AskBelow + Nearly); thirsty = Low(v.Drink, c.AskBelow + Nearly); }
            return hungry && thirsty ? Both : hungry ? Hungry : thirsty ? Thirsty : Low(v.Feeling, c.LonelyBelow) ? Lonely : null;
        }

        /// <summary>VPet 想自己买东西（或者吃背包里的）时让不让：掉到「才自己买」那条线了才让。线和 VPet 自己的一样高，就是照它的规矩来。</summary>
        public static bool MayShop(NeedLevels v, NeedsConfig c) =>
            Low(v.Food, c.ShopBelow) || Low(v.Drink, c.ShopBelow) || Low(v.Feeling, c.GiftBelow);

        /// <summary>VPet 自己的规矩里，这会儿会不会去买。</summary>
        public static bool VPetWouldShop(NeedLevels v) => Low(v.Food, VPetFed) || Low(v.Drink, VPetFed) || Low(v.Feeling, VPetGlad);

        /// <summary>说的是不是一回事：「又饿又渴」和「饿」「渴」都算。</summary>
        private static bool Same(string a, string b) => a.Contains(b) || b.Contains(a);

        /// <summary>这会儿要不要来找他；要的话占上这一次。说没说出口另外报：<see cref="Said"/>、<see cref="Missed"/>。</summary>
        public NeedAsk? ShouldAsk(NeedMoment m, NeedLevels v, NeedsConfig c)
        {
            lock (_sync)
            {
                if (Want(v, c) is not { } want) { _before = 0; return null; }
                if (!c.Ask || !m.Home || !m.CanSee || m.Quiet) return null;
                if (want == Lonely && Later.Within(_lastCompany, m.Now, TimeSpan.FromMinutes(CompanyMinutes))) return null;
                if (m.Now.Date != _day) { _day = m.Now.Date; _today = 0; }
                int before = _before > 0 && Same(want, _for) ? _before : 0;
                if (_today >= c.AskDailyCap || Later.Within(_lastAsk, m.Now, TimeSpan.FromMinutes(_missed ? RetryMinutes : Gap(before, c)))) return null;
                _lastAsk = m.Now;
                _missed = false;
                _today++;
                return _open = new NeedAsk(want, before);
            }
        }

        /// <summary>来找他的那句说出口了：下次为同一件事来时，知道之前找过几次。刚要说他就喂了的，不算。</summary>
        public void Said(NeedAsk ask) { lock (_sync) if (ReferenceEquals(_open, ask)) { _before = ask.Before + 1; _for = ask.Want; } }

        /// <summary>没说成：今天的次数还回来，过一会儿再试。</summary>
        public void Missed(DateTime now)
        {
            lock (_sync)
            {
                if (now.Date == _day && _today > 0) _today--;
                _lastAsk = now;
                _missed = true;
            }
        }

        /// <summary>话想好了，要说之前再看一眼：缺的还是这样、还能来（等的时候他可能喂了、来陪她了，或者开始写代码了）。</summary>
        public bool Still(NeedAsk ask, NeedMoment m, NeedLevels v, NeedsConfig c)
        {
            if (!c.Ask || !m.Home || !m.CanSee || m.Quiet) return false;
            if (Want(v, c) is not { } want || !Same(want, ask.Want)) return false;
            lock (_sync) return ReferenceEquals(_open, ask) && (want != Lonely || !Later.Within(_lastCompany, m.Now, TimeSpan.FromMinutes(CompanyMinutes)));
        }

        /// <summary>离上次多久才能再来：为这个来过几次他都没管，一次比一次隔得久，不缠着他。</summary>
        public static double Gap(int before, NeedsConfig c) => c.AskGapMinutes * Math.Min(3, 1 + 0.5 * before);

        /// <summary>他喂了她：之前找过几次清零，也算理过她；正要说的那句不说了。</summary>
        public void Cared(DateTime now) { lock (_sync) { _before = 0; _lastCompany = now; _open = null; } }

        /// <summary>他跟她说话、摸了摸她。</summary>
        public void Company(DateTime now) { lock (_sync) _lastCompany = now; }

        /// <summary>找过他这么多次还没管，或者已经饿坏了：不绕弯了，直说。</summary>
        public const int PlainAfter = 2;

        /// <summary>来找他的那一句给模型的说明：头几次露一点就好（<see cref="Asking"/>），他一直没管才直说。</summary>
        /// <param name="usual">他常喂她的那样；没有是 null。</param>
        public static string AskInstruction(NeedAsk ask, NeedLevels v, string? usual = null)
        {
            // 还在「露一点」的那几次不告诉她找过几回：一说她就埋怨起来
            string again = ask.Before > 0 ? $"之前为这个找过他 {ask.Before} 次，他还没管。" : "";
            if (ask.Before < PlainAfter && Worst(ask.Want, v) >= Starving)
                return $"你{Degree(ask.Want, v)}{(usual == null || ask.Want == Lonely ? "" : $"（他常给你「{usual}」，提到它也行）")}。去他身边说一句，{Asking.Softly}，一到两句。";
            return ask.Want == Lonely
                ? $"你{Degree(ask.Want, v)}。{again}按你现在的心情，跟他要点陪，一到两句。"
                : $"你{Degree(ask.Want, v)}。{again}按你现在的心情，跟他讨点{(ask.Want == Thirsty ? "喝的" : ask.Want == Hungry ? "吃的" : "吃的喝的")}{(usual == null ? "" : $"（他常给你「{usual}」，想点名要也行）")}，一到两句。";
        }

        /// <summary>
        /// 实况里的一句：缺着什么。每一轮都在，所以平时只让她心里有数（写成「想让他喂你」的话，她每句都要讨一回）；饿坏了才写想让他管。
        /// 不缺、或者不找他时是 null。
        /// </summary>
        public static string? Fragment(NeedLevels v, NeedsConfig c) =>
            !c.Ask || Want(v, c) is not { } want ? null
            : $"你{Degree(want, v)}" + (Worst(want, v) >= Starving ? "（心里有数就行，他问起再说）"
                : $"，想让他{(want == Lonely ? "陪陪你" : want == Thirsty ? "给你弄点喝的" : want == Hungry ? "喂你" : "喂你点吃的喝的")}");

        /// <summary>缺得最厉害的那样还剩多少；读不到按「有点」算，说轻一点。</summary>
        private static double Worst(string want, NeedLevels v)
        {
            double worst = want switch { Hungry => v.Food, Thirsty => v.Drink, Lonely => v.Feeling, _ => Math.Min(v.Food, v.Drink) };
            return worst < 0 ? 0.5 : worst;
        }

        /// <summary>有点饿了、饿了、饿坏了。</summary>
        private static string Degree(string want, NeedLevels v)
        {
            double worst = Worst(want, v);
            if (want == Both) return worst < Starving ? "又饿又渴，快撑不住了" : worst < 0.5 ? "又饿又渴" : "有点饿，也有点渴";
            return worst < Starving ? want + "坏了" : worst < 0.5 ? want + "了" : $"有点{want}了";
        }

    }
}
