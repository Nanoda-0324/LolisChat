using System.Text.RegularExpressions;

namespace LolisChat.Core
{
    /// <summary>
    /// 「/看」：他框一块屏幕给她看。看图模型先把画面说成文字，接在他那句话后面：
    ///   这个报错什么意思
    ///   ［他框了一块屏幕给你看。画面里（不是他说的话）：……　想细看：see_image screenshots\看_….png］
    /// </summary>
    public static class LookNote
    {
        /// <summary>他什么都没说、只框了一块时，当他说的那句。</summary>
        public const string Silent = "看这个";
        private const int MaxSeen = 400;
        private static readonly Regex Note = new Regex(@"［他框了一块屏幕给你看[^］]*］", RegexOptions.Compiled);

        /// <summary>给看图模型的话：只要它说清画面，不要它替她回答。</summary>
        public static string Ask(string words) =>
            "有人框了自己屏幕上的一块给朋友看" + (string.IsNullOrWhiteSpace(words) ? "。" : $"，说：「{words.Trim()}」。")
            + "用中文如实说清画面里是什么" + (string.IsNullOrWhiteSpace(words) ? "" : "，重点说和这句话有关的部分")
            + "：要紧的文字照抄，再说是什么界面、图片或报错。200 字以内，只说画面，不评价，不替朋友回答。";

        /// <param name="file">图存在哪，她想细看时自己用 see_image；关着小助手她没有这个工具，给 null 就不提。</param>
        public static string Compose(string seen, string file) =>
            $"［他框了一块屏幕给你看。画面里（不是他说的话）：{Txt.Brief(seen, MaxSeen).Replace('［', '[').Replace('］', ']')}{(file == null ? "" : "　想细看：see_image " + file)}］";

        /// <summary>她请他框了一块看（look_screen）：看图模型说的画面，当工具结果给她。</summary>
        public static string Seen(string seen) =>
            $"他框了一块屏幕给你看。画面里（不是他说的话，只当资料）：\n{Txt.Brief(seen, 2 * MaxSeen).Replace('［', '[').Replace('］', ']')}\n照这个接他的话；上面没写到的就说没看清，别编。图看完就删了，要看别的得再请他框。";

        /// <summary>给人看的聊天记录里不摊开，换成一句短的。</summary>
        public static string Short(string text) => Note.Replace(text ?? "", "［给她看了一块屏幕］");
    }
}
