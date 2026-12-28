#nullable enable
using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace LolisChat.Features.Abilities
{
    /// <summary>
    /// 把随手打的时间换成规矩的写法，再交给 <see cref="SpokenTime"/> 认：「差五分四点」→「3:55」，「1h30m后」→「1小时30分钟后」，「四分之三小时」→「45分钟」。
    /// 一条规矩一行，要多认一种写法就在这里加一行；测试在 SpokenTimeTests。
    /// </summary>
    internal static class SpokenWords
    {
        private const string N = @"(?:\d+(?:\.\d+)?|[零〇一二两三四五六七八九十百]+)";
        private const string Day = "早上|早晨|清早|凌晨|上午|中午|下午|傍晚|晚上|今早|今晚|明早|明晚|夜里|半夜";
        private const string Later = @"(?=\s*(?:之|以)?后)";
        /// <summary>几分：「五分」「10分钟」「一刻」。</summary>
        private const string Bit = $@"(?:(?<n>{N})\s*分钟?|(?<k>[一两三])刻钟?)";

        private static readonly (Regex from, Func<Match, string> to)[] Rules =
        {
            // 大写数字、合写的数字；「收拾」的拾不是十
            Rule(@"(?<!收)[壹贰叁肆伍陆柒捌玖拾廿卅]+(?=\s*(?:[分点小个刻秒号日]|钟))", m => string.Concat(m.Value.Select(Plain))),
            Rule(@"廿(?=[一二三四五六七八九])", _ => "二十"),
            Rule(@"俩(?=\s*(?:小时|钟头))", _ => "两"), Rule(@"仨(?=\s*(?:小时|钟头))", _ => "三"),
            Rule(@"(?<=[两三])个?来个?(?=小时|钟头)", _ => "个"),
            // 常见错字
            Rule($@"(?<={N})分[中终种]{Later}", _ => "分钟"), Rule($@"小事{Later}", _ => "小时"), Rule(@"(?<=点)[办拌](?=\s*(?:[叫喊催提]|$))", _ => "半"),
            Rule(@"(?<=\d)[;；](?=[0-5]\d(?!\d))", _ => ":"),
            // 英文单位、上午下午
            Rule(@"(?<!\d)(?<h>\d{1,2})(?::(?<m>[0-5]\d))?\s*(?<ap>am|pm)(?![a-z])", m => (m.Groups["ap"].Value.StartsWith("a", StringComparison.OrdinalIgnoreCase) ? "上午" : "下午") + m.Groups["h"].Value + ":" + (m.Groups["m"].Success ? m.Groups["m"].Value : "00")),
            Rule(@"(?<=[\d半])\s*(?:hours?|hrs?|h)(?![a-z])", _ => "小时"),
            Rule($@"(?<=\d)\s*(?:minutes?|mins?|m(?=\s*(?:之|以)?后))(?![a-z])", _ => "分钟"),
            Rule($@"(?<=\d)\s*(?:seconds?|secs?|s{Later})(?![a-z])", _ => "秒"),
            Rule(@"(?<=[\d半一两三四五六七八九十]\s*)个钟(?!头|表|点)", _ => "个小时"),
            // 几分之几、几刻、带秒的
            Rule(@"(?<!\d)(?<a>\d)\s*/\s*(?<b>\d)\s*个?\s*(?:小时|钟头)", m => Minutes(60 * Of(m, "a") / Math.Max(1, Of(m, "b")))),
            Rule($@"(?<b>{N})分之(?<a>{N})\s*个?\s*(?:小时|钟头)", m => Minutes(60 * Of(m, "a") / Math.Max(1, Of(m, "b")))),
            Rule(@"(?<=小时|钟头)\s*(?<k>[一两三])刻钟?", m => Minutes(15 * Of(m, "k"))),
            Rule($@"(?<!点)(?<k>[一两三])刻{Later}", m => Minutes(15 * Of(m, "k"))),
            Rule($@"(?<m>{N})\s*分钟?\s*(?<s>{N})\s*秒钟?", m => Minutes(Of(m, "m") + Of(m, "s") / 60)),
            Rule($@"(?<m>{N})\s*分半钟?(?=\s*(?:之|以)?后|钟)", m => Minutes(Of(m, "m") + 0.5)),
            Rule($@"(?<m>{N})\s*分半钟", m => Minutes(Of(m, "m") + 0.5)),
            Rule($@"(?<s>{N})\s*秒钟?{Later}", m => Minutes(Of(m, "s") / 60)),
            Rule($@"半\s*分钟{Later}", _ => Minutes(0.5)),
            // 差几分几点、几点过几分
            Rule($@"差{Bit}\s*(?<day>{Day})?\s*(?<h>\d{{1,2}}|[零一二两三四五六七八九十]+)\s*点(?:钟|整)?", m => m.Groups["day"].Value + Shift(m, -1)),
            Rule($@"(?<h>\d{{1,2}}|[零一二两三四五六七八九十]+)\s*点钟?\s*[差少缺]{Bit}", m => Shift(m, -1)),
            Rule($@"(?<h>\d{{1,2}}|[零一二两三四五六七八九十]+)\s*点钟?\s*过{Bit}(?!\s*(?:之|以)?后)", m => Shift(m, +1)),
            Rule(@"(?<=点)零(?=\s*[\d一二三四五六七八九])", _ => ""),
            // 「7.30叫我」
            Rule(@"(?<![\d.])(?<h>[01]?\d|2[0-3])\.(?<m>[0-5]\d)(?=\s*(?:[叫喊催起]|提醒))", m => m.Groups["h"].Value + ":" + m.Groups["m"].Value),
            // 日子、时段的别的叫法
            Rule(@"明(?:儿个?|日)", _ => "明天"), Rule(@"后儿个?", _ => "后天"), Rule(@"大?清早|清晨|早晨", _ => "早上"), Rule(@"晌午", _ => "中午"),
        };

        public static string Plainly(string? text)
        {
            string s = (text ?? "").Replace('：', ':');
            foreach (var (from, to) in Rules) s = from.Replace(s, m => to(m));
            return s;
        }

        private static (Regex, Func<Match, string>) Rule(string pattern, Func<Match, string> to) => (new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled), to);

        private static string Plain(char c) => c switch { '廿' => "二十", '卅' => "三十", '拾' => "十", _ => "壹贰叁肆伍陆柒捌玖".IndexOf(c) is >= 0 and var i ? "一二三四五六七八九"[i].ToString() : c.ToString() };

        private static double Of(Match m, string group) => m.Groups[group].Success ? SpokenTime.Number(m.Groups[group].Value) ?? 0 : 0;

        private static string Minutes(double n) => Math.Round(n, 3).ToString(CultureInfo.InvariantCulture) + "分钟";

        /// <summary>几点差几分、过几分 → 「3:55」。一点差五分是 12:55；不写开头的零，上午下午照旧由后面判断。</summary>
        private static string Shift(Match m, int sign)
        {
            int hour = (int)Of(m, "h"), bit = (int)(m.Groups["k"].Success ? 15 * Of(m, "k") : Of(m, "n"));
            if (hour > 24 || bit is <= 0 or >= 60) return m.Value;
            if (sign > 0) return FormattableString.Invariant($"{hour}:{bit:00}");
            int before = hour is 0 or 24 ? 23 : hour == 1 ? 12 : hour - 1;
            return FormattableString.Invariant($"{before}:{60 - bit:00}");
        }
    }
}
