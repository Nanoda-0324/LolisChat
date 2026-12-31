using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using LolisChat.Core;

namespace LolisChat.Features.Senses
{
    /// <summary>
    /// 桌面场景感知（纯逻辑，采样由插件喂）：
    ///   场景：前台程序归成「打游戏」「写代码」「看视频」「聊天」「办公」「上网」「其他」，只用进程名和路径，不看标题；
    ///         换场景时（上一个持续 ≥20 分钟）提一次，同一场景连续 2 小时提一次。
    ///   听歌：常见播放器窗口标题里的「歌名 - 歌手」。
    ///   电脑：CPU 连续 10 分钟 ≥80% 算高负载；开机超过 12 小时每 6 小时提一次。
    /// </summary>
    public static class Scene
    {
        public const string Game = "打游戏", Code = "写代码", Video = "看视频", Chat = "聊天", Office = "办公", Web = "上网", Other = "其他";

        /// <summary>
        /// 归类：先认进程名（<see cref="AppKinds"/>），再看装在哪儿（Steam、Epic 这些游戏文件夹），都不认得、又铺满全屏的当作打游戏。
        /// 浏览器铺满全屏是在看视频。
        /// </summary>
        public static string Classify(string process, string exePath, bool fullscreen)
        {
            string p = process ?? "";
            string known = AppKinds.Of(p);
            if (known == Web && fullscreen) return Video;
            if (known != null) return known;
            if (AppKinds.InGameFolder(exePath ?? "")) return Game;
            return fullscreen && p.Length > 0 && !p.Equals("explorer", StringComparison.OrdinalIgnoreCase) ? Game : Other;
        }

        /// <summary>认得标题的播放器（进程名）。</summary>
        public static readonly string[] Players = { "cloudmusic", "QQMusic", "Spotify", "KuGou", "KwMusic", "foobar2000", "AIMP", "MusicBee" };

        /// <summary>程序自己藏着用的窗口，标题里带一串 {编号}，比如网易云的「MediaPlayer SMTC window - {…}」。</summary>
        private static readonly Regex Inner = new Regex(@"\{[0-9A-Fa-f]{8}-[0-9A-Fa-f-]{27}\}", RegexOptions.Compiled);

        /// <summary>
        /// 一个播放器的几个窗口标题里，哪个是在放的歌；都不是返回 null。
        /// 主窗口之外还有桌面歌词、迷你播放器这些，标题不是歌名，挨个看过去就跳过了。
        /// </summary>
        public static string SongIn(string process, IEnumerable<string> titles) => titles.Select(t => Song(process, t)).FirstOrDefault(s => s != null);

        /// <summary>播放器窗口标题 → 「歌名 - 歌手」；空闲/暂停时的标题（就是播放器名）返回 null，标题设成了显示文件位置的也是（那会带出他的用户名、文件夹）。</summary>
        public static string Song(string process, string title)
        {
            string t = (title ?? "").Trim();
            if (!t.Contains(" - ") || Txt.HasPath(t) || Inner.IsMatch(t)) return null;
            if (!Players.Contains(process, StringComparer.OrdinalIgnoreCase)) return null;
            return t.Length > 50 ? t.Substring(0, 50) : t;
        }

        public static string Dur(TimeSpan d) => d.TotalHours >= 1 ? $"{(int)d.TotalHours} 小时{(d.Minutes > 0 ? d.Minutes + " 分" : "")}" : $"{(int)d.TotalMinutes} 分钟";
    }

    /// <summary>场景跟踪：每分钟喂一次当前场景，返回该提的那一句（一次性）。</summary>
    public sealed class SceneTracker
    {
        public const double SwitchMinMinutes = 20, LongMinutes = 120;
        public string Current { get; private set; }
        public DateTime Since { get; private set; }
        /// <summary>离开这么久再回来，前面那段就不接着算了。</summary>
        public const double RestartAwayMinutes = 30;
        /// <summary>每分钟喂一次；隔了这么久才又来一次，是电脑睡过去了。</summary>
        public const double AsleepMinutes = 5;
        private bool _longSaid;
        private DateTime? _awayFrom, _last;

        /// <summary>重新起头（开关关过）。</summary>
        public void Reset() { Current = null; _awayFrom = _last = null; }

        /// <summary>
        /// 喂一次。away = 他不在（不在时不算场景，也不提；离开的那段时间不算进「连续」，离开久了就重新起头）。
        /// 返回要提的话或 null；pulse = 值得给开口欲加一截。
        /// </summary>
        public string Feed(string scene, DateTime now, bool away, out bool pulse)
        {
            pulse = false;
            if (_last is DateTime last)
            {
                if ((now - last).TotalMinutes > AsleepMinutes) _awayFrom ??= last;   // 睡过去的那段当作他走开了
                if (now < Since) Reset();                                            // 时钟往回拨过
            }
            _last = now;
            if (away) { _awayFrom ??= now; return null; }
            if (string.IsNullOrEmpty(scene)) return null;
            if (_awayFrom is DateTime left)
            {
                _awayFrom = null;
                if ((now - left).TotalMinutes >= RestartAwayMinutes) Current = null;
                else Since += now - left;
            }
            if (Current == null) { Current = scene; Since = now; _longSaid = false; return null; }
            if (scene == Current)
            {
                if (!_longSaid && Current != Scene.Other && (now - Since).TotalMinutes >= LongMinutes)
                {
                    _longSaid = true;
                    return $"他已经连续「{Current}」{Scene.Dur(now - Since)}了";
                }
                return null;
            }
            var lasted = now - Since;
            string from = Current;
            Current = scene; Since = now; _longSaid = false;
            if (lasted.TotalMinutes < SwitchMinMinutes || from == Scene.Other) return null;
            pulse = true;
            return scene == Scene.Other
                ? $"他刚结束「{from}」（{Scene.Dur(lasted)}），回到桌面了"
                : $"他刚从「{from}」（{Scene.Dur(lasted)}）切到「{scene}」";
        }
    }

    /// <summary>CPU 高负载判定：每分钟喂一次占用率（0~100）。</summary>
    public sealed class LoadTracker
    {
        public const double HighPercent = 80, HighMinutes = 10;
        private DateTime _highSince = DateTime.MinValue, _last = DateTime.MinValue;

        public string Feed(double cpu, DateTime now)
        {
            if (cpu < HighPercent) { _highSince = DateTime.MinValue; return null; }
            if (_highSince == DateTime.MinValue || now < _last || (now - _last).TotalMinutes > SceneTracker.AsleepMinutes) _highSince = now;   // 睡过去的那段不算在跑
            _last = now;
            double m = (now - _highSince).TotalMinutes;
            return m >= HighMinutes ? $"电脑满负荷跑了 {(int)m} 分钟了（CPU {cpu:0}%，你住在里面，脚底下有点烫）" : null;
        }
    }
}
