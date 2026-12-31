using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Bond;
using LolisChat.Features.Dialogue;
using LolisChat.Features.Life;
using LolisChat.Kernel;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.Storage;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.World;

/// <summary>异常恢复复查（155ade4）找出来、修过的问题：文件暂时读不到、写不进去、重试时不出错。</summary>
internal static partial class Program
{
    /// <summary>占住一个文件：share = None 读写都不让；Read = 能读不能换。</summary>
    private static FileStream Hold(string path, FileShare share) => new FileStream(path, FileMode.Open, FileAccess.Read, share);

    private static async Task ReviewFixTests5()
    {
        Console.WriteLine("[异常恢复] 暂时读不到的文件不当成空的存回去，写不进去不当成功");
        string dir = Path.Combine(Path.GetTempPath(), "lolis-review5-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var clock = new ManualClock(new DateTime(2026, 12, 17, 10, 0, 0));
        try
        {
            // 公共件：五种情况分得清
            string jf = Path.Combine(dir, "x.json");
            Check(AtomicFile.ReadJson<List<int>>(jf, JsonOptions.Data).State == ReadState.Missing, "读：没有文件");
            File.WriteAllText(jf, "[1,2]");
            Check(AtomicFile.ReadJson<List<int>>(jf, JsonOptions.Data).Value.Count == 2, "读：读好了");
            using (Hold(jf, FileShare.None))
                Check(AtomicFile.ReadJson<List<int>>(jf, JsonOptions.Data) is { State: ReadState.Unavailable, CanOverwrite: false }, "读：被占着算「暂时读不到」，不能覆盖");
            File.WriteAllText(jf, "[坏");
            Check(AtomicFile.ReadJson<List<int>>(jf, JsonOptions.Data) is { State: ReadState.Damaged, CanOverwrite: true } && Directory.GetFiles(dir, "x.json.bad-*").Length == 1, "读：坏了、没备份，坏的另存一份");

            // 02：历史文件启动时被占着：从空的开始但不覆盖；解开后存盘把原来的接在前面
            string hp = Path.Combine(dir, "history.json");
            var h0 = new HistoryStore(hp);
            h0.Add(Msg.User("原来的一句")); h0.Add(Msg.Assistant("原来的回答"));
            h0.Save();
            var h = new HistoryStore(hp);
            using (var lockH = Hold(hp, FileShare.None))
            {
                Check(h.LoadOrEmpty() == ReadState.Unavailable && h.Messages.Count == 0, "历史：被占着读不到，先从空的开始");
                h.Add(Msg.User("新的一句"));
                bool threw = false;
                try { h.Save(); } catch (IOException) { threw = true; }
                Check(threw, "历史：还读不到时存盘会失败（不盖原文件）");
            }
            h.Save();
            var back = new HistoryStore(hp); back.LoadOrEmpty();
            Check(back.Messages.Select(m => m.Content).SequenceEqual(new[] { "原来的一句", "原来的回答", "新的一句" }), "历史：解开后补读原来的，这次新说的接在后面");

            // 03：委托簿启动时读不到：不出题、不存盘；解开后读回原来的纸条和回信
            string qp = Path.Combine(dir, "quests.json");
            var q0 = new QuestBook(qp);
            q0.State.Notes.Add(new QuestNote { At = clock.Now.AddDays(-1), Reason = "测试", Text = "给你的纸条" });
            Check(q0.ReplyToNote(clock.Now.AddDays(-1), "收到啦", clock.Now), "（测试）先回一句");
            QuestBook q;
            using (Hold(qp, FileShare.None)) q = new QuestBook(qp);
            Check(!q.Ready && q.State.Notes.Count == 0, "委托簿：读不到时标成没准备好");
            q.Issue(new Quest { Id = "q-new", Kind = QuestKind.Pat, Deadline = clock.Now.AddHours(2) });
            var check = new QuestBook(qp);
            Check(check.State.Notes.Count == 1 && check.State.Notes[0].Reply == "收到啦", "委托簿：没准备好时的改动不存盘，原来的纸条和回信还在");
            Check(q.TryReload() && q.State.Notes.Count == 1, "委托簿：解开后读回来");

            // 05：回信写不进文件就不算回上
            using (Hold(qp, FileShare.Read))
            {
                Check(!q.ReplyToNote(clock.Now.AddDays(-1), "改一句", clock.Now) && q.State.Notes[0].Reply == "收到啦", "纸条回信：存不上返回 false，纸条照旧");
            }

            // 04：预算账本读不到 / 写不进：有上限的不放行
            string bp = Path.Combine(dir, "budget.json");
            var bs = new BudgetSettings { SidePerDay = 1 };
            var b0 = new BudgetBook(bp, clock, () => bs);
            Check(b0.TryUse(CostKind.Side, "测试", out _), "（测试）先用掉今天唯一的一次");
            BudgetBook b1;
            using (Hold(bp, FileShare.None))
            {
                b1 = new BudgetBook(bp, clock, () => bs);
                Check(!b1.TryUse(CostKind.Side, "测试", out string why) && why.Contains("无法读取"), "预算：账本读不到时不放行");
            }
            Check(!b1.TryUse(CostKind.Side, "测试", out _), "预算：读到以后按账本算，用满了照样拦");
            string bp2 = Path.Combine(dir, "budget2.json");
            var b2 = new BudgetBook(bp2, clock, () => bs);
            b2.Used(CostKind.Side);   // 先建出文件
            File.WriteAllText(bp2, JsonSerializer.Serialize(new { day = BudgetBook.DayKey(clock.Now) }));
            using (Hold(bp2, FileShare.Read))
                Check(!b2.TryUse(CostKind.Side, "测试", out string why2) && why2.Contains("未能保存") && b2.Used(CostKind.Side) == 0, "预算：这一次记不进账本就不放行、不算数");

            // 附注 A：设置文件启动时读不到：不写盘；解开后刷新读回原来的
            string sp = Path.Combine(dir, "settings.json");
            File.WriteAllText(sp, "{\"selfcare\":{\"enabled\":false},\"other\":{\"keep\":1}}");
            SettingsStore store;
            using (Hold(sp, FileShare.None)) store = new SettingsStore(sp, clock);
            store.Refresh(true);
            Check(!store.Section<SelfCareConfig>().Value.Enabled && File.ReadAllText(sp).Contains("\"other\""), "设置：启动时读不到，解开后刷新读回原来的（别的节也还在）");

            // 06：布局标记暂时读不到，也不会猜成 1.x
            string root = Path.Combine(dir, "layout-test");
            var layout = new DataLayout(root);
            layout.EnsureDirectories();
            layout.MarkVersion(DataLayout.CurrentVersion, clock.Now);
            File.WriteAllText(Path.Combine(root, "config.json"), "{}");
            using (Hold(layout.VersionFile, FileShare.None))
                Check(layout.DetectVersion() == DataLayout.CurrentVersion, "布局：标记暂时读不到，仍按 2.0 算（不去根目录找文件）");

            // 14：生成完、冒气泡前复查，已经不该说了就作废
            var sp2 = new GateSpeaker();
            var voice = new VoiceArbiter(sp2, clock, () => new VoiceRules(), new MemoryLog());
            bool open = true; string dropped = null;
            voice.Offer(new Utterance("委托出题", async _ => { await Task.Yield(); open = false; return new SpokenLine("摸摸我"); }) { NeedsPresence = false, StillValid = () => open, Dropped = w => dropped = w });
            var t = voice.Tick(new WorldSnapshot { Now = clock.Now });
            if (t != null) await t;
            Check(sp2.Lines.Count == 0 && dropped != null && dropped.Contains("不用说"), "开口：等模型时委托撤回了，想好的那句不说");

            // 01（对话层那一半）：当前记录存不上就不换，指向的还是原来那份
            string ha = Path.Combine(dir, "work_a.json"), hb = Path.Combine(dir, "work_b.json");
            var wh = new HistoryStore(ha);
            wh.Add(Msg.User("A 的活")); wh.Save();
            bool switched = true;
            using (Hold(ha, FileShare.Read)) { try { wh.SwitchTo(hb); } catch (Exception) { switched = false; } }
            Check(!switched && wh.Path == ha && wh.Messages.Count == 1, "工作台记录：当前的存不上就不换（项目和记录不会一个指 A 一个指 B）");

            // 12：归档写到一半（给人看的 txt 被占着）：原样记录照存、算成功；同一批再归档不会记两遍
            var arc = new ChatArchive(Path.Combine(dir, "archive"), "chat");
            var batch = new List<Msg> { new Msg { Role = "user", Content = "在吗", At = new DateTime(2026, 12, 1, 9, 0, 0) }, new Msg { Role = "assistant", Content = "在呀", At = new DateTime(2026, 12, 1, 9, 0, 5) } };
            Directory.CreateDirectory(arc.Dir);
            string txt = Path.Combine(arc.Dir, "chat_2026-12.txt");
            File.WriteAllText(txt, "");
            using (Hold(txt, FileShare.None)) Check(arc.Append(batch) == 2, "归档：给人看的 txt 写不上不算失败（原样记录已存）");
            arc.Append(batch);
            Check(arc.ReadMonth("2026-12").Count == 2 && File.ReadAllText(txt).Split('\n', StringSplitOptions.RemoveEmptyEntries).Length == 2, "归档：同一批再归档一次，不会记两遍");

            // 13：补写昨天的日记一次写完：备份里不会有「今天」的日记
            string mp = Path.Combine(dir, "memory.json");
            var mem = new LolisChat.Features.Memory.MemoryStore(mp);
            mem.Add("fact", "他喜欢猫");
            var yesterday = DateTime.Now.Date.AddDays(-1);
            mem.AddDiary(yesterday, "昨天一起听了歌", null);
            var onDisk = AtomicFile.ReadJson<List<LolisChat.Features.Memory.MemoryEntry>>(mp, JsonOptions.Data).Value;
            var inBak = AtomicFile.ReadJson<List<LolisChat.Features.Memory.MemoryEntry>>(mp + ".bak", JsonOptions.Data).Value;
            Check(onDisk.Any(e => e.Type == "diary" && e.Timestamp.Date == yesterday) && !inBak.Any(e => e.Type == "diary" && e.Timestamp.Date == DateTime.Now.Date), "日记：补写昨天的一次写完，备份里不会留成今天的");

            // 15：替换的那条不在，不新记
            int before = mem.Live.Count;
            bool rejected = false;
            try { mem.Add(null, "fact", "他喜欢猫", replacesId: 999); } catch (ArgumentException) { rejected = true; }
            Check(rejected && mem.Live.Count == before, "记忆：替换一条不存在的，什么都不记");

            // 17：摘要清空了自动补
            var cat = mem.Live.First(e => e.Type == "fact");
            mem.Update(cat.Id, summary: "", content: "他特别喜欢橘猫");
            Check(!string.IsNullOrWhiteSpace(mem.Get(cat.Id).Summary) && mem.Get(cat.Id).Summary.Contains("橘猫"), "记忆：清空摘要后自动补，跟重启后一样");

            // 附注 B：他删掉的日记，那天不再自动补写
            var diary = mem.Live.First(e => e.Type == "diary");
            mem.ForgetId(diary.Id);
            Check(mem.HasDiary(yesterday), "日记：删掉的那天算写过，不再自动补写");
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }
}
