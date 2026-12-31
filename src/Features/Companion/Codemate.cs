#nullable enable
using System;
using LolisChat.Kernel.Settings;

namespace LolisChat.Features.Companion
{
    /// <summary>陪写代码的设置（settings.json 的「codemate」节）。</summary>
    [SettingsSection("codemate", "能力与安全", "陪写代码", Order = 2.3,
        Summary = "你写代码停下来时，她偶尔说一句话。")]
    public sealed class CodemateConfig
    {
        [Setting("陪写代码", Switch = true, Keywords = "编程 项目 编辑器 VS Code 陪伴",
            Hint = "只看你开着哪个程序，不读代码、不截图")]
        public bool Enabled { get; set; } = false;

        [Setting("编辑器", Level = SettingLevel.Tune, Keywords = "VS Code Cursor Rider 路径",
            Hint = @"填写 .exe 路径，不填时默认为 VS Code")]
        public string Editor { get; set; } = "";

        [Setting("可以提项目名", Level = SettingLevel.Tune,
            Hint = "关闭后，只提你写了多久代码")]
        public bool ShareProject { get; set; } = false;

        /// <summary>读进来以后的修正，要能反复调。</summary>
        public static void Normalize(CodemateConfig c) => c.Editor = (c.Editor ?? "").Trim();
    }

    /// <summary>前台是什么（场景归类由插件喂进来）。</summary>
    public enum CodingSight
    {
        /// <summary>读不到，或者他正对着她：不累计，也不算走开。</summary>
        Unknown,
        Coding,
        Elsewhere,
        /// <summary>打游戏、看视频：不是中途查东西，这一段到此为止。</summary>
        Play,
    }

    /// <summary>
    /// 他这一段写了多久代码（每分钟喂一次前台是什么）。相邻两次都在编辑器里才累计；写代码要不停切出去查东西，
    /// 所以离开编辑器不超过 <see cref="MaxBreakMinutes"/> 分钟不算断，去打游戏、看视频马上算断。线程安全。
    /// </summary>
    public sealed class CodingSpan
    {
        public const double MaxBreakMinutes = 5;
        /// <summary>两次采样隔得再久，一次最多算这么多（电脑睡过去、心跳停过）。</summary>
        private const double MaxStepMinutes = 1.5;

        private readonly object _sync = new object();
        private double _minutes;
        private DateTime _codeAt = DateTime.MinValue, _last = DateTime.MinValue;
        private bool _wasCoding;
        private string? _label;
        private DateTime _labelAt;
        private bool _labelUsed;

        /// <summary>这一段累计写了几分钟；已经断了是 0。</summary>
        public double Minutes(DateTime now) { lock (_sync) { Expire(now); return _minutes; } }

        /// <summary>这一段还没断。</summary>
        public bool Alive(DateTime now) { lock (_sync) { Expire(now); return _codeAt != DateTime.MinValue; } }

        /// <summary>这一段写的是哪个项目（他用「/项目」打开的）；没有、断过了是 null。</summary>
        public string? Label(DateTime now) { lock (_sync) { Expire(now); return _label; } }

        public void Sample(CodingSight sight, bool away, DateTime now)
        {
            lock (_sync)
            {
                Expire(now);
                if (sight == CodingSight.Play) Clear();
                if (now < _last && !Gone(_last, now)) return;   // 电脑忙的时候，先采的那份可能后到：不要它
                bool coding = sight == CodingSight.Coding && !away;
                if (coding)
                {
                    if (_wasCoding && now > _last) _minutes += Math.Min((now - _last).TotalMinutes, MaxStepMinutes);
                    _codeAt = now;
                    if (_label != null) _labelUsed = true;
                }
                _wasCoding = coding;
                _last = now;
            }
        }

        /// <summary>他打开了一个项目：接下来这一段写的就是它。打开以后迟迟没开始写，也不算。</summary>
        public void Opened(string label, DateTime now)
        {
            lock (_sync) { Expire(now); _label = label; _labelAt = now; _labelUsed = false; }
        }

        /// <summary>离开编辑器太久了（或者时钟往回跳了一大截）：这一段断了。</summary>
        private void Expire(DateTime now)
        {
            if (_codeAt != DateTime.MinValue && Gone(_codeAt, now)) Clear();
            else if (_label != null && !_labelUsed && Gone(_labelAt, now)) _label = null;
        }

        /// <summary>往回差一点点不算时钟跳了：各处拿的「现在」本来就有先有后，差几毫秒到几秒。</summary>
        private static bool Gone(DateTime from, DateTime now) => Math.Abs((now - from).TotalMinutes) > MaxBreakMinutes;

        private void Clear()
        {
            _minutes = 0;
            _codeAt = DateTime.MinValue;
            _wasCoding = false;
            if (_labelUsed) _label = null;
        }
    }

    /// <summary>他正在写代码，这一刻是什么情形（插件现取；不在写、开关关着时没有这个）。</summary>
    public sealed class CodingNow
    {
        /// <summary>这一段累计写了几分钟。</summary>
        public double Minutes { get; init; }
        /// <summary>眼前就是编辑器（不是正好切出去查东西）。</summary>
        public bool AtEditor { get; init; }
        /// <summary>键鼠停了几秒。</summary>
        public double IdleSeconds { get; init; }
        /// <summary>离上一句话（他说的、她说出口的）几分钟。</summary>
        public double SinceTalkMinutes { get; init; }
        public bool Fullscreen { get; init; }
        /// <summary>正在专心计时。</summary>
        public bool Focusing { get; init; }
        /// <summary>能告诉她的项目名；不让说、不知道是 null。</summary>
        public string? Project { get; init; }
        /// <summary>那一刻最后一次键鼠输入的记号：后来变了，就是他又动手了。</summary>
        public long InputMark { get; init; }
        /// <summary>那一刻上一句话是什么时候的记号：后来变了，就是刚有人说过话（同时排着两句时，第二句不说）。</summary>
        public long TalkMark { get; init; }
    }

    /// <summary>
    /// 陪写代码：他写代码时，她只在他停手的空当说一句。
    /// 第一道门（<see cref="WhyNot"/>）管想不想说，在搭话调度器里，换掉平常的搭话；第二道门在气泡要画的那一刻，他又动了手就不画。
    /// 说完不等他回、不算被晾着。
    /// </summary>
    public static class Codemate
    {
        /// <summary>记账、历史里用的标签。不用 proactive 开头：那是等他回的话。</summary>
        public const string TurnTag = "codemate";
        public const string StubHead = "［系统·陪写代码";
        /// <summary>留在历史里的短版：他接话时她接得上。</summary>
        public const string Stub = StubHead + "｜他在写代码，你在旁边说了一句，不用他回］";

        public const double MinMinutes = 15, IdleFrom = 20, IdleTo = 180, GapMinutes = 30;

        /// <summary>他在写代码，这会儿为什么不说；能说返回 null。原因写成固定的几句，日志不会一直刷。</summary>
        public static string? WhyNot(CodingNow n) =>
            !n.AtEditor ? "他在写代码，正好切出去了"
            : n.Minutes < MinMinutes ? $"他在写代码，还没写够 {MinMinutes:0} 分钟"
            : n.Focusing ? "他在写代码，开着专心计时"
            : n.Fullscreen ? "他在写代码，全屏着"
            : n.IdleSeconds < IdleFrom ? "他在写代码，手上没停"
            : n.IdleSeconds > IdleTo ? "他在写代码，停手太久，多半没在看"
            : n.SinceTalkMinutes < GapMinutes ? $"他在写代码，离上一句话还不到 {GapMinutes:0} 分钟"
            : null;
    }
}
