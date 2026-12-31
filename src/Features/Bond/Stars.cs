#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LolisChat.Kernel.Journal;

namespace LolisChat.Features.Bond
{
    /// <summary>得的一笔。Key 是哪件事给的：同一件事只算一次。</summary>
    public sealed class StarGain
    {
        public string Key { get; set; } = "";
        /// <summary>给他看的缘由：「今日委托」「心愿」。</summary>
        public string What { get; set; } = "";
        public int Stars { get; set; }
        public DateTime At { get; set; }
    }

    /// <summary>到手的一件：换来的写着花了几颗，过节送的是 0。</summary>
    public sealed class StarBuy
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public int Price { get; set; }
        public DateTime At { get; set; }
    }

    /// <summary>state\stars.json。</summary>
    public sealed class StarState
    {
        /// <summary>哪天开张的；null = 还没有。</summary>
        public DateTime? Opened { get; set; }
        /// <summary>从什么时候起的事算数：开张那一刻，关了又开就是开的那一刻。</summary>
        public DateTime From { get; set; }
        public List<StarGain> Got { get; set; } = new List<StarGain>();
        public List<StarBuy> Bought { get; set; } = new List<StarBuy>();
        /// <summary>过节送的，卡片还没弹过的那几件（他那天在全屏、不在）。</summary>
        public List<string> Untold { get; set; } = new List<string>();
        /// <summary>过节送的，她还没跟他提过的那几件。</summary>
        public List<string> Unsaid { get; set; } = new List<string>();

        public static void Fix(StarState s)
        {
            (s.Got ??= new List<StarGain>()).RemoveAll(g => g == null || string.IsNullOrEmpty(g.Key));
            (s.Bought ??= new List<StarBuy>()).RemoveAll(b => b == null || string.IsNullOrEmpty(b.Id));
            (s.Untold ??= new List<string>()).RemoveAll(string.IsNullOrEmpty);
            (s.Unsaid ??= new List<string>()).RemoveAll(string.IsNullOrEmpty);
        }
    }

    /// <summary>节日专属走到哪一步：还没到（什么都不说）、正当时（那天起一周，白送）、过去了（用星糖换）。</summary>
    public enum FestiveStage { NotYet, Here, Past }

    public enum BuyResult { Ok, Have, NotNow, Short }

    /// <summary>
    /// 星糖的账。纯逻辑：哪件事给几颗、同一件事只算一次、一天的上限、换一件、过节送。
    /// 事件簿是第二份账：开张、开关、换的、送的都在那边也记一条。存档退回上一版、整个没了，照它对一遍就补得回来，换来的不会丢，也不会多给。
    /// 只在 LolisChat 里用，换来的只有样子和动作；和 VPet 的钱、经验、好感没有关系，也不收真钱。她不知道有这回事。
    /// 改数目只改上面这几个常量，和 <see cref="Looks.PriceOf"/>。
    /// </summary>
    public static class Stars
    {
        public const int Daily = 10, Small = 4, SmallPerDay = 3, Week = 20, Milestone = 20, PerSticker = 4, WelcomeMax = 200;
        /// <summary>启动时往回看几天的事件簿找漏记的（存档更旧就从它最后一笔看起）。</summary>
        public const int LookBackDays = 14;
        /// <summary>过节那天之后还白送几天：连当天正好一周。</summary>
        public const int GraceDays = 6;

        /// <summary>心愿按难得的程度（Wishlist.Rarity，0~1）。</summary>
        public static int Wish(double level) => level >= 0.9 ? 100 : level >= 0.6 ? 40 : level >= 0.3 ? 15 : 5;

        /// <summary>小铺那几条事件的 Data 键：开张（见面礼几颗）、开关（on / off）、到手的一件。</summary>
        public const string OpenKey = "open", SwitchKey = "switch", IdKey = "id", NameKey = "name", PriceKey = "price";

        public static int Balance(StarState s) => Math.Max(0, s.Got.Sum(g => g.Stars) - s.Bought.Sum(b => b.Price));

        public static HashSet<string> Owned(StarState s) => s.Bought.Select(b => b.Id).ToHashSet();

        // ---------------- 得 ----------------

        public static bool Counts(string kind) => kind is JournalKinds.QuestDone or JournalKinds.WishMet or JournalKinds.Milestone;

        /// <summary>一条事件给几笔；不给的是空的。键不能跟着时区变：委托用它自己的编号，别的用 UTC 时刻。</summary>
        public static IEnumerable<StarGain> Of(JournalEntry e)
        {
            string when = e.At.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture) + "|" + e.Text;
            string quest = e.Get(JournalKeys.QuestId) ?? when;
            StarGain One(string key, string what, int stars) => new StarGain { Key = key, What = what, Stars = stars, At = e.At };
            switch (e.Kind)
            {
                case JournalKinds.QuestDone when e.Get(JournalKeys.Quest) == "daily":
                    yield return One("daily:" + quest, "今日委托", Daily);
                    if (int.TryParse(e.Get(JournalKeys.Streak), out int n) && n > 0 && n % 7 == 0) yield return One("week:" + quest, $"连着 {n} 天", Week);
                    break;
                case JournalKinds.QuestDone: yield return One(SmallKey + quest, "小委托", Small); break;
                case JournalKinds.WishMet:
                    double.TryParse(e.Get(Reward.LevelKey), NumberStyles.Float, CultureInfo.InvariantCulture, out double level);
                    yield return One("wish:" + (e.Get(JournalKeys.WishId) ?? when), "心愿", Wish(level));
                    break;
                case JournalKinds.Milestone when e.Get("key") is string key:   // 装上时补齐的那条没有 key，不给
                    yield return One($"mark:{key}:{e.Get("at")}", "里程碑", Milestone);
                    break;
            }
        }

        private const string SmallKey = "small:";

        /// <summary>从哪天的事件簿看起：两周前；存档退回了很旧的一版，就从它最后一笔看起，一笔都没有的从开张看起。</summary>
        public static DateTime ReadFrom(StarState s, DateTime now)
        {
            var last = s.Got.Select(g => g.At).Concat(s.Bought.Select(b => b.At)).DefaultIfEmpty(s.Opened ?? now).Max();
            return last < now.AddDays(-LookBackDays) ? last : now.AddDays(-LookBackDays);
        }

        /// <summary>
        /// 拿事件簿对一遍账：没算过的记上，记着换过、存档里却没有的那几件补回来。返回新得的、补回来的。
        /// 小铺关着的那几段（开关各记了一条）里做的不算。
        /// </summary>
        public static (IReadOnlyList<StarGain> got, IReadOnlyList<StarBuy> back) Settle(StarState s, IEnumerable<JournalEntry> entries, DateTime now)
        {
            if (s.From > now) s.From = now;   // 系统时间往后拨错过又拨回来：不然以后一颗都不给
            var got = new List<StarGain>();
            var back = new List<StarBuy>();
            var seen = s.Got.Select(g => g.Key).ToHashSet();
            bool closed = false;
            var ordered = entries.OrderBy(e => e.At).ToList();
            // 重开后 From 已经前移。只补事件簿里能看到关店边界的旧收入；
            // 如果读取范围从关店中间开始，不能把第一条开店记录之前的收入也算上。
            var switches = new Queue<JournalEntry>(ordered.Where(e => e.Kind == JournalKinds.Shop && e.Get(SwitchKey) != null));
            foreach (var e in ordered)
            {
                if (e.Kind == JournalKinds.Shop)
                {
                    if (e.Get(SwitchKey) is string turned)
                    {
                        switches.Dequeue();
                        closed = turned == "off";
                    }
                    if (e.Get(IdKey) is not { Length: > 0 } id || s.Bought.Any(b => b.Id == id)) continue;
                    var b = new StarBuy { Id = id, Name = e.Get(NameKey) ?? id, Price = Number(e.Get(PriceKey)), At = e.At };
                    s.Bought.Add(b);
                    back.Add(b);
                }
                else if (!closed && (e.At >= s.From || e.At >= s.Opened && switches.TryPeek(out var next) && next.Get(SwitchKey) == "off"))
                    foreach (var g in Of(e))
                    {
                        if (seen.Contains(g.Key) || g.Key.StartsWith(SmallKey, StringComparison.Ordinal) && Smalls(s, g.At) >= SmallPerDay) continue;
                        seen.Add(g.Key);
                        s.Got.Add(g);
                        got.Add(g);
                    }
            }
            return (got, back);
        }

        /// <summary>到手了、事件簿那边却没有的（那会儿没写进去）：补记一条，两份账才对得上。entries 是从 from 起读到的。</summary>
        public static IReadOnlyList<StarBuy> Unlogged(StarState s, IEnumerable<JournalEntry> entries, DateTime from)
        {
            var logged = entries.Where(e => e.Kind == JournalKinds.Shop).Select(e => e.Get(IdKey)).ToHashSet();
            return s.Bought.Where(b => b.At >= from && !logged.Contains(b.Id)).ToList();
        }

        private static int Smalls(StarState s, DateTime at)
        {
            string day = QuestGen.DayKey(at);
            return s.Got.Count(x => x.Key.StartsWith(SmallKey, StringComparison.Ordinal) && QuestGen.DayKey(x.At) == day);
        }

        private static int Number(string? text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? Math.Max(0, n) : 0;

        /// <summary>今天得了几颗、从哪来（「今日委托 10、小委托 8」）；一颗都没有是空串。</summary>
        public static (int stars, string from) Today(StarState s, DateTime now)
        {
            var today = s.Got.Where(g => QuestGen.DayKey(g.At) == QuestGen.DayKey(now)).ToList();
            return (today.Sum(g => g.Stars), string.Join("、", today.GroupBy(g => g.What).Select(g => $"{g.Key} {g.Sum(x => x.Stars)}")));
        }

        // ---------------- 开张、重算 ----------------

        public static int Welcome(int stickers) => Math.Min(WelcomeMax, stickers * PerSticker);

        /// <summary>开张：以前攒的贴纸折成见面礼，之前的事不再算。</summary>
        public static void Open(StarState s, int welcome, DateTime now)
        {
            s.Opened = s.From = now;
            if (welcome > 0) s.Got.Add(new StarGain { Key = "hello", What = "见面礼", Stars = welcome, At = now });
        }

        /// <summary>存档没了：从事件簿里开张那条起，重新对一遍。没开过张是 null。</summary>
        public static StarState? Rebuild(IEnumerable<JournalEntry> entries, DateTime now)
        {
            var all = entries.OrderBy(e => e.At).ToList();
            if (all.FirstOrDefault(e => e.Kind == JournalKinds.Shop && e.Get(OpenKey) != null) is not { } open) return null;
            var s = new StarState();
            Open(s, Number(open.Get(OpenKey)), open.At);
            Settle(s, all, now);
            return s;
        }

        // ---------------- 节日专属 ----------------

        /// <summary>节日专属走到哪一步。平时就能换的别问。</summary>
        /// <param name="on">那个日子那一年是公历哪天。</param>
        public static FestiveStage Stage(LookItem look, DateTime today, Func<string, int, DateTime?> on)
        {
            DateTime? last = null;
            for (int year = Math.Max(look.First, today.Year - 1); year <= today.Year; year++)
                foreach (string id in look.Days)
                    if (on(id, year) is DateTime d && d.Date <= today.Date && (last == null || d.Date > last)) last = d.Date;
            return last == null ? FestiveStage.NotYet : (today.Date - last.Value).Days <= GraceDays ? FestiveStage.Here : FestiveStage.Past;
        }

        /// <summary>这会儿该白送的几件：正当时、还没有的。</summary>
        public static IReadOnlyList<LookItem> Gifts(StarState s, IEnumerable<LookItem> all, DateTime now, Func<string, int, DateTime?> on)
        {
            if (s.Opened == null) return Array.Empty<LookItem>();
            var owned = Owned(s);
            return all.Where(l => l.Days.Length > 0 && !owned.Contains(l.Id) && Stage(l, now, on) == FestiveStage.Here).ToList();
        }

        /// <summary>送到手一周以内、她还没提过的：只有已经是他的，没到的节日不会在里面。</summary>
        public static IReadOnlyList<LookItem> Unsaid(StarState s, IEnumerable<LookItem> all, DateTime now) =>
            all.Where(l => s.Unsaid.Contains(l.Id) && s.Bought.Any(b => b.Id == l.Id && (now.Date - b.At.Date).Days is >= 0 and <= GraceDays)).ToList();

        // ---------------- 换 ----------------

        /// <summary>现在换不换得了。</summary>
        public static BuyResult CanBuy(StarState s, LookItem look, DateTime now, Func<string, int, DateTime?> on) =>
            s.Bought.Any(b => b.Id == look.Id) ? BuyResult.Have
            : look.At > 0 || look.Price <= 0 || look.Days.Length > 0 && Stage(look, now, on) != FestiveStage.Past ? BuyResult.NotNow
            : Balance(s) < look.Price ? BuyResult.Short : BuyResult.Ok;

        /// <summary>记上到手的一件；price 是 0 就是送的。</summary>
        public static StarBuy Take(StarState s, LookItem look, int price, DateTime now)
        {
            var b = new StarBuy { Id = look.Id, Name = Looks.Title(look), Price = price, At = now };
            s.Bought.Add(b);
            return b;
        }

        /// <summary>到手的一件在事件簿里写的那行。</summary>
        public static string Line(StarBuy b) => (b.Price > 0 ? "小铺换了 · " : "过节到手 · ") + b.Name;

        public static Dictionary<string, string> Data(StarBuy b) =>
            new Dictionary<string, string> { [IdKey] = b.Id, [NameKey] = b.Name, [PriceKey] = b.Price.ToString(CultureInfo.InvariantCulture) };
    }
}
