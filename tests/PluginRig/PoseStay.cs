using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using VPet_Simulator.Core;
using PetMain = VPet_Simulator.Core.Main;

/// <summary>
/// 姿势台架的「待」：低落时蹲下去，一直待着；他打字、发话、她自己开口、要做别的动作、被摸头、有事要做时怎么接。
/// 分两份跑：「待」是一直待着和他来说话，「起」是要做别的事、被打断。什么时候抬头、待多久在 CoreTest 里测。
/// </summary>
internal static partial class Program
{
    private static void StayClips()
    {
        Clip(Path.Combine(_root, "pet"), @"IDEL\squat\PoorCondition");
        foreach (string part in new[] { "A", "B_1", "B_2", "C" }) Clip(Pack, @"pet\vup\Common\squatstay\PoorCondition\" + part, part[0] == 'B' ? 6 : 4, 100);
        Clip(Pack, @"pet\vup\Common\squatstayhold\PoorCondition\B", 4, 100);
        Clip(Pack, @"pet\vup\Common\tugsleeve\PoorCondition");
        foreach (string part in "ABC".Select(c => c.ToString())) Clip(Pack, @"pet\vup\Common\listen\PoorCondition\" + part);
    }

    private static async Task Staying(object mod, Func<Task> stand, Func<string, Task> type, Func<string, string, double, Task> match, Action<bool, string, string> ok)
    {
        object speech = Get(mod, "Speech"), pose = Get(mod, "Pose");
        Set(Get(Get(Get(mod, "Settings"), "Body"), "Value"), "IdleActions", false);
        Set(Get(Get(mod, "ProactiveConfig"), "Drive"), "Mode", "off");
        void Forget() { var recent = speech.GetType().GetField("_recentActions", Any).GetValue(speech); recent.GetType().GetMethod("Clear").Invoke(recent, null); }
        bool In(string name, GraphInfo.AnimatType part = GraphInfo.AnimatType.B_Loop) => _main.DisplayType.Name == name && _main.DisplayType.Animat == part;
        bool Up() => pose.GetType().GetProperty("Staying").GetValue(pose) == null;
        Task<bool> Squat() => Ui(() => (bool)Call(speech, "TryAct", "蹲下", false, true));
        async Task Low() { _main.Core.Save.Mode = IGameSave.ModeType.PoorCondition; await Ui(() => _main.MsgBar.ForceClose()); await stand(); Forget(); }
        async Task<bool> Down() { await Low(); return await Squat() && await Soon(() => In("squatstay")); }
        const string Drawing = "squatstay.A squatstay.B";
        Heartbroken(mod, true);
        if (Part == "起") { await Rising(); return; }

        ok(await Down(), "她闲着时自己起意：蹲下去", Played());
        await Task.Delay(2500);
        ok(In("squatstay") && Regex.IsMatch(Played(), @"squatstay\.B\+$"), "…一直蹲着，不站起来", Played());
        ok(((string)await Ui(() => Call(Get(mod, "State"), "Line"))).Contains("你正蹲在地上"), "…实况里写着她正蹲着", (string)await Ui(() => Call(Get(mod, "State"), "Line")));
        ok(!await Ui(() => (bool)Call(speech, "TryNative", 0.5, (Func<bool>)_main.DisplayIdel)) && !await Ui(() => (bool)Call(speech, "TryAct", "委屈", false, true)), "…这时候不插别的闲时小动作", Played());
        await Task.Run(() => Call(mod, "Say", "（小声）才不理你……"));
        await match("她自己嘟囔一句：抬头说，说完低头接着蹲", Drawing + " squatstayhold.B squatstay.B", 15);
        await Task.Delay(1200); ok(!Up() && !Played().Contains(".C"), "…没有站起来", Played());
        await type("在"); await type("吗在吗");
        ok(await Soon(() => In("squatstayhold")), "他在打字：抬头看着", Played());
        await type("");
        ok(await Soon(() => In("squatstay")) && !Played().Contains("listen"), "没发出来：低头接着蹲，不去摆听他打字的姿势", Played());
        Forward(9 * 60);
        ok(await Soon(() => Played().EndsWith("squatstay.C Default")) && Up(), "过了八分钟还没人理：自己站起来", Played());

        await Down(); _onAsk = () => Thread.Sleep(1500); _script.Enqueue("……你还知道来找我。");
        await SayAs(mod, "怎么蹲在这儿");
        await match("他发了话：抬头等着、抬头答，说完才站起来，不跳去站着想", Drawing + " squatstayhold.B squatstay.C Default", 20);
        ok(!Played().Contains("think") && Opens("……你还知道来找我。") == 1, "…话照说，只说一次", Played());

        await Down(); _onAsk = () => Thread.Sleep(900); _script.Enqueue("[委屈]你才想起我。");
        await SayAs(mod, "我回来啦");
        await match("回复里带了别的动作：先站起来再做", Drawing + " squatstayhold.B squatstay.C pout Default", 20);
        ok(Opens("你才想起我。") == 1, "…话也说了", string.Join("｜", _opens.TakeLast(3)));

        await Down(); await Ui(() => Call(pose, "Rise", new object[] { null })); await Soon(() => In("squatstay", GraphInfo.AnimatType.C_End));
        _onAsk = () => Thread.Sleep(1500); _script.Enqueue("嗯。");
        await SayAs(mod, "等等");
        await match("正站起来时他发了话：站好了再想", Drawing + " squatstay.C think.A think.B think.C", 20);
        await Calm();

        async Task Calm() { Heartbroken(mod, false); _main.Core.Save.Mode = IGameSave.ModeType.Nomal; await stand(); }

        async Task Rising()
        {
            await Down(); await Ui(() => _main.DisplayTouchHead());
            ok(await Soon(() => Regex.IsMatch(Played(), "pout|tugsleeve")) && Up() && !Played().Contains(".C squat"), "蹲着时被摸头：马上抬头应他", Played());
            await Task.Delay(1500); ok(!Regex.IsMatch(Played(), "(pout|tugsleeve).*squat"), "…不抢回来", Played());

            await Down(); await Ui(() => Call(speech, "Say", "你看这个。", "委屈", null)); await Soon(() => In("squatstay", GraphInfo.AnimatType.C_End)); await Ui(() => _main.DisplayTouchHead());
            ok(await Soon(() => Opens("你看这个。") == 1), "站起来的路上被摸头：那句话照说，不丢", Played());
            await Task.Delay(900); await Soon(() => _main.DisplayType.Type == GraphInfo.GraphType.Default, 6);   // 刚起手就喊她站回去，会当成被顶掉、再播一次（ActStart）

            await Down(); await Command(mod, "有事时 他好久才回来");
            ok(await Soon(() => Played().EndsWith("squatstay.C Default")), "有事要做：先站起来", Played());
            ok((await Command(mod, "有事时 他好久才回来")).Contains("揪衣角"), "…站好了再做", Played());
            await Task.Delay(500);   // 刚起手就喊她站回去，会当成被顶掉、再播一次（ActStart）

            await Down(); await Ui(() => _main.Core.Save.Mode = IGameSave.ModeType.Nomal);
            ok(await Soon(() => Played().EndsWith("squatstay.C Default")), "样子不低落了：起来", Played());
            await stand(); Forget(); await Squat(); await Soon(() => Played().Contains("squat")); await Task.Delay(300);
            ok(Up() && !Played().Contains("squatstay"), "不低落时蹲下：蹲一下就起来，不待着", Played());

            await Low(); _script.Enqueue("[蹲下]不理你了。");
            await SayAs(mod, "今天没空");
            ok(await Soon(() => In("squatstay"), 15) && Opens("不理你了。") == 1, "说着话做的：说完就蹲下去", Played());
            Forward(130);
            ok(await Soon(() => Played().EndsWith("squatstay.C Default")), "…两分钟内就起来", Played());

            await Down(); await Ui(() => _main.DisplaySleep(true)); await Task.Delay(2500);
            ok(_main.State == PetMain.WorkingState.Sleep && Up() && _main.DisplayType.Type == GraphInfo.GraphType.Sleep, "蹲着时去睡了：睡下，不会又蹲起来", Played());
            await Ui(() => _main.State = PetMain.WorkingState.Nomal);
            await Calm();
        }
    }
}
