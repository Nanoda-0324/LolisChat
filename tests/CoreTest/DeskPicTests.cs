#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Expression;
using LolisChat.Kernel.World;

/// <summary>他自己加的表情图怎么认；她在桌面上冒表情：什么时候冒、冒哪张、多大、摆哪边。</summary>
internal static partial class Program
{
    private static void DeskPicTests()
    {
        Console.WriteLine("[桌面表情] 自己加的图");
        string root = Path.Combine(KTemp("自己加的表情"), MyPics.Folder);
        Check(MyPics.Scan(root).Count == 0, "还没有那个文件夹：没有图，也不报错");
        void Put(string file, int bytes = 8) { string to = Path.Combine(root, file); Directory.CreateDirectory(Path.GetDirectoryName(to)!); File.WriteAllBytes(to, new byte[bytes]); }
        foreach (string f in new[] { "招手.png", "说明.txt", ".藏着.png", "开心/比耶.PNG", "开心/比心.gif", "难过/哭哭.jpg", "开心/更里面/太深.png", "HappyImage/1.png", "IllImage/1.png", "不认得的/随便.webp" }) Put(f);
        Put("开心/空的.png", 0);
        var files = MyPics.Scan(root);
        Check(files.Count == 7 && files.Contains("开心/比耶.PNG") && files.Contains("招手.png") && !files.Any(f => f.Contains("太深") || f.Contains("空的") || f.Contains("藏着") || f.EndsWith(".txt")), "认得图，不认别的：只看外面和小文件夹里一层", string.Join("、", files));
        var mine = MyPics.Read(files, new[] { "哭哭" });
        ChatPic Of(string file) => mine.Single(p => p.Photo == MyPics.Prefix + file);
        Check(Of("开心/比耶.PNG") is { Name: "比耶", Mood: "happy", Mine: true, Use: "自己加的图，开心时用" } && Of("招手.png") is { Mood: ChatPics.Plain, Use: "自己加的图" } && Of("不认得的/随便.webp").Mood == ChatPics.Plain, "小文件夹就是心情，放在外面的算平时");
        Check(Of("HappyImage/1.png").Mood == "happy" && Of("IllImage/1.png").Mood == "tired" && MyPics.MoodOf("nomalimage") == ChatPics.Plain && MyPics.MoodOf("PoorConditionImage") == "sad", "工坊那个表情包 mod 的四个文件夹拷过来就认得");
        Check(Of("难过/哭哭.jpg").Name == "哭哭2" && mine.Select(p => p.Name).Distinct().Count() == mine.Count, "和图库里的、自己的重名：后面加个数", string.Join("、", mine.Select(p => p.Name)));
        Check(MyPics.Starters.All(s => s == "平时" || MyPics.MoodOf(s) != ChatPics.Plain) && MyPics.Starters.Concat(new[] { "睡觉" }).All(s => ChatPics.Moods.Contains(MyPics.MoodOf(s))), "替他建好的几个文件夹都认得");
        Check(MyPics.FileOf(Of("开心/比心.gif").Photo) == "开心/比心.gif" && MyPics.FileOf("NO.1/01.png") == null, "记得图在哪，不和图库里的混");
        var odd = MyPics.Read(new[] { "他（笑）[1]：、.png", "（）.png", "开心/【】.png", new string('长', 40) + ".png", "一二三四五六七八九十甲😀😀.png", "长/" + new string('长', 40) + ".png" }, Array.Empty<string>());
        Check(odd.All(p => ChatPics.GoodName(p.Name)) && odd.Select(p => p.Name).Distinct().Count() == odd.Count && odd[0].Name == "笑1" && odd[1].Name == "表情" && odd[2].Name == "开心" && odd[4].Name == "一二三四五六七八九十甲", "怪名字收拾干净：括号去掉，太长的截短，表情符号不劈成两半", string.Join("、", odd.Select(p => p.Name)));
        var hidden = MyPics.Read(new[] { "猫\uD800咪.png", "\u202E倒着\u200B写.png", "\uDC00.png" }, Array.Empty<string>()).Select(p => p.Name).ToList();
        Check(hidden.SequenceEqual(new[] { "猫咪", "倒着写", "表情" }), "半个字、看不见的字也去掉", string.Join("、", hidden));
        var spaced = MyPics.Read(new[] { "猫  咪.png", "猫 咪.png", "蓝　天.png", "长\u2028河.png" }, Array.Empty<string>());
        Check(spaced.Select(p => p.Name).Distinct().Count() == spaced.Count && spaced.All(p =>
            PicTag.Offered(Txt.OneLine(ChatPics.Line(new[] { p }, true)), p.Name)), "文件名空白折叠后仍能按原图认回，不与另一张同名");
        string filed = Path.Combine(KTemp("自己加的表情占了名"), MyPics.Folder); File.WriteAllText(filed, "");
        Check(MyPics.Scan(filed).Count == 0, "「表情」被一个文件占了名：当没有图，不报错");
        string offer = "［实况｜" + ChatPics.Line(odd, false) + "］";
        Check(odd.All(p => PicTag.Offered(offer, p.Name) && PicTag.Cut("好[发图：" + p.Name + "]") == (p.Name, "好")), "每个名字她照着写，都认得回来");

        Console.WriteLine("[桌面表情] 自己加的图也给她挑");
        ChatPic Pic(string name, string mood, bool own = false) => new ChatPic(name, "虚构的样子", mood, Array.Empty<string>(), null, null, name) { Mine = own };
        var day = new DateTime(2026, 11, 3, 15, 0, 0);
        var many = Enumerable.Range(0, 60).Select(i => Pic("官" + i, "happy")).Concat(Enumerable.Range(0, 6).Select(i => Pic("我" + i, "happy", true))).ToList();
        int[] rounds = Enumerable.Range(0, 400).Select(i => ChatPics.Choose(many, null, PicMood.Fine, day, Array.Empty<string>(), new Random(i)).Count(p => p.Mine)).ToArray();
        Check(rounds.Average() > ChatPics.Offer * 6.0 / 66 * 1.4 && rounds.Any(n => n < ChatPics.Offer), "比平摊更常轮到，也不会全是它", rounds.Average().ToString("0.##"));

        Console.WriteLine("[桌面表情] 什么时候冒");
        var fine = new WorldSnapshot { Now = day };
        Check(DeskPics.Hold(fine) == null && DeskPics.Hold(fine with { Activity = PetActivity.Working }) == null, "平常、她在干活：能冒");
        Check(new[]
        {
            fine with { OnlyAsked = true }, fine with { InCharge = false }, fine with { QuietHours = true }, fine with { HushUntil = day.AddHours(1) }, fine with { Fullscreen = true }, fine with { Presence = Presence.Away },
            fine with { Activity = PetActivity.Sleeping }, fine with { Speaking = true }, fine with { UserEngaged = true }, fine with { LastUserMessage = day.AddSeconds(-30) },
        }.All(w => DeskPics.Hold(w) != null), "被动应答、别的聊天 mod 在、安静、全屏、他不在、睡着、正说着话、刚说过话：都不冒");
        Check(DeskPics.Hold(fine with { LastUserMessage = day.AddMinutes(-2) }) == null && DeskPics.Hold(fine with { LastUserMessage = day.AddHours(3) }) == null, "说完话过一会儿就行；钟拨回去也不会一直不冒");
        var gaps = Enumerable.Range(0, 500).Select(i => (DeskPics.Next(day, 20, new Random(i)) - day).TotalMinutes).ToList();
        Check(gaps.Min() >= 12 && gaps.Max() <= DeskPics.Longest(20) && DeskPics.Longest(20) <= 28.001 && Math.Abs(gaps.Average() - 20) < 1 && gaps.Max() - gaps.Min() > 10, "平均隔设的那么久，前后错开", $"{gaps.Min():0.#} 到 {gaps.Max():0.#}，平均 {gaps.Average():0.#}");

        Console.WriteLine("[桌面表情] 冒哪张");
        var set = new[] { Pic("乐", "happy"), Pic("羞", "shy"), Pic("平", ChatPics.Plain), Pic("哭", "sad"), Pic("气", "sulk"), Pic("困", "tired"), Pic("睡", ChatPics.Sleep), Pic("火锅", ChatPics.Topic), Pic("惊", "wow"), Pic("嫌", "no") };
        HashSet<string> Seen(PicMood mood) => Enumerable.Range(0, 300).Select(i => DeskPics.Pick(set, mood, day, Array.Empty<string>(), _ => false, new Random(i))?.Name ?? "没有").ToHashSet();
        Check(Seen(PicMood.Fine).SetEquals(new[] { "乐", "羞", "平", "困" }) && Seen(PicMood.Low).SetEquals(new[] { "哭", "气", "困" }) && Seen(PicMood.Hurt).SetEquals(new[] { "哭", "气" }) && Seen(PicMood.Asleep).SetEquals(new[] { "睡" }), "照心情来：说到才用的、没由头的惊讶嫌弃不冒，睡着了只有睡觉的",
            string.Join("｜", new[] { PicMood.Fine, PicMood.Low, PicMood.Hurt, PicMood.Asleep }.Select(m => string.Join("、", Seen(m)))));
        Check(DeskPics.Pick(new[] { Pic("乐", "happy") }, PicMood.Asleep, day, Array.Empty<string>(), _ => false, new Random(1)) == null && DeskPics.Any(new[] { Pic("乐", "happy") }, PicMood.Asleep, day, Array.Empty<string>(), _ => false, new Random(1))?.Name == "乐"
            && DeskPics.Any(Array.Empty<ChatPic>(), PicMood.Fine, day, Array.Empty<string>(), _ => false, new Random(1)) == null, "他亲手点的：没有合心情的也来一张，一张图都没有才没有");
        Check(Seen(PicMood.Unwell).SetEquals(Seen(PicMood.Low)) && Seen(PicMood.Bright).SetEquals(Seen(PicMood.Fine)), "饿着病着和低落时一样，不笑嘻嘻的");
        int Joy(PicMood mood) => Enumerable.Range(0, 3000).Count(i => DeskPics.Pick(set, mood, day, Array.Empty<string>(), _ => false, new Random(i))!.Name == "乐");
        Check(Joy(PicMood.Bright) > Joy(PicMood.Fine) * 1.3, "状态开心：欢快的更常轮到", Joy(PicMood.Bright) + "／" + Joy(PicMood.Fine));
        var recent = new List<string>(); int twice = 0; var rng = new Random(7);
        for (int i = 0; i < 200; i++) { string got = DeskPics.Pick(set, PicMood.Fine, day, recent, _ => false, rng)!.Name; if (recent.FirstOrDefault() == got) twice++; recent.Remove(got); recent.Insert(0, got); }
        Check(twice == 0 && DeskPics.Pick(new[] { Pic("独苗", "happy") }, PicMood.Fine, day, new[] { "独苗" }, _ => false, rng)?.Name == "独苗", "不会接连两张一样；只有一张的就还是它");
        var even = new[] { Pic("普", "happy"), Pic("藏", "happy"), Pic("自", "happy", true) };
        var tally = Enumerable.Range(0, 3000).Select(i => DeskPics.Pick(even, PicMood.Fine, day, Array.Empty<string>(), p => p.Name == "藏", new Random(i))!.Name).GroupBy(n => n).ToDictionary(g => g.Key, g => g.Count());
        Check(tally["藏"] > tally["普"] * 2 && tally["自"] > tally["普"] * 2 && tally["普"] > 200, "收藏的、自己加的更常轮到", string.Join("、", tally.Select(t => t.Key + t.Value)));
        Check(DeskPics.Pick(new[] { new ChatPic("夜宵", "", "happy", Array.Empty<string>(), (21, 3), null, "x") }, PicMood.Fine, day, Array.Empty<string>(), _ => false, rng) == null, "不到钟点的不冒");

        Console.WriteLine("[桌面表情] 多大、摆哪边");
        Check(DeskPics.Side("small", 100) < DeskPics.Side("medium", 100) && DeskPics.Side("medium", 100) < DeskPics.Side("large", 100) && DeskPics.Side("medium", 200) > DeskPics.Side("medium", 100) && DeskPics.Side(null, 100) == DeskPics.Side("medium", 100)
            && DeskPics.Side("large", 9999) <= 230 && DeskPics.Side("small", 1) >= 72, "三档，跟着她的大小走，不会没边地大");
        BubblePlace.Box Box(double x, double y, double w, double h) => new BubblePlace.Box(x, y, w, h);
        var work = Box(0, 0, 1920, 1040);
        bool Clear(BubblePlace.Box head, double x, double y, double w, double h) => x + w <= head.X || x >= head.Right || y + h <= head.Y;
        var mid = Box(900, 500, 110, 90); var a = DeskPics.Place(mid, 160, 150, work);
        Check(a.side == BubblePlace.Side.Left && Clear(mid, a.x, a.y, 160, 150) && a.y < mid.CenterY && a.y + 150 > mid.CenterY, "平常在左边，和头差不多高，不压着脸", $"{a}");
        var b1 = DeskPics.Place(Box(20, 500, 110, 90), 160, 150, work);
        Check(b1.side == BubblePlace.Side.Right && b1.x >= 130, "左边出屏了：去右边", $"{b1}");
        var c1 = DeskPics.Place(Box(100, 500, 110, 90), 160, 150, Box(0, 0, 300, 1040));
        Check(c1.side == BubblePlace.Side.Above && c1.y + 150 <= 500, "两边都窄：到头顶", $"{c1}");
        var d1 = DeskPics.Place(mid, 160, 150, work, ceiling: mid.Y);
        Check(d1.y >= mid.Y, "头顶开着她自己的气泡：往下让", $"{d1}");
        Check(new[] { Box(5, 5, 110, 90), Box(1800, 5, 110, 90), Box(5, 940, 110, 90), Box(1800, 940, 110, 90), Box(900, 2, 110, 90) }.All(h => DeskPics.Place(h, 160, 150, work) is var p && p.x >= 0 && p.y >= 0 && p.x + 160 <= 1920 && p.y + 150 <= 1040 && Clear(h, p.x, p.y, 160, 150)), "她贴着屏幕四角：图不出屏，也不压着脸");

        Console.WriteLine("[桌面表情] 设置");
        var fresh = new BubbleConfig();
        Check(!fresh.DeskPics && fresh.DeskPicSize == "medium" && fresh.DeskPicMinutes == 20 && fresh.DeskPicSeconds == 8, "默认关着");
        var bad = new BubbleConfig { DeskPicMinutes = -5, DeskPicSeconds = 0 };
        BubbleConfig.Normalize(bad);
        Check(bad.DeskPicMinutes == 20 && bad.DeskPicSeconds == 8 && DeskPics.Side("巨大", 100) == DeskPics.Side("medium", 100), "手改坏了的收拾回来", $"{bad.DeskPicMinutes} {bad.DeskPicSeconds}");
    }
}
