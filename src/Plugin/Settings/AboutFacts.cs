#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Bond;
using LolisChat.Features.Play;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Settings;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 「关于 LolisChat」里的数从哪来：{节.项} 是他现在的设置（{安静时段} 是那份档案现在的时间），{=名字} 是写在程序里的规矩，登记在这里。
    /// 新加一条规矩想写进说明：这里加一行，about.md 里用它的名字。
    /// </summary>
    internal static class AboutFacts
    {
        public static readonly IReadOnlyDictionary<string, string> Fixed = new Dictionary<string, string>
        {
            ["今日委托心气"] = Num(QuestBook.DoneReward(new Quest { Daily = true }).Morale),
            ["小委托心气"] = Num(QuestBook.DoneReward(new Quest()).Morale),
            ["贴贴心气"] = Num(QuestBook.CuddleReward.Morale),
            ["委托过期心气"] = Num(-QuestBook.ExpiredReward(new Quest()).Morale),
            ["小游戏心气"] = Num(PlayLog.Morale),
            ["小游戏每天"] = Num(PlayLog.RewardsPerDay),
            ["心愿换新天数"] = Num(Wishlist.RefreshDays),
            ["心愿歇几天"] = Num(Wishlist.RestDaysAfterFulfilled),
            ["心愿提起小时"] = Num(Wishlist.MentionEveryHours),
            ["星糖今日"] = Num(Stars.Daily),
            ["星糖小委托"] = Num(Stars.Small),
            ["星糖小委托每天"] = Num(Stars.SmallPerDay),
            ["星糖每周"] = Num(Stars.Week),
            ["星糖里程碑"] = Num(Stars.Milestone),
            ["星糖心愿"] = string.Join(" / ", new[] { 0, 0.3, 0.6, 0.9 }.Select(Stars.Wish)) + " 颗",
            ["里程碑小时"] = string.Join(" / ", Milestones.Lines.First(l => l.Key == Milestones.Company).Steps),
            ["预算主动"] = Cap(CostKind.Proactive),
            ["预算小请求"] = Cap(CostKind.Side),
            ["预算看图"] = Cap(CostKind.Vision),
            ["预算出图"] = Cap(CostKind.Image),
            ["预算搜索"] = Cap(CostKind.Search),
        };

        /// <summary>大括号里的那个名字 → 写成什么；没有这一项是 null。current：某一节现在的设置。</summary>
        public static string? Value(string hole, IEnumerable<(SectionDescriptor section, SettingDescriptor setting)> settings, Func<SectionDescriptor, object?> current)
        {
            if (hole.StartsWith('=')) return Fixed.GetValueOrDefault(hole.Substring(1));
            if (hole == QuietHours)
            {
                var hours = settings.Select(x => x.section).FirstOrDefault(s => s.Type == typeof(HoursSettings));
                if (hours == null || current(hours) is not HoursSettings h) return null;
                return h.Enabled && h.Find(HourProfile.QuietId) is { Enabled: true } quiet ? quiet.When() : "已关闭";
            }
            bool percent = hole.EndsWith('%');
            string path = percent ? hole[..^1] : hole;
            var (section, setting) = settings.FirstOrDefault(x => string.Equals(x.section.Key + "." + x.setting.Path, path, StringComparison.OrdinalIgnoreCase));
            if (setting == null || current(section) is not { } root) return null;
            object? value = setting.GetValue(root);
            if (percent) return Num(Convert.ToDouble(value, CultureInfo.InvariantCulture) * 100) + "%";
            return setting.Display(value).Split('（')[0];   // 选项的显示名后面跟着括号解释的，只要前面那截
        }

        /// <summary>安静时段那份档案现在是几点到几点。</summary>
        private const string QuietHours = "安静时段";

        private static string Num(double x) => Core.Num.Format($"{x:0.##}");

        private static string Cap(CostKind kind) => Num(BudgetBook.DefaultCap(BudgetLevel.Balanced, kind));
    }
}
