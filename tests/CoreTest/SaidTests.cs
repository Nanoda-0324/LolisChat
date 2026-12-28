using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Expression;

/// <summary>聊天记录里的小字：气泡里冒过、历史里没有的话补进来；她睡着时的回绝。</summary>
internal static partial class Program
{
    private static void SaidTests()
    {
        Console.WriteLine("[聊天记录小字] 气泡里的话补齐、睡着时回绝");
        var t0 = new DateTime(2026, 12, 25, 3, 0, 0);
        var history = new List<Msg> { Msg.User("在吗"), Msg.Assistant("[开心]在呀。\n\n怎么了喵？") };
        var book = new SaidBook();
        IReadOnlyList<(string text, DateTime at)> At(double seconds, bool busy = false) => book.Settle(t0.AddSeconds(seconds), busy, () => history, "小测");

        // VPet 自己冒的
        string longLine = string.Concat(Enumerable.Repeat("很长的一句台词", 40));
        Check(book.Native("升级了!\r\n真棒", t0) == "VPet · 升级了! 真棒" && book.Native(longLine, t0) == "VPet · " + longLine, "VPet 冒的：并成一行，长的也写全，不截断");
        Check(book.Native("讨厌啦~", t0) != null && book.Native("讨厌啦~", t0.AddSeconds(30)) == null && book.Native("讨厌啦~", t0.AddMinutes(3)) != null && book.Native("  ", t0) == null, "同一句一分钟内只记一次，隔得久照记");

        // 选项对话：他挑一句，VPet 接着冒的第一句是回他的
        Check(!book.Answers(t0), "他没挑过：VPet 冒的不算回他");
        book.Picked(t0);
        Check(book.Answers(t0.AddSeconds(1)) && !book.Answers(t0.AddSeconds(2)), "挑了一句：接着冒的第一句算回他，再后面的不算");
        book.Picked(t0);
        Check(!book.Answers(t0.AddSeconds(30)) && !book.Answers(t0.AddSeconds(1)), "隔了半分钟才冒的不算，也不再等");
        var talk = ChatLog.Merge(new List<ChatLine>(), new[]
        {
            new ChatNote { At = t0, Kind = ChatNote.His, Text = "是不是偷偷摸鱼了" }, new ChatNote { At = t0.AddSeconds(1), Kind = "up", Text = "聊天 · 心气 +1" },
            new ChatNote { At = t0.AddSeconds(2), Kind = ChatNote.Hers, Text = "摸鱼，最爽了喵" }, new ChatNote { At = t0.AddSeconds(3), Kind = "sys", Text = "VPet · 。。。。" },
        });
        Check(string.Join("｜", talk.Select(l => (l.IsNote ? "小字" : l.IsUser ? "他" : "她") + l.Text)) == "他是不是偷偷摸鱼了｜小字聊天 · 心气 +1｜她摸鱼，最爽了喵｜小字VPet · 。。。。", "选项对话的一来一回是话框，别的照旧是小字");

        // 她说的
        book.Ours("在呀。 怎么了喵？", t0); book.Ours("嘿嘿，我出布！", t0); book.Ours("（她睡着了，等她醒了再玩）", t0);
        Check(At(5).Count == 0 && At(9, busy: true).Count == 0, "刚说完、这一轮还没完：先不记");
        var got = At(10);
        Check(got.Select(g => g.text).SequenceEqual(new[] { "小测 · 嘿嘿，我出布！", "提示 · 她睡着了，等她醒了再玩" }) && got.All(g => g.at == t0), "历史里有的不记（空白不一样也认得）；玩小游戏时说的、括号里的提示记下，时间是说的那时 " + string.Join("｜", got.Select(g => g.text)));
        Check(At(60).Count == 0, "对过一次就不再对");
        book.Ours("说得很慢的一轮", t0);
        Check(At(300, busy: true).Count == 0 && At(601, busy: true).Count == 1, "她一直在说：最多等十分钟");
        // 短的一句碰巧是别的话里的几个字：照记；历史里单独有这么一句：不记
        history.Add(Msg.Assistant("要是你觉得好呀那就这么定。来了！等我一下"));
        book.Ours("好呀", t0); book.Ours("来了", t0);
        got = At(700);
        Check(got.Count == 1 && got[0].text == "小测 · 好呀", "两三个字的话：历史里得是单独一句才算同一句 " + string.Join("｜", got.Select(g => g.text)));
        string essay = string.Concat(Enumerable.Repeat("很长很长的一段回复。", 150));
        history.Add(Msg.Assistant(essay));
        book.Ours(essay, t0);
        Check(At(800).Count == 0, "一千多字的回复，历史里有：不再截短了另记一条");
        book.Ours("平手啦，再来一局！", t0.AddMinutes(20));
        Check(book.Native("平手啦，再来一局！", t0.AddMinutes(20).AddSeconds(5)) != null && At(1220).Count == 0, "她说的还没对上，VPet 先冒了同一句：只留一条");
        Check(SaidBook.IsHint("（没打开：地址不对）") && !SaidBook.IsHint("（歪头）主人在看什么？") && !SaidBook.IsHint("（歪头）你好（笑）") && !SaidBook.IsHint("你好"), "整句在一对括号里才是提示，带旁白的话不是");

        // 睡着时
        Check(SleepRefusal.Line("玩") == "（她睡着了，等她醒了再玩）" && SaidBook.IsHint(SleepRefusal.Line("去")), "睡着时的回绝：玩和去干活同一个说法");
        Check(SleepRefusal.Hint(true).Contains("关闭夜间睡眠") && !SleepRefusal.Hint(false).Contains("夜间睡眠") && SleepRefusal.Due(DateTime.MinValue, t0) && !SleepRefusal.Due(t0, t0.AddHours(5)) && SleepRefusal.Due(t0, t0.AddHours(6)), "小字提示：夜里说关夜间睡眠，白天说先叫醒；六小时一次");
    }
}
