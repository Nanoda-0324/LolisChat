using System;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Companion;

/// <summary>她自己听他的口气：回复最前面的记号怎么拆、怎么算心气、和词表怎么不重复。</summary>
internal static partial class Program
{
    private static void ToneTests()
    {
        // ---- 拆记号 ----
        Check(ToneTag.Split("[他凶][蹲下]（缩成一团）知道了") == ("凶", "蹲下", "（缩成一团）知道了") && ToneTag.Split("【他哄】 哼") == ("哄", null, "哼"), "口气记号在前、表情标签在后，都拆掉");
        Check(ToneTag.Split("[害羞][他夸]才没有") == ("夸", "害羞", "才没有"), "两个写反了也认");
        Check(ToneTag.Split("[点头]好呀") == (null, "点头", "好呀") && ToneTag.Split("好[他凶]呀") == (null, null, "好[他凶]呀") && ToneTag.Split(null) == (null, null, null) && ToneTag.Split("[他乐]好") == (null, null, "好"), "没写的、写在中间的不动；她自己编的记号去掉");
        Check(MoodTag.Parse("[他哄][害羞]嗯") == ("害羞", "嗯") && MoodTag.Parse("[他夸]嗯") == (null, "嗯") && MoodTag.Parse(" 嗯") == (null, " 嗯"), "别处只拆表情标签的，口气记号也一起去掉，不会念出来");
        var said = new Msg { Role = "assistant", Content = "哼", Mood = "撇头", Tone = "凶" };
        Check((string)DeepSeekClient.ToJson(said)["content"] == "[他凶][撇头]哼" && (string)DeepSeekClient.ToJson(new Msg { Role = "assistant", Content = "嗯", Tone = "夸" })["content"] == "[他夸]嗯", "发给模型时拼回开头，她才会一直记得写");
        Check(ToneTag.Rule.Length < 260 && new[] { ToneTag.Scold, ToneTag.Soothe, ToneTag.Praise }.All(t => ToneTag.Rule.Contains(ToneTag.Mark(t)) && MoraleWhy.Of(t) != MoraleWhy.Talk) && MoraleWhy.Of(null) == MoraleWhy.Talk,
            $"规矩里三种都写了，不长（{ToneTag.Rule.Length} 字）");

        // ---- 算心气 ----
        var t = new DateTime(2026, 12, 24, 10, 0, 0);
        var cfg = new ProactiveConfig();
        var c = cfg.Morale;
        c.TalkGain = 0;
        CompanionLoop Loop(Morale x) => new CompanionLoop(new ProactiveScheduler(new ProactiveState(), t, () => 1), new SpeakDrive(() => 1), x, () => cfg, () => 1);
        string Turn(CompanionLoop l, DateTime at, string text, string tone) { var k = l.UserSpoke(at, text).kind; return (k ?? "-") + (l.Heard(at.AddSeconds(3), new[] { text }, tone) ?? "-"); }

        var m = new Morale(60, null, t);
        var loop = Loop(m);
        Check(Turn(loop, t, "离我远点行不行", "凶") == "-凶" && m.Value == 40 && m.HurtState.Scolds.Count == 1, "词表里没有的话，她听出来是凶：照样扣，记一次凶");
        Check(Turn(loop, t.AddMinutes(5), "你好烦", "凶") == "凶-" && m.HurtState.Scolds.Count == 2, "词表当场认过了：不扣两遍");
        Check(Turn(loop, t.AddMinutes(6), "我怎么会不要你呢", "哄") == "-哄" && m.HurtState.Scolds.Count == 1, "心气低，听出来在哄：抵掉一次凶");
        Check(Turn(loop, t.AddMinutes(8), "帮我看看这段代码", null) == "--", "没写记号：什么都不算");
        var fine = Loop(new Morale(80, null, t));
        Check(Turn(fine, t, "以后都陪着你", "哄") == "--" && Turn(fine, t.AddMinutes(1), "怎么会有你这么聪明的小猫", "夸") == "-夸" && Turn(fine, t.AddMinutes(2), "今天好冷", "开心") == "--", "心气不低时哄不算；夸算；不认识的口气不管");

        // 他连发两句、她一起回：里面有一句词表认过同一种，就不再算；她还没回的那句留着
        loop.UserSpoke(t.AddMinutes(10), "谢谢"); loop.UserSpoke(t.AddMinutes(10), " 有你真好 "); loop.UserSpoke(t.AddMinutes(11), "真可爱");
        Check(loop.Heard(t.AddMinutes(11), new[] { "谢谢", "有你真好" }, "夸") == null && loop.Heard(t.AddMinutes(12), new[] { "真可爱" }, "夸") == null && loop.Heard(t.AddMinutes(13), new[] { "真可爱" }, "夸") == "夸", "几句并成一条回：认过的不重复算，算过就销账");
        Check(loop.Heard(t.AddMinutes(14), Array.Empty<string>(), "凶") == null, "不是他说的话（她主动开的口）：不算");

        // 伤了心：不用说中词表里的词也哄得好
        var sad = new Morale(60, null, t); sad.Force(true, c);
        var l2 = Loop(sad);
        string[] comfort = { "我哪儿也不去", "以后好好陪你", "别不理我了嘛" };
        for (int i = 0; i < comfort.Length; i++) Turn(l2, t.AddMinutes(20 + i * 2), comfort[i], "哄");
        Check(!sad.IsHurt, "伤了心，哄三句、一个词都没说中：好了");

        c.HearTone = false;
        Check(Turn(Loop(new Morale(60, null, t)), t, "离我远点行不行", "凶") == "--", "关了「让她自己判断你的语气」：只看词表");
    }
}
