#nullable enable
using System.Globalization;

namespace LolisChat.Core
{
    /// <summary>
    /// VPet 版本号的两种写法互转：整数（info.lps 里的 gamever、ver，比如 11083）和文字（1.10.83）。
    /// 整数转文字跟 VPet 自己的 INTtoVER 是同一个算法。
    /// </summary>
    public static class GameVersion
    {
        public static string Text(int ver) => ver < 10000
            ? string.Format(CultureInfo.InvariantCulture, "{0}.{1:00}", ver / 100, ver % 100)
            : string.Format(CultureInfo.InvariantCulture, "{0}.{1}.{2:00}", ver / 10000, ver % 10000 / 100, ver % 100);

        /// <summary>「1.10.83」→ 11083；认不出来是 null（少于三段、不是数字、中间两段超过 99）。</summary>
        public static int? Number(string? text)
        {
            var parts = (text ?? "").Trim().TrimStart('v', 'V').Split('.');
            if (parts.Length < 3) return null;
            if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int major)
                || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int minor)
                || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int patch)
                || minor > 99 || patch > 99) return null;
            return major * 10000 + minor * 100 + patch;
        }
    }
}
