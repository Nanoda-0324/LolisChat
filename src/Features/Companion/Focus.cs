#nullable enable
using System;
using System.Globalization;
using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Companion
{
    /// <summary>番茄钟的设置（settings.json 的「focus」节）。开始、停止在设置页这张卡上、聊天框 /专心、菜单栏「专心计时」。</summary>
    [SettingsSection("focus", "陪伴", "专心计时", Summary = "番茄钟。在聊天框输入 /专心 开始，再输入一次停止。", Order = 4)]
    public sealed class FocusConfig
    {
        [Setting("单次专心时长", Unit = "分钟", Level = SettingLevel.Tune, Min = 5, Max = 180, Keywords = "专心多久")]
        public double WorkMinutes { get; set; } = 25;
        [Setting("短休息时长", Unit = "分钟", Level = SettingLevel.Tune, Min = 1, Max = 60, Keywords = "歇多久")]
        public double RestMinutes { get; set; } = 5;
        [Setting("长休息时长", Unit = "分钟", Level = SettingLevel.Tune, Min = 5, Max = 90, Keywords = "长休息多久")]
        public double LongRestMinutes { get; set; } = 15;
        [Setting("每几轮长休息一次", Unit = "轮", Level = SettingLevel.Tune, Min = 2, Max = 10, Keywords = "几轮歇一次长的")]
        public int LongEvery { get; set; } = 4;
        [Setting("专心时她安静", Hint = "只说要紧的话", Level = SettingLevel.Tune)]
        public bool Quiet { get; set; } = true;
        [Setting("计时结束时她说一句话", Costs = true, Hint = "提醒你休息，或提醒你回来继续专心", Level = SettingLevel.Tune, Keywords = "时间到她说一句")]
        public bool HerLines { get; set; } = true;
    }

    public enum FocusPhase { None, Work, Rest, LongRest, Single }

    /// <summary>番茄钟现在走到哪（存在 state\focus.json，重启接着走）。</summary>
    public sealed class FocusState
    {
        public FocusPhase Phase { get; set; }
        /// <summary>这一段到几点。</summary>
        public DateTime Until { get; set; }
        /// <summary>现在是第几轮专心（从 1 数）。</summary>
        public int Round { get; set; }
        /// <summary>这次番茄钟一共专心完了几轮、几分钟。</summary>
        public int DoneRounds { get; set; }
        public double DoneMinutes { get; set; }
        /// <summary>这一段多长（分钟，给「专心了多久」用）。</summary>
        public double Minutes { get; set; }
        public DateTime Started { get; set; }

        public bool Running => Phase != FocusPhase.None;
        public bool Focusing => Phase is FocusPhase.Work or FocusPhase.Single;
    }

    public enum FocusEventKind { WorkDone, RestDone, SingleDone, Expired }

    /// <summary>到点了：哪一段结束、专心了多久、接下来是什么。</summary>
    public sealed record FocusEvent(FocusEventKind Kind, int Round, double Minutes, FocusPhase Next, double NextMinutes, int DoneRounds, double DoneMinutes)
    {
        /// <summary>刚结束的是哪一段（错过太久、整个结束时，补报要说清停在哪）。</summary>
        public FocusPhase Ended { get; init; }
    }

    /// <summary>
    /// 番茄钟的规矩（纯逻辑）：专心 → 歇 → 专心……每 LongEvery 轮歇一次长的；也能只专心一次。
    /// VPet 关着错过了点：差得不多（不到下一段那么长）就照常切一次，差太多就当这次番茄钟结束了（不补说一串，用卡片说一次停在哪）。
    /// 点子来自官方 DemoClock 的番茄钟。线程：只在一个线程上调。
    /// </summary>
    public sealed class FocusTimer
    {
        public FocusState State { get; private set; }

        public FocusTimer(FocusState? state = null) { State = state ?? new FocusState(); }

        public void StartPomodoro(DateTime now, FocusConfig c) =>
            State = new FocusState { Phase = FocusPhase.Work, Round = 1, Started = now, Minutes = c.WorkMinutes, Until = now.AddMinutes(c.WorkMinutes) };

        public void StartSingle(DateTime now, double minutes) =>
            State = new FocusState { Phase = FocusPhase.Single, Round = 1, Started = now, Minutes = minutes, Until = now.AddMinutes(minutes) };

        /// <summary>停下；返回停之前在不在跑。</summary>
        public bool Stop() { bool was = State.Running; State = new FocusState(); return was; }

        public TimeSpan Left(DateTime now) => State.Running && State.Until > now ? State.Until - now : TimeSpan.Zero;

        /// <summary>到点就切到下一段，返回发生了什么；没到点（或者没在跑）返回 null。</summary>
        public FocusEvent? Tick(DateTime now, FocusConfig c)
        {
            var s = State;
            if (!s.Running || now < s.Until) return null;
            double late = (now - s.Until).TotalMinutes;
            switch (s.Phase)
            {
                case FocusPhase.Single:
                    Stop();
                    return late > 30 ? new FocusEvent(FocusEventKind.Expired, s.Round, s.Minutes, FocusPhase.None, 0, 1, s.Minutes) { Ended = s.Phase }
                        : new FocusEvent(FocusEventKind.SingleDone, s.Round, s.Minutes, FocusPhase.None, 0, 1, s.Minutes);
                case FocusPhase.Work:
                {
                    int done = s.DoneRounds + 1;
                    double minutes = s.DoneMinutes + s.Minutes;
                    bool longRest = c.LongEvery > 0 && done % c.LongEvery == 0;
                    double rest = longRest ? c.LongRestMinutes : c.RestMinutes;
                    if (late > rest) { Stop(); return new FocusEvent(FocusEventKind.Expired, s.Round, s.Minutes, FocusPhase.None, 0, done, minutes) { Ended = s.Phase }; }
                    State = new FocusState { Phase = longRest ? FocusPhase.LongRest : FocusPhase.Rest, Round = s.Round, Started = s.Started, DoneRounds = done, DoneMinutes = minutes, Minutes = rest, Until = now.AddMinutes(rest) };
                    return new FocusEvent(FocusEventKind.WorkDone, s.Round, s.Minutes, State.Phase, rest, done, minutes);
                }
                default:
                {
                    if (late > c.WorkMinutes) { Stop(); return new FocusEvent(FocusEventKind.Expired, s.Round, 0, FocusPhase.None, 0, s.DoneRounds, s.DoneMinutes) { Ended = s.Phase }; }
                    State = new FocusState { Phase = FocusPhase.Work, Round = s.Round + 1, Started = s.Started, DoneRounds = s.DoneRounds, DoneMinutes = s.DoneMinutes, Minutes = c.WorkMinutes, Until = now.AddMinutes(c.WorkMinutes) };
                    return new FocusEvent(FocusEventKind.RestDone, s.Round + 1, s.Minutes, FocusPhase.Work, c.WorkMinutes, s.DoneRounds, s.DoneMinutes);
                }
            }
        }

        /// <summary>这一段到点时会发生什么（提前把那句话想好用）；没在跑返回 null。不改状态。</summary>
        public FocusEvent? Upcoming(FocusConfig c) => State.Running ? new FocusTimer(State).Tick(State.Until, c) : null;

        /// <summary>给他看的一句（菜单栏、聊天页底下那行）：「专心中 · 第 2 轮，还剩 12 分钟」；没在跑是 null。</summary>
        public string? Describe(DateTime now)
        {
            var s = State;
            if (!s.Running) return null;
            string left = LeftText(now);
            return s.Phase switch
            {
                FocusPhase.Work => $"专心中 · 第 {s.Round} 轮，还剩 {left}",
                FocusPhase.Single => $"专心中 · 还剩 {left}",
                FocusPhase.LongRest => $"长休息 · 还剩 {left}",
                _ => $"休息中 · 还剩 {left}",
            };
        }

        /// <summary>实况里的一句：她知道他在专心（别打扰）还是在歇（可以陪他聊两句）。</summary>
        public string? Fragment(DateTime now)
        {
            var s = State;
            if (!s.Running) return null;
            string left = LeftText(now);
            return s.Focusing
                ? $"他开了专心计时，正在专心（{(s.Phase == FocusPhase.Work ? $"番茄钟第 {s.Round} 轮，" : "")}还剩 {left}）：他问什么就好好答，答完让他接着专心"
                : $"他专心完了 {s.DoneRounds} 轮，正在{(s.Phase == FocusPhase.LongRest ? "长" : "")}休息（还剩 {left}）：可以陪他聊两句";
        }

        private string LeftText(DateTime now)
        {
            var left = Left(now);
            return left.TotalMinutes >= 1 ? Math.Ceiling(left.TotalMinutes).ToString("0", CultureInfo.InvariantCulture) + " 分钟" : "不到 1 分钟";
        }

        /// <summary>让她说那一句的说明。</summary>
        public static string Instruction(FocusEvent e) => e.Kind switch
        {
            FocusEventKind.WorkDone => $"他开着番茄钟，刚专心完第 {e.Round} 轮（{Min(e.Minutes)}{(e.DoneRounds > 1 ? $"，今天这次一共 {e.DoneRounds} 轮" : "")}）。"
                + $"叫他起来{(e.Next == FocusPhase.LongRest ? "好好歇" : "歇")} {Min(e.NextMinutes)}，一到两句。",
            FocusEventKind.RestDone => $"他歇了一会儿，番茄钟第 {e.Round} 轮要开始了（专心 {Min(e.NextMinutes)}）。叫他回去继续，给他打打气，一句。",
            FocusEventKind.SingleDone => $"他开的专心计时到了（专心了 {Min(e.Minutes)}）。告诉他时间到了，叫他歇一会儿，一到两句。",
            _ => "",
        };

        /// <summary>没接模型、请求失败、设置关着时说的现成的话。</summary>
        public static string Fallback(FocusEvent e) => e.Kind switch
        {
            FocusEventKind.WorkDone => $"第 {e.Round} 轮专心完啦，起来歇 {Min(e.NextMinutes)}，喝口水！",
            FocusEventKind.RestDone => $"歇好了吗？第 {e.Round} 轮开始，加油！",
            FocusEventKind.SingleDone => $"时间到啦，专心了 {Min(e.Minutes)}，辛苦啦，歇会儿吧。",
            FocusEventKind.Expired => e.Ended switch
            {
                FocusPhase.Single => $"{Min(e.Minutes)}的专心计时已经结束，当时没能提醒你。",
                FocusPhase.Work => $"番茄钟第 {e.Round} 轮专心已经结束，当时没能提醒你，计时停在这里：{Total(e)}。",
                _ => $"番茄钟第 {e.Round} 轮后的休息已经结束，当时没能提醒你，计时停在这里：{Total(e)}。",
            },
            _ => "",
        };

        /// <summary>说那句时配的动作（她自己没挑时用）。</summary>
        public static string? Action(FocusEvent e) => e.Kind switch
        {
            FocusEventKind.WorkDone => e.Next == FocusPhase.LongRest ? "转圈" : "鼓掌",
            FocusEventKind.RestDone => "盯着看",
            FocusEventKind.SingleDone => "转圈",
            _ => null,
        };

        private static string Total(FocusEvent e) => $"一共专心 {e.DoneRounds.ToString(CultureInfo.InvariantCulture)} 轮、{Min(e.DoneMinutes)}";

        private static string Min(double m) => Math.Round(m).ToString("0", CultureInfo.InvariantCulture) + " 分钟";

        /// <summary>/专心 后面跟的话：空 = 番茄钟（在跑就停下）、「停」= 停下、数字 = 只专心那么多分钟（5~180）；认不出返回 null。</summary>
        public static (string kind, double minutes)? ParseArg(string? arg)
        {
            string a = (arg ?? "").Trim().Replace("分钟", "").Replace("分", "");
            if (a.Length == 0 || a is "番茄" or "番茄钟") return ("pomodoro", 0);
            if (a is "停" or "停止" or "结束" or "不专心了") return ("stop", 0);
            if (double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out double m) && m >= 5 && m <= 180) return ("single", Math.Round(m));
            return null;
        }
    }
}
