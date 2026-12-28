#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using LolisChat.Features.Expression;
using LolisChat.Features.Life;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Time;
using LolisChat.Plugin;

/// <summary>随手画画、翻资料（短、简单）和学画画、研究（精细）分得开：画法、写法、仓库、文件名、怎么算数。</summary>
internal static partial class Program
{
    private static async Task HobbyTests()
    {
        Console.WriteLine("[随手做的] 涂鸦、小记和画作、研究笔记分开");
        var now = new DateTime(2026, 12, 26, 17, 30, 0);
        string root = Directory.CreateTempSubdirectory("lolis-hobby-").FullName;
        try
        {
            // 画：提示词、想画什么
            string p = PaintLogic.BuildPrompt(PaintLogic.DoodlePrompt, "窗边的猫", now);
            Check(p.Contains("quick doodle") && p.Contains("窗边的猫") && !p.Contains('{'), "涂鸦有自己的提示词，占位符都填上", p);
            Check(PaintLogic.IdeaSystem("猫", Hobbies.Paint).Contains("越简单越好") && !PaintLogic.IdeaSystem("猫", "学画画").Contains("越简单越好"), "问她画什么：随手画画只要一两样东西，学画画不限");

            // 仓库：涂鸦单放一个子文件夹，互相不拿
            string mod = Directory.CreateDirectory(Path.Combine(root, "mod")).FullName, mine = Directory.CreateDirectory(Path.Combine(root, "mine")).FullName;
            foreach (string d in new[] { mod, mine }) { Directory.CreateDirectory(Path.Combine(d, "涂鸦")); File.WriteAllText(Path.Combine(d, "01_大画.png"), "1"); }
            File.WriteAllText(Path.Combine(mine, "涂鸦", "01_大画.png"), "1");
            var packs = new[] { ("lolischat", mod) };
            var paintings = PaintStock.All(PaintStock.Both, packs, mine);
            var doodles = PaintStock.All(PaintStock.Both, packs, mine, doodles: true);
            Check(paintings.Count == 2 && doodles.Single().File == Path.Combine(mine, "涂鸦", "01_大画.png") && !paintings.Select(x => x.Key).Contains(doodles[0].Key), "两边各拿各的，同名的也分开记用没用过");
            Check(PaintStock.Status(doodles, new[] { doodles[0].Key }, "涂鸦仓库") == "涂鸦仓库用尽，1 张都用过了" && PaintStock.Status(Array.Empty<StockPicture>(), Array.Empty<string>(), "涂鸦仓库") == "涂鸦仓库是空的", "说清楚是哪个仓库");

            // 相册、回忆册认得出来
            string art = Directory.CreateDirectory(Path.Combine(root, "画")).FullName, notes = Directory.CreateDirectory(Path.Combine(root, "笔记")).FullName;
            foreach (string f in new[] { "画_20261226_1000.png", "涂鸦_20261226_1730.png", "涂鸦本.png" }) File.WriteAllText(Path.Combine(art, f), "1");
            var job = new ResearchJob { Work = Hobbies.Study, Topic = "猫为什么呼噜", Subject = "呼噜", Source = "curious", MaterialFrom = "网上搜了「猫为什么呼噜」" };
            string jot = Research.NotePath(notes, now, job.Topic, jot: true), full = Research.NotePath(notes, now, job.Topic);
            string text = Research.NoteFile("# 呼噜是在哄自己\n\n原来猫不舒服的时候也会呼噜，像在哄自己。\n\n—— 萝莉斯 · 12-26", job);
            File.WriteAllText(jot, text); File.WriteAllText(full, text);
            Check(Path.GetFileName(jot) == "小记_20261226_1730_猫为什么呼噜.md" && Path.GetFileName(full).StartsWith("研究_"), "翻资料记的叫「小记_…」");
            Check(string.Join("、", Album.Paintings(art).Where(i => i.Light).Select(i => Path.GetFileName(i.File))) == "涂鸦_20261226_1730.png" && Album.Paintings(art).Count == 3 && Album.ResearchNotes(notes).Count(i => i.Light) == 1, "相册、回忆册：随手的标得出来，别的图不误认");
            Check(Lores.Read(jot, text, now.AddDays(9)) is { Topic: "猫为什么呼噜", Subject: "呼噜" } lore && lore.At == now && lore.Gist.Contains("哄自己"), "小记也是见识：聊到时想得起来");

            // 小记怎么写
            string ask = Research.JotAsk(job, "一段资料", now), blind = Research.JotAsk(job, "", now);
            Check(ask.Contains("一段资料") && ask.Contains("两三句") && ask.Contains("12-26") && blind.Contains("凭你自己知道") && !Research.NoteAsk(job, now, false).Contains("两三句"), "小记只要两三句，研究笔记照旧");

            // 熟练度：两件随手的算一件
            Check(Proficiency.Of("画画", 6, 0, Proficiency.PaintLevels).Level == 1 && Proficiency.Of("画画", 6, 0, Proficiency.PaintLevels, light: 2) is { Level: 0, ToNext: 1, Works: 6, Score: 5 }, "熟练度：涂鸦两张算一张，张数照实说");

            // 事件簿：涂鸦、小记也算画了、写了
            JournalEntry E(string kind, string t) => new JournalEntry { At = now, Kind = kind, Text = t };
            var day = DayTimeline.Summarize(DayTimeline.Build(new[] { E("note.paint", "涂鸦完成"), E("note.paint", "画作完成"), E("note.ok", "小记 · 呼噜"), E("note.ok", "研究笔记 · 猫"), E("note.ok", "小记性不好") }));
            Check(day is { Paintings: 2, Research: 2 }, "她的一天：都数进去", $"{day.Paintings} {day.Research}");

            // 小计划：两回都没出东西就不再先挑它
            var acts = new List<ActOption> { new ActOption { Kind = ActKind.Play, Name = Hobbies.Paint, Minutes = 30 } };
            var plan = new DayPlanState { Items = { new PlanItem { Kind = PlanKind.Paint, Activity = Hobbies.Paint, Text = "画一张画" } } };
            DayPlanner.NoteActivity(plan, Hobbies.Paint + " ×13", now);
            bool again = DayPlanner.Prefer(plan, acts, 50) != null;
            DayPlanner.NoteActivity(plan, Hobbies.Paint, now); DayPlanner.NoteActivity(plan, "跳绳", now);
            Check(again && DayPlanner.Prefer(plan, acts, 50) == null && plan.Items[0].Tries == 2 && !plan.Items[0].Done, "小计划：画了两回没出东西，就去做别的");
            Check(DayPlanner.Note(plan, PlanKind.Paint, now) != null, "…后来真画出来了，照样算做完");

            // 时长写在 VPet 的活动表里：随手的比正式的短
            string lps = File.ReadAllText(Path.Combine(RepoRoot(), "mod", "pet", "vup.lps"));
            Check(lps.Contains("Name#随手画画:") && lps.Contains("Time#30:") && lps.Contains("Name#翻资料:") && lps.Contains("Time#25:"), "随手画画 30 分钟，翻资料 25 分钟");

            // 真走一遍手艺台：开着分三步、每张都临摹，随手画画还是一次涂完
            Directory.CreateDirectory(Path.Combine(root, "refs")); File.WriteAllBytes(Path.Combine(root, "refs", "a.png"), new byte[] { 1 });
            using var beat = new Heartbeat(new ManualClock(now));
            using var m = new PaintModule(root, beat, new GateSpeaker()) { Cfg = new PaintConfig { Endpoint = "https://paint.invalid", AskIdea = false, Source = "api", CopyEvery = 1, Stages = true } };
            m.Api.Reply.SetResult(HttpStatusCode.OK);
            m.Crafts.WorkStarted(Hobbies.Paint, 30);
            await m.Crafts.Settled();
            var craft = m.Crafts.Current("画画")!;
            Check(craft.Get("copyRef") == null && m.Plan(craft).Count == 0, "随手画画：不临摹、不分步");
            m.Crafts.WorkEnded(true, "到点");
            await m.Crafts.Settled().WaitAsync(TimeSpan.FromSeconds(10));
            Check(m.Api.Paths.Single().EndsWith("/generations", StringComparison.Ordinal) && Path.GetFileName(craft.Get("final")) == "涂鸦_20261226_1730.png" && craft.Get("how") == Hobbies.Doodle && m.Shown == 1
                && PaintState.Open(Path.Combine(root, "paint_state.json")).Value.Count == 0, "…收工出一张涂鸦，不算进临摹的张数", craft.Get("final"));
        }
        finally { Directory.Delete(root, true); }
    }
}
