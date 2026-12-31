using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;
using PetMain = VPet_Simulator.Core.Main;

/// <summary>
/// 姿势台架的「事」「试」「想」：有事发生时她做了什么、什么时候不做；「有事时」这条调试命令；想到一半翻书、写笔记；自己起意的动作做到一半要开口，收掉张嘴说。
/// 哪件事算哪件、先后和间隔在 CoreTest 里测。
/// </summary>
internal static partial class Program
{
    /// <summary>这一套要用的假动画。做给他看的长一点，来得及在中间打断。</summary>
    private static void CueClips()
    {
        foreach (string act in new[] { "wavehi", "cheer", "proud", "fighton" }) Clip(Pack, $@"pet\vup\Common\{act}\Nomal", 12, 100);
        Clip(Pack, @"pet\vup\Switch\Down\Nomal", 16, 100);   // 「泄气」：VPet 自带的，类型不是闲时动作
        foreach (string act in new[] { "search", "note" }) Clip(Pack, $@"pet\vup\IDEL\{act}\Nomal", 12, 100);
        Clip(Pack, @"pet\vup\Common\tugsleeve\PoorCondition");
    }

    private static async Task Cues(object mod, Func<Task> stand, Action<bool, string, string> ok)
    {
        object journal = Get(Get(mod, "Kernel"), "Journal"), speech = Get(mod, "Speech"), drive = Get(mod, "SpeakDrive"), body = Get(Get(Get(mod, "Settings"), "Body"), "Value");
        Set(body, "IdleActions", false);   // 闲着时的小动作别来掺和
        Set(Get(Get(mod, "ProactiveConfig"), "Drive"), "Mode", "off");   // 她别自己找话说；开口欲关着，「他回来了」也要认得
        void Add(string kind, params string[] pairs) => Call(journal, "Add", kind, "虚构的一条", pairs.Chunk(2).ToDictionary(p => p[0], p => p[1]));
        void Finished() => Add("life.end", "type", "Work", "reason", "TimeFinish");
        void Expired() => Add("bond.quest.expired", "reward.morale", "-3");
        void Forget() { var recent = speech.GetType().GetField("_recentActions", Any).GetValue(speech); recent.GetType().GetMethod("Clear").Invoke(recent, null); }
        // 「他从全屏里出来」单独看一次，别的时候别来掺和：下面拨时钟全靠装作他在看片
        object desk = GetField(((System.Collections.IEnumerable)GetField(mod, "_started")).Cast<object>().First(m => m.GetType().Name == "BodyCueModule"), "_desk");
        var done = (System.Collections.Generic.Dictionary<string, DateTime>)GetField(desk, "_done");
        done["他从全屏里出来"] = DateTime.MaxValue;
        // 过一阵，心跳跟上。时钟一下拨过去，看起来就像电脑睡过一觉：当他在看片，不然每次都算「他回来了」
        async Task Later(double minutes) { await Ui(() => _main.MsgBar.ForceClose()); await Soon(() => _main.DisplayType.Type == GraphInfo.GraphType.Default); _full = true; Forward(minutes * 60); await Task.Delay(1300); _full = false; await stand(); Forget(); await Task.Delay(1000); }
        Task<bool> Did(string graph, double seconds = 5) => Soon(() => Played().Split(' ').Any(p => p.StartsWith(graph)), seconds);
        async Task<bool> Nothing() { await Task.Delay(2600); return Played().Split(' ').All(p => p.StartsWith("Default")); }
        async Task Leave(double minutes) { Forward(31); await Task.Delay(1300); _idle = minutes * 60; Forward(31); await Task.Delay(1300); _idle = 0; }

        await stand(); Expired();
        ok(await Nothing(), "刚启动时补记的委托过期：不做", Played());
        await Later(5); Finished();
        ok(await Did("proud"), "干完活：叉个腰", Played());
        ok(await Soon(() => Played().TrimEnd('+').EndsWith("Default")), "…做完站好", Played());
        await stand(); Expired();
        ok(await Nothing(), "刚做过动作（3 分钟内）：别的事不接着做", Played());
        await Later(5); Finished();
        ok(await Nothing(), "一小时内又干完一件：不再叉腰", Played());

        await Later(5); done.Remove("他从全屏里出来"); _full = true; Forward(3); await Task.Delay(1300); Forward(25 * 60); await Task.Delay(1300); await stand(); _full = false; Forward(3);
        ok(await Did("wavehi"), "他全屏 25 分钟出来：探头（没有这个动画就招手）", Played());
        done["他从全屏里出来"] = DateTime.MaxValue;

        await Later(5); await Leave(25); await stand(); Forward(31);
        ok(await Did("wavehi"), "他离开 25 分钟回来（开口欲关着也认得）：招手", Played());
        await Later(10); await Leave(10); await stand(); Forward(31);
        ok(await Nothing(), "离开 10 分钟：不算", Played());

        await Later(70); await Task.Run(() => Call(mod, "Say", "这句话说到一半的时候她干完活了，要说得长一点点才行。"));
        await Soon(() => _main.DisplayType.Type == GraphInfo.GraphType.Say && _main.DisplayType.Animat == GraphInfo.AnimatType.B_Loop);
        Finished();
        ok(await Did("proud", 15) && Regex.IsMatch(Played(), @"\.A\+? \S+\.B\+? \S+\.C\+? (Default\+? )?proud"), "正说着话：说完、收了嘴才做", Played());

        await Later(70); _full = true; Forward(3); await Task.Delay(1300); Add("bond.milestone", "key", "days", "at", "100"); Finished();
        ok(await Nothing(), "他在全屏：不做", Played());
        Forward(40 * 60); await Task.Delay(1300); _full = false; Forward(3);
        ok(await Soon(() => Played().Split(' ').Any(p => p.StartsWith("cheer") || p.StartsWith("highfivereach"))) && !Played().Contains("proud"), "40 分钟后退出全屏：里程碑还记着，这会儿欢呼或击掌；干完活那件早算了", Played());
        await Later(70); Add("bond.milestone");
        ok(await Nothing(), "装上新版时补齐的里程碑：不欢呼", Played());

        await Later(5); await Ui(() => _main.DisplaySleep(true)); await Soon(() => _main.DisplayType.Type == GraphInfo.GraphType.Sleep); lock (_played) _played.Clear();   // 先打个哈欠才躺下
        Finished(); await Task.Delay(2600);
        ok(!Played().Contains("proud"), "她睡着：不做", Played());
        await Ui(() => _main.State = PetMain.WorkingState.Nomal);

        await Later(70); Set(body, "Cues", false); Finished();
        ok(await Nothing(), "关掉「有事时做个动作」：不做", Played());
        Set(body, "Cues", true);

        await Later(70);
        await Task.Run(() => { for (int i = 0; i < 4; i++) typeof(LolisEventsProxy).GetMethod(nameof(LolisEventsProxy.Touch)).Invoke(null, new[] { Get(mod, "Pet"), "raised" }); });
        ok(await Nothing(), "他连着拎她好几回：什么都不做", Played());

        await Later(5); Heartbroken(mod, true); await Leave(200);
        _main.Core.Save.Mode = IGameSave.ModeType.PoorCondition;   // 样子等 VPet 下一次算账才换：这里替它换
        await stand(); Forward(31);
        ok(await Did("tugsleeve"), "低落时他好久才回来：揪衣角，不去抱他", Played());
        Heartbroken(mod, false); _main.Core.Save.Mode = IGameSave.ModeType.Nomal; await stand();
    }

    /// <summary>「有事时」这条调试命令：从命令文件来的、从聊天框里发的。</summary>
    private static async Task CueCommand(object mod, Func<Task> stand, Action<bool, string, string> ok)
    {
        Set(Get(Get(Get(mod, "Settings"), "Body"), "Value"), "IdleActions", false);
        string all = await Command(mod, "有事时");
        ok(all.Split('\n').Length == 10 && all.Contains("他回来了：招手、（探头）；还没做过"), "「有事时」列出整张表：做不出的打括号", all);
        // 在聊天框里发（不是命令文件）：回执只冒气泡，不能把刚起手的动作收掉；连着发也照做
        foreach (string time in new[] { "第一次", "马上再发" })
        {
            await Ui(() => _main.MsgBar.ForceClose()); await stand();
            await Task.Run(() => Call(Get(mod, "TalkBox"), "Responded", "/调试 有事时 他回来了"));
            ok(await Soon(() => Regex.IsMatch(Played(), @"^(Default\+? )?wavehi\+? Default"), 8), $"聊天框里发「/调试 有事时 他回来了」（{time}）：招完手才站好，不去张嘴念回执", Played());
        }
        await Ui(() => _main.MsgBar.ForceClose()); await stand();
        ok((await Command(mod, "有事时 他回来了")).Contains("做了「招手」") && (await Command(mod, "有事时 下雨了")).Contains("没有这件事"), "「有事时 他回来了」：当作刚发生，马上做", Played());
    }

    /// <summary>借它发一次「被拎起来」。</summary>
    private static class LolisEventsProxy
    {
        public static void Touch(object pet, string what) => ((Action<string>)GetField(pet, "Touched"))?.Invoke(what);
    }

    private static async Task Thoughts(object mod, Func<Task> stand, Func<Task> sit, Func<string, string, double, Task> match, Action<bool, string, string> ok)
    {
        object think = Get(mod, "Think"), speech = Get(mod, "Speech");
        Set(Get(Get(Get(mod, "Settings"), "Body"), "Value"), "IdleActions", false);
        Set(Get(Get(Get(mod, "Settings"), "Body"), "Value"), "Answer", false);   // 听见他说话当场的反应在「应」里看
        void Forget() { var recent = speech.GetType().GetField("_recentActions", Any).GetValue(speech); recent.GetType().GetMethod("Clear").Invoke(recent, null); }
        async Task Again()   // 上一句说完、嘴收好了再来
        {
            await Ui(() => _main.MsgBar.ForceClose());
            await Soon(() => _main.DisplayType.Type == GraphInfo.GraphType.Default); await Task.Delay(300);
            await stand(); Forget();
        }
        // 第一步想一会儿再用工具，用完工具这么久才回
        void Pace(int ms) => _onAsk = () => { _onAsk = () => Thread.Sleep(ms); Thread.Sleep(700); };
        bool In(string name) => _main.DisplayType.Name == name;
        const string Keep = "remember {\"content\":\"他说虚构的甲乙丙是明天\",\"summary\":\"虚构的事\",\"topic\":\"虚构\"}";

        await Again(); Pace(3500); _script.Enqueue(Keep); _script.Enqueue("记住啦。");
        await SayAs(mod, "记一下，甲乙丙是明天");
        await match("记他的事：想到一半写笔记，写完从头接着想", "think.A think.B note think.A think.B think.C self.A", 20);
        await Again(); Pace(400); _script.Enqueue(Keep); _script.Enqueue("记住啦。");
        await SayAs(mod, "再记一下，甲乙丙是后天");
        await match("写到一半回复到了：马上收掉说话，不等写完、不回去想", "think.A think.B note self.A", 20);

        await Command(mod, "小助手 开"); await Again(); Pace(400); _script.Enqueue("list_directory {\"path\":\".\"}"); _script.Enqueue("[查资料]翻到啦。");
        await SayAs(mod, "看看文件夹里有什么");
        await match("翻文件：冒「翻一下文件」的气泡，照样翻书；回复里又标了 [查资料] 也不翻第二遍", @"think.A think.B search (self|shy|serious|shining).A", 20);

        await Again(); await Task.Run(() => Call(think, "Begin")); await Soon(() => In("think") && _main.DisplayType.Animat == GraphInfo.AnimatType.B_Loop);
        await Task.Run(() => Call(think, "Aside", "记笔记")); await Soon(() => In("note")); await Task.Delay(300); await Task.Run(() => Call(think, "End"));
        await match("写到一半这一轮断了、没话说：站回来", "think.A think.B note Default", 8);
        await Task.Delay(1500); ok(!Regex.IsMatch(Played(), "note.*think"), "…不会又想起来", Played());

        await Again(); await Task.Run(() => Call(think, "Begin")); await Soon(() => In("think") && _main.DisplayType.Animat == GraphInfo.AnimatType.B_Loop);
        await Task.Run(() => { Call(think, "Aside", "记笔记"); Call(think, "Aside", "查资料"); }); await Soon(() => Played().Contains("note") && In("think")); await Task.Run(() => Call(think, "Aside", "查资料")); await Task.Delay(800);
        ok(!Played().Contains("search"), "同一轮又查又记：只插一段", Played());
        await Task.Run(() => Call(think, "End")); await Again();
        await Task.Run(() => Call(think, "Begin")); await Soon(() => In("think")); await Task.Run(() => Call(think, "Aside", "记笔记")); await Soon(() => In("note")); await Ui(() => _main.DisplayTouchHead());
        await Task.Delay(1500); ok(!Regex.IsMatch(Played(), "touch_head.*(note|think)"), "写到一半被摸头：不抢回来", Played());
        await Task.Run(() => Call(think, "End"));

        await sit(); Forget(); Pace(1200); _script.Enqueue(Keep); _script.Enqueue("记住啦。");
        await SayAs(mod, "坐着记一下，甲乙丙是大后天");
        await match("坐着等的时候：不站起来写", "sittalk.A sittalkhold.B sittalk.B", 20);

        // 自己起意的动作做到一半要开口
        await Again(); await Command(mod, "有事时 干完活"); await Soon(() => In("proud")); await Task.Delay(200);
        await Task.Run(() => Call(mod, "Say", "哼哼，干完啦，厉害吧。"));
        await match("叉着腰要开口：收掉，张嘴说", "proud (self|shy|serious|shining).A", 5);
        await Again(); await Command(mod, "有事时 他回来了"); await Soon(() => In("wavehi")); await Task.Delay(200);
        await Ui(() => Call(speech, "Say", "我刚才可厉害了。", "骄傲", null));
        await match("招着手要开口，那句自己带了动作：换成那个动作", "wavehi proud Default", 6);
        await Again(); await Ui(() => Call(speech, "Say", "看我的。", "骄傲", null)); await Soon(() => In("proud")); await Task.Delay(200); await Task.Run(() => Call(mod, "Say", "还没完呢。"));
        await match("说话带的动作没演完又来一句：照旧演完", "proud Default", 6);

        await Again(); await Ui(() => Call(speech, "TryAct", "泄气", true, true)); await Soon(() => In("switch_down")); await Task.Delay(200);
        await SayAs(mod, "怎么蔫了");
        await match("正泄着气他发来话：收掉，照样想着再说", "switch_down think.A", 6);
        await Again(); await Task.Run(() => Call(mod, "Say", "这一句说得长一点，好让她张着嘴。")); await Soon(() => _main.DisplayType is { Type: GraphInfo.GraphType.Say, Animat: GraphInfo.AnimatType.B_Loop });
        await Task.Delay(200);   // 张嘴的动画刚换上一毫秒就关气泡，VPet 会两段动画来回跳（旧版也这样）：等它换完
        bool cut = await Ui(() => (bool)Call(speech, "TryNative", 0.5, (Func<bool>)_main.DisplayIdel) || (bool)Call(speech, "TryAct", "骄傲", true, true));
        ok(!cut && _main.DisplayType.Type == GraphInfo.GraphType.Say, "嘴还张着：不插闲时小动作", Played());

        await Again(); await Ui(() => Call(Get(mod, "Focus"), "Run", "45"));
        await match("开始专心：说那句时给他加个油", "fighton Default", 6);
    }
}
