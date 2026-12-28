using System;
using LolisChat.Core;
using LolisChat.Features.Companion;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;
using Mode = VPet_Simulator.Core.IGameSave.ModeType;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 样子跟着心气：在 VPet 算「现在是哪一档」（GameSave_VPet.CalMode）后面挂一个 Harmony 后缀，把结果换成按心气算的（规矩在 <see cref="MoodLook"/>）。
    /// 换档时的过渡动画、之后各种动作挑哪一套画，都是 VPet 自己照着这个结果做的。
    ///
    /// 不插手的时候：健康低（生病、状态差）、心气关着、「样子跟着心气」关着、不是桌面上这一只（联机来串门的）。
    /// 开关改了马上生效；补丁挂不上就照 VPet 原来的。
    ///
    /// 动作包里有「被哄好」、她又是被他哄着缓过来的：先拦着不换，等她闲站着，换样子的同时演这一段（规矩在 <see cref="CheerUp"/>，每秒看一次）。
    /// </summary>
    internal sealed class MoodLookModule : ILolisModule
    {
        private static LolisChatPlugin _host;
        private static readonly CheerUp _cheer = new CheerUp();

        public string Name => "样子跟着心气";

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            if (!VPetPatches.Apply(VPetPatches.MoodLook)) { _host = null; throw new InvalidOperationException("补丁没挂上（见上一行），她的样子还按 VPet 的心情来"); }
            host.Kernel?.Heartbeat.Every("被哄好", TimeSpan.FromSeconds(1), _ => { if (_cheer.Waiting) host.MW.Dispatcher.BeginInvoke(new Action(CheerWhenResting)); });
            host.Kernel?.Console.Register("低落", "低落 [试看 [分钟] | 来 | 好]：试看 = 只换成低落的样子（默认 2 分钟），什么数都不动；来 / 好 = 真的伤心 / 哄好，心气和 VPet 心情跟着变；不写 = 现在怎么样", args => Low(host, args));
            var c = host.ProactiveConfig.Morale;
            Log.Write(c.Enabled && c.LookByMorale
                ? $"样子跟着心气就绪：{c.LookHappyFrom:0} 以上开心；连着 {c.NeglectDays} 天没人理、或者一天被凶 {c.ScoldTimes} 次才低落，哄 {c.HealTimes} 下才好；别的时候平常"
                : "样子跟着心气：设置里关着，按 VPet 的心情来");
        }

        // Harmony 后缀：VPet 刚算完这一档。会在计时器线程上被调；任何异常都吞掉，留着 VPet 自己的结果
        internal static void Postfix(GameSave_VPet __instance, ref Mode __result)
        {
            try
            {
                var host = _host;
                if (host?.Morale == null || !ReferenceEquals(__instance, host.MW.Core?.Save)) return;
                var now = __instance.Mode;
                var look = __result == Mode.Ill ? null : Should(host, __instance);
                if (Hold(host, now, look)) { __result = now; return; }
                if (look == null) return;
                var next = ModeOf(look.Value);
                if (next != now) Log.Write($"样子：心气 {host.Morale.Value:0}，{now} → {next}（按心情算是 {__result}）");
                __result = next;
            }
            catch { /* 留着 VPet 自己的结果 */ }
        }

        /// <summary>按心气她该是哪一档；null = 这会儿不归心气管。</summary>
        private static Look? Should(LolisChatPlugin host, IGameSave save)
        {
            var c = host.ProactiveConfig.Morale;
            if (host.Morale == null || !c.Enabled || !c.LookByMorale || MoodLook.HealthDecides(save.Health, save.Likability)) return null;
            return MoodLook.Of(host.Morale.Value, Sad, c, LookOf(save.Mode));
        }

        /// <summary>她伤着心（或者正在试看低落的样子）。任意线程。</summary>
        public static bool Sad => _host is { } host && (host.Now < _tryUntil || host.ProactiveConfig.Morale.Enabled && host.Morale?.IsHurt == true);

        /// <summary>调试命令「低落 试看」：到这时为止样子当低落的。</summary>
        private static DateTime _tryUntil = DateTime.MinValue;

        private static string Low(LolisChatPlugin host, string[] args)
        {
            var c = host.ProactiveConfig.Morale;
            var m = host.Morale;
            if (m == null) return "心气没启动";
            string what = args.Length > 0 ? args[0] : "";
            if (what == "试看") _tryUntil = host.Now.AddMinutes(args.Length > 1 && double.TryParse(args[1], out double min) ? Math.Clamp(min, 0, 60) : 2);
            else if (what is "来" or "好") { _tryUntil = DateTime.MinValue; m.Force(what == "来", c); }
            var h = m.HurtState;
            return $"心气 {m.Value:0} · {m.Plain(c)}；低落的动作 {(LowArt.On ? "开" : "关")}；晾了 {h.Days} 天（{c.NeglectDays} 天低落，今天 {h.Minutes:0} 分钟），24 小时里凶了 {h.Scolds.Count} 次（{c.ScoldTimes} 次低落），心情{(host.FeelingPress is { On: true } ? "压着" : "没压")}"
                + (host.Now < _tryUntil ? $"；试看到 {_tryUntil:HH:mm:ss}" : "") + "。样子最多 15 秒换过来";
        }

        private static Look? LookOf(Mode mode) => mode switch { Mode.Happy => Look.Happy, Mode.Nomal => Look.Normal, Mode.PoorCondition => Look.Low, _ => null };
        private static Mode ModeOf(Look look) => look switch { Look.Happy => Mode.Happy, Look.Low => Mode.PoorCondition, _ => Mode.Nomal };

        // ---------------- 被哄好 ----------------

        /// <summary>先拦着不换吗。没装这一段、说话时也做动作关着：从来不拦。</summary>
        private static bool Hold(LolisChatPlugin host, Mode now, Look? next) =>
            _cheer.Hold(LookOf(now), host.Settings.Bubble.Value.Actions && Drawn(host) ? next : null, host.Morale.LastUserTalk, host.Now);

        private static bool Drawn(LolisChatPlugin host) => host.MW.Core.Graph?.FindGraph(CheerUp.Graph, GraphInfo.AnimatType.Single, Mode.Nomal) != null && LowArt.On && !LowArt.Switches.Off(CheerUp.Graph, low: true);

        /// <summary>她闲站着了没有；是就换样子、演这一段。界面线程。</summary>
        private static void CheerWhenResting()
        {
            var host = _host;
            if (host == null) return;
            try
            {
                var main = host.MW.Main;
                var save = host.MW.Core.Save;
                var look = Should(host, save);
                if (!Hold(host, save.Mode, look) || look == null) return;
                if (main.State != Main.WorkingState.Nomal || main.DisplayType?.Type != GraphInfo.GraphType.Default) return;
                _cheer.Played(host.Now);
                Log.Write($"样子：心气 {host.Morale.Value:0}，被哄好了，{save.Mode} → {ModeOf(look.Value)}");
                save.Mode = ModeOf(look.Value);
                host.Speech.Perform(CheerUp.Graph, main.DisplayToNomal);
            }
            catch (Exception ex) { Log.Write("样子：「被哄好」没演成 " + ex.Message); _cheer.Played(host.Now); }
        }

        public void Dispose()
        {
            _host = null;
            VPetPatches.Remove(VPetPatches.MoodLook);
        }
    }
}
