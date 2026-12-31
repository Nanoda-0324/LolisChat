using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using LolisChat.Kernel;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.World;

/// <summary>「安静一会儿」：到点作废、存盘、到明早是几点、开口仲裁只放紧急的。</summary>
internal static partial class Program
{
    private static async Task KernelHush()
    {
        Console.WriteLine("[内核·安静一会儿] 到点作废、重启记着、到明早、只放紧急的");
        string dir = KTemp("hush");
        string path = Path.Combine(dir, "hush.json");
        var clock = new ManualClock(new DateTime(2026, 12, 15, 14, 0, 0));
        var log = new MemoryLog();
        var hush = new Hush(path, clock, log);
        int changed = 0;
        hush.Changed += () => changed++;
        Check(hush.Until == null && !hush.Active, "一开始没在安静");
        hush.For(TimeSpan.FromHours(1));
        Check(hush.Until == new DateTime(2026, 12, 15, 15, 0, 0) && hush.Active && changed == 1, "安静一小时：到 15:00，通知");
        Check(new Hush(path, clock, log).Until == new DateTime(2026, 12, 15, 15, 0, 0), "存盘：重启 VPet 也记着");
        clock.Advance(TimeSpan.FromMinutes(61));
        Check(hush.Until == null && changed == 2 && log.Contains("安静时间到了"), "到点自己作废，通知一次");
        Check(hush.Until == null && changed == 2 && new Hush(path, clock, log).Until == null, "作废也存盘，不重复通知");
        hush.To(clock.Now.AddMinutes(-5));
        Check(hush.Until == null, "时刻已经过了：等于不安静");
        hush.For(TimeSpan.FromMinutes(30));
        int before = changed;
        hush.Stop();
        hush.Stop();
        Check(hush.Until == null && changed == before + 1, "提前结束；没在安静时再结束不通知");
        var eight = TimeSpan.FromHours(8);
        Check(Hush.NextMorning(new DateTime(2026, 12, 15, 23, 0, 0), eight) == new DateTime(2026, 12, 16, 8, 0, 0)
            && Hush.NextMorning(new DateTime(2026, 12, 16, 3, 0, 0), eight) == new DateTime(2026, 12, 16, 8, 0, 0)
            && Hush.NextMorning(new DateTime(2026, 12, 16, 8, 0, 0), eight) == new DateTime(2026, 12, 17, 8, 0, 0), "到明早：还没到 8 点是今天的 8 点，过了是明天的");
        File.WriteAllText(path, "{ 坏了");
        Check(new Hush(path, clock, log).Until == null, "存的文件坏了：当没在安静");

        // 开口仲裁：安静一会儿时，连「安静时段也能说」的话都先等，紧急的照说
        var speaker = new KSpeaker();
        var voice = new VoiceArbiter(speaker, clock, () => new VoiceRules(), log);
        var hushed = new WorldSnapshot { Now = clock.Now, QuietHours = true, HushUntil = clock.Now.AddHours(1) };
        voice.Offer(KSay("展台", "看我的画", quiet: true));
        var t = voice.Tick(hushed);
        if (t != null) await t;
        Check(speaker.Lines.Count == 0 && voice.Pending(hushed).Single().Waiting.StartsWith("他让她安静一会儿"), "安静一会儿：安静时段能说的也先等，并说明在等什么");
        voice.Offer(KSay("线路", "断网了", VoicePriority.Urgent, quiet: true, busy: true));
        t = voice.Tick(hushed);
        if (t != null) await t;
        Check(speaker.Lines.Count == 1 && speaker.Lines[0].Text == "断网了", "紧急的照说");
        clock.Advance(TimeSpan.FromMinutes(2));
        t = voice.Tick(new WorldSnapshot { Now = clock.Now });
        if (t != null) await t;
        Check(speaker.Lines.Count == 2 && speaker.Lines[1].Text == "看我的画", "安静完了就说");
        try { Directory.Delete(dir, true); } catch { }
    }
}
