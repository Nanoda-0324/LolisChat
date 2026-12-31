#nullable enable
using System;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Features.Senses;
using LolisChat.Kernel.Voice;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 陪写代码（默认关，设置是「codemate」节）：看他是不是在写代码、写了多久，和「这会儿别出声」的两道门（规矩在 <see cref="Codemate"/>、<see cref="CodingSpan"/>）。
    ///   · 场景感知每分钟采一次前台，喂给 <see cref="CodingSpan"/>；陪伴每一拍来问 <see cref="Now"/>，要不要说由搭话调度器定；
    ///   · 写代码时说的每一句（陪写、自言自语、掉档嘀咕）都用 <see cref="Line"/> 包一层：气泡要画的那一下他又动了手，就不画；真画出来了才记账。
    /// 「/项目」的打开顺序在 ProjectOpening，这里只记着他这一段写的是哪个项目。
    /// </summary>
    internal sealed class CodemateModule : ILolisModule
    {
        private readonly CodingSpan _span = new CodingSpan();
        private LolisChatPlugin _host = null!;
        private KernelHost _k = null!;
        private long _lastTalk;   // 上一句话（他说的、她说出口的）是什么时候

        public string Name => "陪写代码";

        private CodemateConfig Cfg => _host.Settings.Codemate.Value;
        internal bool On => Cfg.Enabled;

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，陪写代码不启动");
            Talked();   // 刚启动算作刚说过
            if (host.Scenes != null) host.Scenes.Sampled += (kind, away) => _span.Sample(Sight(kind), away, _k.Clock.Now);
            host.Events.UserSpoke += _ => Talked();
            host.Events.TurnCompleted += t => { if (!t.Failed && t.Tag != SelfCareModule.TurnTag && !Speech.IsSilent(t.Reply)) Talked(); };
            _k.Voice.Spoke += (_, line) => { if (line.Receipt == null) Talked(); };   // 带回执的，画出来了自己会记
            host.Codemate = this;
            _k.Console.Register("陪写", "陪写 [说]：在不在写代码、写了多久、这会儿为什么不说；「说」马上让她说一句（花一次主动开口；几秒后才冒气泡，这期间别动键鼠）", args =>
            {
                if (args.Length > 0 && args[0] == "说")
                {
                    if (!On) return "陪写代码没打开";
                    host.Companion?.OfferCoding(Look(_k.Clock.Now, SceneModule.Look()), _k.Clock.Now);
                    return "交给开口仲裁了，别动键鼠，几秒后看气泡";
                }
                var now = _k.Clock.Now;
                var c = Now(now);
                return $"陪写代码{(On ? "开着" : "关着")}，这一段写了 {_span.Minutes(now):0} 分钟，项目 {_span.Label(now) ?? "-"}；"
                    + (c == null ? "现在不算在写代码" : Codemate.WhyNot(c) ?? "这会儿可以说");
            });
            Log.Write($"陪写代码：{(On ? "开着" : "关着")}");
        }

        /// <summary>刚说过话（他说的、她说出口的都算）。</summary>
        internal void Talked() => System.Threading.Interlocked.Exchange(ref _lastTalk, _k.Clock.Now.Ticks);
        internal bool JustTalked(TimeSpan gap) => Kernel.Time.Later.Within(
            new DateTime(System.Threading.Interlocked.Read(ref _lastTalk)), _k.Clock.Now, gap);

        private static CodingSight Sight(string? kind) => kind switch
        {
            null => CodingSight.Unknown,
            Scene.Code => CodingSight.Coding,
            Scene.Game or Scene.Video => CodingSight.Play,
            _ => CodingSight.Elsewhere,
        };

        /// <summary>他打开了一个项目：接下来这一段写的就是它。</summary>
        internal void Opened(string project) => _span.Opened(project, _k.Clock.Now);

        /// <summary>他现在写代码的情形；不在写、开关关着、「场景切换」关着是 null。会现看一眼前台，别在 UI 线程上频繁调。</summary>
        internal CodingNow? Now(DateTime now) => On && Writing(now, out string? kind) ? Look(now, kind) : null;

        /// <summary>他这会儿在不在写代码：「陪写代码」没开也认。切出去查东西、几分钟里回来的也算在写。「场景切换」关着就认不出来，当作没在写。同样会现看一眼前台。</summary>
        internal bool Writing(DateTime now) => Writing(now, out _);

        private bool Writing(DateTime now, out string? kind)
        {
            kind = null;
            if (!_host.Settings.Senses.Value.Scene) return false;
            kind = SceneModule.Look();
            if (Sight(kind) == CodingSight.Play) { _span.Sample(CodingSight.Play, false, now); return false; }
            return kind == Scene.Code || _span.Alive(now);
        }

        private CodingNow Look(DateTime now, string? kind)
        {
            long talk = System.Threading.Interlocked.Read(ref _lastTalk);
            long mark = Desktop.LastInput();   // 先记下记号再量停了多久：中间他动了手，停的时间就是 0，这次不说
            return new CodingNow
            {
                InputMark = mark, TalkMark = talk, IdleSeconds = Desktop.IdleSeconds(), AtEditor = kind == Scene.Code,
                Minutes = _span.Minutes(now), Project = Cfg.ShareProject ? _span.Label(now) : null,
                Fullscreen = Desktop.IsFullscreen(), Focusing = _host.Focus?.Running == true,
                SinceTalkMinutes = (now - new DateTime(talk)).TotalMinutes,
            };
        }

        /// <summary>离上一句话（他说的、她说出口的）过了几分钟。</summary>
        internal double SinceTalkMinutes(DateTime now) => (now - new DateTime(System.Threading.Interlocked.Read(ref _lastTalk))).TotalMinutes;

        /// <summary>第二道门：从想说到现在，为什么不该说了；还能说是 null。</summary>
        internal string? Moved(CodingNow then) =>
            !On ? "陪写代码关了"
            : then.Project != null && !Cfg.ShareProject ? "不再提项目名了"
            : Desktop.LastInput() != then.InputMark ? "他又动手了"
            : Desktop.IdleSeconds() > Codemate.IdleTo ? "停手太久，多半走开了"   // 等模型回话的这会儿，他一直没回来
            : System.Threading.Interlocked.Read(ref _lastTalk) != then.TalkMark ? "刚说过话"
            : _host.Agent.Busy ? "他正在跟她说话"
            : null;

        /// <summary>
        /// 写代码时说的一句。起手前、出第一个字前各再看一次 <see cref="Moved"/>；画出来了才补进历史（tag、stub）、调 said 记账。
        /// </summary>
        internal SpokenLine Line(CodingNow then, string text, string? mood, string tag, string stub, Action said) => new SpokenLine(text)
        {
            Mood = mood, Tag = tag, HistoryStub = stub,
            Receipt = new QuietReceipt(_host, Name, text, _ => Moved(then), said),
        };

        public void Dispose() { }
    }
}
