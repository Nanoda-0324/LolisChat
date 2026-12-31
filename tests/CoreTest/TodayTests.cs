using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Bond;
using LolisChat.Features.Expression;
using LolisChat.Kernel.Journal;

/// <summary>委托当天结（零点换日，12-31）；聊天页顶上「委托与心愿」点开写什么。</summary>
internal static partial class Program
{
    private static void QuestsMidnight()
    {
        Console.WriteLine("[小委托] 零点结算：当天出的当天结，不拖到第二天");
        var cfg = new QuestConfig();
        var day = new DateTime(2026, 12, 30);
        var rng = new Random(5);
        QuestContext At(DateTime now) => new QuestContext { Now = now, SittingMinutes = 200 };

        // 一天里每 7 分钟、两种委托各抽几十次：没有一件截止在第二天，限时的也没有被掐得太短
        var all = Enumerable.Range(0, 24 * 60 / 7).Select(i => day.AddMinutes(i * 7)).SelectMany(now => Enumerable.Range(0, 40).Select(i => QuestGen.Pick(i % 2 == 0, At(now), rng, null, cfg))).Where(q => q != null).ToList();
        Check(all.Count > 3000 && all.All(q => q.Deadline.Date == q.IssuedAt.Date && q.Deadline > q.IssuedAt), "全天任何时候出的，截止都在当天");
        Check(all.All(q => (q.Deadline - q.IssuedAt).TotalMinutes >= 9.9) && all.Where(q => q.Daily).All(q => (q.Deadline - q.IssuedAt).TotalMinutes >= 29.9), "剩下的时间不够做的不出：小委托至少 10 分钟，今日委托至少半小时");
        Check(Enumerable.Range(0, 50).All(_ => QuestGen.Pick(true, At(day.AddHours(23.6)), rng, null, cfg) == null && QuestGen.Pick(false, At(day.AddMinutes(23 * 60 + 52)), rng, null, cfg) == null), "快零点了：都不出，等明天");
        var sleeps = all.Where(q => q.Kind == QuestKind.Sleep).Select(q => q.Param).Distinct().ToList();
        Check(sleeps.Contains("23:30") && sleeps.Contains("24:00") && sleeps.Contains("01:30") && !sleeps.Contains("00:00"), "早点睡：零点前的写到 24:00 为止，过了零点的照旧", string.Join("、", sleeps));

        // 昨天的今日委托：零点一过就结，今天的照常出
        string path = Path.Combine(Path.GetTempPath(), "lolis_quest_midnight.json");
        try { File.Delete(path); } catch { }
        var book = new QuestBook(path);
        var chat = new Quest { Kind = QuestKind.Chat, Daily = true, Target = 8, Progress = 3, IssuedAt = day.AddHours(14), Deadline = QuestGen.DayEnd(day), Announced = true };
        book.Issue(chat);
        var midnight = day.AddDays(1);
        Check(book.Expire(midnight.AddSeconds(-1)).Count == 0 && book.Fragment(midnight.AddMinutes(-1)) != null, "23:59：还开着");
        Check(book.Fragment(midnight) == null && book.Today(midnight).Count == 0 && book.Chat(midnight).Count == 0 && book.Active()[0].Progress == 3, "过了零点、还没来得及结：她不当还开着，也不再记进度，今天的单子里没有它");
        Check(book.Expire(midnight.AddSeconds(20)).Single().Id == chat.Id, "零点一过就结");
        var sim = new QuestSim(new QuestConfig { Disabled = new List<string> { "pat", "ask", "feed", "music" } });
        var events = new List<LolisChat.Kernel.Diagnostics.SimEvent>();
        sim.Tick(new LolisChat.Kernel.Diagnostics.SimWorld { Now = day.AddHours(11), Present = true }, events);
        sim.Tick(new LolisChat.Kernel.Diagnostics.SimWorld { Now = midnight.AddMinutes(10) }, events);
        Check(events.Single(e => e.Kind == "过期").At == QuestGen.DayEnd(day), "模拟器跨天结算也用截止时刻记过期");
        var early = new QuestConfig { DailyFromHour = 0 };
        Check(book.DailyDue(midnight.AddMinutes(1), early) && !book.DailyDue(midnight.AddMinutes(1), cfg) && book.DailyDue(midnight.AddHours(10), cfg), "今天的到了派发时间就出");

        // 旧版存下来、截止在今天凌晨 4 点的：读回来改成当天结；说好了几点睡的照旧
        var old = new QuestState { LastDailyDay = "2026-12-30", LastSleepDay = "2026-12-30" };
        old.Active.Add(new Quest { Id = "old", Kind = QuestKind.Pat, Daily = true, Target = 9, IssuedAt = day.AddHours(15), Deadline = midnight.AddHours(4), Announced = true });
        old.Active.Add(new Quest { Id = "bed", Kind = QuestKind.Sleep, Param = "00:30", IssuedAt = day.AddHours(23.2), Deadline = midnight.AddMinutes(30), Announced = true });
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(old, JsonOptions.Data));
        book = new QuestBook(path);
        Check(book.Expire(midnight.AddMinutes(1)).Single().Id == "old" && book.Active().Single().Id == "bed" && book.SleepAskedTonight(midnight.AddHours(1)) && !book.SleepAskedTonight(midnight.AddHours(20)), "旧版留下的：零点结；说好 00:30 睡的等到 00:30，这一晚不再催第二回");

        // 旧版里过了零点才做完昨天那件：贴纸贴在今天，但算昨天的，今天的照出，连续天数不断
        old = new QuestState { LastDailyDay = "2026-12-30", StreakDay = "2026-12-30", Streak = 4 };
        old.History.Add(new Quest { Id = "late", Kind = QuestKind.Pat, Daily = true, IssuedAt = day.AddHours(15), Deadline = midnight.AddHours(4), Announced = true, DoneAt = midnight.AddHours(1), Reported = true });
        old.Stickers = new List<Sticker> { new Sticker { QuestId = "late", Daily = true, Title = "摸摸头 ×9", At = midnight.AddHours(1) } };
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(old, JsonOptions.Data));
        book = new QuestBook(path);
        Check(book.DailyDue(midnight.AddHours(11), cfg) && book.CurrentStreak(midnight.AddHours(11)) == 4, "旧版里凌晨做完昨天那件的：今天的照出，连续天数还在");
        var next = new Quest { Kind = QuestKind.Hold, Daily = true, IssuedAt = midnight.AddHours(11), Deadline = QuestGen.DayEnd(midnight), Announced = true };
        book.Issue(next); book.Hold(midnight.AddHours(12));
        Check(book.State.Streak == 5, "接着往上数");
        try { File.Delete(path); } catch { }

        // 交换日记不跟着改：半夜回的信，她还是睡过一觉才读到
        using (var temp = new PaintSandbox())
        {
            string dir = temp.Next(), saved = Path.Combine(dir, "quests.json");
            old.Streak = 7;
            File.WriteAllText(saved, System.Text.Json.JsonSerializer.Serialize(old, JsonOptions.Data));
            var journal = new JournalBook(dir, new LolisChat.Kernel.Time.ManualClock(midnight.AddHours(2)));
            for (int i = 0; i < 2; ++i) new QuestBook(saved).RetryRewards(journal, midnight.AddHours(2));
            var gains = journal.Recent(10, JournalKinds.QuestDone).SelectMany(Stars.Of).ToList();
            Check(gains.Count == 2 && gains.Sum(g => g.Stars) == 30, "旧版第七天凌晨完成，事件没写上：两次重开只补一份 30 颗", gains.Sum(g => g.Stars).ToString());
        }
        var mail = new QuestBook(null);
        mail.NoteWritten("缘由", "虚构的一张", day.AddHours(20));
        mail.ReplyToNote(mail.State.Notes[0].At, "收到", day.AddHours(23.5));
        Check(mail.TakeReplyToRead(midnight.AddHours(1)) == null && mail.TakeReplyToRead(midnight.AddHours(9)) != null, "交换日记：过了零点还不算第二天");

        // 过期记在到点那一刻：在「她的一天」和聊天里都算昨天的
        Check(DayTimeline.DayOf(chat.Deadline) == day && chat.Deadline.Date == day, "昨天没完成的，记在昨天");
        var quick = new Quest { Kind = QuestKind.Pat, IssuedAt = day.AddHours(22), Deadline = day.AddHours(22).AddMinutes(10) };
        Check(QuestBook.ExpiredReward(quick, day.AddHours(23))?.Morale == -3 && QuestBook.ExpiredReward(new Quest { Deadline = QuestGen.DayEnd(day) }, midnight.AddSeconds(25))?.Morale == -3
            && QuestBook.ExpiredReward(quick, midnight.AddHours(10)) == null, "当天没做的照扣；关着 VPet 过了夜才结的，不扣到今天头上");
    }

    private static void TodayBoardRows()
    {
        Console.WriteLine("[委托与心愿] 今天的委托、奖励、剩余时间");
        var cfg = new QuestConfig();
        var day = new DateTime(2026, 12, 30);
        var now = day.AddHours(18).AddMinutes(40);
        Quest New(QuestKind kind, double hour, int minutes, bool daily = false, int target = 1, string param = null)
        {
            var at = day.AddHours(hour);
            return new Quest { Kind = kind, Daily = daily, Target = target, Param = param, Announced = true, IssuedAt = at, Deadline = daily ? QuestGen.DayEnd(at) : at.AddMinutes(minutes) };
        }
        var book = new QuestBook(null);
        void Add(Quest q) => book.Issue(q);
        Add(New(QuestKind.Hold, -5, 15));   // 昨天的
        var pat = New(QuestKind.Pat, 11, 10); Add(pat); book.Pat(pat.IssuedAt.AddMinutes(2));
        Add(New(QuestKind.Water, 15, 20)); book.Expire(now);
        var chat = New(QuestKind.Chat, 18.5, 30, target: 3); Add(chat); book.Chat(chat.IssuedAt.AddMinutes(1));
        var music = New(QuestKind.Music, 10, 0, daily: true, target: 20); Add(music); book.Music(day.AddHours(11), 8);
        var unsaid = New(QuestKind.Hold, 18.6, 15); unsaid.Announced = false; Add(unsaid);
        var pulled = New(QuestKind.Hold, 18.65, 15); Add(pulled); book.Withdraw(pulled.Id);

        var today = book.Today(now);
        Check(today.Select(q => q.Kind).SequenceEqual(new[] { QuestKind.Music, QuestKind.Chat, QuestKind.Pat, QuestKind.Water }), "今天的单子：今日委托、还能做的、完成的、没完成的；昨天的、没说出口的、撤回的不在", string.Join("、", today.Select(q => q.Kind)));
        today[0].Progress = 99;
        Check(book.Active().First(q => q.Daily).Progress == 8, "拿到的是副本，改了不影响委托簿");
        today = book.Today(now);
        var rows = TodayBoard.Quests(today, 5, now, cfg, null);
        Check(rows[0] is { Mark: TodayMark.Open, Side: "剩余 5 小时 20 分", Tag: "今日委托", Progress: "8/20 分钟", Share: 0.4, Reward: "心气 +14（完成后摸头再 +5） · 星糖 +10 · 贴纸 +1" }, "今日委托：剩余时间、进度、奖励都写全", rows[0].ToString());
        Check(rows[1] is { Mark: TodayMark.Open, Side: "剩余 20 分钟", Tag: "", Progress: "1/3", Reward: "心气 +6 · 星糖 +4 · 贴纸 +1" } && rows[1].How.Length > 0, "小委托：剩几分钟", rows[1].ToString());
        Check(rows[2] is { Mark: TodayMark.Done, Side: "11:02 完成", Reward: "心气 · 星糖 +4 · 贴纸 +1", How: "" } && rows[3] is { Mark: TodayMark.Missed, Side: "未完成", Reward: "" }, "完成的写几点、得了什么；没完成的不写奖励", rows[2] + "\n" + rows[3]);
        Check(TodayBoard.Quests(today, 6, now, cfg, null)[0].Reward.Contains("星糖 +30") && TodayBoard.Quests(today, 5, now, new QuestConfig { Shop = false, Cuddle = false }, null, mood: false)[0].Reward == "贴纸 +1", "连着第七天多 20 颗；心气、小铺关着的不写");
        Check(TodayBoard.Quests(today, 5, day.AddDays(1), cfg, null).All(r => r.Mark != TodayMark.Open), "到点了就不再当能做的");

        // 小委托的星糖一天三份：第四件只有贴纸
        var many = new QuestBook(null);
        for (int i = 0; i < 4; i++) { var q = New(QuestKind.Pat, 12 + i, 10); many.Issue(q); many.Pat(q.IssuedAt.AddMinutes(1)); }
        many.Issue(New(QuestKind.Hold, 18.6, 15));
        var paid = TodayBoard.Quests(many.Today(now), 0, now, cfg, null);
        Check(paid.Count(r => r.Reward.Contains("星糖")) == 3 && !paid[0].Reward.Contains("星糖") && !paid[4].Reward.Contains("星糖"), "小委托的星糖一天三份：满了就不写");

        var night = new QuestBook(null);
        night.Issue(New(QuestKind.Sleep, -1, 90));
        night.Asleep(day.AddMinutes(10));
        for (int i = 0; i < 3; ++i)
        {
            var small = New(QuestKind.Pat, 12 + i, 10);
            night.Issue(small); night.Pat(small.IssuedAt.AddMinutes(1));
        }
        var shown = TodayBoard.Quests(night.Today(now), 0, now, cfg, null, smallPrizes: night.SmallPrizes(now));
        Check(night.State.Stickers.Count == 4 && shown.Count == 3 && shown.Count(r => r.Reward.Contains("星糖")) == 2, "旧早睡在今天凌晨完成：今天剩两份小委托星糖，不重列昨日委托");
        // 今日委托还没出
        string Wait(double hour, bool asked = false) => TodayBoard.Waiting(day.AddHours(hour), cfg, asked);
        Check(Wait(8) == "10:00 后派发" && Wait(12) == "即将派发" && Wait(23.7) == "今日不再派发" && Wait(12, asked: true).StartsWith("被动应答") && TodayBoard.Waiting(now, new QuestConfig { Daily = false }, false) == null, "今日委托还没出：写什么时候出");
        Check(TodayBoard.Quests(new List<Quest>(), 0, now, cfg, Wait(12)).Single() is { Mark: TodayMark.Waiting, Tag: "今日委托" } && TodayBoard.Quests(today, 0, now, cfg, Wait(12)).All(r => r.Mark != TodayMark.Waiting), "出过了就不写");

        var none = new QuestConfig { Disabled = new List<string> { "pat", "feed", "chat", "ask", "music" } };
        Check(QuestGen.Pick(true, new QuestContext { Now = now }, new Random(1), null, none) == null
            && TodayBoard.Waiting(now, none, false) == "今日不再派发", "今日委托全部禁用，不再预告即将派发");
        // 心愿：惦记三天，在零点换
        var foods = new[] { 20.0, 50, 80, 120, 200 }.Select((p, i) => new Wishlist.Item { Name = "虚构点心" + i, Price = p, Type = i == 4 ? "Gift" : "Snack" }).ToList();
        var overdue = new Wishlist(null);
        overdue.Refresh(foods, now, new Random(1));
        var item = foods.Single(x => x.Name == overdue.Now.Name);
        var until = day.AddDays(3);
        Check(overdue.Fragment(until, 500) == null && overdue.Peek(until, 500) == null, "心愿到期后尚未刷新，不再向模型提旧心愿");
        Check(!overdue.Accept(item, foods, until.AddMinutes(1)) && overdue.Now.Name == item.Name, "心愿到期后尚未刷新，不再兑现旧心愿");
        var wish = new Wishlist(null);
        Check(wish.Refresh(foods, now, new Random(1)) && !wish.Refresh(foods, day.AddDays(3).AddMinutes(-1), new Random(2)) && wish.Refresh(foods, day.AddDays(3).AddMinutes(1), new Random(2)), "心愿：连当天三天，零点换下一件");
        var w = new Wishlist.State { Name = "虚构点心", Type = "Snack", Price = 120, Since = now };
        var row = TodayBoard.Wish(w, now, 100, 0.65, 15, 12, true);
        Check(row is { Mark: TodayMark.Open, Title: "虚构点心", Side: "剩余 3 天", How: "食物 · 120 金币（还差 20）", Reward: "心气 +15 起（稳定 20 小时） · 星糖 +40" }, "心愿：价钱、还差多少、奖励、剩几天", row?.ToString());
        Check(TodayBoard.Wish(w, day.AddDays(2).AddHours(20), 500, 1, 15, 0, false) is { Side: "剩余 4 小时", How: "食物 · 120 金币（余额足够）", Reward: "心气加满" }, "最后一天写几小时；最难得的加满");
        Check(TodayBoard.Wish(w, day.AddDays(3).AddMinutes(5), 0, 0, null, 12, false) is { Side: "即将更换", Reward: "" }, "过了零点、还没换上新的");
        var met = new Wishlist.State { LastFulfilled = "虚构点心", FulfilledAt = day.AddHours(9) };
        Check(TodayBoard.Wish(met, now, 0, 0, 15, 12, true) is { Mark: TodayMark.Done, Side: "09:00 实现" } && TodayBoard.Wish(met, now.AddDays(1), 0, 0, 15, 12, true) == null, "今天实现的写一天，第二天就没有了");
    }
}
