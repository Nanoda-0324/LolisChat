#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Bond;
using LolisChat.Features.Companion;
using LolisChat.Features.Dialogue;
using LolisChat.Features.Life;
using LolisChat.Kernel;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.World;

/// <summary>12-26 复审（委托小铺、日历跨年两份）改的几处。日程点头只算那一条、小铺开关在 PluginRig 的 schedule、shop 里看。</summary>
internal static partial class Program
{
    private static async Task ReviewFix9Tests()
    {
        await FixAskOnlyWhenWanted();
        FixStarLedger();
        FixGiftOnce();
        FixTimetableEdges();
        FixArchiveCounts();
        FixHalfReadSteam();
        FixLateMorale();
    }

    private static async Task FixAskOnlyWhenWanted()
    {
        Console.WriteLine("[复审9·开口] 排着的时候就不用说了：不去问模型");
        var clock = new ManualClock(new DateTime(2026, 12, 26, 10, 0, 0));
        var speaker = new KSpeaker();
        var voice = new VoiceArbiter(speaker, clock, () => new VoiceRules(), new MemoryLog());
        bool open = true, asked = false; string? dropped = null;
        voice.Offer(new Utterance("委托出题", _ => { asked = true; return Task.FromResult<SpokenLine?>(new SpokenLine("摸摸我")); }) { NeedsPresence = false, StillValid = () => open, Dropped = w => dropped = w });
        open = false;
        if (voice.Tick(new WorldSnapshot { Now = clock.Now }) is Task t) await t;
        Check(!asked && speaker.Lines.Count == 0 && dropped?.Contains("不用说") == true, "开关关掉以后才轮到它：一次请求都不花", dropped);
        voice.Offer(new Utterance("坏的", _ => { asked = true; return Task.FromResult<SpokenLine?>(new SpokenLine("x")); }) { NeedsPresence = false, StillValid = () => throw new InvalidOperationException("虚构"), Dropped = w => dropped = w });
        if (voice.Tick(new WorldSnapshot { Now = clock.Now }) is Task t2) await t2;
        Check(!asked && speaker.Lines.Count == 0, "看不出还要不要说：当不用说");
        Check(new MuseReply().Tried && !new MuseReply { Skipped = true }.Tried && !new MuseReply { OverBudget = true }.Tried, "没发出去的、预算用完的，不算试过一次");
    }

    private static void FixStarLedger()
    {
        Console.WriteLine("[复审9·星糖] 同一个心愿只给一次、旧存档从开张看起、事件簿漏记的补上");
        var t0 = new DateTime(2026, 12, 25, 12, 0, 0);
        string path = Path.Combine(Path.GetTempPath(), "lolis_wish9_" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            string Met(DateTime at)
            {
                File.WriteAllText(path, "{\"Name\":\"虚构蛋糕\",\"Price\":100,\"Type\":\"Meal\",\"Since\":\"2026-12-24T08:00:00\"}");   // 实现了却没存上：下回开着还惦记着它
                var w = new Wishlist(path);
                Check(w.Ate("虚构蛋糕", at), null);
                return new Wishlist(path).Now.FulfilledId;
            }
            string first = Met(t0.AddHours(1)), again = Met(t0.AddHours(5));
            Check(first == again && first.EndsWith("|虚构蛋糕"), "同一个心愿实现两遍：认得出是同一个", first);
            JournalEntry Wish(DateTime at, string id) => new JournalEntry { Kind = JournalKinds.WishMet, At = at, Text = "愿望", Data = new Dictionary<string, string> { [JournalKeys.WishId] = id } };
            var s = new StarState(); Stars.Open(s, 0, t0);
            Check(Stars.Settle(s, new[] { Wish(t0.AddHours(1), first), Wish(t0.AddHours(5), again), Wish(t0.AddHours(6), "另一个") }, t0.AddHours(7)).got.Count == 2, "…星糖也只给一次，别的心愿照给");
        }
        finally { File.Delete(path); }

        var old = new StarState(); Stars.Open(old, 0, t0);
        Check(Stars.ReadFrom(old, t0.AddDays(60)) <= t0 && Stars.ReadFrom(old, t0.AddDays(3)) == t0.AddDays(3 - Stars.LookBackDays), "开张后一笔都没有、隔了很久：从开张那天看起");
        var sea = Looks.Find("sea")!;
        var b = Stars.Take(old, sea, 10, t0.AddHours(1));
        var logged = new JournalEntry { Kind = JournalKinds.Shop, At = b.At, Text = Stars.Line(b), Data = Stars.Data(b) };
        Check(Stars.Unlogged(old, Array.Empty<JournalEntry>(), t0).Single() == b && Stars.Unlogged(old, new[] { logged }, t0).Count == 0 && Stars.Unlogged(old, Array.Empty<JournalEntry>(), t0.AddHours(2)).Count == 0,
            "换到手了、事件簿没写进去：补一条；写过的、太早没读的不补", Stars.Line(b));
    }

    private static void FixGiftOnce()
    {
        Console.WriteLine("[复审9·谢礼] 划掉了才画：存不上就等下回");
        string path = Path.Combine(Path.GetTempPath(), "lolis_gift9_" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var book = new QuestBook(path);
            book.State.PendingGifts.Add("虚构谢礼");
            File.WriteAllText(path, "{}");
            using (Hold(path, FileShare.Read)) Check(!book.GiftDone("虚构谢礼") && book.PeekGift() == "虚构谢礼", "委托簿存不上：先不画，那份还留着");
            Check(book.GiftDone("虚构谢礼") && book.PeekGift() == null && new QuestBook(path).PeekGift() == null && !book.GiftDone("虚构谢礼"), "存上了：划掉，只画一张");
        }
        finally { File.Delete(path); }
    }

    private static void FixTimetableEdges()
    {
        Console.WriteLine("[复审9·日程] 撤销跨过了钟点、一口气做了两条同样的、过了时候的提醒不补");
        var fri = new DateTime(2026, 12, 25);
        var s = new TimetableState();
        var book = new TimetableBook(s);
        int plan = book.New(fri).plan!.Id;
        foreach (string at in new[] { "13:00", "14:00", "18:00" }) book.Put(TimetablePlace.In(plan), new TimetableItem { At = at, Do = "跳绳" }, fri);
        book.Apply(plan, new[] { fri }, fri.AddHours(8));
        book.Apply(0, new[] { fri }, fri.AddHours(12).AddMinutes(58));
        Check(book.Undo(fri.AddHours(13).AddMinutes(1)) == null && Timetable.Pending(s, fri.AddHours(13).AddMinutes(1)).Count == 1, "12:58 换掉、13:01 撤销：13:00 那条照样去");
        foreach (var x in Timetable.Of(s, fri).Take(2)) Timetable.Mark(s, x, RowState.Doing, null, fri.AddHours(14));
        Check(Timetable.Ended(s, "跳绳", finished: true) && Timetable.Of(s, fri).Select(x => x.State).SequenceEqual(new[] { RowState.Done, RowState.Done, RowState.Ahead }) && !Timetable.Ended(s, "跳绳", finished: true), "做一件赶上了两条同样的：一起算做完，后面那条不动");

        var box = new NudgeBox(new NudgeState());
        box.Add("plan:1", fri, "虚构提醒", forCard: true, until: fri.AddHours(12));
        box.Add("timer:1", fri, "没有期限的", forCard: true);
        Check(box.ForCard(fri.AddHours(12)).Count == 2 && box.ForCard(fri.AddHours(13)).Single().Key == "timer:1" && box.Find("plan:1", fri) != null, "日程的提醒过了十二小时：不再弹卡片，留着等日程那边来收回");
    }

    private static void FixArchiveCounts()
    {
        Console.WriteLine("[复审9·聊天归档] 裁进归档的那几天也数得到，两边都有的只算一次");
        string dir = Path.Combine(Path.GetTempPath(), "lolis_arc9_" + Guid.NewGuid().ToString("N").Substring(0, 8));
        try
        {
            var arc = new ChatArchive(dir);
            Msg Said(DateTime at, string text, string role = "user") => new Msg { Role = role, Content = text, At = at };
            var nov = new DateTime(2026, 11, 30, 23, 0, 0);
            var past = new[] { Said(nov, "虚构一"), Said(nov.AddMinutes(1), "虚构答", "assistant"), Said(nov.AddHours(2), "虚构二"), Said(nov.AddHours(3), "虚构三") };
            arc.Append(past);
            var now = new[] { past[3], Said(nov.AddHours(4), "虚构四") };   // 归档了、那一刻历史还没裁完：两边都有
            var got = arc.Between(now, nov.Date, nov.Date.AddDays(2), out bool whole);
            Check(whole && string.Join("", got.Select(m => m.Content)) == "虚构一虚构答虚构二虚构三虚构四" && ChatLog.Said(got, nov.Date, nov.Date.AddDays(2)) == 4, "跨月的两天：归档加现在的，一条不重", string.Join("、", got.Select(m => m.Content)));
            Check(arc.Between(now, nov.Date.AddDays(1), nov.Date.AddDays(2), out _).Count == 3, "只要后一天的：前一天的不算");
            File.WriteAllText(Path.Combine(dir, "chat_2026-12.jsonl"), File.ReadAllText(Path.Combine(dir, "chat_2026-12.jsonl")));
            using (Hold(Path.Combine(dir, "chat_2026-12.jsonl"), FileShare.None))
            {
                Check(arc.Between(now, nov.Date, nov.Date.AddDays(2), out bool half).Count == 4 && !half, "有一个月这会儿读不出来：照实说不全");
                Check(arc.Between(now, now[1].At, now[1].At.AddHours(1), out bool kept).Count == 1 && kept, "历史里还留着更早的：那段没裁过，不去翻归档");
            }
            Check(new ChatArchive(Path.Combine(dir, "没有")).Between(now, nov.Date, nov.Date.AddDays(2), out bool none).Count == 2 && none, "还没归档过：只有现在的");
        }
        finally { foreach (string f in Directory.Exists(dir) ? Directory.GetFiles(dir) : Array.Empty<string>()) File.Delete(f); if (Directory.Exists(dir)) Directory.Delete(dir); }
    }

    private static void FixHalfReadSteam()
    {
        Console.WriteLine("[复审9·陪伴时长] Steam 正写到一半：半截的数不当真");
        string? Find(string text) => SteamVdf.Find(new StringReader(text), "Software", "apps", "1920960", "Playtime");
        const string Whole = "\"Store\" { \"Software\" { \"apps\" { \"1920960\" { \"Playtime\" \"75491\" } } } }";
        int at = Whole.IndexOf("75491", StringComparison.Ordinal);
        Check(Find(Whole) == "75491" && Find(Whole.Substring(0, at + 3)) == null && Find(Whole.Substring(0, at + 5)) == null && Find(Whole.Substring(0, at + 6)) == "75491", "数字写到一半、引号没收：等下回再读");
    }

    private static void FixLateMorale()
    {
        Console.WriteLine("[复审9·心气] 启动时存档被占着，过一会儿才读到：从存的接着来");
        var t = new DateTime(2026, 12, 26, 9, 0, 0); var c = new MoraleConfig();
        var hurt = new Morale(80, null, t);
        for (int i = 0; i < 8; i++) hurt.UserSaid("你好烦", t.AddMinutes(i * 5), c);
        var m = new Morale(c.Start, null, DateTime.MinValue);
        Check(hurt.IsHurt && !m.IsHurt, "存档里伤着心，刚开着的这份不知道");
        m.Resume(hurt.Value, hurt.Reason, hurt.LastUserTalk, hurt.HurtState, hurt.ContentMinutes);
        Check(m.IsHurt && m.Value == hurt.Value && m.LastUserTalk == hurt.LastUserTalk, "读到以后：还伤着心，要他来哄");
        m.UserSaid("在吗", t.AddHours(5), c); m.Resume(hurt.Value, hurt.Reason, hurt.LastUserTalk, hurt.HurtState);
        Check(m.LastUserTalk == t.AddHours(5), "这期间他说过话：照新的算");
        var s = new ProactiveScheduler(new ProactiveState(), t);
        s.Resume(new ProactiveState { TodayCount = 3 });
        Check(s.State.TodayCount == 3, "今天说过几次也接着数");

        string key = Path.Combine(Path.GetTempPath(), "lolis_key9_" + Guid.NewGuid().ToString("N") + ".key");
        try
        {
            File.WriteAllText(key, Secret.Mark + Convert.ToBase64String(new byte[] { 1, 2, 3, 4 }));
            bool other = Secret.Locked(key) && Secret.AnyLocked && Secret.ReadFile(key) == "";
            Secret.WriteFile(key, "sk-test-0000");
            Check(other && !Secret.Locked(key) && !Secret.Locked(key + ".没有"), "别的电脑上加密的密钥：认得出解不开；重填就好了");
        }
        finally { File.Delete(key); }
    }

    /// <summary>
    /// 要花钱问模型的候选都写了 StillValid：仲裁先问它、再去想（见 <see cref="Utterance.StillValid"/>）。漏写的话，排队的时候开关关了也照样花一次。
    /// 现成的话（Task.FromResult）和别的 mod 递来的（LolisChatApi，那边自己判断）不用写。
    /// </summary>
    private static void PaidLinesTests(string src)
    {
        var missing = new List<string>();
        int seen = 0;
        foreach (string file in Directory.EnumerateFiles(Path.Combine(src, "Plugin"), "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(@"\Api\")))
        {
            string text = File.ReadAllText(file);
            foreach (Match m in Regex.Matches(text, @"new Utterance\("))
            {
                int end = Closed(text, m.Index + m.Length - 1), brace = end;
                while (brace < text.Length && char.IsWhiteSpace(text[brace])) brace++;
                string compose = text.Substring(m.Index, end - m.Index), rest = brace < text.Length && text[brace] == '{' ? text.Substring(brace, Closed(text, brace) - brace) : "";
                if (compose.Contains("Task.FromResult")) continue;
                seen++;
                if (!rest.Contains("StillValid =")) missing.Add(Path.GetFileName(file) + ":" + (text.Take(m.Index).Count(c => c == '\n') + 1).ToString(CultureInfo.InvariantCulture));
            }
        }
        Check(seen >= 10 && missing.Count == 0, "要花钱想的话都写了「还用不用说」（StillValid）", $"看了 {seen} 处；" + string.Join("、", missing));

        static int Closed(string s, int open)
        {
            char a = s[open], z = a == '(' ? ')' : '}';
            int deep = 0;
            for (int i = open; i < s.Length; i++)
                if (s[i] == a) deep++;
                else if (s[i] == z && --deep == 0) return i + 1;
            return s.Length;
        }
    }
}
