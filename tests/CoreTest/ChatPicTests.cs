#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Dialogue;
using LolisChat.Features.Expression;

/// <summary>聊天里的表情图：记号怎么认、哪些能发、一轮给哪几张、发过的怎么进历史。</summary>
internal static partial class Program
{
    private static async Task ChatPicTests()
    {
        Console.WriteLine("[表情图] 记号");
        Check(PicTag.Cut("好呀[发图：应援]") == ("应援", "好呀") && PicTag.Cut("【发图: 应援 】冲！") == ("应援", "冲！") && PicTag.Cut("[发图：哭哭（委屈得掉眼泪）]") == ("哭哭", ""), "写在哪儿、什么括号都认，连说明一起抄也认");
        Check(PicTag.Cut("好[发图：甲]呀[发图：乙]") == ("甲", "好呀") && PicTag.Cut("我去发图：等等") == (null, "我去发图：等等") && PicTag.Cut(null) == (null, null), "写了几个取第一个，都去掉；没有记号原样");
        Check(new[] { "好呀[发图：]", "好呀[发图： ]", "好呀（发图：）", "好呀[发图：" }.All(t => PicTag.Cut(t) == (null, "好呀")) && PicTag.Cut("（发图：墨镜）酷吧") == ("墨镜", "酷吧") && PicTag.Cut("看[发图：墨镜\n第二行") == ("墨镜", "看\n第二行") && PicTag.Cut("好[发图：甲（" + new string('长', 90) + "）]") == ("甲", "好"), "没写名字、圆括号、没收尾、说明太长：也去掉，不漏给他看");
        ChatPic Pic(string name, string mood, string words = "") => new ChatPic(name, "虚构的样子", mood, words.Split('|', StringSplitOptions.RemoveEmptyEntries), null, null, "包/" + name);
        string line = "［实况 12-25｜" + ChatPics.Line(new[] { Pic("甲", "happy"), Pic("乙乙", "sad") }, asked: false) + "］";
        Check(PicTag.Offered(line, "甲") && PicTag.Offered(line, "乙乙") && !PicTag.Offered(line, "乙") && !PicTag.Offered(line, "名字") && !PicTag.Offered(null, "甲") && !PicTag.Offered("［实况｜前台：甲（窗口）、甲（］", "甲"), "那一轮的实况里给过的才算", line);

        Console.WriteLine("[表情图] 自带的说明表");
        var table = ChatPicTable.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "mod", "lolischat", "chatpics.json")));
        var rows = table.Pics.Where(r => !r.Skip).ToList();
        Check(rows.Count > 80 && table.Pics.Select(r => r.Photo.ToLowerInvariant()).Distinct().Count() == table.Pics.Count && rows.Select(r => r.Name).Distinct().Count() == rows.Count, "一张一行，名字不重", rows.Count.ToString());
        Check(rows.All(r => ChatPics.GoodName(r.Name) && ChatPics.Moods.Contains(r.Mood) && r.Use.Length is > 1 and <= 12 && r.Use.IndexOfAny("（）、｜［］".ToCharArray()) < 0), "名字、心情、说明都写对了",
            string.Join("、", rows.Where(r => !ChatPics.GoodName(r.Name) || !ChatPics.Moods.Contains(r.Mood) || r.Use.Length is <= 1 or > 12).Select(r => r.Name)));
        Check(rows.All(r => r.Mood != ChatPics.Topic || r.Words.Length > 0), "只在说到时用的，都写了说到什么");
        var all = ChatPics.Usable(table, rows.Select(r => new OpenPhoto(r.Photo, "图库里的名字", new[] { ChatPics.Tag })));
        Check(all.Count == rows.Count && all.Count(p => p.Hours != null) == rows.Count(r => r.At.Length > 0) && all.Count(p => p.Days != null) == rows.Count(r => r.Days.Length > 0), "钟点、日子都读得懂");

        // 他审过、说不要的六张：图库里标着「表情包」也不发；以前发过的还认得出是哪张
        var no = new[] { "伸手", "学猫", "就是你", "和猫玩", "唱歌", "歪头等" };
        var barred = table.Pics.Where(r => no.Contains(r.Name)).ToList();
        Check(barred.Count == no.Length && barred.All(r => r.Skip) && ChatPics.Usable(table, barred.Select(r => new OpenPhoto(r.Photo, "图库里的名字", new[] { ChatPics.Tag }))).Count == 0
            && ChatPics.Photo(table, all, "伸手") == "2025/58.png" && ChatPics.Photo(table, all, all[0].Name) == all[0].Photo && ChatPics.Photo(table, all, "没有这张") == null, "说了不要的不发，聊天记录里发过的照样显示");

        Console.WriteLine("[表情图] 哪些能发");
        var small = ChatPicTable.Parse("""
            {"pics": [   // 注释、多余的逗号都行
                {"photo": "包/a.png", "name": "甲", "use": "样子", "mood": "happy"},
                {"photo": "包/b.png", "name": "乙", "use": "样子", "mood": "sad"},
                {"photo": "包/c.png", "name": "丙", "skip": true},
            ]}
            """);
        OpenPhoto Open(string photo, string name, params string[] tags) => new OpenPhoto(photo, name, tags);
        var got = ChatPics.Usable(small, new[] { Open("包\\A.png", "官方名"), Open("包/c.png", "丙", "表情包"), Open("别的/1.png", "新的", "表情包", "生气"), Open("别的/2.png", "没标的", "插画"), Open("别的/3.png", "乙", "表情包"), Open("别的/4.png", "带（括号）", "表情包"), Open("别的/5.png", "看不出", "表情包") });
        Check(string.Join("｜", got.Select(p => p.Name + p.Mood)) == "新的sulk｜看不出any｜甲happy", "表里写了的照表，没解锁的没有；没写到的看标签；和表里重名、名字带括号的不要", string.Join("｜", got.Select(p => p.Name + p.Mood)));
        Check(ChatPics.Usable(new ChatPicTable(), new[] { Open("包/a.png", "甲", "表情包", "开心") }).Single() is { Name: "甲", Mood: "happy" }, "说明表没读成：照样能用标签");

        Console.WriteLine("[表情图] 一轮给哪几张");
        var day = new DateTime(2026, 11, 3, 15, 0, 0);
        List<ChatPic> Choose(string? his, PicMood mood = PicMood.Fine, DateTime? at = null, string[]? recent = null, int seed = 1) => ChatPics.Choose(all, his, mood, at ?? day, recent ?? Array.Empty<string>(), new Random(seed));
        var talk = Enumerable.Range(0, 200).Select(i => Choose("晚上吃火锅还是点外卖", seed: i)).ToList();
        Check(talk.All(c => c.Count == ChatPics.Offer && c.Distinct().Count() == c.Count && c.Count(p => p.Mood == ChatPics.Topic) is > 0 and <= ChatPics.OnTopic && c.Where(p => p.Mood == ChatPics.Topic).All(p => p.Words.Any("晚上吃火锅还是点外卖".Contains))), "说到吃的：有几张吃的，剩下的各种心情都有");
        Check(talk.All(c => c.Where(p => p.Mood != ChatPics.Topic).GroupBy(p => p.Mood).Count() >= 4) && talk.SelectMany(c => c).Select(p => p.Name).Distinct().Count() > 40, "不会总是那几张");
        Check(Enumerable.Range(0, 50).All(i => Choose(null, seed: i).All(p => p.Mood != ChatPics.Topic)), "她自己开口的：不拿说到才用的凑数");
        Check(Enumerable.Range(0, 50).All(i => Choose("晚上吃什么，哈哈", PicMood.Hurt, seed: i) is { Count: > 0 } c && c.All(p => p.Mood is "sad" or "sulk")), "她伤心着：只有难过、赌气的");
        Check(Enumerable.Range(0, 50).All(i => Choose("在吗", PicMood.Low, seed: i).All(p => p.Mood is not ("happy" or "love" or "proud" or "tease" or "shy" or ChatPics.Topic))), "低落时：没有笑着的");
        Check(Enumerable.Range(0, 50).All(i => Choose("睡了吗", seed: i).All(p => p.Mood != ChatPics.Sleep)) && Choose("睡了吗", PicMood.Asleep, day.Date.AddHours(23)) is { Count: > 0 } bed && bed.All(p => p.Mood == ChatPics.Sleep), "睡觉的图只在夜里；她睡着了只有睡觉的");
        Check(Choose("圣诞快乐").All(p => p.Days == null) && Choose("圣诞快乐", at: new DateTime(2026, 12, 25, 12, 0, 0)).Any(p => p.Days != null), "只在那几天的，别的日子不给");
        var over = new[] { new ChatPic("年底", "样子", "happy", Array.Empty<string>(), (22, 6), (1230, 102), "包/x") };
        bool Has(DateTime t) => ChatPics.Choose(over, null, PicMood.Fine, t, Array.Empty<string>(), new Random(1)).Count == 1;
        Check(Has(new DateTime(2026, 12, 30, 22, 0, 0)) && Has(new DateTime(2027, 1, 2, 5, 59, 0)) && !Has(new DateTime(2027, 1, 2, 6, 0, 0)) && !Has(new DateTime(2027, 1, 3, 1, 0, 0)) && !Has(new DateTime(2026, 12, 29, 23, 0, 0)), "跨过零点、跨过年底的也认");
        var few = new[] { Pic("一", "happy"), Pic("二", "sad"), Pic("三", "wow"), Pic("四", "no") };
        Check(ChatPics.Choose(few, null, PicMood.Fine, day, new[] { "一", "二", "三", "四" }, new Random(1)).Select(p => p.Name).OrderBy(n => n).SequenceEqual(new[] { "三", "四" }.OrderBy(n => n)), "刚发过的先不给；解锁得少，只避开一半");
        Check(ChatPics.Choose(Array.Empty<ChatPic>(), "哈哈", PicMood.Fine, day, Array.Empty<string>(), new Random(1)).Count == 0, "一张都没解锁：不给");
        var want = new PicCue(true, Array.Empty<string>(), Array.Empty<string>());
        var cheers = new[] { Pic("笑", "happy") };
        foreach (var state in new[] { PicMood.Unwell, PicMood.Asleep })
            Check(ChatPics.Choose(cheers, "发张开心的表情", state, day, Array.Empty<string>(), new Random(1), PicCues.Read("发张开心的表情")).Count == 0,
                $"指名但只有不合状态的图，不用它凑数 {state}");
        var meals = new[] { Pic("饭", ChatPics.Topic, "吃饭"), Pic("面", ChatPics.Topic, "吃面") };
        Check(ChatPics.Choose(meals, "发个表情包", PicMood.Fine, day, Array.Empty<string>(), new Random(1)).Count == 0 && ChatPics.Choose(meals, "发个表情包", PicMood.Fine, day, Array.Empty<string>(), new Random(1), want).Count == 2, "他开口要，对得上的没有：手上有什么给什么");
        Check(ChatPics.Choose(meals, "发个表情包", PicMood.Low, day, Array.Empty<string>(), new Random(1), want).Count == 0, "她低落着：不拿不相干的凑数");

        Console.WriteLine("[表情图] 他是不是在要");
        string Wrong(string[] said, bool yes, bool just = false) => string.Join("｜", said.Where(t => PicCues.Asked(t, just) != yes));
        string[] plain = { "帮我发个表情包", "替我发张表情", "发个表情包", "来张表情", "表情图呢", "发几个表情看看", "斗图！", "在吗，给我发个表情包", "想看你的表情包", "换张别的表情包", "特别想看你发表情", "再来一张表情图",
            "有表情包吗", "有没有表情包", "你有表情包吗", "你有什么好玩的表情包吗", "整个表情包", "整一张表情", "配个表情", "用表情包回我", "用表情回复我", "表情包", "表情包表情包", "表情包来", "发个梗图", "跟我斗图", "来斗图", "这个表情不错，再来一张表情", "刚才那个再发一张表情", "能不能发个表情包", "发张哭的表情包" };
        string[] others = { "你什么表情", "看他的表情", "发消息给我", "", "别发表情包了", "不要发表情", "刚才那个表情包好丑", "我在做表情包", "同事群里都在斗图", "他给我发了个表情包", "我发个表情包给他", "你发的表情包真好看",
            "看看你的表情", "整理表情包", "我有表情包", "没有表情包", "有个表情包特别好笑", "表情包好可爱", "控制一下你的表情", "表情包来源是哪", "再来一张", "换一张", "来个开心的" };
        Check(Wrong(plain, true) == "" && Wrong(others, false) == "" && !PicCues.Asked(null), "他开口要的认得出来，提到、不让发、说别人的不算", "没认出 " + Wrong(plain, true) + "；认错 " + Wrong(others, false));
        string[] more = { "再来一张", "再发一个", "换一张", "换个图", "来个图", "来个开心的", "发张图给我看看", "再来一张嘛", "来张可爱的", "还有别的图吗", "哈哈，再来一个" }, notMore = { "再来一局", "再来一杯奶茶", "换个话题", "再来一首歌", "再发一遍文件", "换一个方案", "来个闹钟", "别再来一张了", "你再说一遍", "还有别的吗", "发个文件给我" };
        Check(Wrong(more, true, true) == "" && Wrong(notMore, false, true) == "", "刚发过图：「再来一张」「来个开心的」也是要；「再来一局」「换个话题」不是", "没认出 " + Wrong(more, true, true) + "；认错 " + Wrong(notMore, false, true));

        Console.WriteLine("[表情图] 指名要的、听出来的情绪");
        PicCue Read(string? his, bool just = false) => PicCues.Read(his, just, t => LolisChat.Features.Companion.HeardCues.Of(t).Name);
        string Named(string his, bool just = false) => string.Join(" ", Read(his, just).Named);
        Check(Named("发张哭的表情包") == "sad" && Named("来个搞笑的表情") == "tease happy" && Named("来个可爱的", true) == "love shy happy" && Named("发个表情包") == "" && Named("笑死我了，发张生气的表情包") == "sulk", "指名了哪种，只看要图的那一小句", Named("笑死我了，发张生气的表情包"));
        List<ChatPic> Ask(string his, PicMood mood = PicMood.Fine, int seed = 1) => ChatPics.Choose(all, his, mood, day, Array.Empty<string>(), new Random(seed), Read(his));
        var cry = Enumerable.Range(0, 200).Select(i => Ask("发张哭的表情包", seed: i)).ToList();
        Check(cry.All(c => c.Count == ChatPics.Offer && c.Take(2).All(p => p.Mood == "sad") && c.Distinct().Count() == c.Count), "要哭的：每次都有，排在最前", cry.Min(c => c.Count(p => p.Mood == "sad")).ToString());
        string Felt(string? his) => string.Join(" ", Read(his).Felt);
        var feels = new[] { ("气死我了", "sulk no"), ("笑死我了", "tease happy"), ("无语", "no wow"), ("对不起嘛", "sulk love"), ("你真棒", "proud shy"), ("今天被老板骂了，好难过", "love sad tired"), ("我考试没过", "love sad"), ("真的假的？", "wow"), ("我回来啦", "happy love"), ("项目终于上线了", "happy proud"), ("你好可爱", "proud shy"),
            ("在吗", ""), ("帮我查一下", ""), ("不好笑", ""), ("没被骂", ""), ("说服了客户", ""), ("我去上班", ""), ("明天几点开会", "") };
        Check(feels.All(f => Felt(f.Item1) == f.Item2) && Felt(null) == "" && Felt(new string('写', 60) + "哈哈") == "", "气话、好笑、道歉、夸她都听得出；反着说的、问事的、太长的不算", string.Join("｜", feels.Where(f => Felt(f.Item1) != f.Item2).Select(f => f.Item1 + "→" + Felt(f.Item1))));
        Check(Felt("好累啊\n哈哈哈没事") == "tease happy" && PicCues.HeardNames.All(n => LolisChat.Features.Companion.HeardCues.Kinds.Any(k => k.Name == n)), "连着发几句：听最后那句；借来的叫法那张表里都有", Felt("好累啊\n哈哈哈没事"));
        var mad = Enumerable.Range(0, 200).Select(i => Ask("气死我了", seed: i)).ToList();
        Check(mad.All(c => c.Count == ChatPics.Offer && c.Take(ChatPics.OnFeel).All(p => p.Mood is "sulk" or "no") && c.GroupBy(p => p.Mood).Count() >= 5), "听出情绪：先给几张配得上的，别的心情也还有得挑");

        Console.WriteLine("[表情图] 机会");
        Check(PicCues.Chance(0, true) == 0 && PicCues.Chance(0, false) == 0 && PicCues.Chance(100, true) == 100 && PicCues.Chance(100, false) == 100 && new[] { 10d, 20, 30, 60 }.All(c => PicCues.Chance(c, true) > c * 1.4 && PicCues.Chance(c, false) < c * 0.8)
            && Math.Round(PicCues.Chance(30, true)) == 66 && Math.Round(PicCues.Chance(30, false)) == 16, "对得上的比设的高，对不上的低；关着、每句都给的不变", $"{PicCues.Chance(30, true):0.#}／{PicCues.Chance(30, false):0.#}");
        bool Fits(string? his) => ChatPics.Fits(all, his, Read(his));
        string[] fit = { "没钱了", "今天又要加班", "气死我了", "想喝奶茶" }, plainTalk = { "在吗", "我积累了不少经验", "明天几点", "嗯", "住宅区那边" };
        Check(fit.All(Fits) && !plainTalk.Any(Fits) && !Fits(null) && !Fits(new string('写', 60) + "奶茶"), "说到图上的事、听得出情绪，才算对得上", string.Join("｜", fit.Where(t => !Fits(t)).Concat(plainTalk.Where(Fits))));
        var ownPic = Pic("比耶", ChatPics.Plain) with { Mine = true };
        Check(ChatPics.Hits(ownPic, "来，比耶！") && !ChatPics.Hits(ownPic with { Mine = false }, "来，比耶！") && !ChatPics.Hits(ownPic with { Name = "耶" }, "耶"), "自己加的图：说到它的文件名也算说到");

        Console.WriteLine("[表情图] 看 VPet 的状态");
        Check(ChatPics.Feel(PicMood.Fine, "Ill") == PicMood.Unwell && ChatPics.Feel(PicMood.Fine, "PoorCondition") == PicMood.Unwell && ChatPics.Feel(PicMood.Hurt, "Ill") == PicMood.Hurt && ChatPics.Feel(PicMood.Low, "Happy") == PicMood.Low && ChatPics.Feel(PicMood.Asleep, "Happy") == PicMood.Asleep
            && ChatPics.Feel(PicMood.Fine, "Happy") == PicMood.Bright && ChatPics.Feel(PicMood.Fine, "Nomal") == PicMood.Fine && ChatPics.Feel(PicMood.Fine, null) == PicMood.Fine, "心气低落、伤心着、睡着的照旧；心气还行才看状态");
        var ill = Enumerable.Range(0, 100).Select(i => Ask("好饿，吃什么", PicMood.Unwell, i)).ToList();
        Check(ill.All(c => c.Count == ChatPics.Offer && c.All(p => p.Mood is not ("happy" or "proud" or "tease")) && c.Any(p => p.Mood == ChatPics.Topic)) && Enumerable.Range(0, 50).All(i => Ask("发张开心的表情包", PicMood.Unwell, i).All(p => p.Mood is not ("happy" or "proud" or "tease"))), "饿着病着：没有欢快的，说到的事照给");
        double Glad(PicMood mood) => Enumerable.Range(0, 300).Average(i => ChatPics.Choose(all, null, mood, day, Array.Empty<string>(), new Random(i)).Count(p => ChatPics.Cheers(p.Mood)));
        Check(Glad(PicMood.Bright) >= 3 && Glad(PicMood.Bright) > Glad(PicMood.Fine) * 1.3, "状态开心：欢快的多给", $"{Glad(PicMood.Bright):0.##}／{Glad(PicMood.Fine):0.##}");

        Console.WriteLine("[表情图] 一轮走下来");
        var env = new Env();
        env.Agent.Pics = true;
        async Task<string> Turn(string his, string? state, string reply) { env.Api.Script.Enqueue(FakeApi.Text(reply)); return await env.Agent.RunTurnAsync(his, state, CancellationToken.None); }
        string first = await Turn("我考完啦", line, "[闪亮]好耶！[发图：甲]");
        Check(first == "好耶！" && env.Agent.LastMood == "闪亮" && env.History.Messages[^1] is { Pic: "甲", Content: "好耶！" }, "图和表情标签都拆出来");
        string second = await Turn("嗯", "［实况 12-25］", "在呢[发图：乙乙]");
        Check(second == "在呢" && env.History.Messages[^1].Pic == null, "这一轮没给她挑，照着上一轮写的不算");
        Check(env.Api.Requests[^1]["messages"]!.AsArray().Any(m => (string?)m!["content"] == "[闪亮]好耶！[发图：甲]"), "再发给模型时拼回去");
        Check(ChatPics.Sent(env.History.Messages) is var (sent, gap) && sent.SequenceEqual(new[] { "甲" }) && gap == 1 && ChatPics.Sent(Array.Empty<Msg>()).gap > 1000, "发过哪张、隔了几句，从历史里数", gap.ToString());
        string only = await Turn("来", line, "[发图：乙乙]");
        Check(only == "……" && ChatLog.Visible(env.History.Messages).Last() is { Pic: "乙乙", Text: "……", IsUser: false }, "只发图不说话：记成「……」带图，和气泡一样");
        Check(ChatLog.Recent(env.History.Messages, 20, 40).All(l => !l.Contains("发图")) && ChatLog.Recent(env.History.Messages, 20, 40).Any(l => l.EndsWith("好耶！")), "给别的请求看的对话里没有记号");
        var receipt = new TurnReceipt();
        env.Api.Script.Enqueue(FakeApi.Text("[发图：甲]"));
        string silent = await env.Agent.RunTurnAsync("［系统·主动搭话］", line, CancellationToken.None, receipt: receipt);
        receipt.DropPic();
        env.Agent.Settle(receipt, true);
        for (int i = 0; i < 100 && receipt.Pending; i++) await Task.Delay(10);
        await env.Agent.IdleAsync();
        Check(Speech.IsSilent(silent) && ChatPics.Sent(env.History.Messages).recent[0] == "乙乙", "她自己开口、只写了张图：算没开口，不记成发过");
        new ChatArchive(Path.Combine(env.Dir, "归档")).Append(env.History.Messages);
        string kept = string.Join("\n", Directory.GetFiles(Path.Combine(env.Dir, "归档")).Select(File.ReadAllText));
        Check(kept.Contains("好耶！［表情图：甲］") && kept.Contains("\"Pic\":\"甲\""), "归档里也写着发了哪张", kept);
        env.History.Save();
        var again = new HistoryStore(Path.Combine(env.Dir, "history.json"));
        again.LoadOrEmpty();
        Check(again.Messages.Count(m => m.Pic != null) == 2, "重启以后还在");

        Console.WriteLine("[表情图] 他收藏的");
        ChatPic Kept(string name) => new ChatPic(name, "", ChatPics.Plain, Array.Empty<string>(), null, null, "包/" + name + ".png");
        ChatPic one = Kept("一"), two = Kept("二"), three = Kept("三"); var faves = new PicFaves();
        faves.Front(one); faves.Front(two); faves.Front(three);
        Check(faves.Has(one) && faves.Among(new[] { one, two, three }).SequenceEqual(new[] { three, two, one }), "后收藏的摆在前头");
        faves.Front(one); faves.Drop(three);
        Check(!faves.Has(three) && faves.Among(new[] { one, two, three }).SequenceEqual(new[] { one, two }) && faves.Photos.Count == 2, "再置顶就挪到最前，不会有两份；取消了就没有");
        Check(faves.Among(new[] { two }).SequenceEqual(new[] { two }) && faves.Has(one), "又锁上了的先不摆，还记着");
        faves.Photos = new List<string> { "包/一.png", "", "包/一.PNG", "包/二.png" }; PicFaves.Fix(faves);
        Check(faves.Photos.Count == 2, "存档里重了的、空的收拾掉");

        Console.WriteLine("[表情图] 他发来的");
        string mark = HisPic.Mark("比心", "喜欢你［真的］");
        Check(HisPic.Name(mark) == "比心" && HisPic.In("在吗\n" + mark) && !HisPic.In("［表情图：］") && !HisPic.In("我想要［表情图：比心（喜欢）］这种") && HisPic.Words("在吗\n" + mark + "\n看") == "在吗\n看", "单独占一行、写全了才算图", mark);
        Check(HisPic.Split("一\n二\n" + mark + "\n三").SequenceEqual(new[] { ("一\n二", (string?)null), ("", "比心"), ("三", null) }) && HisPic.Split("一\n二").Single() == ("一\n二", null), "几句和图按先后拆开");
        Check(PicTag.Cut("好呀" + HisPic.Mark("甲", "样子")) == ("甲", "好呀"), "她学着他的写法写：也当要发图，不会印在气泡里");
        Check(HisPic.Name(HisPic.Mark("比心", "[甲]\r\n【乙】［丙］")) == "比心" && PicTag.Cut(HisPic.Mark("比心", "[甲]\r\n【乙】")) == ("比心", ""), "说明里带方括号、换行：照样认得回来");
        var eve = new DateTime(2026, 12, 25, 21, 0, 0); var log = new List<Msg> { new Msg { Role = "user", Content = "看这个\n" + mark, At = eve }, new Msg { Role = "assistant", Content = "哇", At = eve }, new Msg { Role = "user", Content = mark, At = eve.AddMinutes(1) } };
        var told = LolisChat.Features.Memory.Diary.Transcript(log, eve);
        Check(told[0].Contains("他：看这个 （发来一张表情图：比心）") && told[2] == "21:01 他：（发来一张表情图：比心）" && !told.Any(t => t.Contains("喜欢你")), "写日记时：图写成一句说明，不当成他说的话", string.Join("｜", told));
        Check(ChatLog.Said(log, eve.Date, eve.Date.AddDays(1)) == 1 && ChatLog.Said(log, eve.AddMinutes(1), eve.Date.AddDays(1)) == 0, "数他说了几句：表情图不算");
        var twins = new ChatPicTable { Pics = { new ChatPicRow { Photo = "包/一.png", Name = "同名", Use = "甲" }, new ChatPicRow { Photo = "包/二.png", Name = "同名", Use = "乙" } } };
        Check(ChatPics.Usable(twins, new[] { new OpenPhoto("包/一.png", "一", Array.Empty<string>()), new OpenPhoto("包/二.png", "二", Array.Empty<string>()) }).Count == 1, "说明表里两张重名：只认前一张");
        var his = new UserLine(mark, DateTime.Now, Source: LineSource.Pic);
        Check(new TurnContext(null, new[] { his }) is { FromUser: false } alone && alone.Own.Count == 0 && new TurnContext(null, new[] { his, new UserLine("打开记事本", DateTime.Now) }).Own.Single() == "打开记事本", "图名不算他说的话：不能拿来当点头、让她开东西");
        int before = env.History.Messages.Count;
        await Turn("在吗\n" + mark, line, "收到啦");
        var seen = ChatLog.Visible(env.History.Messages.Skip(before));
        Check(seen.Count == 3 && seen[0] is { IsUser: true, Text: "在吗", Pic: null } && seen[1] is { IsUser: true, Text: "", Pic: "比心" } && seen[2].Text == "收到啦", "聊天记录里：一句话、一张图、她的回话");
        Check(ChatLog.Recent(env.History.Messages, 3, 40)[1] == "主人：［表情图：比心］" && env.Api.Requests[^1]["messages"]!.AsArray().Last(m => (string?)m!["role"] == "user")!["content"]!.ToString().Contains(mark), "发给模型的带着图上的样子；给别的请求看的只写图名");
        env.Agent.Pics = false;
        Check(await Turn("你写的是什么", null, "是 [发图：甲] 这种记号") == "是 [发图：甲] 这种记号", "没开这一样的（工作台）：原样，不当记号");
    }
}
