#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LolisChat.Features.Bond;
using LolisChat.Features.Life;
using LolisChat.Features.Memory;

/// <summary>见识（研究过的想得起来、不研究第二遍）和默契（你们之间的话、常喂的、委托口味）。对话、话头都是编的。</summary>
internal static partial class Program
{
    private static void Check(bool ok, string what, string? got) => Check(ok, ok ? what : what + "　实际：" + got);

    private static void LoreTests()
    {
        var now = new DateTime(2026, 12, 25, 20, 0, 0);
        string Old(string topic, string title, string body) => $"# {title}\n\n{body}\n\n—— 她 · 12-13\n\n> 选题：自己好奇的；资料：网上搜了「{topic}」\n";
        var penguin = Lores.Read(@"D:\n\研究_20261215_0155_为什么企鹅.md", Old("为什么企鹅站在冰上脚不会冻僵", "企鹅光脚踩冰居然不冻僵", "今天难得认真了一回。查完才发现，它们的脚本来就很冷。后面还有。"), now)!;
        Check(penguin.Topic == "为什么企鹅站在冰上脚不会冻僵" && penguin.At == new DateTime(2026, 12, 15, 1, 55, 0) && penguin.Subject == null, "旧笔记：题目从「网上搜了」里来，日子从文件名来");
        Check(penguin.Gist == "查完才发现，它们的脚本来就很冷。后面还有。", "…开头的闲话跳过，从像结论的那句起取");
        Check(Lores.Read("a.md", "# 我的待办\n\n买牛奶", now) == null && Lores.Read("a.md", "", now) == null, "不是她写的研究笔记（没有「选题」那行）：不认");
        var free = Lores.Read(@"D:\n\研究_坏名字.md", "# 云为什么是白的\n\n因为光。\n\n> 选题：自己好奇的；资料：凭她自己知道的", now)!;
        Check(free.Topic == "云为什么是白的" && free.At == now, "没上网查的旧笔记拿标题当题目；文件名认不出日子就用写文件的时间");

        var job = new ResearchJob { Topic = "为什么猫爱钻纸箱", Subject = "纸箱", Source = "curious", MaterialFrom = "网上搜了「别的」", Points = { "窄的地方有安全感", "纸板保暖" } };
        var box = Lores.Read(@"D:\n\研究_20261224_2000_猫.md", Research.NoteFile("# 猫和箱子\n\n正文。", job), now)!;
        Check(box.Topic == "为什么猫爱钻纸箱" && box.Subject == "纸箱" && box.Gist == "窄的地方有安全感；纸板保暖" && box.Title == "猫和箱子", "新笔记：题目、主角、弄明白的写在末尾，读得回来");
        job.Subject = null;
        Check(Lores.Read("x.md", Research.NoteFile("# 猫和箱子\n\n正文。", job), now)!.Subject == null, "没有主角也读得回来");
        string two = Research.NoteFile("# 第一份\n\n" + new string('字', 300) + "\n\n—— 她 · 12-24\n\n# 第二份\n\n重复的话", job);
        Check(two.Contains("第一份") && !two.Contains("第二份") && two.Contains("> 题目：为什么猫爱钻纸箱"), "模型一次写了两份：只留第一份");
        Check(Research.NoteFile("# 标题\n\n# 小标题\n\n正文", job).Contains("小标题"), "…开头就连着两个标题的不算两份");

        // 同题、不同题
        string[] topics = { "为什么打哈欠会传染", "为什么键盘的字母不是按顺序排的", "为什么海獭睡觉的时候要手牵手", "为什么月亮永远只把同一面朝向地球", "为什么萤火虫发光不会把自己烫到" };
        var again = new[] { ("为什么打哈欠会传染给别人", 0), ("为什么键盘字母不是按ABC排列的", 1), ("海獭为什么要手牵手睡觉", 2), ("月亮为什么总是同一面对着地球", 3), ("萤火虫发光为什么不烫", 4) };
        Check(again.All(a => Lores.Alike(a.Item1, topics[a.Item2]) >= Lores.SameAt), "换个说法的同一个问题认得出", string.Join("、", again.Select(a => Lores.Alike(a.Item1, topics[a.Item2]).ToString("0.00"))));
        Check(topics.SelectMany((a, i) => topics.Skip(i + 1).Select(b => Lores.Alike(a, b))).Max() < Lores.SameAt && Lores.Alike("为什么火烈鸟总爱单脚站着睡觉", topics[2]) < Lores.SameAt && Lores.Alike("", "") == 0, "不同的问题不会当成一样的");

        var offered = Research.ParseTopics("1. 为什么打哈欠会传染给别人｜好奇｜哈欠\n- 「糖为什么会拉丝」｜看到了甜品｜主角：糖丝\n题目：猫为什么踩奶 | 想知道 | 一个太长太长的主角名字");
        Check(offered.Count == 3 && offered[1] == ("糖为什么会拉丝", "看到了甜品", "糖丝") && offered[2] is { topic: "猫为什么踩奶", subject: null }, "拆三个题目：编号、引号、「主角：」去掉，太长的主角不要");
        Check(Research.ParseTopics("彩虹为什么是弯的\n下雨后看到了") is [("彩虹为什么是弯的", "下雨后看到了", null)] && Research.ParseTopics("").Count == 0 && Research.ParseTopics(null).Count == 0, "没照格式写的按老样子读");
        Check(Lores.Fresh(offered, o => o.topic, topics).topic == "糖为什么会拉丝" && Lores.Fresh(offered, o => o.topic, Array.Empty<string>()).topic == offered[0].topic, "挑第一个没研究过的");
        Check(Lores.Fresh(new[] { ("为什么打哈欠会传染", "甲"), ("萤火虫和灯泡谁发光厉害", "乙") }, o => o.Item1, topics).Item2 == "乙", "都研究过时挑出来的不是空的（题目带着理由、科目一起来）");
        Check(Lores.Fresh(new[] { "为什么打哈欠会传染", "萤火虫和灯泡谁发光厉害" }, t => t, topics) == "萤火虫和灯泡谁发光厉害", "三个都研究过：挑最不像的，照样研究");
        Check(Research.TopicAsk("curious", null!, Enumerable.Range(0, 30).Select(i => "题" + i)) is var ask && ask.Contains("题11") && !ask.Contains("题12"), "告诉她最近十二个题目，别越攒越长");

        // 说到时想起来
        Lore L(string topic, int day, string? subject = null) => new Lore(topic, subject, topic, new DateTime(2026, 12, day), topic + ".md", "因为如此");
        var all = topics.Select((t, i) => L(t, 10 + i)).Append(L("为什么企鹅站在冰上脚不会冻僵", 15)).Append(L("为什么企鹅的脚踩在冰上不会冻伤", 19)).Append(L("为什么猫爱钻纸箱", 21, "纸箱")).ToList();
        var none = new Dictionary<string, DateTime>();
        string? Of(string said) => Lores.For(said, "Lolis", all, none, now)?.Text;
        foreach (string said in new[] { "为什么突然报错了", "你为什么不理我", "我睡觉的时候你在干嘛", "帮我想想晚饭吃什么", "今天好累", "我去睡觉了", "你睡觉了吗", "我刚买了个键盘", "脚好冷", "今晚月亮好圆", "怎么又下雨了", "你在吗", "现在几点了", "为什么要上班", "晚上好", "" })
            Check(Of(said) == null, "闲聊不扯研究：" + said, Of(said) ?? "");
        foreach (var (said, topic) in new[] { ("打哈欠了", topics[0]), ("贝壳", ""), ("海獭牵手睡觉的视频好可爱", topics[2]), ("月亮为什么老是一面朝着我们", topics[3]), ("萤火虫！", topics[4]), ("企鹅的脚不冷吗", "为什么企鹅的脚踩在冰上不会冻伤"), ("快递的纸箱还没扔", "为什么猫爱钻纸箱") })
            Check(topic == "" ? Of(said) == null : Of(said) is string t && t.Contains("「" + topic + "」") && t.Contains("因为如此"), "说到了就想起来：" + said, Of(said) ?? "");
        Check(Of("企鹅的脚不冷吗" + new string('长', 90)) == null, "一大段贴进来的文章：不在里面找");
        var files = Lores.For("企鹅的脚不冷吗", "Lolis", all, none, now)!.Files;
        Check(files.Count == 2, "同一个问题研究过两遍：两篇一起记成提过了");
        Check(Lores.For("企鹅的脚不冷吗", "Lolis", all, files.ToDictionary(f => f, _ => now.AddDays(-1)), now) == null && Lores.For("企鹅的脚不冷吗", "Lolis", all, files.ToDictionary(f => f, _ => now.AddDays(-4)), now) != null
            && Lores.For("企鹅的脚不冷吗", "Lolis", all, files.ToDictionary(f => f, _ => now.AddDays(2)), now) != null, "三天内不重复；时间往回拨过也不会一直不提");
        Check(Of("你最近研究了什么") is string list && list.Contains("「为什么猫爱钻纸箱」、「为什么企鹅的脚踩在冰上不会冻伤」、「") && !list.Contains("冻僵"), "问她研究过什么：列最近三个，同一个问题只列一遍", Of("你最近研究了什么") ?? "");
        Check(Of("我最近研究了什么都忘了") == null && Lores.For("你最近研究了什么", "Lolis", new List<Lore>(), none, now) == null, "…说的是他自己、她什么都没研究过：不给");
        Check(Lores.Distinct(all).Count == 7, "数研究过几个问题：重复的算一个");

        // 拿来画画
        var paint = PaintTopics.FromToday(new PaintToday { Research = new[] { "甲", "乙" }, Song = "丙" });
        Check(paint.Where(p => p.Kind == PaintTopicKind.Research).Select(p => (p.Text, p.Weight)).SequenceEqual(new[] { ("你研究过的「甲」", 0.5), ("你研究过的「乙」", 0.5) }) && paint.Count == 3, "画画题材：研究过的几个合起来算一份");
    }

    private static void RapportTests()
    {
        var day = new DateTime(2026, 12, 3);
        string[] spoken = { "21:05 他：猫饼侦探，出动！", "21:06 她：收到，本猫饼侦探这就去。" };
        RapportState With(string say = "猫饼侦探")
        {
            var s = new RapportState();
            Check(Rapport.Learn(s, say, "找丢掉的文件时给她起的外号", day, spoken, _ => 1), "日记里写到、那天真说过：记下");
            return s;
        }
        var st = With();
        Check(!Rapport.Learn(st, "没说过的话", "编的", day, spoken, _ => 0) && !Rapport.Learn(st, "出动", "太短", day, spoken, _ => 0) && !Rapport.Learn(st, "收到本猫饼侦探这就去", "", day, spoken, _ => 0)
            && !Rapport.Learn(new RapportState(), "猫饼侦探", "平常话", day, spoken, _ => Rapport.CommonDays) && st.Words.Count == 1, "没说过的、两个字的、没写意思的、天天挂在嘴边的：不收");
        Check(Rapport.Heard(st, "猫饼侦探在吗", day.AddHours(23)) == (false, null) && Rapport.Known(st).Count == 0, "当天再说到：还不算");
        var (changed, word) = Rapport.Heard(st, "猫饼 侦探！来活了", day.AddDays(4));
        Check(changed && word?.Say == "猫饼侦探" && Rapport.Known(st).Count == 1 && Rapport.Line(word!).Contains("「猫饼侦探」是你们俩之间的话：找丢掉的文件时给她起的外号（12 月 3 日来的"), "隔天又说到：算数了，给她一句（标点空格不管）");
        word!.Given = day.AddDays(4);
        Check(Rapport.Heard(st, "猫饼侦探", day.AddDays(5)).word == null && Rapport.Heard(st, "猫饼侦探", day.AddDays(8)).word != null, "提醒过的三天里不重复");
        Check(Rapport.Heard(st, "今天吃什么", day.AddDays(9)).word == null && Rapport.Heard(st, "猫饼侦探" + new string('长', 90), day.AddDays(9)).word == null, "没说到、贴进来的长文章：不给");
        Check(Rapport.Learn(st, "猫饼侦探出动", "又写到", day.AddDays(20), new[] { "他：猫饼侦探出动" }, _ => 1) && st.Words.Count == 1 && st.Words[0].Mean.StartsWith("找丢掉"), "日记再写到差不多的一句：算又出现一天，不多记一条");
        var once = With();
        Rapport.Heard(once, "嗯", day.AddDays(Rapport.KeepDays)); int kept = once.Words.Count; Rapport.Heard(once, "嗯", day.AddDays(Rapport.KeepDays + 1));
        Check(kept == 1 && once.Words.Count == 0, "只出现过一次：三十天后忘掉");
        Check(Rapport.Forget(st, "猫饼侦探") && st.Words.Count == 0 && !Rapport.Learn(st, "猫饼侦探", "又来", day.AddDays(30), spoken, _ => 0) && !Rapport.Forget(st, "没有的"), "他让忘掉的：日记再写到也不收");

        // 日记顺带要的那一项
        string plain = Diary.Instruction(false), more = Diary.Instruction(true);
        Check(plain.EndsWith("- loops：他自己的事里，那天随口提到、过几天值得问一句的（他要去做、在等结果、打算弄完的），最多 2 件，没有就填 []。你想要的、你跟他讨过的不算。\n  what 用一句话写清是什么事（15 字内），ask 是哪天问（MM-dd，那天之后 1~7 天）。\n只输出一个 JSON 对象，不加解释、不加代码块：{\"diary\":\"……\",\"summary\":\"……\",\"loops\":[{\"what\":\"……\",\"ask\":\"MM-dd\"}]}")
            && !plain.Contains("ours"), "关着：不多一条规矩、不多一个字段", plain[^200..]);
        Check(more.Contains("- ours：") && more.EndsWith("\"loops\":[{\"what\":\"……\",\"ask\":\"MM-dd\"}],\"ours\":{\"say\":\"……\",\"mean\":\"……\"}}"), "开着：多一条规矩、多一个字段", more[^160..]);
        const string Good = "{\"diary\":\"今天找文件\",\"summary\":\"找文件\",\"loops\":[{\"what\":\"交作业\",\"ask\":\"12-05\"}],\"ours\":{\"say\":\"猫饼侦探\",\"mean\":\"外号\"}}";
        Check(Diary.Ours(Good) == ("猫饼侦探", "外号") && Diary.Parse(Good, day).diary == "12-03 日记：今天找文件" && OpenLoops.Parse(Good, day).Count == 1, "读得出那一句，日记、惦记的事照旧");
        Check(Diary.Ours(Good.Replace("{\"say\":\"猫饼侦探\",\"mean\":\"外号\"}", "null")) == null && Diary.Ours("{\"ours\":[]}") == null && Diary.Ours("{\"ours\":{\"say\":1}}") == null && Diary.Ours("乱写") == null, "没有、写歪了：当没有");
        string broken = Good.Replace("猫饼侦探", "他说\"猫饼\"侦探");
        Check(Diary.Ours(broken) == null && Diary.Parse(broken, day) == ("12-03 日记：今天找文件", "找文件") && OpenLoops.Parse(broken, day).Count == 1, "抄原话带了引号读不出来：日记、惦记的事不受连累");

        // 常喂的
        var fed = new RapportState();
        for (int i = 0; i < 3; i++) Rapport.Fed(fed, "布丁", "Snack", day.AddDays(i));
        Rapport.Fed(fed, "汽水", "Drink", day); Rapport.Fed(fed, "项链", "Gift", day); Rapport.Fed(fed, "", "Meal", day);
        Check(Rapport.Usual(fed, false) == "布丁" && Rapport.Usual(fed, true) == null && fed.Fed.Count == 2, "喂过三回算常喂；礼物不算吃的");
        Check(Needs.AskInstruction(new NeedAsk(Needs.Hungry, 0), new NeedLevels(0.5, 0.9, 0.9), "布丁").Contains("（他常给你「布丁」，提到它也行）") && !Needs.AskInstruction(new NeedAsk(Needs.Hungry, 0), new NeedLevels(0.5, 0.9, 0.9)).Contains("（他常"), "讨吃的时想着他常喂的；没有就和以前一样");

        // 委托口味
        var q = new QuestState { Stickers = Enumerable.Range(0, 10).Select(_ => new Sticker { Kind = QuestKind.Pat }).ToList() };
        for (int i = 0; i < 10; i++) { q.History.Add(new Quest { Kind = QuestKind.Hold, Announced = true, Expired = true }); q.History.Add(new Quest { Kind = QuestKind.Water, Announced = true, Expired = true }); }
        q.History.Add(new Quest { Kind = QuestKind.Feed, Expired = true }); q.History.Add(new Quest { Kind = QuestKind.Feed, Announced = true, Expired = true, Withdrawn = true });
        var taste = QuestGen.Taste(q);
        Check(taste(QuestKind.Pat) == 1.5 && taste(QuestKind.Hold) == 0.5 && taste(QuestKind.Water) == 1 && taste(QuestKind.Feed) == 1 && taste(QuestKind.Chat) == 1, "爱做的多出、老过期的少出；催喝水的不看这个；没说出口的、撤回的不算");
        Check(QuestGen.Taste(new QuestState())(QuestKind.Pat) == 1, "新用户：和以前一样");
        int Holds(Func<QuestKind, double>? t) { var rng = new Random(5); return Enumerable.Range(0, 600).Count(_ => QuestGen.Pick(false, new QuestContext { Now = new DateTime(2026, 12, 25, 15, 0, 0), Morale = 60 }, rng, null, new QuestConfig(), t).Kind == QuestKind.Hold); }
        Check(Holds(taste) < Holds(null) * 0.75, "老过期的那种真的出得少了", $"{Holds(taste)} / {Holds(null)}");
    }
}
