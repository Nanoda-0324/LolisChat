using System;
using System.Collections.Generic;
using LolisChat.Core;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel.Time;

namespace LolisChat.Features.Companion
{
    /// <summary>
    /// 开口欲：只活在代码里，不给模型看数字。
    /// 时间是主燃料（每分钟 +BasePerMinute），真实信号当倍率或一次性加减；每分钟按当前值摇一次骰子决定开不开口，
    /// 所以同样的状态有时二十分钟就说话、有时一小时都不吭声。
    ///   · 他说话 / 她说话 / 一起玩 → 清零（正在聊、正陪着就不需要主动）
    ///   · 她主动说了、他 IgnoreMinutes 内没回 → 清零，并在 ColdMinutes 内涨速 ×ColdRate（傲娇不追着说）
    ///   · 他回了她主动说的话 → 下一轮从 WarmStart 起步（被理会了，愿意多说）
    ///   · 模块用 Bump 加一次性的量（回来了、开活、干完活），用 AddRate 挂倍率（音乐、心情、深夜）
    /// 线程：定时器线程调 Step/ShouldFire，对话线程调 UserSpoke/SheSpoke，全部上锁。
    /// </summary>
    public sealed class SpeakDrive
    {
        private readonly object _sync = new object();
        private readonly List<Func<double>> _rates = new List<Func<double>>();
        private readonly Func<double> _rand;

        public double Value { get; private set; }
        public DateTime LastStep { get; private set; } = DateTime.MinValue;
        public DateTime ColdUntil { get; private set; } = DateTime.MinValue;
        /// <summary>她主动开口的时刻；他回话或判定被晾着后清掉。</summary>
        public DateTime AwaitingSince { get; private set; } = DateTime.MinValue;
        private bool _warm;

        public SpeakDrive(Func<double> rand = null)
        {
            var rng = new Random();
            _rand = rand ?? rng.NextDouble;
        }

        /// <summary>挂一个涨速倍率（只在启动阶段挂）。返回 1 = 不影响；抛异常当 1。</summary>
        public void AddRate(Func<double> rate) { lock (_sync) _rates.Add(rate); }

        public void Bump(double amount, DriveConfig cfg = null)
        {
            lock (_sync)
            {
                Value = Math.Max(0, Value + amount);
                if (cfg != null) Value = Math.Min(Value, cfg.Max);
            }
        }

        public void Restore(double value, DateTime coldUntil)
        {
            lock (_sync) { Value = Math.Max(0, value); ColdUntil = coldUntil; }
        }

        /// <summary>他说话了。返回 true = 这是在回她刚才主动说的那句。</summary>
        public bool UserSpoke(DateTime now, DriveConfig cfg)
        {
            lock (_sync)
            {
                bool answered = AwaitingSince != DateTime.MinValue && Later.Within(AwaitingSince, now, TimeSpan.FromMinutes(cfg.IgnoreMinutes));
                // 已经判过「没回」，但他回来后 LateAnswerMinutes 内开口了：也算回了那句（只是晚了）
                bool late = !answered && cfg.LateAnswerMinutes > 0 && _lateFrom != DateTime.MinValue && Later.Within(_lateFrom, now, TimeSpan.FromMinutes(cfg.LateAnswerMinutes));
                AwaitingSince = DateTime.MinValue;
                _lateFrom = DateTime.MinValue;
                LastAnswerLate = late;
                if (answered || late) { _warm = true; ColdUntil = DateTime.MinValue; }
                Value = 0;
                return answered || late;
            }
        }

        /// <summary>上一次 UserSpoke 返回 true 时，是不是晚回（已经判过没回之后才回）。</summary>
        public bool LastAnswerLate { get; private set; }
        private DateTime _lateFrom = DateTime.MinValue;

        /// <summary>他是不是多半没看见她主动说的那句（全屏、人不在）。没看见就不算他不理，不冷下来。</summary>
        public Func<bool> Unseen { get; set; }

        /// <summary>她主动说的话被晾着了（Step 里判定）。在锁外触发。</summary>
        public event Action Ignored;

        /// <summary>她开口了。proactive = 是她自己开的口；expectReply = 要不要等他回（睡着、安静时段传 false，不判被晾）。</summary>
        public void SheSpoke(DateTime now, bool proactive, DriveConfig cfg, bool expectReply = true)
        {
            lock (_sync)
            {
                Value = 0;
                // 暖意一直留到她下一次自己开口（他回了 → 她接着聊 → 聊完静下来，下一次起步高一点）
                if (proactive) { _warm = false; _lateFrom = DateTime.MinValue; AwaitingSince = expectReply ? now : DateTime.MinValue; }
            }
        }

        /// <summary>她自己嘀咕了一句：开口欲只留 keep 成，不等他回、不算被晾着、不动暖意。</summary>
        public void Muttered(double keep)
        {
            lock (_sync) Value = Math.Max(0, Value * Math.Clamp(keep, 0, 1));
        }

        /// <summary>他和她一起做了点什么、没说话：开口欲清零，重新攒。不算他回了话，不动暖意。</summary>
        public void Accompanied() => Muttered(0);

        /// <summary>开口欲从「关」拨回来：关着时说的那句不再等他回，不然第一拍就判成被晾着。</summary>
        public void Resume(DateTime now)
        {
            lock (_sync) { AwaitingSince = _lateFrom = DateTime.MinValue; LastStep = now; }
        }

        /// <summary>按经过的时间涨。返回本次涨速倍率（给日志看）。</summary>
        public double Step(DateTime now, DriveConfig cfg)
        {
            // 倍率在锁外算：有的要切到界面线程取数。拿着锁等界面线程，而界面线程正好在等这把锁（她开活、他发消息），两边就一起卡死
            double rate = Rates();
            bool ignored = false;
            try { lock (_sync) return StepLocked(now, cfg, rate, out ignored); }
            finally { if (ignored) try { Ignored?.Invoke(); } catch { } }
        }

        private double Rates()
        {
            Func<double>[] all;
            lock (_sync) all = _rates.ToArray();
            double rate = 1;
            foreach (var r in all)
            {
                double x = 1;
                try { x = r(); } catch { }
                if (double.IsNaN(x) || x < 0) x = 1;
                rate *= x;
            }
            return rate;
        }

        private double StepLocked(DateTime now, DriveConfig cfg, double rate, out bool ignored)
        {
            ignored = false;
            {
                if (LastStep == DateTime.MinValue) { LastStep = now; return 1; }
                double minutes = Math.Clamp((now - LastStep).TotalMinutes, 0, 10); // 睡眠/卡顿后别一口气跳太多
                LastStep = now;
                // 时钟往回拨过：记下的时刻停在以后，不傻等
                if (AwaitingSince - now > TimeSpan.FromMinutes(1)) AwaitingSince = DateTime.MinValue;
                if (ColdUntil - now > TimeSpan.FromMinutes(cfg.ColdMinutes)) ColdUntil = DateTime.MinValue;

                if (AwaitingSince != DateTime.MinValue && (now - AwaitingSince).TotalMinutes > cfg.IgnoreMinutes)
                {
                    _lateFrom = AwaitingSince;
                    AwaitingSince = DateTime.MinValue;
                    ignored = true;
                    bool unseen = false;
                    try { unseen = Unseen?.Invoke() == true; } catch { }
                    if (!unseen)
                    {
                        ColdUntil = now.AddMinutes(cfg.ColdMinutes);
                        Value = 0;
                        SpeakLog.Write($"开口欲：主动说的那句他没回，{cfg.ColdMinutes:0} 分钟内懒得再开口");
                    }
                }

                if (now < ColdUntil) rate *= cfg.ColdRate;
                double start = _warm ? cfg.WarmStart : 0;
                if (Value < start) Value = start;
                Value = Math.Min(cfg.Max, Value + cfg.BasePerMinute * rate * minutes);
                return rate;
            }
        }

        /// <summary>这一分钟开口的概率（纯函数，测试用）。</summary>
        public static double Probability(double value, DriveConfig cfg)
        {
            if (value <= cfg.Threshold) return 0;
            double x = (value - cfg.Threshold) / cfg.Scale;
            return Math.Min(cfg.MaxPerMinute, x * x * cfg.PerMinuteAtScale);
        }

        /// <summary>摇骰子。minutes = 距上次摇过了几分钟（检查周期 30 秒就传 0.5）。</summary>
        public bool Roll(double minutes, DriveConfig cfg)
        {
            double p;
            lock (_sync) p = Probability(Value, cfg);
            if (p <= 0) return false;
            double pInterval = 1 - Math.Pow(1 - p, Math.Max(0, minutes));
            return _rand() < pInterval;
        }
    }

    /// <summary>proactive.json 里的 drive 节。</summary>
    public sealed class DriveConfig
    {
        /// <summary>off = 不用；shadow = 只算、只写日志（"本来会开口"），开口仍走旧的静默线；on = 接管普通搭话。</summary>
        [Setting("开口欲", Options = "off=关（只用静默时长）|shadow=只记录（日志里写「本来会开口」）|on=接管（由开口欲决定什么时候说）", Level = SettingLevel.Tune, Hint = "你越久没理她，她越想说话")]
        public string Mode { get; set; } = "on";
        [Setting("开口欲每分钟增加多少", Level = SettingLevel.Lab, Min = 0, Max = 10, Keywords = "每分钟自然涨多少")]
        public double BasePerMinute { get; set; } = 1;
        /// <summary>低于这个值不会开口。</summary>
        [Setting("开口门槛（低于此值不开口）", Hint = "30 大约是安静半小时", Level = SettingLevel.Tune, Min = 0, Max = 150, Keywords = "门槛（低于它不开口）")]
        public double Threshold { get; set; } = 30;
        /// <summary>超出门槛 Scale 时，每分钟开口概率 = PerMinuteAtScale；按平方往上长。</summary>
        [Setting("超出门槛多少时，开口概率达到下一项的数值", Level = SettingLevel.Lab, Min = 1, Max = 300, Keywords = "超出门槛多少时，开口概率达到下面那个数")]
        public double Scale { get; set; } = 60;
        [Setting("超出上一项的数值时，每分钟开口的概率", Level = SettingLevel.Lab, Min = 0, Max = 1, Keywords = "到那个值时每分钟开口概率")]
        public double PerMinuteAtScale { get; set; } = 0.12;
        [Setting("每分钟开口概率上限", Level = SettingLevel.Lab, Min = 0, Max = 1)]
        public double MaxPerMinute { get; set; } = 0.25;
        [Setting("开口欲上限", Level = SettingLevel.Lab, Min = 1, Max = 500, Keywords = "开口欲最多涨到")]
        public double Max { get; set; } = 150;
        [Setting("主动搭话后，多久没回应算不理她", Unit = "分钟", Level = SettingLevel.Tune, Min = 1, Max = 240, Keywords = "主动说了多久没回算被晾着")]
        public double IgnoreMinutes { get; set; } = 20;
        /// <summary>判过「没回」后，他多少分钟内开口仍算回了她那句（晚回）。0 = 不算。</summary>
        [Setting("算作不理她后，多久内回复仍算回应", Unit = "分钟", Hint = "超过上一项的时间后再回复也算，0 表示不算", Level = SettingLevel.Tune, Min = 0, Max = 1440, Keywords = "判了没回，之后多久内回她仍算回了")]
        public double LateAnswerMinutes { get; set; } = 180;
        [Setting("没得到回应后，开口变少的时长", Unit = "分钟", Level = SettingLevel.Tune, Min = 0, Max = 240, Keywords = "被晾着之后懒多久")]
        public double ColdMinutes { get; set; } = 60;
        [Setting("没得到回应后，开口欲的增长速度", Level = SettingLevel.Lab, Min = 0, Max = 1, Unit = "倍", Keywords = "懒的时候开口欲涨速")]
        public double ColdRate { get; set; } = 0.4;
        [Setting("你回了她以后，下一轮从多少涨起", Level = SettingLevel.Lab, Min = 0, Max = 150, Hint = "你回了她，她会更想接着聊")]
        public double WarmStart { get; set; } = 15;

        // 一次性加减
        [Setting("你回到电脑前时，开口欲增加多少", Level = SettingLevel.Lab, Min = 0, Max = 150, Keywords = "你回到电脑前时加")]
        public double BumpReturn { get; set; } = 30;
        [Setting("她开始做事时，开口欲增加多少", Level = SettingLevel.Lab, Min = 0, Max = 150, Keywords = "她开一件活时加")]
        public double BumpActivityStart { get; set; } = 5;
        [Setting("她做完事时，开口欲增加多少", Level = SettingLevel.Lab, Min = 0, Max = 150, Keywords = "她干完活时加")]
        public double BumpActivityEnd { get; set; } = 15;
        /// <summary>他离开多久（无键鼠输入）再回来算"回来了"。</summary>
        [Setting("多久没动键盘鼠标，算你不在", Unit = "分钟", Hint = "用指令 /2 关闭屏幕，也算你不在", Level = SettingLevel.Tune, Min = 1, Max = 120, Keywords = "多久没动键鼠算你不在")]
        public double AwayMinutes { get; set; } = 10;

        // 倍率
        [Setting("你播放音乐时，开口欲的增长速度", Level = SettingLevel.Lab, Min = 0, Max = 5, Unit = "倍", Keywords = "你放歌时开口欲涨速")]
        public double MusicRate { get; set; } = 1.3;
        [Setting("VPet 心情好（80% 以上）时的增长速度", Level = SettingLevel.Lab, Min = 0, Max = 5, Unit = "倍", Keywords = "VPet 心情好（80% 以上）时涨速")]
        public double HighMoodRate { get; set; } = 1.2;
        [Setting("VPet 心情差（40% 以下）时的增长速度", Level = SettingLevel.Lab, Min = 0, Max = 5, Unit = "倍", Keywords = "VPet 心情差（40% 以下）时涨速")]
        public double LowMoodRate { get; set; } = 0.7;
        [Setting("深夜（22 点到 7 点）的增长速度", Level = SettingLevel.Lab, Min = 0, Max = 5, Unit = "倍", Keywords = "深夜（22 点到 7 点）涨速")]
        public double NightRate { get; set; } = 0.5;
        /// <summary>他不在电脑前（息屏或 AwayMinutes 没动键鼠）时开口欲涨速再乘这个。</summary>
        [Setting("你不在时，开口欲的增长速度", Hint = "1 表示不变慢", Level = SettingLevel.Tune, Min = 0, Max = 1, Unit = "倍", Keywords = "你不在时开口欲涨速")]
        public double AwayRate { get; set; } = 0.5;

        public bool Shadow => string.Equals(Mode, "shadow", StringComparison.OrdinalIgnoreCase);
        public bool On => string.Equals(Mode, "on", StringComparison.OrdinalIgnoreCase);
    }
}
