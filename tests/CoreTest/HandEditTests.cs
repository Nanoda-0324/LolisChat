using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Features.Abilities;
using LolisChat.Kernel;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.Showcase;
using LolisChat.Kernel.Storage;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.World;

/// <summary>他手改设置写错一项、文件一时读不到、时钟往回拨、正说着话就关掉：别丢东西，也别傻等。</summary>
internal static partial class Program
{
    private static async Task HandEditTests()
    {
        Console.WriteLine("[手改和收尾] 写错一项只丢那一项，读不到的过会儿再读，拨钟不傻等，关的时候不再开口");
        string root = KTemp("handedit");
        var clock = new ManualClock(new DateTime(2026, 12, 26, 20, 0, 0));

        // 设置：一节里写错一项，别的照旧；没写设置说明的那段（自定义指令）也不能跟着没了
        string path = Path.Combine(root, "settings.json");
        void Put(string slash, int ahead) { File.WriteAllText(path, "{\"slash\":" + slash + "}"); File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(ahead)); }
        const string mine = "\"commands\":[{\"id\":\"mine\",\"names\":[\"/泡茶\"],\"action\":\"say\",\"arg\":\"泡茶去\"}]";
        Put("{\"enabled\":\"也许\"," + mine + ",\"removed\":[\"chatlog\"]}", 0);
        var store = new SettingsStore(path, clock);
        var slash = store.Section<SlashConfig>();
        Check(slash.Value.Enabled && slash.Value.Commands.Single().Id == "mine" && slash.Value.Removed.Single() == "chatlog" && slash.Unread("enabled") && !slash.Unread("commands"),
            "开关写错了：用默认值，自定义的指令、删掉的内置指令都还在");
        Put("{\"commands\":[{\"id\":\"mine\",\"names\":\"/泡茶\"}],\"removed\":[\"chatlog\"]}", 1);
        clock.Advance(TimeSpan.FromSeconds(3));
        Check(slash.Value.Commands.Count == 0 && slash.Value.Removed.Count == 1 && slash.Unread("Commands"), "指令那段写错了：说得出是它读不懂，好让补内置指令的那头别写回去");
        clock.Set(clock.Now.AddHours(-1));
        Put("{" + mine + "}", 2);
        Check(slash.Value.Commands.Count == 1 && !slash.Unread("commands"), "时钟往回拨了一小时：改了设置照样马上认");

        // 「实验室」那一页平时搜不出来
        var layout = SettingsLayout.Build(new[] { SettingsCatalog.Describe<SlashConfig>() }, new[] { new CardDecl(SettingsPages.Lab, "调试命令", 1, "跑一条命令", "debug") });
        Check(layout.Pages.Where(p => p.Name == SettingsPages.Lab).SelectMany(p => p.Cards).Select(c => c.VisibleWithoutLab).SequenceEqual(new[] { false }), "「实验室」那一页的卡平时不露面");

        // 旧版本：攒满了以后时钟往回拨，刚留的那份不能马上被清掉
        string text = Path.Combine(root, "persona.txt");
        var versions = new TextVersions(Path.Combine(root, "backups"), clock);
        for (int i = 0; i < TextVersions.KeepCount; i++) { File.WriteAllText(text, "第" + i); versions.Keep(text, "persona.txt"); clock.Advance(TimeSpan.FromMinutes(1)); }
        clock.Set(clock.Now.AddDays(-1));
        File.WriteAllText(text, "拨钟以后");
        string kept = versions.Keep(text, "persona.txt");
        Check(File.Exists(kept) && File.ReadAllText(kept) == "拨钟以后" && versions.List("persona.txt").Count == TextVersions.KeepCount, "时钟往回拨过：刚留的那份在，总数还是 20");

        // 展台：开机那一下文件被占着，放开以后自己读回来
        string shelf = Path.Combine(root, "showcase.json");
        new ShowcaseQueue(shelf, clock).Add(new Exhibit { Title = "雪夜" });
        ShowcaseQueue show;
        using (new FileStream(shelf, FileMode.Open, FileAccess.Read, FileShare.None)) show = new ShowcaseQueue(shelf, clock);
        var voice = new VoiceArbiter(new KSpeaker(), clock, () => new VoiceRules(), new MemoryLog());
        bool empty = show.Waiting.Count == 0;
        show.OfferTo(voice, e => new SpokenLine(e.Title));
        Check(empty && show.Waiting.Single().Title == "雪夜" && voice.Pending(new WorldSnapshot { Now = clock.Now }).Count == 1, "展台：没读到的那份过会儿读回来，照样举");

        // 等零点那句时时钟往回拨：闲话不用跟着等
        voice.Hold(clock.Now.AddHours(1), "等着零点那句");
        bool waits = voice.Pending(new WorldSnapshot { Now = clock.Now }).Single().Waiting == "等着零点那句";
        Check(waits && voice.Pending(new WorldSnapshot { Now = clock.Now.AddHours(-3) }).Single().Waiting != "等着零点那句", "掐着点要说的那句：钟拨回去就不拦别的了");

        // 正想着一句就关掉 VPet
        var speaker = new KSpeaker();
        voice = new VoiceArbiter(speaker, clock, () => new VoiceRules(), new MemoryLog());
        using var started = new ManualResetEventSlim(false);
        CancellationToken given = default;
        voice.Offer(new Utterance("主动搭话", async ct => { given = ct; started.Set(); await Task.Delay(Timeout.Infinite, ct); return new SpokenLine("在吗"); }));
        var talk = voice.Tick(new WorldSnapshot { Now = clock.Now });
        started.Wait(TimeSpan.FromSeconds(10));
        voice.Offer(KSay("到点提醒", "该喝水啦", VoicePriority.Urgent, quiet: true));
        voice.Stop();
        await talk;
        Check(given.IsCancellationRequested && speaker.Lines.Count == 0 && voice.Tick(new WorldSnapshot { Now = clock.Now }) == null, "关的时候：正在想的叫停，排着的不说");
        try { Directory.Delete(root, true); } catch { }
    }
}
