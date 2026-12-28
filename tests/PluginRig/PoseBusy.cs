using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using VPet_Simulator.Core;
using PetMain = VPet_Simulator.Core.Main;

/// <summary>
/// 姿势台架的「忙」「应」：她干着活时说话带动作，停下手做完接着干；动作比话短，做完接着张嘴说；
/// 他一说话她先当场反应一下再去想。哪种话做什么在 CoreTest 里测。
/// </summary>
internal static partial class Program
{
    private static void BusyClips()
    {
        foreach (string act in new[] { "wavehi", "peek", "proud", "salute" }) Clip(Pack, $@"pet\vup\Common\{act}\Nomal", 8, 100);
        foreach (string act in new[] { "search", "note" }) Clip(Pack, $@"pet\vup\IDEL\{act}\Nomal", 8, 100);
        Clip(Pack, @"pet\vup\Common\drawcircle\Nomal");
    }

    /// <summary>让她去干一件虚构的活，等她坐下来干上。</summary>
    private static async Task AtWork()
    {
        await Ui(() => _main.MsgBar.ForceClose());
        await Ui(() => { _main.NowWork = new GraphHelper.Work { Type = GraphHelper.Work.WorkType.Study, Name = "虚构活", Graph = "study", Time = 60 }; _main.State = PetMain.WorkingState.Work; _main.DisplayToNomal(); });
        await Soon(() => _main.DisplayType is { Type: GraphInfo.GraphType.Work, Animat: GraphInfo.AnimatType.B_Loop });
        lock (_played) _played.Clear();
    }

    private static void ForgetActs(object mod)
    {
        object speech = Get(mod, "Speech"), recent = speech.GetType().GetField("_recentActions", Any).GetValue(speech);
        recent.GetType().GetMethod("Clear").Invoke(recent, null);
    }

    private static async Task Busy(object mod, Func<Task> stand, Func<string, string, double, Task> match, Action<bool, string, string> ok)
    {
        object speech = Get(mod, "Speech"), body = Get(Get(Get(mod, "Settings"), "Body"), "Value");
        Set(body, "IdleActions", false);
        Task Tell(string text, string mood) => Task.Run(() => Call(speech, "Say", text, mood, null));
        bool Working() => _main.State == PetMain.WorkingState.Work && _main.DisplayType.Type == GraphInfo.GraphType.Work;
        const string Long = "这一句说得很长很长，长到动作早就做完了，她的字还在一个一个往外冒，所以要接着张嘴把它说完才行，不能干站在那儿，一直到最后一个字都冒出来为止。";

        await AtWork(); await Tell("哼，我可厉害了。", "骄傲");
        await match("干着活说话带动作：停下手做，做完接着干", @"(study\.B\+? )*proud study.A study.B", 10);
        ok(await Ui(Working), "…还算在干活，没收工", await Ui(() => $"{_main.State} {_main.DisplayType}"));
        await AtWork(); ForgetActs(mod); await Tell(Long, "骄傲");
        await Soon(() => Played().Contains("proud study.A study.B"), 10); await Task.Delay(2500);
        ok(!Regex.IsMatch(Played(), "(self|shy|serious|shining)"), "干着活说得再长：做完动作就回去干，不站起来张嘴", Played());
        await AtWork(); await Tell("就这么一句，没带动作。", "自若"); await Task.Delay(1800);
        ok(Played().Split(' ', StringSplitOptions.RemoveEmptyEntries).All(p => p.StartsWith("study")), "干着活说话没带动作：手里不停", Played());
        await AtWork(); ForgetActs(mod); await Ui(() => Call(speech, "TryAct", "招手", true, true)); await Soon(() => _main.DisplayType.Name == "wavehi"); await Task.Delay(200);
        await Tell("看我的。", "骄傲");
        await match("正歇手招着，那句自己带了动作：换成那个，做完接着干", @"(study\.B\+? )*wavehi proud study.A", 10);

        // 他放着音乐：VPet 让她一直跟着跳，也别挡住我们的动作
        void Dance() => _main.Display("music", GraphInfo.AnimatType.B_Loop, _main.DisplayBLoopingForce);
        await AtWork(); ForgetActs(mod); await Ui(Dance); await Tell("我自己说说。", "骄傲"); await Task.Delay(1500);
        ok(!Played().Contains("proud"), "跟着音乐跳着，她自己起头说一句：接着跳，不停下来", Played());
        await stand(); _script.Enqueue("嗯。"); await SayAs(mod, "今天星期几来着");   // 他刚说过话：下面那几句当是答他的
        await Soon(() => _main.DisplayType.Type == GraphInfo.GraphType.Default, 12);
        await AtWork(); ForgetActs(mod); await Ui(Dance); await Tell("看我的。", "骄傲");
        await match("干着活跟着音乐跳：照样停下来做动作，做完接着干", "(study.B )*(music.B )*proud study.A", 10);
        // 刚坐回去的那一下（起手段）就叫她站起来，两段动画会撞在一起：等她坐稳
        await Soon(() => _main.DisplayType is { Type: GraphInfo.GraphType.Work, Animat: GraphInfo.AnimatType.B_Loop });
        await stand(); ForgetActs(mod); await Ui(Dance); await Tell("短短一句。", "骄傲");
        await match("闲着跟着音乐跳：照样做动作", "(music.B )*proud Default", 10);
        await stand(); ForgetActs(mod); await Ui(() => _main.Display("walk", GraphInfo.AnimatType.B_Loop, _main.DisplayBLoopingForce)); await Tell("短短一句。", "骄傲");
        await match("走着路说话带动作：站住做", "(walk.B )*proud Default", 10);

        // VPet 自己要做闲时动作：先挑我们的
        Set(body, "IdleActions", true);
        string log = System.IO.Path.Combine(_root, "data", "logs", "log.txt");
        int Swapped() => Regex.Matches(ReadShared(log), "VPet 要做闲时动作，换成我们的").Count;
        async Task Idle() { Forward(4 * 60); await Task.Delay(1300); int was = Swapped(); await Task.Run(() => _main.DisplayIdel()); await Soon(() => Swapped() > was, 2); }
        await AtWork(); ForgetActs(mod); await Idle();
        bool shown = await Soon(() => Played().Split(' ').Any(p => p.Length > 0 && !p.StartsWith("study")), 2);   // 记下来了，画面晚一点点才换上
        ok(Swapped() == 1 && shown, "干活时 VPet 要她动一动：换成我们的", Played());
        await Soon(Working, 8); await Task.Run(() => _main.DisplayIdel()); await Task.Delay(300);
        ok(Swapped() == 1, "…刚做过一个：这回照 VPet 自己的来", Swapped() + " 次；" + Played());
        await stand(); for (int i = 0; i < 6 && Swapped() < 2; i++) { ForgetActs(mod); await Soon(() => _main.DisplayType.Type == GraphInfo.GraphType.Default, 8); await Idle(); }
        ok(Swapped() >= 2, "闲着时也先挑我们的", Swapped() + " 次；" + Played());
        Set(body, "IdleActions", false); int had = Swapped();
        await Soon(() => _main.DisplayType.Type == GraphInfo.GraphType.Default, 8); await Idle();
        ok(Swapped() == had, "关掉「自己做小动作」：都照 VPet 的来", Swapped() + " 次");

        await Task.Delay(500);   // 刚播到「接着干」就让她站好的话，VPet 会把那段干活接着往下放，和下一句撞在一起
        await stand(); ForgetActs(mod); await Tell(Long, "骄傲");
        await match("闲着时话比动作长：做完接着张嘴说，字冒完收嘴", "proud shining.A shining.B shining.C Default", 25);
        await stand(); ForgetActs(mod); await Tell("短短一句。", "骄傲");
        await match("话短：做完站好，不再张嘴", "proud Default", 8);
        await Task.Delay(800); ok(!Regex.IsMatch(Played(), "(self|shy|serious|shining)"), "…站好以后也没有", Played());
        await stand(); ForgetActs(mod); await Tell(Long, "骄傲"); await Soon(() => _main.DisplayType.Type == GraphInfo.GraphType.Say); await Ui(() => _main.MsgBar.ForceClose());
        ok(await Soon(() => _main.DisplayType.Type == GraphInfo.GraphType.Default, 6), "接着说到一半他把气泡关了：收嘴站好", Played());
    }

    private static async Task Answering(object mod, Func<Task> stand, Func<Task> sit, Func<string, string, double, Task> match, Action<bool, string, string> ok)
    {
        object body = Get(Get(Get(mod, "Settings"), "Body"), "Value"), cues = Get(mod, "Think");
        Set(body, "IdleActions", false);
        void Pace(int ms) => _onAsk = () => System.Threading.Thread.Sleep(ms);
        async Task Again() { await Ui(() => _main.MsgBar.ForceClose()); await Soon(() => _main.DisplayType.Type == GraphInfo.GraphType.Default); await Task.Delay(300); await stand(); ForgetActs(mod); }

        await Again(); Pace(2600); _script.Enqueue("来啦。");
        await SayAs(mod, "早上好");
        await match("跟她打招呼：先招手，做完再去想，想好了说", "wavehi think.A think.B think.C (self|shy|serious|shining).A", 20);
        await Again(); Pace(300); _script.Enqueue("来啦。");
        await SayAs(mod, "早上好");
        await match("招着手回复就到了：换成说话", "wavehi (self|shy|serious|shining).A", 20);
        await Again(); Pace(1200); _script.Enqueue("[招手]早呀，今天起得挺早。");
        await SayAs(mod, "早上好");
        await match("回复又标了 [招手]：刚招过，不招第二遍", "wavehi think.A think.B think.C shining.A", 20);
        await Again(); Pace(1500); _script.Enqueue("好呀。");
        await SayAs(mod, "今天天气真好");
        await match("平常的一句：直接去想", "think.A think.B think.C", 20);

        const string Keep = "remember {\"content\":\"他说虚构的甲乙丙是明天\",\"summary\":\"虚构的事\",\"topic\":\"虚构\"}";
        await Again(); _onAsk = () => { _onAsk = () => System.Threading.Thread.Sleep(2500); System.Threading.Thread.Sleep(150); }; _script.Enqueue(Keep); _script.Enqueue("记住啦。");
        await SayAs(mod, "记一下，甲乙丙是明天");
        await match("交代她记事：先敬礼，接着写笔记，写完再想", "salute note think.A think.B think.C", 20);

        await AtWork(); ForgetActs(mod); Pace(2500); _script.Enqueue("来啦。");
        await SayAs(mod, "早上好");
        await match("她干着活时打招呼：停下手招一招，接着干", @"(study\.B\+? )*wavehi study.A study.B", 10);
        await Ui(() => _main.NowWork = null);

        Set(body, "Answer", false); await Again(); Pace(1200); _script.Enqueue("来啦。");
        await SayAs(mod, "早上好");
        await match("关掉「你一说话她先有反应」：直接去想", "think.A think.B think.C", 20);
        Set(body, "Answer", true);
    }
}
