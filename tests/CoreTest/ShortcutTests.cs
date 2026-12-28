#nullable enable
using System;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Abilities;

/// <summary>小助手 · 网址类快捷方式（.url）：读得出、只收哪几种、和程序撞名时让着谁、游戏的简称怎么记。</summary>
internal static partial class Program
{
    private static void ShortcutTests()
    {
        Console.WriteLine("[小助手 · 网址类快捷方式] 只收 Steam 游戏和普通网址");
        const string steam = "steam://rungameid/413150";

        // ---- 读文件 ----
        Check(UrlShortcut.Read("[{000214A0-0000-0000-C000-000000000046}]\r\nProp3=19,0\r\n[InternetShortcut]\r\nIDList=\r\nIconIndex=0\r\nURL=" + steam + "\r\nIconFile=C:\\a.ico\r\n") == steam, "Steam 建的那种读得出");
        Check(UrlShortcut.Read("[internetshortcut]\nurl = https://a.com/x?y=1 \n") == "https://a.com/x?y=1", "大小写、空格、换行方式都认");
        Check(UrlShortcut.Read("[Other]\nURL=https://bad.com/\n[InternetShortcut]\nIconFile=x\n[More]\nURL=https://bad.com/") == null, "只看 InternetShortcut 那一节");
        Check(UrlShortcut.Read("[InternetShortcut]\nBASEURL=https://bad.com/\nURL=\n") == null && UrlShortcut.Read("") == null && UrlShortcut.Read(null) == null, "没写网址、空文件：没有");

        // ---- 收哪些 ----
        var game = UrlShortcut.Entry("星露谷物语", "Stardew Valley", steam);
        Check(game is { Kind: OpenKind.Game, Name: "星露谷物语", Target: steam, KindText: "Steam", IsSite: false } && game.Aliases!.Single() == "Stardew Valley", "Steam 的当游戏，第一次要他点；两个名字都认");
        var site = UrlShortcut.Entry("样例面板", "样例面板", "https://panel.example.com/user/?a=b");
        Check(site is { Kind: OpenKind.Program, Target: "https://panel.example.com/user/?a=b", KindText: "网站 · panel.example.com", Aliases: null }, "普通网址写明域名");
        Check(UrlShortcut.Entry("本机面板", "本机面板", "http://127.0.0.1:8080/") != null, "他自己电脑上的快捷方式，本机地址也收");
        foreach (string bad in new[]
        {
            "file:///C:/Windows/System32/cmd.exe", @"C:\Windows\System32\cmd.exe", @"\\server\share\a.exe", "javascript:alert(1)", "ms-settings:about", "steam://run/413150", "steam://rungameid/", "steam://rungameid/41a",
            "steam://rungameid/413150/extra", "steam://rungameid/413150\" /x", "steam://uninstall/413150", "steam://rungameid/413150//-dev", "https://u:p@a.com/", "https://a.com/\" --x", "ftp://a.com/", "https://a.com/\uFFFD", "", null!,
        })
            Check(UrlShortcut.Entry("某个", "某个", bad) == null, $"不收：{bad}");
        Check(UrlShortcut.Entry("某个", "某个", "STEAM://RunGameID/413150/")!.Target == steam, "写法不同也归成一样的");
        Check(UrlShortcut.Entry("卸载样例", "a", steam) == null && UrlShortcut.Entry("a", "Uninstall Foo", "https://a.com/") == null && UrlShortcut.Entry("！", "！", steam) == null, "卸载、没名字的不收");

        // ---- VPet 自己 ----
        Check(UrlShortcut.Entry("虚拟桌宠模拟器", "虚拟桌宠模拟器", "steam://rungameid/1920960") == null && UrlShortcut.Entry("改了名的", "改了名的", "steam://rungameid/1920960/") == null
            && UrlShortcut.Entry("VPet", "VPet", "steam://rungameid/12345678901234567890") == null, "VPet 自己不收，改了名、当非 Steam 游戏加进去的也不收");
        Check(UrlShortcut.Entry("别的", "别的", "steam://rungameid/19209601") != null, "编号只是开头一样的照收");
        Check(OpenCatalog.Accept("桌宠", @"C:\Steam\steam.exe", "-applaunch 1920960", @"C:\Windows") == null && OpenCatalog.Accept("Steam", @"C:\Steam\steam.exe", "", @"C:\Windows") == OpenKind.Program, "让 Steam 去开 VPet 的快捷方式也不收");
        Check(OpenCatalog.ParseFavorite("桌宠 = steam://rungameid/1920960") is (null, var vpet) && vpet!.Contains("VPet"), "收藏里写了也不行");

        // ---- 收藏里写 ----
        Check(OpenCatalog.ParseFavorite("CS2、反恐精英 = steam://rungameid/730") is ({ Kind: OpenKind.Favorite, Target: "steam://rungameid/730", KindText: "Steam" }, null)
            && OpenCatalog.ParseFavorite("x = steam://run/730") is (null, { Length: > 0 }), "收藏能写 Steam 游戏的地址，别的 steam 命令不行");

        // ---- 找 ----
        OpenEntry P(string name) => new OpenEntry(OpenKind.Program, name, $@"C:\Menu\{name}.lnk");
        OpenEntry U(string name, string url) => UrlShortcut.Entry(name, name, url)!;
        var cat = new OpenCatalog(new[]
        {
            P("样例频道"), U("样例频道官网", "https://www.example.com/?from_start_menu"), P("Sakura 启动器"), U("访问 Sakura 管理面板", "https://panel.example.com/"), U("Git 常见问题", "https://git.example.com/faq"),
            P("Steam"), U("边缘世界 RimWorld", "steam://rungameid/294100"), U("Counter-Strike 2", "steam://rungameid/730"), P("Blender"), U("Blender", "steam://rungameid/365670"),
        });
        var now = new DateTime(2026, 12, 23, 1, 0, 0);
        TurnContext Turn(params string[] said) => new TurnContext(null, said.Select(s => new UserLine(s, now)).ToArray());
        string Decide(string said, string name, bool trust = false)
        {
            var d = OpenRequest.Decide(Turn(said), name, cat, _ => trust);
            return d.Direct != null ? "开 " + d.Direct.Target : d.Why != null ? "不开" : "卡片 " + string.Join("、", d.Choices.Select(c => c.KindText));
        }
        Check(Decide("打开样例频道", "样例频道") == @"开 C:\Menu\样例频道.lnk" && Decide("打开sakura", "sakura") == @"开 C:\Menu\Sakura 启动器.lnk", "原来能直接开的程序，不会因为多了它的官网就要他选");
        Check(Decide("打开样例频道官网", "样例频道官网") == "开 https://www.example.com/?from_start_menu" && Decide("打开管理面板", "管理面板") == "开 https://panel.example.com/", "说清楚是网站，就开网站");
        Check(Decide("打开rimworld", "RimWorld") == "卡片 Steam" && Decide("打开边缘世界", "边缘世界", trust: true) == "开 steam://rungameid/294100", "Steam 游戏：第一次出卡片，勾过就直接开");
        Check(Decide("打开blender", "Blender", trust: true) == "卡片 程序、Steam", "两边都装了：分得清哪个是哪个");
        Check(Decide("打开 steam://rungameid/730", "steam://rungameid/730") == "不开", "话里的 steam 地址不认，只按名字");

        // ---- 简称：网上查到的就是他装着的游戏 ----
        var cs = cat.Find("Counter-Strike 2").Single();
        var hits = SiteFinds.Parse("1. Steam 上的 Counter-Strike 2\n   https://www.counter-strike.net/\n   虚构\n");
        Check(hits.Count == 1 && SiteFinds.Installed(hits, cat) == cs && SiteFinds.ForHer("CS2", hits, cs) is var told && told.Contains("open_thing") && told.Contains("「Counter-Strike 2」") && told.Contains("别记网站"), "查到就是他装着的游戏：让她再开那个，别把官网记成它");
        Check(SiteFinds.ForHer("CS2", hits).Contains("正式名字") && SiteFinds.ForHer("CS2", Array.Empty<SiteHit>()).Contains("正式名字") && !SiteFinds.ForHer("CS2", hits, cs).Contains("正式名字"), "没认出来：让她用全名再找一次");
        Check(SiteFinds.Installed(SiteFinds.Parse("1. 样例频道官网 首页\n   https://www.example.com/\n   虚构\n"), new OpenCatalog(new[] { U("样例频道官网", "https://www.example.com/") })) == null, "开始菜单里的网址不算装着的客户端");
        var turn = Turn("打开CS2");
        var found = new SiteFound("CS2", hits, now, turn);
        Check(OpenRequest.Nick(turn, found, cs, cat) == "CS2" && OpenRequest.Nick(Turn("对"), found, cs, cat) == "CS2", "同一轮、或者问过他答应了：记得住他的叫法");
        Check(OpenRequest.Nick(Turn("打开 Counter-Strike 2"), found, cs, cat) == null && OpenRequest.Nick(Turn("在吗"), found, cs, cat) == null && OpenRequest.Nick(Turn("打开边缘世界"), found, cat.Find("边缘世界").Single(), cat) == null
            && OpenRequest.Nick(turn, null, cs, cat) == null && OpenRequest.Nick(turn, found with { Asked = null }, cs, cat) == null, "他说的是别的、本来就找得到：没有叫法要记");
        Check(OpenRequest.Nick(turn, found with { Asked = "C=S、2" }, cs, cat) == null, "写不进一行收藏的叫法不记");
        Check(OpenRequest.NickLine("CS2", cs) == "CS2 = steam://rungameid/730" && new OpenCatalog(new[] { OpenCatalog.ParseFavorite(OpenRequest.NickLine("CS2", cs)).entry! }.Concat(cat.Entries)) is var with
            && OpenRequest.Decide(Turn("打开cs2"), "CS2", with, _ => false).Direct?.Target == cs.Target && with.Find("Counter-Strike 2").Count == 1, "记下以后：说简称直接开，说全名还是同一个");
    }
}
