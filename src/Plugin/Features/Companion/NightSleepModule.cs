using System;
using System.Threading;
using LolisChat.Core;
using LolisChat.Features.Companion;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 夜间强制睡眠（23:00–08:00 默认）：一到点（或夜里刚启动）就说一句、躺下；她自己挑的活先停掉；
    /// 只有他让干的活会让她站着，干完或被叫醒后静默 idleSleepMinutes 再睡回去。规则在 Features/Companion/NightSleepLogic。
    /// 每秒（心跳）看一眼；睡前那句交给开口仲裁（紧急：不等间隔、安静时段照说）。
    /// 订阅：UserSpoke 和他发起的那轮结束 → 算互动（她主动搭话不算）。只在没有别的聊天 mod 管着她时管。配置：night_sleep.json。
    /// </summary>
    internal sealed class NightSleepModule : ILolisModule
    {
        private LolisChatPlugin _host;
        private NightSleepConfig _cfg => _host.Settings.Night.Value;
        private NightSleepLogic _logic;
        private KernelHost _k;
        private readonly Random _rand = new Random();

        public string Name => "夜间睡眠";

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，夜间睡眠不启动");
            host.Settings.Night.Changed += (old, now) =>
            {
                // 关掉时不在这里直接叫醒：下一拍交给规则判断，只叫醒夜间睡眠自己按下去的那一觉（他手动让她睡的不动）
                Log.Write($"夜间睡眠：配置已更新，{now.From}–{now.To}，静默 {now.IdleSleepMinutes} 分钟，enabled={now.Enabled}");
            };

            _logic = new NightSleepLogic(_k.Clock.Now);
            host.Events.UserSpoke += _ => _logic.NoteUserActivity(_k.Clock.Now);
            host.Events.TurnCompleted += t => { if (t.IsUser) _logic.NoteUserActivity(t.At); };

            _k.Console.Register("叫醒", "叫醒：她睡着就叫起来，和 VPet 菜单里再点一次「睡觉」一样；夜里没活干的话，静默一阵会自己睡回去", _ =>
                host.MW.Dispatcher.Invoke(() => PetActions.Wake(host.MW.Main)) switch
                {
                    PetActions.WakeResult.Woke => "叫醒了",
                    PetActions.WakeResult.Ill => "她在生病，VPet 不让叫醒",
                    _ => "她没在睡",
                });

            _k.Heartbeat.Every("夜间睡眠", TimeSpan.FromSeconds(1), _ => Tick());
            Log.Write($"夜间睡眠就绪：{_cfg.From}–{_cfg.To}，到点就睡、被叫醒后静默 {_cfg.IdleSleepMinutes} 分钟睡回去，enabled={_cfg.Enabled}");
        }

        private void Tick()
        {
            try
            {
                var mw = _host.MW;
                string state = null;
                bool inCharge = false;
                try { state = _k.World.Current.Trip?.Unfinished == true ? "Travel" : mw.Main.State.ToString(); inCharge = _k.World.Current.InCharge; } catch { }

                bool own = false;
                try { own = _host.OwnActivityRunning?.Invoke() == true; } catch { }
                var d = _logic.Tick(_cfg, _k.Clock.Now, state, inCharge, own, _host.StaysUp(_k.Clock.Now));
                if (d.Log != null) Log.Write("夜间睡眠：" + d.Log);

                if (d.Action == NightAction.StopOwnActivity)
                    mw.Dispatcher.Invoke(() => { try { _host.StopActivity?.Invoke(); } catch (Exception ex) { Log.Write("夜间睡眠：停活失败 " + ex.Message); } });
                else if (d.Action == NightAction.Announce)
                {
                    string line = _cfg.Lines[_rand.Next(_cfg.Lines.Length)];
                    // 边说边犯困（做哪个看规矩「睡觉前」）；做完就躺下；没动作的等几秒（NightSleepLogic.AnnounceToSleepSeconds）
                    string sleepy = mw.Dispatcher.Invoke(() => _host.Bedtime?.Told(() => _logic.LieDown(_k.Clock.Now)));
                    _k.Voice.Offer(new LolisChat.Kernel.Voice.Utterance("睡前那句", _ => System.Threading.Tasks.Task.FromResult<LolisChat.Kernel.Voice.SpokenLine>(new LolisChat.Kernel.Voice.SpokenLine(line) { Mood = sleepy, Again = true, Tag = "night" }))
                    {
                        Key = "night:announce",
                        Priority = LolisChat.Kernel.Voice.VoicePriority.Urgent,
                        NeedsPresence = false,
                        AllowInQuiet = true,
                        Expires = _k.Clock.Now.AddSeconds(30),   // 过几秒她就躺下了，那以后再说就怪了
                        StillValid = () => _k.World.Current.Activity != LolisChat.Kernel.World.PetActivity.Sleeping,
                    });
                }
                else if (d.Action == NightAction.Wake)
                    WakeIfSleeping("天亮了，叫起来", "天亮了，但她在生病，VPet 不让叫醒，先躺着");
                else if (d.Action == NightAction.Sleep)
                    mw.Dispatcher.Invoke(() =>
                    {
                        string cur = mw.Main.State.ToString();
                        if (cur != "Sleep" && cur != "Work" && cur != "Travel" && VPetTravel.Now(mw)?.Unfinished != true) mw.Main.DisplaySleep(true);   // 旅行时睡下，旅行就停在半路了
                    });
            }
            catch (Exception ex) { Log.Write("夜间睡眠异常：" + ex.Message); }
        }

        /// <summary>夜间睡眠被关掉、或天亮出窗口时她还躺着（而且是夜间睡眠按她睡的）：叫起来（生病时 VPet 不让，就不动）。</summary>
        private void WakeIfSleeping(string done, string ill)
        {
            try
            {
                var r = _host.MW.Dispatcher.Invoke(() => PetActions.Wake(_host.MW.Main));
                if (r != PetActions.WakeResult.NotAsleep) Log.Write("夜间睡眠：" + (r == PetActions.WakeResult.Ill ? ill : done));
            }
            catch (Exception ex) { Log.Write("夜间睡眠：叫醒失败 " + ex.Message); }
        }

        public void Dispose() { }
    }
}
