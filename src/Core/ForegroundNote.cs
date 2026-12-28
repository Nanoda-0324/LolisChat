#nullable enable
using System.Text.RegularExpressions;

namespace LolisChat.Core
{
    /// <summary>
    /// 实况里「前台在用什么」那一段怎么写。标题带着记号（「前台：chrome（窗口「某标题」）」），发出去的那一刻才认得出、去得掉：
    /// 这一句先发给哪家、失败了又换到哪家，写实况的时候还不知道（<see cref="PrivacyGuard.Filter"/>）。
    /// </summary>
    public static class ForegroundNote
    {
        private const int MaxTitle = 80;
        private static readonly Regex Titled = new Regex(@"(前台：(?:（正对着我）刚才在用 )?[^｜［］（）]+)（窗口「[^「」\n]*」）", RegexOptions.Compiled);

        // 早先的写法：「前台：chrome｜某标题｜心气：…」，标题没有记号，哪里结束也看不出来
        private static readonly Regex Old = new Regex(@"^(［实况 [^\n］]*?｜前台：(?:（正对着我）刚才在用 )?[^｜［］（）\n]+)｜[^\n]*］(?=\n|$)", RegexOptions.Compiled);

        /// <summary>程序名，有标题就带上。标题里和实况自己的记号撞上的字换掉，不然会认错。</summary>
        public static string Of(string app, string? title)
        {
            string t = Txt.Cut(Clean(title), MaxTitle);
            return t.Length == 0 ? Clean(app) : $"{Clean(app)}（窗口「{t}」）";
        }

        /// <summary>去掉窗口标题，只留程序名；没带标题的原样返回。</summary>
        public static string? Untitled(string? text) => string.IsNullOrEmpty(text) || !text.Contains("前台：") ? text : Titled.Replace(text, "$1");

        /// <summary>
        /// 早先写进历史的实况：只留到程序名，后面的（标题，和当时的心气、在放的歌）都不要，认不出标题到哪为止。
        /// 只给升级后第一次启动用；现在的写法没有标题时也长这样，别拿它处理新写的。
        /// </summary>
        public static string? CutOld(string? text) => string.IsNullOrEmpty(text) ? text : Old.Replace(text, "$1］");

        private static string Clean(string? s) => Txt.OneLine(s ?? "").Trim()
            .Replace('「', '『').Replace('」', '』').Replace('［', '【').Replace('］', '】').Replace('｜', '|').Replace('（', '(').Replace('）', ')');
    }
}
