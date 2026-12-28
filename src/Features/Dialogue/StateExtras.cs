using System;
using LolisChat.Core;

namespace LolisChat.Features.Dialogue
{
    /// <summary>离开标记的判断结果。</summary>
    public struct AwayStatus
    {
        public bool Away;
        public DateTime At;
        /// <summary>标记已作废（脏数据、超时、他回来了），调用方把文件删掉。</summary>
        public bool Delete;
    }

    /// <summary>
    /// 实况补全的纯逻辑：困倦度（越晚越困）、离开标记、回复模式（详尽时才出现）、前台窗口开关。
    /// 都是拼进每轮那一行实况的短片段，不进 system，不影响缓存。
    /// </summary>
    public static class StateExtras
    {
        public const double AwayIdleToleranceSeconds = 30;
        public const double AwayGraceSeconds = 60;
        public const double AwayMaxHours = 12;

        /// <summary>夜越深越迷糊。白天返回 null。</summary>
        public static string Nightly(DateTime now)
        {
            int h = now.Hour;
            string s =
                h == 22 ? "快到点了，开始有点倦，还撑得住" :
                h >= 23 || h < 1 ? "刚开始犯困，嘴还硬，句子变短、容易走神" :
                h < 3 ? "困得厉害，反应慢半拍，别讲长句" :
                h < 5 ? "已经迷糊了，半梦半醒，几个字也够" :
                h < 7 ? "天快亮了还没睡，困过头，说话软下来" : null;
            return s == null ? null : "困倦：" + s;
        }

        /// <summary>写进 away.txt 的那一行：熄屏那一刻的本地时间。</summary>
        public static string AwayMarker(DateTime at) => at.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>
        /// away.txt：熄屏标记，一行本地时间，可带「|…」。/2 内置熄屏时 mod 自己写（<see cref="AwayMarker"/>）；
        /// 自己的熄屏脚本也可以写它，回来时删掉也行、不删也行。
        /// 自己兜底：读不出时间 → 作废；超过 12 小时、或者记的是以后的时间（时钟往回拨过）→ 作废；灭屏 1 分钟后键鼠 30 秒内动过 → 当他回来了，作废。
        /// </summary>
        public static AwayStatus Away(string content, DateTime now, double idleSeconds)
        {
            if (content == null) return default;
            string stamp = content.Trim();
            int bar = stamp.IndexOf('|');
            if (bar >= 0) stamp = stamp.Substring(0, bar).Trim();
            if (!DateTime.TryParse(stamp, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out DateTime at)) return new AwayStatus { Delete = true };
            double age = (now - at).TotalSeconds;
            if (age > AwayMaxHours * 3600 || age < -AwayGraceSeconds) return new AwayStatus { Delete = true };
            if (age > AwayGraceSeconds && idleSeconds < AwayIdleToleranceSeconds) return new AwayStatus { Delete = true };
            return new AwayStatus { Away = true, At = at };
        }

        /// <summary>没息屏、但好久没动键鼠：多半不在电脑前。不到 awayMinutes 返回 null。</summary>
        public static string IdleAwayFragment(double idleSeconds, double awayMinutes) =>
            idleSeconds >= awayMinutes * 60
                ? "他好一阵没碰键鼠了，多半不在电脑前：说的话要等他回来才看得到"
                : null;

        public const string AwayFragment =
            "他熄屏走了，人不在，屏幕是黑的：你说的话要等他回来才看得到";

        /// <summary>reply_mode.txt 写 verbose / detail / 详尽 / 详细 → 详尽；其余是默认精简，不占实况。</summary>
        public static string ReplyMode(string text)
        {
            string m = (text ?? "").Trim().ToLowerInvariant();
            bool verbose = m.Contains("verbose") || m.Contains("detail") || m.Contains("详尽") || m.Contains("详细");
            return verbose ? "回复：详尽（他要过细节：再困也讲清楚，可以铺开讲，步骤一行一步；他说切回精简就切回）" : null;
        }

        /// <summary>foreground.txt 写 off / 关 / 0 / false → 不报前台窗口。</summary>
        public static bool ForegroundOff(string text)
        {
            string s = (text ?? "").Trim().ToLowerInvariant();
            return s.Contains("off") || s.Contains("关") || s == "0" || s == "false";
        }
    }
}
