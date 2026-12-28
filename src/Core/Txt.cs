using System;
using System.Text.RegularExpressions;

namespace LolisChat.Core
{
    /// <summary>文字小工具，全项目共用。</summary>
    public static class Txt
    {
        private static readonly Regex Space = new Regex(@"\s+", RegexOptions.Compiled);

        /// <summary>文件夹叫什么（路径的最后一段）；盘符这样没有名字的照原样。</summary>
        public static string Folder(string path)
        {
            string t = (path ?? "").TrimEnd('\\', '/');
            int cut = t.LastIndexOfAny(new[] { '\\', '/' });
            return cut < 0 ? path ?? "" : t.Substring(cut + 1);
        }

        /// <summary>并成一行：换行和连着的空白都变成一个空格。</summary>
        public static string OneLine(string s) => Space.Replace(s ?? "", " ").Trim();

        /// <summary>最多留 n 个字，超了加「…」。</summary>
        public static string Cut(string s, int n) => s == null ? "" : s.Length <= n ? s : s.Substring(0, n) + "…";

        /// <summary>并成一行再截短（日志、列表里用）。</summary>
        public static string Brief(string s, int n) => Cut(OneLine(s), n);

        private static readonly Regex Path = new Regex(@"[A-Za-z]:[\\/]|\\|://", RegexOptions.Compiled);

        /// <summary>里面有文件路径、网址（会带出他的用户名、文件夹）。</summary>
        public static bool HasPath(string s) => s != null && Path.IsMatch(s);

        /// <summary>「周一」。</summary>
        public static string WeekDay(DateTime d) => "周" + "日一二三四五六"[(int)d.DayOfWeek];
    }
}
