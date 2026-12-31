using System;
using System.IO;
using System.Text.Json;
using LolisChat.Core;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.Time;

namespace LolisChat.Features.Companion
{
    /// <summary>
    /// 夜间睡眠的设置（night_sleep.json；2.0 数据迁移后并进 settings.json 的 night 节，键名不变）。
    /// lines：睡前那句的候选（不写就用内置四句）。
    /// </summary>
    [SettingsSection("night", "陪伴", "作息", Order = 3)]
    public sealed class NightSleepConfig
    {
        [Setting("夜间睡眠", Hint = "到时间她会自己去睡，叫醒后过一会儿会再睡")]
        public bool Enabled { get; set; } = true;
        [Setting("睡觉：从", Format = SettingFormat.Time)]
        public string From { get; set; } = "23:00";
        [Setting("睡觉：到", Format = SettingFormat.Time)]
        public string To { get; set; } = "08:00";
        /// <summary>夜里最后一次互动之后静默多久自己睡（0~720）。</summary>
        [Setting("夜里被叫醒后，多久没有互动就再睡", Unit = "分钟", Level = SettingLevel.Tune, Min = 0, Max = 720, Keywords = "夜里被叫醒后多久没动静再睡")]
        public double IdleSleepMinutes { get; set; } = 15;
        [Setting("睡前说的话", Hint = "一行一句，随机挑", Rows = 4, Level = SettingLevel.Tune, Keywords = "睡前那句")]
        public string[] Lines { get; set; } =
        {
            "……我先躺了。你还要折腾就折腾，别太晚，喵。",
            "……撑不住了，先睡一会儿。有事叫我。",
            "灯我就不替你关了。……晚安。",
            "……这台机器的电还够，我的不够了。睡了。",
        };

        public static NightSleepConfig LoadOrCreate(string path) => ConfigFile.LoadOrCreate<NightSleepConfig>(path, Normalize);

        /// <summary>读进来以后的修正（越界的拉回来、空的补上）。从 settings.json 读也走这一步，所以要能反复调。</summary>
        public static void Normalize(NightSleepConfig c)
        {
            if (c.IdleSleepMinutes < 0 || c.IdleSleepMinutes > 720) c.IdleSleepMinutes = 15;
            if (c.Lines == null || c.Lines.Length == 0) c.Lines = new NightSleepConfig().Lines;
        }

        /// <summary>是否在夜间窗口里（跨零点也认；from==to 视为关闭；时间写错按默认）。</summary>
        public bool InWindow(DateTime now)
        {
            if (!Enabled) return false;
            TimeSpan from = Parse(From, new TimeSpan(23, 0, 0)), to = Parse(To, new TimeSpan(8, 0, 0)), t = now.TimeOfDay;
            if (from == to) return false;
            return from < to ? t >= from && t < to : t >= from || t < to;
        }

        private static TimeSpan Parse(string s, TimeSpan fallback)
        {
            var p = (s ?? "").Trim().Split(':');
            if (p.Length >= 1 && int.TryParse(p[0], out int h) && h is >= 0 and <= 23)
            {
                int m = 0;
                if (p.Length < 2 || (int.TryParse(p[1], out m) && m is >= 0 and <= 59)) return new TimeSpan(h, m, 0);
            }
            return fallback;
        }
    }

    public enum NightAction { None, Announce, Sleep, StopOwnActivity, Wake }

    public sealed class NightDecision
    {
        public NightAction Action;
        /// <summary>状态变化时的一句日志（同一状态只给一次）；null 表示不用记。</summary>
        public string Log;
    }

    /// <summary>
    /// 夜间强制睡眠的判断（每秒一拍）：
    ///   白天：不干预。
    ///   一到点（或夜里刚启动）：不管刚才聊没聊，先说一句（Announce），4 秒后躺下（Sleep）。
    ///   夜里：睡着 → 不动；她自己挑的活 → 停掉（StopOwnActivity）再睡；
    ///         他让干的活/出门 → 不打断，并算作他还在用我；
    ///         被叫醒（Sleep → 别的）→ 重新计时，静默满 idleSleepMinutes 再说一句、睡回去。
    /// "互动"= 他说话（NoteUserActivity）、派活、摸醒；她自己主动搭话不算，不然永远睡不下去。
    /// 线程：Tick 在定时器线程，NoteUserActivity 在对话线程，共用一把锁。
    /// </summary>
    public sealed class NightSleepLogic
    {
        public const int AnnounceToSleepSeconds = 7;
        private const int MinSleepGapSeconds = 3;

        private readonly object _sync = new object();
        private DateTime _lastActivity;
        private string _lastState;
        private bool _announced;
        private DateTime _pendingSleepAt = DateTime.MinValue;
        private DateTime _lastSleepCall = DateTime.MinValue;
        private int _lastLogged = -1;

        public NightSleepLogic(DateTime startedAt) { _lastActivity = startedAt; }

        /// <summary>上一拍是不是已经在夜里（归 LolisChat 管）。从白天进夜里的那一拍强制入睡；夜里刚启动也算刚进夜里。</summary>
        private bool _wasNight;

        /// <summary>
        /// 她现在这一觉是不是夜间睡眠按下去的（被叫醒就清掉）。天亮出窗口时只叫醒这种；
        /// 他摸她、她自己躺下的那种是 VPet 原样行为，不管。
        /// </summary>
        private bool _sleptByUs;

        /// <summary>睡前那句带的动作做完了：还等着躺下就现在躺，不用等满那几秒。这会儿不睡了（他又说了话、派了活）是 false。</summary>
        public bool LieDown(DateTime now)
        {
            lock (_sync)
            {
                if (_pendingSleepAt == DateTime.MinValue) return false;
                _pendingSleepAt = DateTime.MinValue;
                _lastSleepCall = now;
                _sleptByUs = true;
                return true;
            }
        }

        public void NoteUserActivity(DateTime at)
        {
            lock (_sync)
            {
                if (at > _lastActivity) _lastActivity = at;
                _announced = false;
                _pendingSleepAt = DateTime.MinValue;
            }
        }

        /// <param name="petState">VPet WorkingState 名：Nomal / Work / Sleep / Travel；null = 拿不到，这拍跳过。</param>
        /// <param name="inCharge">夜间睡眠此刻归不归 LolisChat 管（当前聊天接口是 LolisChat）。不归就当白天处理。</param>
        /// <param name="ownActivity">手上的活是她自己挑的（不是他让干的）：到点就停下去睡。</param>
        /// <param name="stayUp">今晚先不睡（陪他跨年）：到点不去睡，也不叫醒她；变回 false 以后照平常的夜里。</param>
        public NightDecision Tick(NightSleepConfig cfg, DateTime now, string petState, bool inCharge, bool ownActivity = false, bool stayUp = false)
        {
            lock (_sync)
            {
                Rewound(now);
                if (!inCharge || !cfg.InWindow(now))
                {
                    // 天亮（或夜间睡眠被关掉）：夜里是我们按她睡下的、她还躺着 → 叫起来。
                    // 拿不到状态就这拍先不收尾，下一拍再看，免得错过。
                    if (inCharge && _wasNight && _sleptByUs)
                    {
                        if (petState == null) return Say(-1, null);
                        _wasNight = false;
                        _sleptByUs = false;
                        _lastActivity = now;
                        _lastState = null;
                        _announced = false;
                        _pendingSleepAt = DateTime.MinValue;
                        if (petState == "Sleep")
                        {
                            _lastLogged = 7;
                            return new NightDecision { Action = NightAction.Wake, Log = "天亮了，夜里是我按她睡的，叫起来" };
                        }
                        return Say(0, "不在夜间窗口，不干预");
                    }
                    if (!inCharge) _sleptByUs = false;
                    // 不归 LolisChat 管但已经是夜里：切回来时别当成"刚到点"再强制一次
                    _wasNight = cfg.InWindow(now);
                    _lastActivity = now;
                    _lastState = null;
                    _announced = false;
                    _pendingSleepAt = DateTime.MinValue;
                    return Say(0, inCharge ? "不在夜间窗口，不干预" : "当前聊天接口不是 LolisChat，夜间睡眠不管");
                }
                if (petState == null) return Say(-1, null);
                if (stayUp) return StayUp(now, petState, ownActivity);

                // 刚到点（或夜里刚启动）：不管刚才聊没聊，直接去睡
                if (!_wasNight)
                {
                    _wasNight = true;
                    _lastActivity = DateTime.MinValue;
                    _announced = false;
                    _pendingSleepAt = DateTime.MinValue;
                    _lastLogged = -1;
                }

                if (_lastState == "Sleep" && petState != "Sleep")
                {
                    _sleptByUs = false;
                    _lastActivity = now;
                    _announced = false;
                    _pendingSleepAt = DateTime.MinValue;
                    _lastLogged = -1;
                    _lastState = petState;
                    return new NightDecision { Log = $"被叫醒，重新计时（静默 {cfg.IdleSleepMinutes} 分钟后自己睡回去）" };
                }
                _lastState = petState;

                switch (petState)
                {
                    case "Sleep":
                        _announced = false;
                        _pendingSleepAt = DateTime.MinValue;
                        return Say(1, "桌宠已入睡");
                    // 干活/出门算他还在用我；睡前那句作废（旧版不清，干完活会一声不吭直接睡）
                    case "Work":
                        // 她自己挑的活：到点停下来去睡（停了之后下一拍是闲着，静默早就够了，马上说睡前那句）
                        if (ownActivity)
                        {
                            if (Later.Within(_lastSleepCall, now, TimeSpan.FromSeconds(MinSleepGapSeconds))) return Say(-1, null);
                            _lastSleepCall = now;
                            var stop = Say(6, "她自己挑的活，到点了，停下去睡");
                            stop.Action = NightAction.StopOwnActivity;
                            return stop;
                        }
                        _lastActivity = now;
                        _announced = false;
                        _pendingSleepAt = DateTime.MinValue;
                        return Say(2, "他让干的活进行中，不打断（干完静默一阵再睡）");
                    case "Travel":
                        _lastActivity = now;
                        _announced = false;
                        _pendingSleepAt = DateTime.MinValue;
                        return Say(4, "出门了，跳过");
                }

                if (_pendingSleepAt != DateTime.MinValue)
                {
                    if (now < _pendingSleepAt) return Say(-1, null);
                    _pendingSleepAt = DateTime.MinValue;
                }

                double idle = (now - _lastActivity).TotalMinutes;
                if (idle < cfg.IdleSleepMinutes)
                    return Say(5, $"最近还说过话，先醒着（静默 {Math.Round(idle, 1)} / {cfg.IdleSleepMinutes} 分钟）");

                if (Later.Within(_lastSleepCall, now, TimeSpan.FromSeconds(MinSleepGapSeconds))) return Say(-1, null);
                _lastSleepCall = now;

                if (!_announced)
                {
                    _announced = true;
                    _pendingSleepAt = now.AddSeconds(AnnounceToSleepSeconds);
                    return new NightDecision { Action = NightAction.Announce, Log = _lastActivity == DateTime.MinValue ? "到点了，说一句再睡" : $"静默 {Math.Round(idle, 1)} 分钟，说一句再睡" };
                }
                var d = Say(3, "入睡");
                d.Action = NightAction.Sleep;
                _sleptByUs = true;
                return d;
            }
        }

        /// <summary>时钟往回拨过：记下的时刻都跑到以后去了，拉回来，不然要等到那时她才肯睡。</summary>
        private void Rewound(DateTime now)
        {
            if (_lastActivity > now) _lastActivity = now;
            if (_lastSleepCall > now) _lastSleepCall = DateTime.MinValue;
            if (_pendingSleepAt > now.AddSeconds(AnnounceToSleepSeconds)) _pendingSleepAt = now;
        }

        /// <summary>
        /// 夜里、但今晚说好先不睡。照样算进了夜里：结束那一拍不当成「刚到点」，静默从他最后一次动静数起。
        /// 她自己挑的活停下来（不然他要倒数时她在干活）；这期间睡下的算夜间睡眠，天亮照样叫。
        /// </summary>
        private NightDecision StayUp(DateTime now, string petState, bool ownActivity)
        {
            if (!_wasNight)
            {
                _wasNight = true;
                _lastActivity = now;
                _lastState = petState;   // 到点前他就让她睡了的，不是这会儿睡下的
            }
            _announced = false;
            _pendingSleepAt = DateTime.MinValue;
            if (petState != _lastState) _sleptByUs = petState == "Sleep";
            _lastState = petState;
            if (petState == "Work" && ownActivity && (now - _lastSleepCall).TotalSeconds >= MinSleepGapSeconds)
            {
                _lastSleepCall = now;
                return new NightDecision { Action = NightAction.StopOwnActivity, Log = "今晚陪他跨年，她自己挑的活先停下" };
            }
            return petState == "Sleep" ? Say(8, "今晚陪他跨年，她已经睡下了，不叫醒") : Say(9, "今晚陪他跨年，先不睡");
        }

        private NightDecision Say(int code, string log)
        {
            if (code < 0 || code == _lastLogged) return new NightDecision();
            _lastLogged = code;
            return new NightDecision { Log = log };
        }
    }
}
