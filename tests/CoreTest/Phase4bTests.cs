using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Features.Bond;
using LolisChat.Features.Expression;
using LolisChat.Features.Life;
using LolisChat.Kernel.World;

/// <summary>阶段四第二波：回信、一起听歌、梦、节日、熟练度。</summary>
internal static partial class Program
{
    private static void SecondWaveTests()
    {
        Console.WriteLine("[第二波] 回信、一起听歌、梦、节日、熟练度");

        // 回信：她第二天才读到，每封只读一次
        var book = new QuestBook(null);
        var d0 = new DateTime(2026, 12, 14, 20, 0, 0);
        book.QueueNote("今日委托连续 3 天");
        book.NoteWritten(book.PeekNote(), "连着三天都没让我失望呢。", d0);
        var noteAt = book.Snapshot(d0).notes.Single().At;
        Check(!book.ReplyToNote(noteAt, "   ", d0) && !book.ReplyToNote(noteAt.AddMinutes(1), "回信", d0), "回的是空的、找不到那张：不记");
        Check(book.ReplyToNote(noteAt, "我也很开心", d0.AddHours(1)) && book.Snapshot(d0).notes.Single().Reply == "我也很开心", "在纸条下面回一句，回忆册里看得到");
        Check(book.TakeReplyToRead(d0.AddHours(2)) == null, "当天她还读不到");
        var read = book.TakeReplyToRead(new DateTime(2026, 12, 15, 9, 0, 0));
        Check(read?.Reply == "我也很开心" && book.Snapshot(d0).notes.Single().ReplyRead, "第二天读到，记上读过了");
        Check(book.TakeReplyToRead(new DateTime(2026, 12, 15, 10, 0, 0)) == null, "每封只读一次");
        book.ReplyToNote(noteAt, "改一下", new DateTime(2026, 12, 15, 11, 0, 0));
        Check(!book.Snapshot(d0).notes.Single().ReplyRead && book.TakeReplyToRead(new DateTime(2026, 12, 15, 23, 0, 0)) == null && book.TakeReplyToRead(new DateTime(2026, 12, 16, 8, 0, 0))?.Reply == "改一下",
            "重新回一句：她要再读一遍（也是第二天）");

        // 一起听歌：断开 10 分钟算新的一回；听够 3 回才提，一天一次
        var songs = new SongBookState();
        var t = new DateTime(2026, 12, 15, 20, 0, 0);
        for (int i = 0; i < 5; i++) SongBook.Record(songs, "晴天 - 周杰伦", t.AddMinutes(i), 1);
        SongBook.Record(songs, "晴天 - 周杰伦", t.AddMinutes(30), 1);
        SongBook.Record(songs, "七里香 - 周杰伦", t.AddMinutes(31), 1);
        var sunny = songs.Songs.Single(s => s.Title.StartsWith("晴天"));
        Check(sunny.Times == 2 && sunny.Minutes == 6 && SongBook.Top(songs, 1)[0].Title.StartsWith("晴天"), "连着听算一回、断开 10 分钟算新的一回；按一起听的分钟排");
        Check(SongBook.Hint(songs, "晴天 - 周杰伦", "2026-12-15") == null, "才听两回：不提");
        SongBook.Record(songs, "晴天 - 周杰伦", t.AddHours(2), 1);
        Check(SongBook.Hint(songs, "七里香 - 周杰伦", "2026-12-15") == null && SongBook.Hint(songs, null, "2026-12-15") == null, "不是在放的这首、没在放：不提");
        Check(SongBook.Hint(songs, "晴天 - 周杰伦", "2026-12-15")?.Contains("一起听过 3 回") == true && SongBook.Hint(songs, "晴天 - 周杰伦", "2026-12-15") == null, "听够 3 回提一次，同一天不再提");
        Check(SongBook.Hint(songs, "晴天 - 周杰伦", "2026-12-16") != null, "第二天再放还能提");
        Check(SongBook.Duration(35) == "35 分钟" && SongBook.Duration(130) == "2 小时 10 分" && SongBook.Duration(120) == "2 小时", "时长的写法");

        // 梦：素材挑几件，第二天醒来到下午之前提一次
        var items = new List<DayItem>
        {
            new DayItem { At = t, Kind = DayKind.Life, Text = "开始学习 · 研究" },
            new DayItem { At = t, Kind = DayKind.Talk, Text = "（她说的话不当素材）" },
            new DayItem { At = t, Kind = DayKind.Paint, Text = "画作完成" },
            new DayItem { At = t, Kind = DayKind.VPet, Text = "升级了" },
        };
        string facts = Dream.Facts(items, 3);
        Check(facts == "他来跟你聊了 3 句；开始学习 · 研究；画作完成" && Dream.Facts(new List<DayItem>(), 0) == "", "梦的素材：他来聊过天 + 她做的事（她说的话、VPet 提示不算）；没东西是空的");
        Check(Dream.Instruction(facts).Contains("不超过 80 个字"), "做梦的指令");
        var dream = new DreamState { Day = "2026-12-15", Text = "梦见画笔变成了企鹅。" };
        Check(Dream.Fragment(dream, new DateTime(2026, 12, 15, 23, 0, 0), new DateTime(2026, 12, 15)) == null, "当天不提");
        Check(Dream.Fragment(dream, new DateTime(2026, 12, 16, 15, 0, 0), new DateTime(2026, 12, 16)) == null, "第二天下午就不提了");
        Check(Dream.Fragment(dream, new DateTime(2026, 12, 16, 9, 0, 0), new DateTime(2026, 12, 16))?.Contains("画笔变成了企鹅") == true && dream.Told
            && Dream.Fragment(dream, new DateTime(2026, 12, 16, 10, 0, 0), new DateTime(2026, 12, 16)) == null, "第二天早上提一次");

        // 节日：holidays.txt 写了名字的 + 固定日子的
        var extra = Festivals.Parse("# 注释\n2026-02-17 春节\n2026-05-01 劳动节\n2026-10-03\n2026-12-25 圣诞 # 自己写的\n坏行");
        Check(extra.Count == 3 && extra[new DateTime(2026, 2, 17)] == "春节", "holidays.txt：一行一个「日期 名字」，没写名字、坏行不算");
        Check(Festivals.Of(new DateTime(2026, 2, 17), extra) == "春节" && Festivals.Of(new DateTime(2026, 12, 24)) == "平安夜" && Festivals.Of(new DateTime(2026, 12, 15)) == null, "春节（自己写的）、平安夜（固定的）、平常日子");
        Check(Festivals.Of(new DateTime(2026, 5, 1), extra) == "劳动节" && Festivals.Of(new DateTime(2026, 12, 25), extra) == "圣诞节", "同一个名字不重复；「圣诞」和「圣诞节」算一个");

        // 熟练度：一件 1 分、♥ 一个 2 分
        var s0 = Proficiency.Of("画画", 3, 0, Proficiency.PaintLevels);
        var s1 = Proficiency.Of("画画", 4, 1, Proficiency.PaintLevels);
        var top = Proficiency.Of("研究", 20, 0, Proficiency.ResearchLevels);
        Check(s0.Level == 0 && s0.Word == "还在学" && s0.ToNext == 3 && s0.NextWord == "有点样子了", "3 张：还在学，再 3 分到下一档");
        Check(s1.Score == 6 && s1.Level == 1 && s1.Word == "有点样子了", "♥ 算 2 分：4 张 + 1 个 ♥ 升档");
        Check(top.Level == 2 && top.ToNext == 0 && top.NextWord == null, "最高档");
        string prompt = "A small finished painting made by Lolis, a cheerful anime girl desktop pet who is still learning to draw.\nFeel: Warm, a little clumsy but sincere.";
        Check(Proficiency.ApplyToPaintPrompt(prompt, 0) == prompt, "第 0 档：提示词不动");
        string p2 = Proficiency.ApplyToPaintPrompt(prompt, 2);
        Check(p2.Contains("who draws quite well now") && p2.Contains("confident and sincere") && !p2.Contains("still learning"), "画得挺好：提示词里不再是「还在学」");
        Check(Proficiency.ApplyToPaintPrompt("Lolis {skill}; {feel}", 1) == "Lolis who has been practicing drawing for a while; getting steadier, sincere", "自己写的模板可以用 {skill} {feel}");
        Check(Proficiency.ApplyToPaintPrompt("Draw {idea}. {craft}", 3) == "Draw {idea}. " + Proficiency.PaintCraft(3) && !Proficiency.ApplyToPaintPrompt(prompt, 3).Contains(Proficiency.PaintCraft(3)), "写了 {craft} 才带构图、细节、完成度；默认模板不加");
        Check(Proficiency.Fragment(s1, Proficiency.Of("研究", 0, 0, Proficiency.ResearchLevels)) == "你的手艺：画画现在算「有点样子了」（画了 4 张，他点过 1 个 ♥）"
            && Proficiency.Fragment(Proficiency.Of("画画", 0, 0, Proficiency.PaintLevels), Proficiency.Of("研究", 0, 0, Proficiency.ResearchLevels)) == null, "实况里那一句；都没做过不写");
    }
}
