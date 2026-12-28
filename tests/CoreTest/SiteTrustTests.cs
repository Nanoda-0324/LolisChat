#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Abilities;

/// <summary>小助手 · 记网站之前：她想到又核对过的直接记；只是搜来的，把域名说给他听、他点头了才记；一看就是垃圾站的不进候选。</summary>
internal static partial class Program
{
    private static void SiteTrustTests()
    {
        Console.WriteLine("[小助手 · 记网站之前] 核对过的直接记，搜来的先问他");
        var now = new DateTime(2026, 12, 23, 1, 30, 0);
        TurnContext Turn(string said) => new TurnContext(null, new[] { new UserLine(said, now) });
        Uri U(string host) => new Uri("https://" + host + "/");
        var cat = new OpenCatalog(Array.Empty<OpenEntry>());
        var searched = SiteFinds.Parse("1. 样例游戏官网 | 官方站点\n   https://yangliguanwang.example/\n   虚构\n2. 样例游戏\n   https://www.example.com/\n   虚构\n");
        string? Keep(string said, string site, SiteFound? from, bool correcting = false) => FavoriteBook.Decide(Turn(said), "样例", site, from, cat, correcting) is ({ } e, _) ? e.Target : null;
        string Why(string said, string site, SiteFound? from) => FavoriteBook.Decide(Turn(said), "样例", site, from, cat).why ?? "";

        // ---- 直接记的 ----
        var mine = SiteFinds.Checked(U("example.com"), "样例\nhttps://example.com/\n")!;
        var known = new SiteFound("样例游戏", SiteFinds.Merge(new[] { mine }, searched), now);
        Check(mine.Vouched && searched.All(h => !h.Vouched) && known.Hits[0].Vouched && known.Hits.Count == 2, "她想到、连得上的算核对过；和搜来的是同一个网站时，算核对过的那个");
        Check(Keep("帮我打开样例游戏", "example.com", known) == "https://example.com/", "核对过的：当场就记");
        Check(Keep("把 example.org 加到收藏", "example.org", null) == "https://example.org/", "他自己说的网址：照旧直接记");

        // ---- 搜来的 ----
        var found = new SiteFound("样例游戏", searched, now);
        Check(Keep("帮我打开样例游戏", "https://yangliguanwang.example", found) == null && Why("帮我打开样例游戏", "example.com", found).Contains("域名说给他听"), "只是搜来的：排第一、写着官网也不直接记，让她先问");
        Check(Keep("对，就是它", "example.com", found) == null, "没把域名说给他听过，他说「对」也不算");
        var told = found with { Told = new[] { U("example.com") } };
        foreach (string yes in new[] { "对，就是它", "嗯", "是的", "没错", "就是这个", "记下吧", "好呀加上" }) Check(Keep(yes, "example.com", told) == "https://www.example.com/", $"说过域名、他点头了：记（{yes}）");
        foreach (string no in new[] { "在吗", "不是这个", "不对", "算了不用了", "你怎么看" }) Check(Keep(no, "example.com", told) == null, $"没点头：不记（{no}）");
        Check(Keep("对，就是它", "https://yangliguanwang.example", told) == null, "他点头的是另一个：不记");
        Check(Keep("对", "example.net", found with { Told = new[] { U("example.net") } }) == "https://example.net/", "搜来的里面没有、她问他是不是的那个：他点头了也能记，只存首页");
        Check(Keep("对", "192.168.1.1", found with { Told = new[] { new Uri("http://192.168.1.1/") } }) == null, "局域网的：点头了也不替他记");
        Check(Keep("不对，是国际版那个", "example.com", found with { Asked = null }, correcting: true) == null && Keep("对", "example.com", told with { Asked = null }, correcting: true) != null, "改刚记的那条也一样：搜来的先问");

        var general = new SiteFound(null, searched, now);
        Check(Keep("找个样例网站记到收藏", "example.com", general) == null && Keep("好", "example.com", general with { Told = new[] { U("example.com") } }) != null, "平常搜索搜到的：说了要记也先问是哪个，他说好就记");

        // ---- 什么算点头：这一关认错了，会把没确认的网站记下来 ----
        foreach (string yes in new[] { "对头", "是它没跑了", "正是", "bingo", "嗯嗯对的", "yes", "那必须的", "第一个", "是这个，记吧" }) Check(ErrandIntent.Agrees(yes), $"点头：{yes}");
        foreach (string no in new[]
        {
            "嗯…可能吧我得回头查下", "是你说的那个还是我说的那个", "是吗", "是吗？", "对吗", "要不算了", "要不改天", "要不得", "对不起", "对了，今天吃什么", "行了别弄了", "行了", "是不是搞错了", "是谁的网站", "可以不记吗", "好奇怪的网址",
            "嗯？", "就是不太确定", "好像是", "这个是哪个", "就是问问", "没让你记", "别记", "等等我看看", "还是不要了", "是什么网站",
        }) Check(!ErrandIntent.Agrees(no), $"没点头：{no}");
        foreach (string no in new[] { "要不算了", "要不还是别看了", "对不起", "行了行了", "是不是要点哪里", "可以不看吗" }) Check(!ErrandIntent.SaysYes(no), $"没答应：{no}");
        Check(Keep("v2ex.com 存好哈", "v2ex.com", null) != null && Keep("把 example.org 放进书签", "example.org", null) != null, "换个说法要记，也认");

        // ---- 顺带：真人随手打的说法（拿一批口语句子跑出来的漏认） ----
        foreach (string s in new[] { "帮我启动下样例", "把样例点开", "帮我把样例弄开" }) Check(ErrandIntent.OpenTargets(s).SequenceEqual(new[] { "样例" }), $"要打开：{s}");
        foreach (string s in new[] { "5分钟后提个醒", "17:55提我一声", "25分钟后戳我一下", "remind我20分钟后拿外卖" }) Check(ErrandIntent.WantsReminder(s), $"要提醒：{s}");
        foreach (string s in new[] { "帮我扫一眼这个公式", "我电脑现在啥情况啊 你扫一眼", "你盯一眼是不是卡死了" }) Check(ErrandIntent.WantsLook(s), $"要看屏幕：{s}");

        // ---- 绕过这一关的办法（agy 审出来的） ----
        foreach (string no in new[] { "好冷啊", "好饿", "好好休息", "对了，明天开会吗", "要睡了", "要看书去了", "行李收拾好了", "是这样吗", "打开第二个文件夹", "冲咖啡去了", "肯定搞岔了" }) Check(!ErrandIntent.Agrees(no) && !ErrandIntent.SaysYes(no), $"说的是别的，不算点头：{no}");
        foreach (string yes in new[] { "好", "好呀", "好的好的", "好好好", "嗯嗯", "嗯，对", "要", "要的", "行吧", "行行行", "对对对", "对就是这个", "冲冲冲", "昂对的" }) Check(ErrandIntent.SaysYes(yes), $"答应了：{yes}");
        Check(SiteAddress.Parse("https://blbili.com.") == null && SiteAddress.InText("去 https://blbili.com./x 看看").Count == 0, "域名末尾多一个点：不收，免得躲过比对");
        var two = found with { Told = new[] { U("example.com"), U("yangliguanwang.example") } };
        Check(Keep("对", "example.com", two) == null && Keep("第一个", "example.com", two) != null && Keep("第一个", "https://yangliguanwang.example", two) == null && Keep("yangliguanwang那个", "https://yangliguanwang.example", two) != null, "她一口气说了两个：光说「对」不算，说出第几个、哪个才算");
        Check(Keep("有人发了个钓鱼链接 fake.example.org，说是假的", "fake.example.org", found) == null && Keep("我刚才在 http://192.168.1.1:8080 看到一个报错", "http://192.168.1.1:8080", found) == null, "查过以后随口提到的网址：不算在答");
        Check(Keep("是 example.org 呀", "example.org", found) != null && Keep("example.org", "example.org", found) != null, "…整句就是在答的：照记");
        Check(Keep("别把样例记成 http://192.168.1.1:8080", "http://192.168.1.1:8080", null, correcting: true) == null && Keep("样例不要用 example.org，那是假的", "example.org", null, correcting: true) == null, "他否掉的网址：不记");
        Check(Keep("不是 example.org，是 example.net", "example.org", found, correcting: true) == null && Keep("不是 example.org，是 example.net", "example.net", found, correcting: true) != null, "「不是 A，是 B」：记 B");
        Check(!ErrandIntent.WantsUndo("别忘了 5 分钟后提醒我喝水") && !ErrandIntent.WantsUndo("不要忘了叫我") && ErrandIntent.WantsUndo("去掉吧") && ErrandIntent.WantsUndo("别叫我了"), "「别忘了」不是取消");
        var seen = new ErrandMemo();
        seen.Switch(true); seen.Saw(seen.Batch, "1. 某站\n   https://www.junk9.example.com/a\n"); seen.SetFound(seen.Batch, told); seen.SetAskedLook(now, "看看");
        Check(seen.HasSeen(U("junk9.example.com")) && !seen.HasSeen(U("example.com")), "网上的文字里见过的域名：记着，以后她再填不算自己想到的");
        seen.Dropped(); Check(seen.Found(now)!.Told.Count == 0 && seen.AskedLook(now) == null, "他说不用了：问过、等他点头的都不算了");
        int old = seen.Batch; seen.Switch(false); seen.Switch(true); seen.Saw(old, "https://late.example.com/");
        Check(!seen.HasSeen(U("junk9.example.com")) && !seen.HasSeen(U("late.example.com")), "关了再开：清掉，上一批晚到的不收");

        // ---- 她说过哪个域名 ----
        var memo = new ErrandMemo();
        memo.Switch(true); memo.SetFound(memo.Batch, found);
        memo.Heard("是 www.example.com 那个吗喵？");
        Check(memo.Found(now)!.Told.Single().Host == "www.example.com", "她话里说了哪个域名：记着");
        memo.Heard("嗯？"); Check(memo.Found(now)!.Told.Count == 1, "后面一句没提：还算");
        memo.Heard("那是 example.net 吗？"); Check(memo.Found(now)!.Told.Single().Host == "example.net", "又问了另一个：换成新的");
        memo.Settled(); Check(memo.Found(now)!.Told.Count == 0, "记好以后就不算了");
        memo.Switch(false); memo.Switch(true); memo.Heard("example.com 不错"); Check(memo.Found(now) == null, "没在找网站时，随口提到的不记");

        // ---- 垃圾站 ----
        var junk = SiteFinds.Parse("1. 51 虚构站 _全网热点_ 实时 吃 瓜 追踪\n   https://junk1.example/\n   虚构\n2. 双色球开奖号码｛官网｝\n   https://junk2.example/\n3. 某某娱乐城 首页\n   https://junk3.example/\n4. 样例频道\n   https://good.example/\n   大家都在吃瓜\n");
        Check(junk.Select(h => h.Home.Host).SequenceEqual(new[] { "good.example" }), "标题一看就是垃圾站的不进候选；只看标题，正文里提到的不算");

        Check(SiteFinds.Query("样例") == "样例 官网" && SiteFinds.Query("样例官网") == "样例官网", "他自己说了「官网」，就不再加一个");

        // ---- 告诉她怎么办 ----
        string a = SiteFinds.ForHer("样例游戏", known.Hits), b = SiteFinds.ForHer("样例游戏", searched);
        Check(a.Contains("add_favorite") && a.Contains("example.com，就") && b.Contains("这一轮记不了") && b.Contains("域名说给他听") && !a.Contains("这一轮记不了"), "有核对过的：让她记；都是搜来的：让她先问");
        Check(a.Length < 700 && b.Length < 700, $"不长（{a.Length}、{b.Length} 字）");
    }
}
