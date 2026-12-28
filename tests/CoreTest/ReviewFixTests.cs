using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Dialogue;
using LolisChat.Features.Life;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.Time;

/// <summary>代码审查找出来、修过的问题：每条守一个回归。</summary>
internal static partial class Program
{
    private static void ReviewFixTests()
    {
        Console.WriteLine("[审查修复] 设置、事件簿、历史");
        string dir = Path.Combine(Path.GetTempPath(), "lolis-review-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var clock = new ManualClock(new DateTime(2026, 12, 17, 3, 0, 0));
        try
        {
            // 设置：读（缓存没命中）和写同一节同时发生，不能互相等死
            string path = Path.Combine(dir, "settings.json");
            File.WriteAllText(path, "{}");
            var store = new SettingsStore(path, clock);
            var recap = store.Section<RecapConfig>();
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(1.5));
            var readers = Enumerable.Range(0, 4).Select(i => Task.Run(() => { while (!stop.IsCancellationRequested) { bool m = recap.Value.Monthly; } })).ToList();
            var writer = Task.Run(() => { bool on = false; while (!stop.IsCancellationRequested) { on = !on; recap.Update(c => c.Letter = on); } });
            Check(Task.WaitAll(readers.Append(writer).ToArray(), TimeSpan.FromSeconds(15)), "设置：同一节边读边写不会卡死");

            // 设置：文件读不懂时不自动导入；真要写先把原文件留个底
            string bad = Path.Combine(dir, "bad.json");
            string broken = "{\"paint\":{\"enabled\":false},\"recap\":{\"monthly\":fal";
            File.WriteAllText(bad, broken);
            var store2 = new SettingsStore(bad, clock);
            Check(!store2.ImportSection("slash", new JsonObject()) && File.ReadAllText(bad) == broken, "设置：读不懂时不导入、原文件不动");
            store2.Section<RecapConfig>().Update(c => c.Card = false);
            var kept = Directory.GetFiles(dir, "bad.json.读不懂-*");
            Check(kept.Length == 1 && File.ReadAllText(kept[0]) == broken && File.ReadAllText(bad).Contains("\"card\""), "设置：真要写时原文件先留底再写");

            // 设置：写盘失败时内存里不留这次的改动，不会跟着下一次保存别的节写进去
            string held = Path.Combine(dir, "held.json");
            File.WriteAllText(held, "{\"recap\":{\"card\":true}}");
            var store3 = new SettingsStore(held, clock);
            var sec = store3.Section<RecapConfig>();
            bool failed = false;
            using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                try { sec.Update(c => c.Card = false); } catch (IOException) { failed = true; } catch (UnauthorizedAccessException) { failed = true; }
            }
            store3.Section<KnowledgeLikeConfig>().Update(c => c.N = 2);
            Check(failed && JsonNode.Parse(File.ReadAllText(held))!["recap"]!["card"]!.GetValue<bool>(), "设置：上一次没写成的改动不会被下一次保存带进去");

            // 事件簿：上次写到一半（末尾没换行），重启后的第一条好记录不能跟着丢
            string jdir = Path.Combine(dir, "journal");
            var book = new JournalBook(jdir, clock);
            book.Add("t.one", "one");
            File.AppendAllText(Directory.GetFiles(jdir)[0], "{\"at\":\"2026-12-17T03:00:00\",\"kind\":\"t.ha");
            var again = new JournalBook(jdir, clock);
            again.Add("t.two", "two");
            again.Add("t.three", "three");
            var reread = new JournalBook(jdir, clock).Read(new DateTime(2026, 12, 1), new DateTime(2027, 1, 1)).Select(e => e.Text).ToList();
            Check(reread.SequenceEqual(new[] { "one", "two", "three" }), "事件簿：半截的那行不会吞掉下一条");

            // 历史：只认我们写的系统占位句，他打的「［系统设计］」不动
            Check(!ChatLog.IsSystemStub("［系统设计］这是什么意思？") && ChatLog.IsSystemStub("［系统·主动搭话｜静默 5 分钟，你自己开了口］")
                && ChatLog.IsSystemStub("［系统·搭话机会｜你刚干完活，系统记了一笔］\n完成 · 学画画") && !ChatLog.IsSystemStub("［系统·没收尾\n］"), "历史：系统占位句的认法");
            var h = new HistoryStore(null);
            h.Add(Msg.User("［系统设计］这是什么意思？"));
            h.Add(Msg.User("［系统·主动搭话｜静默 5 分钟，你自己开了口］"));
            h.Add(Msg.User("在吗"));
            Check(h.Repair() == 1 && h.Messages.Count == 2 && h.Messages[0].Content.StartsWith("［系统设计］"), "历史：修复只去掉没回答的系统占位句，他打的字不动");
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    private static void ReviewFixTests2()
    {
        Console.WriteLine("[审查修复] 回顾、归档、记忆、预算");
        string dir = Path.Combine(Path.GetTempPath(), "lolis-review2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // 回顾：只有专心、只有心愿的月份不算空；没过完的段不记进度
            Check(!new RecapStats { FocusRounds = 1 }.IsEmpty && !new RecapStats { Wishes = 1 }.IsEmpty && new RecapStats().IsEmpty, "回顾：只有专心或心愿也写");
            var cfg = new RecapConfig();
            var now = new DateTime(2026, 12, 17, 9, 0, 0);
            Check(Recap.Over(RecapPeriod.Month(2026, 11), now, cfg) && !Recap.Over(RecapPeriod.Month(2027, 3), now, cfg) && !Recap.Over(RecapPeriod.Year(2026), now, cfg)
                && Recap.Over(RecapPeriod.Year(2026), new DateTime(2026, 12, 31, 19, 0, 0), cfg), "回顾：未来的月份不算过完；12-31 晚上算今年过完");

            // 聊天归档：一行坏了只跳过这一行
            var arc = new ChatArchive(dir);
            arc.Append(new List<Msg> { new Msg { Role = "user", Content = "一", At = new DateTime(2026, 11, 3) }, new Msg { Role = "assistant", Content = "二", At = new DateTime(2026, 11, 3) } });
            string month = Path.Combine(dir, "chat_2026-11.jsonl");
            File.AppendAllText(month, "{坏的\n");
            arc.Append(new List<Msg> { new Msg { Role = "user", Content = "三", At = new DateTime(2026, 11, 4) } });
            Check(arc.ReadMonth("2026-11").Select(m => m.Content).SequenceEqual(new[] { "一", "二", "三" }), "归档：坏行跳过，同月别的照读");

            // 读 JSON：整份是 null 时用 .bak
            string mem = Path.Combine(dir, "memory.json");
            File.WriteAllText(mem, "null");
            File.WriteAllText(mem + ".bak", "[{\"Id\":1,\"Content\":\"旧的\"}]");
            var loaded = LolisChat.Kernel.AtomicFile.ReadJson<List<LolisChat.Features.Memory.MemoryEntry>>(mem, JsonOptions.Data).Value;
            Check(loaded?.Count == 1 && loaded[0].Content == "旧的" && File.ReadAllText(mem).Contains("旧的"), "读 JSON：主文件是 null 时改用 .bak，主文件马上写好");

            // 记忆：彻底删了最大编号的，新记的不复用这个编号
            var store = new LolisChat.Features.Memory.MemoryStore(null);
            var a = store.Add("fact", "甲");
            var b = store.Add("fact", "乙");
            store.Purge(b.Id);
            var c = store.Add("fact", "丙");
            Check(c.Id > b.Id && store.Live.All(e => e.Id != b.Id), "记忆：彻底删掉的编号不再发给新记忆");
            string kept = Path.Combine(dir, "purge.json");
            var onDisk = new LolisChat.Features.Memory.MemoryStore(kept);
            var secret = onDisk.Add("fact", "密码是 hunter2");
            onDisk.Add("fact", "丁");
            onDisk.Purge(secret.Id);
            Check(!File.ReadAllText(kept).Contains("hunter2") && File.Exists(kept + ".bak") && !File.ReadAllText(kept + ".bak").Contains("hunter2"), "记忆：彻底删掉的，备份里也不留原文");

            // 预算：凌晨 4 点前占的额度，4 点后才退，不退今天的
            var clock = new ManualClock(new DateTime(2026, 12, 17, 3, 59, 0));
            var budget = new LolisChat.Kernel.Budget.BudgetBook(null, clock, () => new LolisChat.Kernel.Budget.BudgetSettings { SidePerDay = 1 });
            budget.TryUse(LolisChat.Kernel.Budget.CostKind.Side, "A", out _, out string dayA);
            clock.Advance(TimeSpan.FromMinutes(2));
            Check(budget.TryUse(LolisChat.Kernel.Budget.CostKind.Side, "B", out _, out _), "预算：4 点换天，额度重新算");
            budget.Refund(LolisChat.Kernel.Budget.CostKind.Side, dayA);
            Check(!budget.TryUse(LolisChat.Kernel.Budget.CostKind.Side, "C", out _), "预算：昨天那笔取消了不退今天的额度");

            // 历史：被裁的那段没归档上就先不裁
            var h = new HistoryStore(null);
            for (int i = 0; i < 6; i++) { h.Add(Msg.User(new string('x', 100))); h.Add(new Msg { Role = "assistant", Content = new string('y', 100) }); }
            h.Trimmed = ms => false;
            int count = h.Messages.Count;
            Check(!h.TrimIfNeeded(300, 0.5) && h.Messages.Count == count, "历史：归档失败时不裁");
            h.Trimmed = ms => true;
            Check(h.TrimIfNeeded(300, 0.5) && h.Messages.Count < count, "历史：归档成功才裁");
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    private static async Task ReviewFixTests3()
    {
        Console.WriteLine("[审查修复] 开口仲裁、旧时间线导入");
        // 开口仲裁：已经选中、正在想的那句，他开口了就不说
        var clock = new ManualClock(new DateTime(2026, 12, 17, 10, 0, 0));
        var speaker = new KSpeaker();
        var voice = new LolisChat.Kernel.Voice.VoiceArbiter(speaker, clock, () => new LolisChat.Kernel.Voice.VoiceRules(), new LolisChat.Kernel.MemoryLog());
        var gate = new TaskCompletionSource<LolisChat.Kernel.Voice.SpokenLine>();
        string dropped = null;
        voice.Offer(new LolisChat.Kernel.Voice.Utterance("主动搭话", _ => gate.Task) { DropWhenUserSpeaks = true, NeedsPresence = false, Dropped = why => dropped = why });
        var tick = voice.Tick(new LolisChat.Kernel.World.WorldSnapshot { Now = clock.Now });
        voice.UserSpoke();
        gate.SetResult(new LolisChat.Kernel.Voice.SpokenLine("在干嘛呀"));
        if (tick != null) await tick;
        Check(speaker.Lines.Count == 0 && dropped == "他开口了" && voice.Composing == null, "开口仲裁：想的时候他开口了，想完也不说，位置让出来");

        // 旧时间线导入：导两次不重
        string dir = Path.Combine(Path.GetTempPath(), "lolis-review3-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string tl = Path.Combine(dir, "timeline.json");
            File.WriteAllText(tl, "[{\"at\":\"2026-11-02T10:00:00\",\"kind\":\"up\",\"text\":\"心气 +3\"}]");
            var book = new JournalBook(Path.Combine(dir, "journal"), clock);
            int first = LolisChat.Kernel.Storage.LegacyLayout.ImportTimeline(tl, book);
            int second = LolisChat.Kernel.Storage.LegacyLayout.ImportTimeline(tl, book);
            Check(first == 1 && second == 0 && book.Read(new DateTime(2026, 11, 1), new DateTime(2026, 12, 1)).Count == 1, "旧时间线：导两次也只有一条");
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    [SettingsSection("reviewTestOther", "实验室", "测试")]
    private sealed class KnowledgeLikeConfig
    {
        public int N { get; set; } = 1;
    }
}
