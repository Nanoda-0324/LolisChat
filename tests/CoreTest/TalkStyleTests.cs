#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Kernel;
using LolisChat.Kernel.Showcase;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.World;

/// <summary>对话模式：「被动应答」时她不起头、不理她不掉心气，他要的、他定的照说。</summary>
internal static partial class Program
{
    private static async Task TalkStyleTests()
    {
        Console.WriteLine("[对话模式] 被动应答：不起头，不理她不掉心气，他要的照说");
        var t = new DateTime(2026, 12, 7, 12, 0, 0);
        DateTime Day(int n) => t.Date.AddDays(n);
        var asked = new ProactiveConfig { Talk = TalkStyle.Asked, ScheduledTime = "22:30" };
        var both = new ProactiveConfig();
        Check(both.Talk == TalkStyle.Both && both.Minds && !both.OnlyAsked && asked.OnlyAsked && !asked.Minds, "默认主动互动");

        // ---- 晾她九天 ----
        (Morale m, int talks, int scheduled) Leave(ProactiveConfig pc, HurtState? hurt = null, double from = 60)
        {
            var m = new Morale(from, null, t, hurt);
            var rnd = new Random(7);
            var loop = new CompanionLoop(new ProactiveScheduler(new ProactiveState(), t, rnd.NextDouble), new SpeakDrive(rnd.NextDouble), m, () => pc, rnd.NextDouble);
            m.Accompanied(t);
            int talks = 0, scheduled = 0;
            for (int d = 1; d <= 9; d++)
                for (int i = 0; i < 26 * 60; i++)   // 十点到二十三点，半分钟一拍
                {
                    var now = Day(d).AddHours(10).AddSeconds(i * 30);
                    var step = loop.Tick(new CompanionInputs { Now = now, Feeling = 0.9, PetState = "Nomal", InCharge = true });
                    if (!step.Decision.Speak) continue;
                    if (step.Decision.Kind == ProactiveKind.Scheduled) { scheduled++; loop.Scheduler.NoteActivity(now); }
                    else { talks++; loop.SheSpoke(now, proactive: true, canSee: true, expectReply: true); }
                }
            return (m, talks, scheduled);
        }
        var quiet = Leave(asked);
        Check(quiet.talks == 0, $"九天没理她：一次都没来搭话（{quiet.talks}）");
        Check(quiet.scheduled == 9, $"「每天定点说一句」是他自己定的：照说（{quiet.scheduled}）");
        Check(!quiet.m.IsHurt && quiet.m.Value >= 60, $"心气没掉，也不低落（{quiet.m.Value:0}）");
        var lively = Leave(both);
        Check(lively.talks > 9 && lively.m.IsHurt, $"主动互动：照旧来找他，九天不理会低落（{lively.talks} 次，{lively.m.Value:0}）");
        var healed = Leave(asked, lively.m.HurtState, lively.m.Value);
        Check(!healed.m.IsHurt, "低落着换成「被动应答」：因为被晾着的那种就好了");

        // ---- 仲裁 ----
        var clock = new ManualClock(t);
        var speaker = new KSpeaker();
        var voice = new VoiceArbiter(speaker, clock, () => new VoiceRules { MinGapSeconds = 0 }, new MemoryLog());
        var gone = new List<string>();
        WorldSnapshot W() => new WorldSnapshot { Now = clock.Now, OnlyAsked = true };
        Utterance Line(string source, int priority, bool his) => new Utterance(source, _ => Task.FromResult<SpokenLine?>(new SpokenLine(source)))
            { Priority = priority, AllowInQuiet = true, Asked = his, Expires = clock.Now.AddMinutes(10), Dropped = why => gone.Add(source) };
        voice.Offer(Line("她想说的", VoicePriority.Normal, false));
        voice.Offer(Line("睡前那句", VoicePriority.Urgent, false));
        voice.Offer(Line("到点提醒", VoicePriority.Urgent, true));
        async Task Beats(int n) { for (int i = 0; i < n; i++) { if (voice.Tick(W()) is { } said) await said; clock.Advance(TimeSpan.FromMinutes(1)); } }
        await Beats(12);
        Check(speaker.Lines.Select(l => l.Text).SequenceEqual(new[] { "到点提醒" }) && gone.Count == 2, "他定的提醒照说；她起头的不说，到时候作罢（" + string.Join("、", speaker.Lines.Select(l => l.Text)) + "）");
        Check(!W().MayStart && new WorldSnapshot().MayStart && !new WorldSnapshot { QuietHours = true }.MayStart && !new WorldSnapshot { HushUntil = t }.MayStart, "MayStart：安静时段、让她安静、被动应答都不能起头");

        // ---- 作品 ----
        var show = new ShowcaseQueue(null, clock);
        show.Add(new Exhibit { Title = "他点的", Asked = true });
        show.Add(new Exhibit { Title = "她自己画的" });
        show.OfferTo(voice, e => new SpokenLine(e.Title));
        await Beats(3);
        Check(speaker.Lines.Count == 2 && speaker.Lines[1].Text == "他点的" && show.Waiting.Single().Title == "她自己画的", "他点的画拿给他看，她自己画的不举（在相册里）");

        // ---- 守着 ----
        var root = Path.Combine(RepoRoot(), "src", "Plugin");
        var own = new[] { "KernelHost.cs", "KernelHost.Commands.cs", "BookshelfModule.cs" };   // 量世界的、调试命令、自己翻书（不出声）
        var loose = Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories).Where(f => !own.Contains(Path.GetFileName(f)))
            .Where(f => Regex.IsMatch(File.ReadAllText(f), @"\b(w|world|World\.Current)\.QuietHours\b")).Select(Path.GetFileName).ToList();
        Check(loose.Count == 0, "能不能起头找他都看 MayStart，不单看安静时段：" + string.Join("、", loose));
    }
}
