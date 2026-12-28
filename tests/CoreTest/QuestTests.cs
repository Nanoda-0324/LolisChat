using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Bond;

/// <summary>小委托：出题、进度、过期、今日委托一天一个、早点睡只在夜里、存盘。</summary>
internal static partial class Program
{
    private static void Quests()
    {
        Console.WriteLine("[小委托] 出题按情境、进度自动判、过期、连续天数、存盘");
        var cfg = new QuestConfig();
        var t0 = new DateTime(2026, 12, 13, 14, 0, 0);

        // 出题：白天随口一句不出「早点睡」；深夜优先出
        var rng = new Random(1);
        var day = Enumerable.Range(0, 200).Select(_ => QuestGen.Pick(false, new QuestContext { Now = t0 }, rng, null, cfg)).ToList();
        Check(day.All(q => q.Kind != QuestKind.Sleep) && day.Select(q => q.Kind).Distinct().Count() >= 4, "白天的随口一句：几种都会出，不出早点睡");
        var night = new DateTime(2026, 12, 13, 23, 10, 0);
        var nq = Enumerable.Range(0, 100).Select(_ => QuestGen.Pick(false, new QuestContext { Now = night }, rng, null, cfg)).ToList();
        Check(nq.Count(q => q.Kind == QuestKind.Sleep) > 60, "深夜的随口一句：多半是早点睡");
        var sleep = nq.First(q => q.Kind == QuestKind.Sleep);
        Check(sleep.Deadline > night.AddMinutes(59) && sleep.Deadline.Date == night.Date.AddDays(1) && sleep.Param == sleep.Deadline.ToString("HH:mm"), "早点睡：截止在今晚零点之后、至少一小时后");
        var late = QuestGen.Pick(false, new QuestContext { Now = new DateTime(2026, 12, 14, 0, 20, 0) }, new Random(3), null, cfg);
        Check(late.Kind != QuestKind.Sleep || late.Deadline >= new DateTime(2026, 12, 14, 1, 20, 0), "过了零点出的早点睡：截止还是今晚（不跳到前一天）");
        var noSleep = Enumerable.Range(0, 50).Select(_ => QuestGen.Pick(false, new QuestContext { Now = night, SleepAskedTonight = true }, rng, null, cfg)).ToList();
        Check(noSleep.All(q => q.Kind != QuestKind.Sleep), "今晚问过早点睡：不再问");
        var noMusic = Enumerable.Range(0, 100).Select(_ => QuestGen.Pick(true, new QuestContext { Now = t0, MusicSense = false }, rng, null, cfg)).ToList();
        Check(noMusic.All(q => q.Kind != QuestKind.Music && q.Daily), "没开听歌识别：不出听歌委托");
        var off = new QuestConfig { Disabled = new List<string> { "pat", "Hold", "chat", "music", "ask", "water" } };
        Check(Enumerable.Range(0, 30).All(_ => QuestGen.Pick(false, new QuestContext { Now = t0 }, rng, null, off) == null), "种类全关掉：不出题");
        var recent = new List<QuestKind> { QuestKind.Pat, QuestKind.Hold, QuestKind.Chat };
        var rq = Enumerable.Range(0, 300).Select(_ => QuestGen.Pick(false, new QuestContext { Now = t0 }, rng, recent, cfg)).ToList();
        Check(rq.Count(q => q.Kind == QuestKind.Music) > rq.Count(q => q.Kind == QuestKind.Pat), "最近出过的少出");

        // 进度：摸头 5 下（限时）
        string path = Path.Combine(Path.GetTempPath(), "lolis_quest_test.json");
        try { File.Delete(path); } catch { }
        var book = new QuestBook(path);
        var pat = new Quest { Kind = QuestKind.Pat, Target = 5, IssuedAt = t0, Deadline = t0.AddMinutes(10) };
        book.Issue(pat);
        Check(book.Pat(t0.AddMinutes(1)).Count == 0 && book.Active()[0].Progress == 0, "她还没说出口：摸了也不算进度");
        book.MarkAnnounced(pat.Id);
        for (int i = 0; i < 4; i++) Check(book.Pat(t0.AddMinutes(1)).Count == 0, i == 0 ? "摸头没够数：不算完成" : null);
        var done = book.Pat(t0.AddMinutes(2));
        Check(done.Count == 1 && done[0].Id == pat.Id && done[0].DoneAt == t0.AddMinutes(2), "第 5 下：完成");
        Check(book.Pat(t0.AddMinutes(3)).Count == 0, "完成了再摸不重复算");
        Check(book.Unreported(t0.AddMinutes(3)).Count == 1, "完成了还没报喜");
        book.Close(pat.Id, t0.AddMinutes(3));
        Check(book.Unreported(t0.AddMinutes(4)).Count == 0 && book.Active().Count == 0 && book.State.History.Any(q => q.Id == pat.Id), "报喜完挪进历史");

        // 过期
        var hold = new Quest { Kind = QuestKind.Hold, IssuedAt = t0, Deadline = t0.AddMinutes(15), Announced = true };
        book.Issue(hold);
        Check(book.Line(t0.AddMinutes(5)) == "抱起来一次 · 还剩 10 分钟", "顶栏那行：标题 + 剩余时间");
        Check(book.Fragment(t0.AddMinutes(5)).Contains("抱起来") && book.Fragment(t0.AddMinutes(5)).Contains("还剩 10 分钟"), "实况里告诉她出过的委托");
        Check(book.Hold(t0.AddMinutes(20)).Count == 0, "过了截止才抱：不算");
        var gone = book.Expire(t0.AddMinutes(20));
        Check(gone.Count == 1 && gone[0].Expired && book.Active().Count == 0, "到点没做：过期");

        // 投喂要对上种类；听歌按分钟累加
        var feed = new Quest { Kind = QuestKind.Feed, Param = "Drink", Daily = true, IssuedAt = t0, Deadline = t0.AddHours(10), Announced = true };
        book.Issue(feed);
        Check(book.Feed(t0.AddMinutes(1), "Snack").Count == 0 && book.Feed(t0.AddMinutes(2), "Drink").Count == 1, "投喂：种类对上才算");
        var music = new Quest { Kind = QuestKind.Music, Target = 20, IssuedAt = t0, Deadline = t0.AddMinutes(40), Announced = true };
        book.Issue(music);
        for (int i = 0; i < 39; i++) book.Music(t0.AddMinutes(1 + i * 0.5), 0.5);
        Check(!book.Active().First(q => q.Kind == QuestKind.Music).Done && QuestText.Progress(book.Active().First(q => q.Kind == QuestKind.Music)) == "19/20 分钟", "听歌：按半分钟累加，没够 20 分钟");
        Check(book.Music(t0.AddMinutes(21), 0.5).Count == 1, "听满 20 分钟：完成");

        // 今日委托一天一个，凌晨四点前算前一天
        Check(book.DailyDue(t0, cfg) == false, "今天已经出过今日委托（投喂）");
        Check(book.DailyDue(new DateTime(2026, 12, 14, 3, 0, 0), cfg) == false && book.DailyDue(new DateTime(2026, 12, 14, 11, 0, 0), cfg), "凌晨 3 点还算昨天；第二天 11 点该出了");
        Check(!book.DailyDue(new DateTime(2026, 12, 14, 9, 0, 0), cfg), "没过 10 点不出");
        Check(book.State.Streak == 1, "完成今日委托：连续 1 天");

        // 随口一句：间隔 + 几率
        Check(!book.QuickDue(t0.AddMinutes(30), cfg, 0.5, 0), "离上一句随口一句不到两小时：不出");
        var b2 = new QuestBook(null);
        Check(b2.QuickDue(t0, cfg, 60, 0.34) && !b2.QuickDue(t0, cfg, 60, 0.4), "过了间隔：每小时 35% 的几率（默认「适中」）");
        var capCfg = new QuestConfig { QuickMinGapMinutes = 1, QuickMaxPerDay = 2 };
        for (int i = 0; i < 2; i++) { var q = new Quest { Kind = QuestKind.Pat, Target = 1, IssuedAt = t0.AddMinutes(i * 10), Deadline = t0.AddMinutes(i * 10 + 5), Announced = true }; b2.Issue(q); b2.Expire(t0.AddMinutes(i * 10 + 6)); }
        Check(b2.QuickToday(t0.AddMinutes(30)) == 2 && !b2.QuickDue(t0.AddMinutes(30), capCfg, 60, 0) && b2.QuickDue(t0.AddDays(1), capCfg, 60, 0), "一天最多两句：今天够了不再出，第二天又可以");

        // 撤回：出错了的题收回来，不奖不罚
        var b3 = new QuestBook(null);
        var wrong = new Quest { Kind = QuestKind.Pat, Target = 4, IssuedAt = t0, Deadline = t0.AddMinutes(10), Announced = true };
        b3.Issue(wrong);
        var older = new Quest { Kind = QuestKind.Hold, Target = 1, IssuedAt = t0.AddMinutes(-5), Deadline = t0.AddMinutes(30), Announced = true };
        b3.Issue(older);
        var pulled = b3.Withdraw();
        Check(pulled?.Id == wrong.Id && pulled.Withdrawn && !b3.Active().Any(q => q.Id == wrong.Id) && b3.State.History.Any(q => q.Id == wrong.Id) && b3.Active().Any(q => q.Id == older.Id),
            "撤回：收回最新出的那个，挪进历史，别的照旧开着");
        Check(b3.Expire(t0.AddMinutes(11)).All(q => q.Id != wrong.Id) && b3.Pat(t0.AddMinutes(2)).Count == 0, "撤回的到期不算过期（不罚），摸头也不再给它记进度");
        Check(b3.Withdraw("没有这个") == null && new QuestBook(null).Withdraw() == null, "没有开着的就什么都不做");

        // 存盘读回
        var back = new QuestBook(path);
        Check(back.State.History.Count == 2 && back.State.Active.Count(q => q.Done && !q.Reported) == 2 && back.State.LastDailyDay == "2026-12-13" && back.State.Streak == 1, "委托簿存盘读回（完成了没报喜的还留在手上，回来再报）");
        try { File.Delete(path); } catch { }

        Check(QuestText.Title(new Quest { Kind = QuestKind.Feed, Param = "Snack" }) == "投喂：零食" && QuestPrompts.Announce(feed).Contains("喝的"), "委托的写法");
        // 口气：想要的只露一点，做到了也不当场讨摸头，纸条里不提要求；要的次数、截止不写
        Check(QuestPrompts.Announce(feed).Contains(Asking.Softly) && !QuestPrompts.Report(new Quest { Kind = QuestKind.Feed, Param = "Drink", Daily = true }, true).Contains("现在就")
            && QuestPrompts.Note("第一次", null).Contains("不讨东西"), "委托的口气：不直接讨");

        QuestsStep2();
    }

    /// <summary>第二步：她判定的、她管你的、贴纸、小纸条。</summary>
    private static void QuestsStep2()
    {
        Console.WriteLine("[小委托] 她判定、她管你、心愿簿贴纸、小纸条");
        var cfg = new QuestConfig();
        var t0 = new DateTime(2026, 12, 13, 14, 0, 0);
        var rng = new Random(7);

        // 出题：今日委托会出「聊点特别的」；坐久了才出起来走走；深夜不催走走喝水；关掉她管你就都不出
        var daily = Enumerable.Range(0, 200).Select(_ => QuestGen.Pick(true, new QuestContext { Now = t0 }, rng, null, cfg)).ToList();
        var ask = daily.FirstOrDefault(q => q.Kind == QuestKind.Ask);
        Check(ask != null && QuestText.AskKeys.Contains(ask.Param) && ask.Deadline == QuestGen.DayStart(t0).AddDays(1), "今日委托会出「聊点特别的」，题目从题库里挑、持续一整天");
        Check(daily.All(q => q.Kind != QuestKind.Walk && q.Kind != QuestKind.Water), "今日委托不出走走、喝水");
        var fresh = Enumerable.Range(0, 300).Select(_ => QuestGen.Pick(false, new QuestContext { Now = t0, SittingMinutes = 30 }, rng, null, cfg)).ToList();
        Check(fresh.All(q => q.Kind != QuestKind.Walk) && fresh.Any(q => q.Kind == QuestKind.Water), "刚坐下：不催走走，偶尔催喝水");
        var sat = Enumerable.Range(0, 300).Select(_ => QuestGen.Pick(false, new QuestContext { Now = t0, SittingMinutes = 150 }, rng, null, cfg)).ToList();
        var walk = sat.FirstOrDefault(q => q.Kind == QuestKind.Walk);
        Check(walk != null && sat.Count(q => q.Kind == QuestKind.Walk) > 60 && walk.Param == "2.5" && walk.Target == 5, "坐了两个半小时：常催起来走走（说明里带坐了几小时）");
        var night = new DateTime(2026, 12, 13, 23, 30, 0);
        var nq = Enumerable.Range(0, 200).Select(_ => QuestGen.Pick(false, new QuestContext { Now = night, SittingMinutes = 300, SleepAskedTonight = true }, rng, null, cfg)).ToList();
        Check(nq.All(q => q.Kind != QuestKind.Walk && q.Kind != QuestKind.Water), "深夜不催走走、喝水");
        var noCare = new QuestConfig { Care = false };
        var nc = Enumerable.Range(0, 300).Select(_ => QuestGen.Pick(false, new QuestContext { Now = night, SittingMinutes = 300 }, rng, null, noCare)).ToList();
        Check(nc.All(q => !q.Care), "关掉「她管你」：喝水、走走、早点睡都不出");

        string path = Path.Combine(Path.GetTempPath(), "lolis_quest_test2.json");
        try { File.Delete(path); } catch { }
        var book = new QuestBook(path);
        Check(book.Judge(null, "好", t0, out string err) == null && err.Contains("没有"), "没有要她判的：quest_done 勾不了");

        // 她判定：讲笑话（今日委托）
        var joke = new Quest { Kind = QuestKind.Ask, Param = "joke", Daily = true, IssuedAt = t0, Deadline = t0.AddHours(12) };
        book.Issue(joke);
        Check(book.Judge(null, "好", t0.AddMinutes(1), out err) == null, "还没说出口的：不能勾");
        book.MarkAnnounced(joke.Id);
        string frag = book.Fragment(t0.AddMinutes(1));
        Check(frag.Contains("讲个笑话") && frag.Contains("quest_done") && frag.Contains(joke.Id) && !frag.Contains("系统会自己算"), "实况里写明要她判定、带编号");
        var water = new Quest { Kind = QuestKind.Water, IssuedAt = t0, Deadline = t0.AddMinutes(20), Announced = true };
        book.Issue(water);
        Check(book.Judge(null, "嗯", t0.AddMinutes(2), out err) == null && err.Contains(joke.Id) && err.Contains(water.Id), "开着两个要她判的：得写编号");
        var j = book.Judge(joke.Id, "冷是冷了点，但我笑了。", t0.AddMinutes(3), out err);
        Check(j != null && j.Done && j.Reported && book.Unreported(t0.AddMinutes(3)).Count == 0, "勾掉笑话：完成、直接算报过喜（她这一轮自己回应）");
        Check(book.State.Stickers.Count == 1 && book.State.Stickers[0].Comment == "冷是冷了点，但我笑了。" && book.State.Stickers[0].Title == "讲个笑话", "贴一枚贴纸，评语是她勾的时候写的");
        Check(book.State.Streak == 1 && book.PeekNote() != null && book.PeekNote().Contains("第一次") && book.PeekNote().Contains("聊点特别的"), "第一次完成这类：要写小纸条");
        var w = book.Judge(null, "", t0.AddMinutes(30), out err);
        Check(w == null && err.Contains("没有"), "喝水过了截止：不能再勾");
        book.Expire(t0.AddMinutes(30));

        // 起来走走：离开够 5 分钟才算
        var walkQ = new Quest { Kind = QuestKind.Walk, Target = 5, Param = "2", IssuedAt = t0.AddHours(1), Deadline = t0.AddHours(1).AddMinutes(40), Announced = true };
        book.Issue(walkQ);
        Check(book.Away(t0.AddHours(1).AddMinutes(5), 2).Count == 0 && book.Away(t0.AddHours(1).AddMinutes(6), 1).Count == 0, "离开 2 分钟、回来又走 1 分钟：不够");
        Check(book.Away(t0.AddHours(1).AddMinutes(10), 5.2).Count == 1, "一口气离开 5 分钟：完成");
        Check(QuestText.Line(walkQ, t0).StartsWith("起来走走 5 分钟 · ") && !QuestText.Line(walkQ, t0).Contains("/5"), "走走不显示进度格");
        book.SetComment(walkQ.Id, "回来啦！外面冷不冷？要不要我给你暖暖。");
        book.SetComment(walkQ.Id, "第二句不该覆盖");
        Check(book.State.Stickers.Last().Comment == "回来啦！外面冷不冷？", "报喜那句的第一句当评语，不重复覆盖");

        // 小纸条：写完划掉；没写出来也划掉
        string reason = book.PeekNote();
        book.NoteWritten(reason, "今天的笑话我记住了。\n——萝莉斯", t0.AddHours(2));
        Check(book.State.Notes.Count == 1 && book.State.Notes[0].Reason == reason && book.PeekNote() != reason, "纸条写好：存进心愿簿、划掉这条");
        while (book.PeekNote() != null) book.NoteWritten(book.PeekNote(), null, t0.AddHours(2));
        Check(book.State.Notes.Count == 1, "没写出来的不存");

        // 连续 3 天：写纸条
        var b3 = new QuestBook(null);
        for (int d = 0; d < 3; d++)
        {
            var day = t0.AddDays(d);
            var q = new Quest { Kind = QuestKind.Pat, Target = 1, Daily = true, IssuedAt = day, Deadline = day.AddHours(8), Announced = true };
            b3.Issue(q);
            b3.Pat(day.AddMinutes(1));
            if (d == 1) Check(b3.PeekNote()?.StartsWith("他今天把你托他的事做完了") == true, "做完今日委托：她写张纸条谢他");
            if (d < 2) while (b3.PeekNote() != null) b3.NoteWritten(b3.PeekNote(), null, day);
        }
        Check(b3.State.Streak == 3 && b3.PeekNote() != null && b3.PeekNote().Contains("连续完成 3 天"), "今日委托连续 3 天：写纸条");
        Check(b3.CurrentStreak(t0.AddDays(3)) == 3 && b3.CurrentStreak(t0.AddDays(4)) == 0, "隔一天没做：连续天数归零");
        var snap = b3.Snapshot(t0.AddDays(2));
        Check(snap.stickers.Count == 3 && snap.stickers[0].At > snap.stickers[2].At && snap.streak == 3, "心愿簿快照：新的在前");

        // 旧存盘（没有贴纸）：读进来时把完成过的补成贴纸
        var back = new QuestBook(path);
        Check(back.State.Stickers.Count == 2 && back.State.Notes.Count == 1, "存盘读回：贴纸和纸条都在");
        var old = new QuestState();
        old.History.Add(new Quest { Kind = QuestKind.Hold, IssuedAt = t0, DoneAt = t0.AddMinutes(3), Reported = true });
        old.History.Add(new Quest { Kind = QuestKind.Chat, Target = 3, IssuedAt = t0, Expired = true });
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(old, LolisChat.Core.JsonOptions.Data));
        var legacy = new QuestBook(path);
        Check(legacy.State.Stickers.Count == 1 && legacy.State.Stickers[0].Title == "抱起来一次" && legacy.State.PendingNotes.Count == 0, "旧存盘：完成过的补成贴纸（不补纸条）");
        try { File.Delete(path); } catch { }

        Check(QuestPrompts.Announce(water).Contains("关心") && QuestPrompts.Report(walkQ, false).Contains("回来"), "她管你的说法");

        QuestsStep3();
    }

    /// <summary>第三步：贴纸攒够解锁小约定、里程碑、最长连续、谢礼。</summary>
    private static void QuestsStep3()
    {
        Console.WriteLine("[小委托] 解锁小约定、里程碑、谢礼");
        var t0 = new DateTime(2026, 12, 13, 14, 0, 0);
        var book = new QuestBook(null);
        int made = 0;
        Quest Quick(QuestKind k, DateTime at)
        {
            var q = new Quest { Kind = k, Target = 1, IssuedAt = at, Deadline = at.AddMinutes(30), Announced = true, Param = k == QuestKind.Feed ? "Snack" : k == QuestKind.Ask ? "joke" : null };
            book.Issue(q);
            made++;
            return q;
        }
        for (int i = 0; i < 9; i++) { var at = t0.AddMinutes(i); Quick(QuestKind.Pat, at); book.Pat(at.AddSeconds(5)); }
        Check(book.State.Stickers.Count == 9 && book.PeekUnlock() == null, "9 枚：还没解锁");
        var hold = Quick(QuestKind.Hold, t0.AddMinutes(20));
        book.Hold(t0.AddMinutes(21));
        var pu = book.PeekUnlock();
        Check(pu != null && pu.Value.at == 10 && pu.Value.kind == "nickname", "第 10 枚：排一个解锁（专属称呼）");
        Check(book.Milestones().First(m => m.Name == "10 枚贴纸").Reached && book.Milestones().First(m => m.Name == "10 枚贴纸").Tip.Contains("还在想"), "里程碑：10 枚达成、她还在想");
        Check(book.PactFragment() == null, "还没想好：实况里不写");
        var u = book.UnlockDone(10, "小笨蛋", t0.AddMinutes(22));
        Check(u != null && u.Kind == "nickname" && book.PeekUnlock() == null && book.PactFragment().Contains("「小笨蛋」") && book.PactFragment().Contains("称呼"), "想好了：存下、写进实况");
        Check(book.UnlockDone(10, "又一个", t0.AddMinutes(23)) == null && book.State.Unlocks.Count == 1, "同一个解锁点不重复");
        book.SetUnlockOff(10, true);
        Check(book.PactFragment() == null && book.UnlockList()[0].Off, "他停用了：实况里不再写");
        book.SetUnlockOff(10, false);
        Check(book.Milestones().First(m => m.Name == "10 枚贴纸").Tip.Contains("小笨蛋") && !book.Milestones().First(m => m.Name == "30 枚贴纸").Reached, "里程碑提示写解锁了什么；30 枚还没到");
        Check(QuestBook.UnlockKindAt(30) == "catchphrase" && QuestBook.UnlockKindAt(60) == "topic" && QuestBook.UnlockKindAt(300) != null && QuestBook.UnlockKindAt(250) == null, "解锁表：30 口头禅、60 小话题、之后每 100 枚一个");
        Check(QuestBook.NextUnlockAt(10) == 30 && QuestBook.NextUnlockAt(200) == 300, "下一个解锁点");

        // 她的回答拆成内容 + 要说的话
        var (item, speech) = QuestPrompts.SplitUnlock("「小笨蛋」\n以后就这么叫你了！\n不许反对喵。");
        Check(item == "小笨蛋" && speech == "以后就这么叫你了！不许反对喵。", "拆回答：第一行内容、后面是话");
        Check(QuestPrompts.SplitUnlock("称呼：阿呆").item == "阿呆" && QuestPrompts.SplitUnlock("").item == null, "拆回答：去掉「称呼：」前缀；空的不算");
        Check(QuestPrompts.UnlockAsk(30, "catchphrase", new[] { "喵呜" }).Contains("喵呜") && QuestPrompts.UnlockAsk(10, "nickname", null).Contains("称呼"), "解锁的说法：带上已有的别重复");

        // 最长连续、连续 7 天的谢礼
        var b7 = new QuestBook(null);
        for (int d = 0; d < 7; d++)
        {
            var day = t0.AddDays(d);
            var q = new Quest { Kind = QuestKind.Chat, Target = 1, Daily = true, IssuedAt = day, Deadline = day.AddHours(8), Announced = true };
            b7.Issue(q);
            b7.Chat(day.AddMinutes(1));
        }
        Check(b7.State.BestStreak == 7 && b7.PeekGift() != null && b7.PeekGift().Contains("7 天"), "连续 7 天：最长 7 天、排一张谢礼");
        b7.GiftDone(b7.PeekGift());
        Check(b7.PeekGift() == null, "谢礼画了就划掉");
        var q8 = new Quest { Kind = QuestKind.Chat, Target = 1, Daily = true, IssuedAt = t0.AddDays(9), Deadline = t0.AddDays(9).AddHours(8), Announced = true };
        b7.Issue(q8); b7.Chat(t0.AddDays(9).AddMinutes(1));
        Check(b7.State.Streak == 1 && b7.State.BestStreak == 7, "断了重新算，最长的还记着");
        var ms = b7.Milestones();
        Check(ms.First(m => m.Name == "连续 7 天").Reached && !ms.First(m => m.Name == "连续 14 天").Reached && !ms.First(m => m.Name == "样样都做过").Reached, "里程碑：连续天数按最长的算");
        Check(QuestPrompts.GiftIdea("今日委托他连续完成了 7 天", new[] { "陪聊 3 句" }).Contains("陪聊"), "谢礼画什么");
    }
}
