using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using HarmonyLib;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;
using PetMain = VPet_Simulator.Core.Main;

/// <summary>
/// 姿势台架的「账」：写代码时的嘀咕从想到说到记账整条都是真的（真的开口仲裁、真的 Say、真的动画和气泡），
/// 起手播到一半被摸头、他动了手，历史、事件簿、开口欲都不许动；没被打断的那句照记。
/// 陪写代码台架（Codemate.cs）里 Say 是假的，动画中间的空档只有这里看得到。
/// </summary>
internal static partial class Program
{
    /// <summary>前台窗口、最后一次键鼠用假的。</summary>
    private static void HookEyes(Harmony h)
    {
        foreach (var (member, prefix) in new[] { ("Foreground", nameof(OnFront)), ("LastInput", nameof(OnInput)) })
            h.Patch(T("LolisChat.Plugin.Desktop").GetMethods(Any).First(m => m.Name == member), new HarmonyMethod(typeof(Program).GetMethod(prefix, Any)));
    }

    private static async Task Ledger(object mod, Func<Task> stand, Func<Func<bool>, double, Task<bool>> till, Action<bool, string, string> ok)
    {
        HookEyes(new Harmony("lolischat.rig.ledger"));
        object section = Get(Get(mod, "Settings"), "Codemate"), kernel = Get(mod, "Kernel"), drive = Get(mod, "SpeakDrive"), history = Get(mod, "History");
        Get(section, "Value").GetType().GetProperty("Enabled").SetValue(Get(section, "Value"), true);
        object Now() => Get(Get(kernel, "Clock"), "Now");
        int Journal() => ((System.Collections.IEnumerable)Call(Get(kernel, "Journal"), "Recent", 500, new[] { "talk.initiative", "talk.monologue" })).Cast<object>().Count();
        int Lines() => ((System.Collections.IEnumerable)Get(history, "Messages")).Cast<object>().Count();
        double Wish() => (double)Get(drive, "Value");
        bool Bubble() => _main.MsgBar is MessageBar { IsVisible: true };

        async Task Once(string what, string line, Action midway, bool recorded)
        {
            await Ui(() => _main.MsgBar.ForceClose());
            await stand();
            Forward(60);   // 两句话之间至少隔 45 秒
            _front = (4, "code", "虚构.cs"); _idle = 40;
            Call(drive, "Restore", 25.0, DateTime.MinValue);   // 不到开口的线：不然心跳会让她另外主动搭一句，账就混了
            var (lines, journal, wish) = (Lines(), Journal(), Wish());
            _script.Enqueue(line);
            var mid = Midway(midway);
            object coding = Call(Get(mod, "Codemate"), "Look", Now(), "code");
            Call(Get(mod, "Companion"), "OfferMonologue", Now(), 1.0, coding);
            bool began = await mid;
            bool popped = await till(Bubble, recorded ? 12 : 3);
            if (recorded) await till(() => Journal() > journal && Lines() - lines >= 2, 10);   // 事件簿在后台记，历史在界面线程记，先后不一定
            else await Task.Delay(11000);   // 没画成的要等它自己认了（12 秒）
            string got = $"起手 {began}，气泡 {popped}，历史 +{Lines() - lines}，事件簿 +{Journal() - journal}，开口欲 {wish:0} → {Wish():0}";
            ok(began && popped == recorded && (recorded ? Lines() - lines == 2 && Journal() - journal == 1 && Wish() < wish - 1 : Lines() == lines && Journal() == journal && Wish() > wish - 1), what, got);
        }
        await Once("写代码时嘀咕，没人打断：气泡出来，历史、事件簿记上，开口欲降下来", "这一行好长呀……", () => { }, recorded: true);
        await Once("嘀咕的起手播到一半被顶掉，气泡没来：历史、事件簿、开口欲都不动", "刚想说什么来着……", Shoved, recorded: false);
        await Once("起手播到一半他接着写了：气泡不开，一样不动", "键盘声好好听……", () => _input++, recorded: false);
    }
}
