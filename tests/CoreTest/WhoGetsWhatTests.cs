#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Dialogue;
using LolisChat.Features.Life;
using LolisChat.Kernel;

/// <summary>什么发给谁：单独填的密钥只给当初那家，画画往哪发、花不花钱，窗口标题到发出去的那一刻才定带不带。</summary>
internal static partial class Program
{
    private static void WhoGetsWhatTests()
    {
        KeysStayHome();
        PaintRoutes();
        TitleLeavesLate();
        PickedPreset();
        RedirectsStayHome().GetAwaiter().GetResult();
    }

    /// <summary>假的对方：按网址回 3xx 或 200，记下每次来了什么。</summary>
    private sealed class Turning : HttpMessageHandler
    {
        public readonly List<string> Seen = new List<string>();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var u = req.RequestUri!;
            Seen.Add($"{req.Method} {u.Scheme}://{u.Host}{u.AbsolutePath}{(req.Content != null ? " 带内容" : "")}");
            var res = new HttpResponseMessage(HttpStatusCode.OK);
            string to = Uri.UnescapeDataString(u.Query.TrimStart('?'));
            if (to.Length > 0) { res.StatusCode = (HttpStatusCode)int.Parse(to.Substring(0, 3)); res.Headers.Location = new Uri(to.Substring(3), UriKind.RelativeOrAbsolute); }
            return Task.FromResult(res);
        }
    }

    private static async Task RedirectsStayHome()
    {
        Console.WriteLine("[发给谁] 对方让转去别的地址");
        string words = "";
        async Task<(string seen, int code)> Go(string url, string? header = null, bool body = false)
        {
            var there = new Turning();
            using var http = new HttpClient(new StayHome(there));
            var req = new HttpRequestMessage(body ? HttpMethod.Post : HttpMethod.Get, url);
            if (header != null) req.Headers.TryAddWithoutValidation(header, "test-only");
            if (body) req.Content = new StringContent("虚构的聊天");
            using var res = await http.SendAsync(req);
            words = await res.Content.ReadAsStringAsync();
            return (string.Join("；", there.Seen), (int)res.StatusCode);
        }
        Check(await Go("https://a.example/s?302https://b.example/x", "X-Subscription-Token") == ("GET https://a.example/s", 302), "带着密钥头：不跟到别家，把 302 交回去");
        Check(await Go("https://a.example/s?307https://b.example/x", body: true) == ("POST https://a.example/s 带内容", 307), "带着内容：不跟到别家");
        Check(words.Contains("让转去 b.example") && ConnectTrouble.Explain("不通：HTTP 307 " + words)?.why.Contains("地址是不是换了") == true, "…报错里说得出让转去哪家：" + words);
        var wrapped = new HttpRequestException($"「名字很长很长的一条线路档案」连不上（HTTP 302 {words}）", null, System.Net.HttpStatusCode.Found);
        Check(wrapped.Message.Length > 60 && LineGuard.Reason(wrapped).Contains("让转去 b.example"), "…档案名再长，这句也不缩掉");
        await Go("https://a.example/s?302https://a.example:8443/x", body: true);
        Check(words.Contains("让转去 https://a.example:8443"), "…只换了端口：把端口也写出来：" + words);
        Check(LineGuard.Unreachable(new HttpRequestException("x", null, System.Net.HttpStatusCode.Found), default) && !LineGuard.Unreachable(new HttpRequestException("x", null, System.Net.HttpStatusCode.Unauthorized), default), "聊天碰上：算这条线路不通，切备用；密钥不对的不切");
        Check(await Go("https://a.example/s?302/t", "Authorization") == ("GET https://a.example/s；GET https://a.example/t", 200), "同一家里转：照跟");
        Check(await Go("http://a.example/s?308https://a.example/t", "Authorization", true) == ("POST http://a.example/s 带内容；POST https://a.example/t 带内容", 200), "同一家从 http 换成 https：照跟，内容还在");
        Check(await Go("https://a.example/s?302http://a.example/t", "Authorization") == ("GET https://a.example/s", 302), "从 https 退回 http：不跟");
        Check(await Go("https://a.example/s?301/t", body: true) == ("POST https://a.example/s 带内容；GET https://a.example/t", 200), "301 以后改用 GET，和 .NET 一样");
        Check(await Go("https://a.example/s?302https://b.example/x") == ("GET https://a.example/s；GET https://b.example/x", 200), "什么都没带（下载图、查天气）：照常跟");
    }

    private static void KeysStayHome()
    {
        Console.WriteLine("[发给谁] 单独填的密钥只给当初那家");
        string dir = Path.Combine(Path.GetTempPath(), "lolis-keys-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string file = Path.Combine(dir, "paint.key"), once = Path.Combine(dir, "state", "settled.txt");
            Check(OwnKeys.For(file, "https://a.example/v1", out var other) == "" && other == null && !File.Exists(file), "没存过：空的，也不留记号");

            Secret.WriteFile(file, "old-key");
            Check(OwnKeys.For(file, "https://a.example/v1", out other) == "" && other != null && Secret.ReadFile(file) == "old-key", "早先存的、还没认过：先不给，也不乱记");
            OwnKeys.Settle(once, (file, "https://a.example/v1/images/generations", true));
            Check(OwnKeys.For(file, "https://a.example/v1", out other) == "old-key" && other == null, "早先存的：第一次启动时记成当时那家的");
            Check(OwnKeys.For(file, "https://b.example/v1", out other) == "" && other == "a.example", "换了一家：不给，说得出是给谁的");
            Check(OwnKeys.For(file, "http://a.example/v1", out _) == "", "https 换成 http 也不给");
            Check(OwnKeys.For(file, "https://A.example/v2", out _) == "old-key", "换回来：照用");
            string moved = Path.Combine(dir, "搬过去.key");
            File.Copy(file, moved);
            Check(OwnKeys.For(moved, "https://a.example", out _) == "old-key" && OwnKeys.For(moved, "https://b.example", out other) == "" && other == "a.example", "换个地方放（搬家、备份恢复）：给谁的跟着一起走");

            OwnKeys.Save(file, "new-key", "b.example");
            Check(OwnKeys.For(file, "https://b.example/x", out _) == "new-key" && OwnKeys.For(file, "https://a.example", out other) == "" && other == "b.example", "重新填一次：改成给新的那家");
            Check(!File.ReadAllText(file).Contains("new-key") && !File.ReadAllText(file).Contains("example"), "密钥、给谁的都加密");

            OwnKeys.Save(file, "later", "");
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read)) Check(OwnKeys.For(file, "https://c.example", out _) == "", "存的时候地址还空着、现在记不下来：先不给");
            Check(OwnKeys.For(file, "https://c.example", out _) == "later" && OwnKeys.For(file, "https://b.example", out _) == "", "…记得下来了：填上的第一个就是它的");

            // 早先存的只在第一次启动认，没认成的不猜
            string Unsettled(string name) { string p = Path.Combine(dir, name); Secret.WriteFile(p, name); return p; }
            string late = Unsettled("late");
            OwnKeys.Settle(once, (late, "https://b.example", true));
            Check(OwnKeys.For(late, "https://b.example", out other) == "" && other != null, "认过一遍以后才冒出来的：不按那时的地址补");
            string open = Unsettled("open"), blank = Unsettled("blank"), unsure = Unsettled("unsure"), locked = Unsettled("locked"), next = Path.Combine(dir, "state", "again.txt");
            OwnKeys.Save(open, "open", "");
            using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.Read))
                OwnKeys.Settle(next, (open, "https://d.example", true), (blank, "", true), (unsure, "https://a.example", false), (locked, "https://a.example", true));
            foreach (string f in new[] { blank, unsure, locked }) OwnKeys.Settle(next, (f, "https://b.example", true));   // 重启，地址换过了
            Check(OwnKeys.For(open, "https://c.example", out _) == "open", "地址还空着的，启动时不替他定");
            Check(OwnKeys.For(blank, "https://b.example", out other) == "" && other != null, "第一次启动时没设地址：说不清是谁的，请他重填");
            Check(OwnKeys.For(unsure, "https://b.example", out other) == "" && other != null && OwnKeys.For(unsure, "https://a.example", out _) == "", "第一次启动时设置读不全：地址不一定是真的，不认");
            Check(OwnKeys.For(locked, "https://b.example", out other) == "" && other != null, "第一次启动时没写进去、之后换了地址再启动：不会认成新的那家");
        }
        finally { Directory.Delete(dir, true); }

        var search = new SearchConfig { Provider = "bocha" };
        Check(SearchProviders.UrlOf(search) == SearchProviders.DefaultUrl("bocha") && SearchProviders.UrlOf(new SearchConfig()) == "" && SearchProviders.UrlOf(new SearchConfig { Provider = "brave", Endpoint = "my.example/s" }) == "https://my.example/s", "搜索词会发去哪，和密钥认的是同一个网址");
        Check(SearchProviders.Target(search, "", other: "api.tavily.com") is { Provider: SearchProviders.Web, Key: "", Fallback: string back } && back.Contains("api.tavily.com"), "搜索换了一家、密钥是上一家的：先用免费的，说清要重新填");
    }

    private static void PaintRoutes()
    {
        Console.WriteLine("[发给谁] 画画走哪、花不花钱");
        var ds = new LolisConfig { ApiBaseUrl = "https://api.deepseek.com", ApiKey = "k-ds", Profile = "DeepSeek 官方" };
        var relay = new LolisConfig { ApiBaseUrl = "https://relay.example.com/v1", ApiKey = "k-relay", Profile = "中转" };
        var both = new[] { new ModelProfile { Name = "DeepSeek 官方", BaseUrl = ds.ApiBaseUrl, ApiKey = "k-ds" }, new ModelProfile { Name = "中转", BaseUrl = relay.ApiBaseUrl, ApiKey = "k-relay" } };
        var dsOnly = both.Take(1).ToArray();
        PaintRoute Go(PaintConfig c, LolisConfig chat, ModelProfile[] all, string key = "", string? other = null) => PaintLogic.Route(c, chat, all, _ => (key, other));

        // 默认：什么都没另配，不拿聊天的密钥去画
        Check(Go(new PaintConfig(), relay, both) is { Key: "", Why: string why } && why.Contains("没单独配绘画接口"), "没另配绘画接口：不画，不花聊天那边的钱");
        Check(Go(new PaintConfig(), ds, dsOnly).Why.Contains("api.deepseek.com"), "只接了 DeepSeek：说清它不支持出图");

        // 打开「没另配时，用对话的接口画」
        var follow = new PaintConfig { FollowChat = true };
        Check(Go(follow, relay, both) is { Key: "k-relay", Why: null, Endpoint: "https://relay.example.com/v1/images/generations" }, "他点了头：用聊天那份");
        Check(Go(follow, ds, both) is { Key: "", Why: string hint } && hint.Contains("「中转」") && hint.Contains("relay.example.com"), "聊天在 DeepSeek、另有一份能画的：他没指定过，不拿来用，告诉他怎么指定");

        // 只另填了密钥，地址跟着聊天
        Check(Go(new PaintConfig(), relay, both, key: "img-own") is { Key: "img-own", Why: null }, "只另填了绘画密钥：照用");
        Check(Go(new PaintConfig(), relay, both, other: "old.example").Why is string stale && stale.Contains("old.example") && stale.Contains("relay.example.com"), "聊天换了一家：绘画密钥不跟过去，说清是给谁的、现在要发给谁");

        // 另填了地址
        var own = new PaintConfig { Endpoint = "https://img.example.com/v1" };
        Check(Go(own, relay, both).Why.Contains("单独填密钥") && Go(own, relay, both, key: "img-own") is { Key: "img-own", Why: null }, "另填了别家的地址：不借聊天的密钥，要单独填");
        foreach (var chat in new[] { relay, ds })
            Check(Go(new PaintConfig { Endpoint = "https://relay.example.com" }, chat, both) is { Key: "k-relay", Why: null }, $"填了地址、档案里有这一家（聊天在{chat.Profile}）：用那份的密钥");
    }

    private static void TitleLeavesLate()
    {
        Console.WriteLine("[发给谁] 窗口标题");
        string on = "［实况 12-23 周三 18:00｜桌宠：空闲｜前台：" + ForegroundNote.Of("chrome", "我的［私事］｜「某页」（一）\n第二行") + "｜在放：某首歌］\n在吗";
        Check(on.Contains("（窗口「") && on.Count(c => c == '］') == 1 && on.Count(c => c == '\n') == 1 && ForegroundNote.Of("game", " ") == "game", "写进实况：标题里撞上记号的字换掉，没标题只写程序名");
        Check(ForegroundNote.Untitled(on) == "［实况 12-23 周三 18:00｜桌宠：空闲｜前台：chrome｜在放：某首歌］\n在吗", "去掉标题：别的一个字不动");
        Check(ForegroundNote.Untitled("前台：（正对着我）刚才在用 " + ForegroundNote.Of("code", "密谋.txt") + "］") == "前台：（正对着我）刚才在用 code］", "「刚才在用」那种写法也去得掉");
        Check(ForegroundNote.Untitled("他说：「（窗口「x」）」") == "他说：「（窗口「x」）」", "平常说的话不动");

        // 早先写进历史的：没有记号
        Check(ForegroundNote.CutOld("［实况 12-20 周六 17:20｜桌宠：空闲｜前台：chrome｜［私事］挂号｜某站 - Chrome｜心气：平常］\n在吗［笑］") == "［实况 12-20 周六 17:20｜桌宠：空闲｜前台：chrome］\n在吗［笑］", "早先的写法：标题连同后面的一起去掉，他说的话不动");
        Check(ForegroundNote.CutOld("［实况 12-20 周六 17:20｜前台：（正对着我）刚才在用 chrome｜挂号｜心气：平常］") == "［实况 12-20 周六 17:20｜前台：（正对着我）刚才在用 chrome］", "「刚才在用」那种也是");
        Check(new[] { on, "［实况 12-20 周六 17:20｜桌宠：空闲｜心气：平常］\n在吗", "［实况 12-20 周六 17:20｜前台：chrome］\n在吗", "前台：chrome｜是什么意思］", "" }.All(t => ForegroundNote.CutOld(t) == t), "带记号的、没有前台的、他自己打的：不动");

        // 读历史时就整理：启动时读、之后补读、从备份恢复，都不会漏
        string dir = Path.Combine(Path.GetTempPath(), "lolischat_titles_" + Guid.NewGuid().ToString("N")), file = Path.Combine(dir, "history.json");
        Directory.CreateDirectory(dir);
        try
        {
            const string old = "［实况 12-20 周六 17:20｜前台：chrome｜私事｜心气：平常］\n在吗";
            Func<Msg, bool> cut = m => { string was = m.Content; m.Content = ForegroundNote.CutOld(was)!; return m.Content != was; };
            AtomicFile.Write(file, System.Text.Json.JsonSerializer.Serialize(new[] { Msg.User(old) }, JsonOptions.Data));
            HistoryStore late;
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                late = new HistoryStore(file) { Reading = cut };
                late.LoadOrEmpty();
            }
            late.Add(Msg.User("新说的"));
            Check(late.Unread, "历史启动时读不到");
            late.Save();
            Check(late.Messages.Count == 2 && !late.Messages[0].Content.Contains("私事") && !File.ReadAllText(file).Contains("私事"), "之后补读进来的：标题也去掉了");
            File.WriteAllText(file + ".bak", System.Text.Json.JsonSerializer.Serialize(new[] { Msg.User(old) }, JsonOptions.Data));
            File.WriteAllText(file, "坏的");
            var again = new HistoryStore(file) { Reading = cut };
            again.LoadOrEmpty();
            Check(again.Messages.Count == 1 && !again.Messages[0].Content.Contains("私事"), "从更早的备份恢复的：也去掉了");
        }
        finally { Directory.Delete(dir, true); }

        // 同一句，先发给信得过的那家，失败了换到中转站：到了中转站那边就没有标题
        var guard = new PrivacyGuard(() => new PrivacyConfig { RelayOnly = true });
        var talk = new[] { Msg.User(on) };
        var fresh = new PrivacyGuard(() => new PrivacyConfig());
        Check(!fresh.Filter(talk, "https://api.deepseek.com/v1")[0].Content.Contains("私事")
            && !fresh.Filter(talk, "https://relay.example.com/v1")[0].Content.Contains("私事")
            && talk[0].Content == on, "默认主备都隐藏窗口标题，只改发送副本");
        Check(guard.Filter(talk, "https://api.deepseek.com/chat/completions")[0].Content.Contains("私事") && !guard.Filter(talk, "https://relay.example.com/v1/chat/completions")[0].Content.Contains("私事")
            && talk[0].Content.Contains("私事"), "切到备用线路：按这一次发给谁定，本机那份不动");
        Check(new PrivacyGuard(() => new PrivacyConfig { HideWindowTitle = false }).Filter(talk, "https://relay.example.com/v1")[0].Content.Contains("私事"), "这一项关着：照样带");
        Check(ScoredLine.LastFrom(new[] { Msg.User(on), Msg.Assistant("在呢。") }).Foreground == "chrome", "打分记录只记程序名");
    }

    private static void PickedPreset()
    {
        Console.WriteLine("[发给谁] 选过的预设");
        var glm = ModelPresets.All[0];
        var picked = ModelPresets.StillPicked(glm, glm.BaseUrl + "/");
        Check(picked == glm && ModelPresets.MayAutoSend(glm.BaseUrl, false, true, picked, null), "地址没离开这一家：填好密钥就自己抓");
        picked = ModelPresets.StillPicked(picked, "https://b.example/v1");
        picked = ModelPresets.StillPicked(picked, glm.BaseUrl);
        Check(picked == null && !ModelPresets.MayAutoSend(glm.BaseUrl, false, true, picked, null) && !ModelPresets.MayKeepQuietly(glm.BaseUrl, "b-key", true, picked, "", null), "改去别家再改回来：密钥可能是别家的，等他自己点");
        Check(glm.NoteFor(glm.Model).Contains("免费的那个") && !glm.NoteFor("glm-5").Contains("已经填好") && glm.NoteFor("glm-5").Contains("收费"), "换成了收费的模型：不再说「已经填好免费的那个」");
        Check(ModelPresets.All.Where(p => p != glm).All(p => p.NoteFor("别的模型") == p.CostNote), "别家的说明不受影响");
    }
}
