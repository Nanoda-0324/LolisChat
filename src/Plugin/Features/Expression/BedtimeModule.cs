#nullable enable
using System;
using System.Threading;
using System.Windows.Threading;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Kernel.Time;
using VPet_Simulator.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 躺下之前先揉揉眼睛或者打个哈欠：到点睡、点菜单里的「睡觉」、叫她去睡都算。做哪个看规矩「睡觉前」（<see cref="ActBook.Bed"/>），什么都不选就直接躺下。
    /// 挂在 VPet 让她睡下的那个方法前面（<see cref="VPetPatches.Bedtime"/>）：先当她睡了（不接活、不玩、摸她也不起身），动作做完才真的躺。
    /// 刚说着「先去睡了」揉过的，不再揉第二遍。打盹、被放下来接着睡的不管。
    /// </summary>
    internal sealed class BedtimeModule : ILolisModule
    {
        private static BedtimeModule? _now;

        private LolisChatPlugin _host = null!;
        private DispatcherTimer? _watch;
        private string? _told;
        private Func<bool>? _lie;
        private DateTime _toldAt;

        public string Name => "睡觉前";

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            if (!VPetPatches.Apply(VPetPatches.Bedtime)) throw new InvalidOperationException("补丁没挂上（见上一行），睡觉前那个动作先停用");
            _now = this;
            host.Bedtime = this;
        }

        /// <summary>她要说「先去睡了」：说着话就做，做完就躺，不再做一遍。直接躺下的是 null。UI 线程。</summary>
        /// <param name="lie">做完时问一声还躺不躺（这几秒里他说了话就先不睡），答应了就算躺下了。</param>
        public string? Told(Func<bool> lie)
        {
            (_lie, _toldAt) = (lie, _host.Now);
            return _told = Pick();
        }

        /// <summary>这会儿说的是「先去睡了」那句，带的就是 <see cref="Told"/> 挑的动作。</summary>
        public bool Telling(string mood) => _lie != null && _told == mood && Later.Within(_toldAt, _host.Now, TimeSpan.FromSeconds(40));

        /// <summary>那句带的动作做完了：还要睡就躺下。返回躺了没有。任意线程。</summary>
        public bool Down()
        {
            if (Interlocked.Exchange(ref _lie, null)?.Invoke() != true) return false;
            var main = _host.MW.Main;
            main.Dispatcher.BeginInvoke(() => { if (main.State == Main.WorkingState.Nomal) main.DisplaySleep(true); });
            return true;
        }

        /// <summary>选了几样就随机挑一样；一天就睡一两回，不用躲开上回那个。</summary>
        private string? Pick()
        {
            var body = _host.Settings.Body.Value;
            string? tag = !body.IdleActions ? null : new ActTurns().Next(ActBook.Get(ActBook.Idle, ActBook.Bed), new ActRules(body.Rules), _host.Speech.CanAct, Random.Shared.NextDouble);
            return tag == ActBook.Native ? null : tag;
        }

        /// <summary>Harmony 前缀：返回 false 就先不躺，动作做完再来叫一次。出了错照常让她躺。</summary>
        internal static bool Prefix(Main __instance, bool force)
        {
            try
            {
                return !force || _now is not { } me || __instance == null || __instance.State == Main.WorkingState.Sleep || !__instance.Dispatcher.Invoke(() => me.First(__instance));
            }
            catch (Exception ex) { Log.Write("睡觉前：动作没做成，直接躺下 " + ex.Message); return true; }
        }

        private bool First(Main main)
        {
            if (_told != null && _host.Speech.Acted(TimeSpan.FromSeconds(20)) == _told) return false;
            if (Pick() is not string tag || !_host.Speech.First(tag, () => { main.Dispatcher.BeginInvoke(() => Lie(main)); return true; }, bed: true)) return false;
            main.State = Main.WorkingState.Sleep;
            // 动作半路被别的动画顶掉了（被拎起来又放下的，VPet 自己会接着让她睡）：过一会儿还没躺，替它躺
            _watch?.Stop();
            _watch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
            _watch.Tick += (_, _) => { _watch?.Stop(); Lie(main); };
            _watch.Start();
            Log.Write($"睡觉前：先做了「{tag}」");
            return true;
        }

        /// <summary>躺下。这几秒里被叫起来了、已经躺着、正被拎着的，不动。UI 线程。</summary>
        private void Lie(Main main)
        {
            _watch?.Stop();
            if (main.State != Main.WorkingState.Sleep || main.DisplayType?.Type is GraphInfo.GraphType.Sleep or GraphInfo.GraphType.Raised_Dynamic or GraphInfo.GraphType.Raised_Static) return;
            main.DisplaySleep(true);
        }

        public void Dispose()
        {
            _now = null;
            _host.Bedtime = null;
            VPetPatches.Remove(VPetPatches.Bedtime);
            try { _host.MW.Dispatcher.Invoke(() => _watch?.Stop()); } catch { }
        }
    }
}
