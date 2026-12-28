#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;

namespace LolisChat.Features.Bond
{
    /// <summary>「我们听过的歌」里的一首。</summary>
    public sealed class SongEntry
    {
        /// <summary>「歌名 - 歌手」（感知那边认出来的原样）。</summary>
        public string Title { get; set; } = "";
        public DateTime FirstAt { get; set; }
        public DateTime LastAt { get; set; }
        /// <summary>一起听了多少分钟。</summary>
        public double Minutes { get; set; }
        /// <summary>听过几回（中间断开 10 分钟以上算新的一回）。</summary>
        public int Times { get; set; }
        /// <summary>上次在实况里提醒她「这首你们听过好几回了」是哪天（一首歌一天最多提一次）。</summary>
        public string? HintDay { get; set; }
    }

    public sealed class SongBookState
    {
        public List<SongEntry> Songs { get; set; } = new List<SongEntry>();
        /// <summary>一共一起听了多少分钟。歌只留最近的 <see cref="SongBook.Keep"/> 首，光把它们加起来会越听越少；旧记录里没有这一项，用 <see cref="SongBook.Total"/> 取。</summary>
        public double? TotalMinutes { get; set; }
    }

    /// <summary>
    /// 一起听歌：真正在播的歌（他在电脑前、那个播放器真的在出声）记进「我们听过的歌」——一起听了多久、听过几回。
    /// 同一首听过好几回了，她第一次在那天听到时实况里会提一句，让她能偶尔聊聊这首歌。纯逻辑，状态由插件层存盘。
    /// </summary>
    public static class SongBook
    {
        public const double NewTimeAfterMinutes = 10;
        /// <summary>听过几回以后才提醒她「这首你们听过好多回了」。</summary>
        public const int HintAfterTimes = 3;
        public const int Keep = 300;

        /// <summary>这一分钟在放这首歌（他也在）：记上。返回这一首。</summary>
        public static SongEntry Record(SongBookState s, string title, DateTime now, double minutes)
        {
            title = title.Trim();
            s.TotalMinutes = Total(s) + Math.Max(0, minutes);
            var e = s.Songs.FirstOrDefault(x => string.Equals(x.Title, title, StringComparison.OrdinalIgnoreCase));
            if (e == null)
            {
                e = new SongEntry { Title = title, FirstAt = now, LastAt = now, Times = 1 };
                s.Songs.Add(e);
                if (s.Songs.Count > Keep) s.Songs.Remove(s.Songs.OrderBy(x => x.LastAt).First());
            }
            else if ((now - e.LastAt).TotalMinutes >= NewTimeAfterMinutes) e.Times++;
            e.LastAt = now;
            e.Minutes += Math.Max(0, minutes);
            return e;
        }

        /// <summary>一共一起听了多少分钟（旧记录没有总数：拿还留着的那些加起来当底）。</summary>
        public static double Total(SongBookState s) => s.TotalMinutes ?? s.Songs.Sum(x => x.Minutes);

        /// <summary>听得最多的几首（按一起听的分钟数）。早先记下的、标题其实是文件位置的不拿出来：会带出他的用户名、文件夹。</summary>
        public static List<SongEntry> Top(SongBookState s, int n) => s.Songs.Where(x => !Txt.HasPath(x.Title)).OrderByDescending(x => x.Minutes).ThenByDescending(x => x.LastAt).Take(n).ToList();

        /// <summary>
        /// 实况里提一句（只在这首确实在放的时候）：「这首《…》你们一起听过 5 回了（不用每次都说）」。
        /// 一首歌一天最多提一次；回数不够返回 null。dayKey 是今天（按早上 4 点分天）。
        /// </summary>
        public static string? Hint(SongBookState s, string? playing, string dayKey)
        {
            if (string.IsNullOrWhiteSpace(playing)) return null;
            var e = s.Songs.FirstOrDefault(x => string.Equals(x.Title, playing.Trim(), StringComparison.OrdinalIgnoreCase));
            if (e == null || e.Times < HintAfterTimes || e.HintDay == dayKey) return null;
            e.HintDay = dayKey;
            return $"他在放的《{e.Title}》你们一起听过 {e.Times} 回了（第一次是 {e.FirstAt:MM-dd}；想聊就聊两句这首歌，不用每次都提）";
        }

        /// <summary>「2 小时 10 分」「35 分钟」。</summary>
        public static string Duration(double minutes)
        {
            int total = (int)Math.Round(minutes);
            if (total < 60) return $"{Math.Max(1, total)} 分钟";
            int h = total / 60, m = total % 60;
            return m == 0 ? $"{h} 小时" : $"{h} 小时 {m} 分";
        }
    }
}
