#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LolisChat.Kernel.Journal;

namespace LolisChat.Features.Play
{
    /// <summary>玩过几局、他赢了几局。</summary>
    public sealed class PlayTally
    {
        public int Played { get; set; }
        public int Won { get; set; }
    }

    /// <summary>一阵：两局之间不超过 <see cref="PlayLog.GapMinutes"/> 分钟、在同一天里的几局。写进事件簿的那句只由这里存着的数拼出来。</summary>
    public sealed class PlaySession
    {
        /// <summary>最后一局玩完的时间：事件簿上记的就是它。</summary>
        public DateTime Last { get; set; }
        /// <summary>游戏编号 → 这一阵玩了几局。</summary>
        public Dictionary<string, PlayTally> Games { get; set; } = new Dictionary<string, PlayTally>();
        /// <summary>最后一局是哪种、几比几；这一阵是不是她叫他玩的。给实况那一行用。</summary>
        public string LastGame { get; set; } = "";
        public int LastHis { get; set; }
        public int LastHers { get; set; }
        public bool SheAsked { get; set; }
    }

    /// <summary>小游戏存着的事（state\play.json）。</summary>
    public sealed class PlayState
    {
        /// <summary>哪一天（yyyy-MM-dd）、这天发过几次心气。</summary>
        public string RewardDay { get; set; } = "";
        public int Rewards { get; set; }
        /// <summary>正在玩的这一阵；没有是 null。</summary>
        public PlaySession? Session { get; set; }
        /// <summary>过去的、还没写进事件簿的。</summary>
        public List<PlaySession> Owed { get; set; } = new List<PlaySession>();
        /// <summary>从装上到现在，每种玩过几局、他赢几局。</summary>
        public Dictionary<string, PlayTally> Total { get; set; } = new Dictionary<string, PlayTally>();
        /// <summary>她主动来问的账（规矩在 <see cref="PlayAsk"/>）。</summary>
        public AskLedger Ask { get; set; } = new AskLedger();

        /// <summary>他和她玩过没有。</summary>
        public bool Played => Total.Values.Any(t => t.Played > 0);

        /// <summary>读出来以后补齐缺的。</summary>
        public static void Fix(PlayState s)
        {
            s.Owed = (s.Owed ?? new List<PlaySession>()).Where(x => x != null).ToList();
            s.Total ??= new Dictionary<string, PlayTally>();
            s.Ask ??= new AskLedger();
            foreach (var x in s.Owed.Append(s.Session)) if (x != null) x.Games ??= new Dictionary<string, PlayTally>();
        }
    }

    /// <summary>小游戏的账怎么记：给状态和时间，改状态。不碰文件、不看钟（见 <see cref="PlayDesk"/>）。</summary>
    public static class PlayLog
    {
        /// <summary>隔这么久没玩，这一阵就算完了；她在这之内记得刚玩过。</summary>
        public const double GapMinutes = 30;
        /// <summary>一天最多发几次心气，一次多少。</summary>
        public const int RewardsPerDay = 3;
        public const double Morale = 1;

        public static string Key(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        /// <summary>今天还能不能发；能就记上一次。</summary>
        public static bool TakeReward(PlayState s, DateTime day)
        {
            if (s.RewardDay != Key(day)) { s.RewardDay = Key(day); s.Rewards = 0; }
            if (s.Rewards >= RewardsPerDay) return false;
            s.Rewards++;
            return true;
        }

        /// <summary>次数信不过（文件坏了、是从备份恢复的，可能少算了几次）：今天按发满算。</summary>
        public static void FullToday(PlayState s, DateTime day)
        {
            s.RewardDay = Key(day);
            s.Rewards = RewardsPerDay;
        }

        /// <summary>这一阵完了没有：隔太久了，或者换了一天。钟往回拨也算（免得一直等）。</summary>
        public static bool Ended(PlaySession x, DateTime now, Func<DateTime, DateTime> dayOf) =>
            Math.Abs((now - x.Last).TotalMinutes) >= GapMinutes || dayOf(now) != dayOf(x.Last);

        /// <summary>玩完一局。</summary>
        public static void Finished(PlayState s, MatchResult r, DateTime at, bool sheAsked, Func<DateTime, DateTime> dayOf)
        {
            Close(s, at, dayOf);
            s.Session ??= new PlaySession { SheAsked = sheAsked };
            s.Session.Last = at;
            s.Session.LastGame = r.Game.Key;
            s.Session.LastHis = r.His;
            s.Session.LastHers = r.Hers;
            Count(s.Session.Games, r);
            Count(s.Total, r);
        }

        /// <summary>这一阵要是完了，挪到「还没写」那边。返回挪没挪。</summary>
        public static bool Close(PlayState s, DateTime now, Func<DateTime, DateTime> dayOf)
        {
            if (s.Session == null || !Ended(s.Session, now, dayOf)) return false;
            s.Owed.Add(s.Session);
            s.Session = null;
            return true;
        }

        private static void Count(Dictionary<string, PlayTally> into, MatchResult r)
        {
            if (!into.TryGetValue(r.Game.Key, out var t)) into[r.Game.Key] = t = new PlayTally();
            t.Played++;
            if (r.HeWon) t.Won++;
        }

        /// <summary>一阵写进事件簿的那一条。同一阵不管拼几次都一模一样，重写时靠这个认出已经有了。</summary>
        public static JournalEntry Entry(PlaySession x) => new JournalEntry
        {
            At = x.Last,
            Kind = JournalKinds.PlaySession,
            Text = "一起玩 · " + string.Join("，", Each(x.Games).Select(g => $"{g.game.Name} {g.tally.Played} 局（你赢 {g.tally.Won} 局）")),
            Data = new Dictionary<string, string> { ["played"] = x.Games.Values.Sum(t => t.Played).ToString(CultureInfo.InvariantCulture) },
        };

        /// <summary>按游戏表里的顺序；以后去掉的游戏不写。</summary>
        private static IEnumerable<(Game game, PlayTally tally)> Each(Dictionary<string, PlayTally> games) =>
            Games.All.Where(g => games.ContainsKey(g.Key)).Select(g => (g, games[g.Key]));

        /// <summary>刚玩完那会儿，实况里的一段；没玩过、过去久了是 null。</summary>
        public static string? Fragment(PlayState s, DateTime now)
        {
            var x = s.Session;
            if (x == null || Math.Abs((now - x.Last).TotalMinutes) >= GapMinutes || Games.Find(x.LastGame) is not { } last) return null;
            string how = $"你{(last.Wins > 1 ? $" {x.LastHers}:{x.LastHis} " : "")}{(x.LastHers > x.LastHis ? "赢了" : "输了")}";
            string who = x.SheAsked ? "刚才你叫他一起玩" : "刚才他叫你一起玩";
            if (x.Games.Values.Sum(t => t.Played) <= 1) return $"{who}{last.Name}（{last.Rule}），{how}";
            return $"{who}{string.Join("、", Each(x.Games).Select(g => $"{g.game.Name} {g.tally.Played} 局（他赢 {g.tally.Won} 局）"))}，最后一局{last.Name}{how}";
        }
    }
}
