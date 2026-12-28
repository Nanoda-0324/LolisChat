using System;
using System.Globalization;

namespace LolisChat.Core
{
    /// <summary>
    /// 界面上的数字一律按中文写法：小数点、百分号紧跟、千分位用逗号，不跟系统语言走
    /// （德语系统上也显示 63.3%、1,234，不是 63,3 % 和 1.234）。
    /// 用法：Num.Format($"命中率 {rate:P1}")；单个数字 x.ToString("0.0", Num.Culture)。
    /// </summary>
    public static class Num
    {
        public static readonly CultureInfo Culture = Load();

        public static string Format(FormattableString s) => s.ToString(Culture);

        private static CultureInfo Load()
        {
            try { return CultureInfo.GetCultureInfo("zh-CN"); }
            catch (CultureNotFoundException) { return CultureInfo.InvariantCulture; }   // 精简环境里没有区域数据：退回不带区域的写法，照样是小数点
        }
    }
}
