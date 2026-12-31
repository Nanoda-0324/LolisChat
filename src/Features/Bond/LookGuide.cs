#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;

namespace LolisChat.Features.Bond
{
    /// <summary>图鉴里的一格：哪件、有了没有；有了写怎么来的，没有写怎么得。</summary>
    public sealed record GuideRow(LookItem Look, bool Have, string How);

    /// <summary>图鉴：全部样子一件一格。还没到日子的节日专属不在里面：是什么、有几件都不说（见 <see cref="Stars.Stage"/>）。纯逻辑。</summary>
    public static class LookGuide
    {
        /// <param name="have">是他的了的那几件。</param>
        /// <param name="bought">用星糖换的、过节送的。</param>
        /// <param name="on">那个日子那一年是公历哪天。</param>
        /// <param name="day">那个日子叫什么。</param>
        public static IReadOnlyList<GuideRow> Rows(IEnumerable<LookItem> all, ICollection<string> have, IReadOnlyList<StarBuy> bought, int stickers, DateTime now, Func<string, int, DateTime?> on, Func<string, string?> day)
        {
            var rows = new List<GuideRow>();
            foreach (var look in all)
            {
                string days = string.Join("、", look.Days.Select(day).Where(d => d != null).Distinct());
                if (have.Contains(look.Id)) rows.Add(new GuideRow(look, true, Came(look, bought.FirstOrDefault(b => b.Id == look.Id), days)));
                else if (look.Days.Length == 0 || Stars.Stage(look, now, on) == FestiveStage.Past) rows.Add(new GuideRow(look, false, Get(look, stickers, days)));
            }
            return rows;
        }

        private static string Came(LookItem look, StarBuy? b, string days) =>
            look.At > 0 ? $"攒到 {look.At} 枚贴纸获得"
            : b == null ? "默认拥有"
            : Num.Format($"{b.At:MM-dd} ") + (b.Price > 0 ? $"用 {b.Price} 颗星糖兑换" : days + "赠送");

        private static string Get(LookItem look, int stickers, string days) =>
            look.At > 0 ? $"{look.At} 枚贴纸，还差 {Math.Max(0, look.At - stickers)}"
            : look.Price == 0 && look.Days.Length > 0 ? (days.Length > 0 ? days + "限定，" : "") + "等下次开放"
            : (days.Length > 0 ? days + "专属，" : "") + $"{look.Price} 颗";
    }
}
