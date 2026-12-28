using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Bond;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.Time;

/// <summary>委托、嘀咕这些走灵感服务的请求，拼出来是什么样（逐字）。改了会让缓存失效，她的口气也可能跟着变，所以守着。</summary>
internal static partial class Program
{
    /// <summary>旁路请求该有的样子：人设 + 规矩；实况、最近几句、指令。</summary>
    private static (string system, string user) SidePlain(string persona, string rule, string state, IEnumerable<string> recent, string ask) =>
        (persona.Trim() + rule, state + "\n（最近几句，供你接上下文，不用复述）\n" + string.Join("\n", recent) + "\n" + ask.Trim());

    private static void BondMuseParity()
    {
        Console.WriteLine("[我们之间] 出题、报喜、解锁约定、小纸条走灵感服务，请求逐字是什么样");
        var clock = new ManualClock(new DateTime(2026, 12, 15, 14, 0, 0));
        var ctx = new MuseContext
        {
            Persona = "  人设全文\n",
            StateLine = "［实况 12-15 14:00］",
            RecentChat = new[] { "他：今天好冷", "我：要多穿点", "他：嗯", "我：喝点热的", "他：好", "我：乖", "他：在写代码", "我：加油" },
        };
        var muse = new MuseService(new KModel(), new BudgetBook(null, clock, () => new BudgetSettings()), _ => ctx,
            new MuseVoiceRules { MoodRule = _ => MoodTag.Rule, ParseMood = s => MoodTag.Parse(s) });
        var q = QuestGen.Pick(false, new QuestContext { Now = clock.Now, Morale = 60, MusicSense = true, SittingMinutes = 180 }, new Random(3), null, new QuestConfig());
        Check(q != null, "能出一个随口一句");
        void Same(MuseRequest r, int recent, string rule, string what)
        {
            var got = muse.Build(r, ctx);
            var (system, user) = SidePlain(ctx.Persona, rule, ctx.StateLine, ctx.RecentChat.TakeLast(recent), r.Instruction);
            Check(got[0].Content == system && got[1].Content.Replace("\r", "") == user, what);
        }
        string talk = "\n\n【这一句】你在对他说话。只输出你要说的话本身，不加引号、不解释。" + MoodTag.Rule;
        Same(new MuseRequest(QuestPrompts.TurnTag, QuestPrompts.Announce(q)) { RecentChat = 8, MaxTokens = 400 }, 8, talk, "出题那句：人设 + 这一句的规矩 + 表情规则，实况 + 最近 8 句 + 指令");
        Same(new MuseRequest(QuestPrompts.TurnTag, QuestPrompts.Report(q, cuddle: false)) { RecentChat = 8, MaxTokens = 400 }, 8, talk, "报喜那句也是");
        Same(new MuseRequest(QuestPrompts.TurnTag, QuestPrompts.UnlockAsk(10, "nickname", new List<string>()).Trim()) { System = QuestPrompts.UnlockTask, AllowMood = false, RecentChat = 6, MaxTokens = 300 },
            6, QuestPrompts.UnlockTask, "解锁约定：人设 + 两段格式的规矩，最近 6 句");
        Same(new MuseRequest(QuestPrompts.TurnTag, QuestPrompts.Note("第一次完成摸头", new[] { "摸摸头" }).Trim()) { System = QuestPrompts.NoteTask, AllowMood = false, RecentChat = 6, MaxTokens = 500 },
            6, QuestPrompts.NoteTask, "小纸条：人设 + 纸条的规矩，最近 6 句");
    }
}
