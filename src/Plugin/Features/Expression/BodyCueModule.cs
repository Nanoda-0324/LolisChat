#nullable enable
using System;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Time;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 有事时做个动作（哪件事做什么、谁先谁后在 <see cref="BodyCues"/>，开关是「body」节的 cues）。这里只管两头：
    ///   · 从哪听来：事件簿新记的一条、他离开一阵又回来了、他从全屏里出来、聊天时她用了工具
    ///   · 什么时候做：每秒看一次，他看得见、她手上空着、没在对话、离上一个动作够久了才做；查东西、记东西在「思考」当中插一段
    /// 被摸、被拎、被喂的反应在 <see cref="BodyLanguageModule"/>，各排各的，互不占间隔。
    /// </summary>
    internal sealed class BodyCueModule : ILolisModule
    {
        private LolisChatPlugin _host = null!;
        private KernelHost _k = null!;
        private BodyCueDesk _desk = null!;

        public string Name => "有事时的动作";

        private bool On => _host.Settings.Body.Value.Cues;

        /// <summary>这件事照他改过的规矩来；他关掉的是 null。</summary>
        private BodyCue? Tuned(BodyCue? cue) => new ActRules(_host.Settings.Body.Value.Rules).Tune(cue);

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，有事时的动作不启动");
            _desk = new BodyCueDesk(_k.Clock.Now);
            _k.Journal.Added += OnJournal;
            host.Events.CameBack += OnBack;
            host.Agent.ToolStarted += OnTool;
            _k.Heartbeat.Every("有事时的动作", TimeSpan.FromSeconds(1), _ => Tick(), TimeSpan.FromSeconds(6));
            _k.Console.Register("有事时", "有事时 [哪件事]：列出哪件事做什么、上次什么时候做的；写上事情（他回来了、干完活……）就当刚发生，马上做", args => args.Length == 0 ? Describe() : Try(args[0]));
            Log.Write("有事时的动作就绪：" + (On ? "开" : "关"));
        }

        // ---------------- 从哪听来 ----------------

        private void OnJournal(JournalEntry e)   // 写事件簿的那个线程上来的：不等界面，自己接住错
        {
            try { Happened(BodyCues.Of(e)); }
            catch (Exception ex) { Log.Write("有事时的动作：没认出来 " + ex.Message); }
        }

        /// <summary>他从什么时候开始全屏的；没在全屏是 null。只在心跳里用。</summary>
        private DateTime? _screenSince;

        private void WatchScreen(bool fullscreen, DateTime now)
        {
            if (fullscreen) { _screenSince ??= now; return; }
            if (_screenSince is DateTime since) Happened(BodyCues.OfScreen((now - since).TotalMinutes));
            _screenSince = null;
        }

        private void OnBack(double minutes) => Happened(BodyCues.OfReturn(minutes));

        private void OnTool(string tool)
        {
            if (On && Tuned(BodyCues.OfTool(tool)) is { } cue && cue.Acts.FirstOrDefault(_host.Speech.CanAct) is string tag) _host.Think?.Aside(tag);
        }

        private void Happened(BodyCue? cue)
        {
            if (On && Tuned(cue) is { } it) _desk.Note(it, _k.Clock.Now);
        }

        // ---------------- 什么时候做 ----------------

        private void Tick()
        {
            try
            {
                var now = _k.Clock.Now;
                var w = _k.World.Current;
                WatchScreen(w.Fullscreen, now);
                if (_desk.Ready(now) is not { } cue) return;
                if (!On) { _desk.Settle(cue, did: false, now); return; }
                if (!w.CanSee || w.Speaking || _host.Play?.Playing == true || Later.Within(_host.Speech.LastActionAt, now, TimeSpan.FromMinutes(BodyCues.RestMinutes))) return;
                if (_host.MW.Dispatcher.Invoke(() => Act(cue)) is not (true, var did)) return;
                _desk.Settle(cue, did != null, now);
                Log.Write($"有事时的动作：{cue.Name}，" + (did != null ? $"做了「{did}」" : "这会儿没有做得出来的，算了"));
            }
            catch (Exception ex) { Log.Write("有事时的动作出错：" + ex.Message); }
        }

        /// <summary>为这件事做个动作。返回（她腾得出来没有，做了哪个）。UI 线程。</summary>
        /// <param name="again">最近做过的也能挑（调试时连着试）。</param>
        private (bool free, string? did) Act(BodyCue cue, bool again = false)
        {
            if (!again)
            {
                if (!On || _desk.Recheck(cue, new ActRules(_host.Settings.Body.Value.Rules), _k.Clock.Now) is not { } current) return (true, null);
                cue = current;
            }
            if (_host.Pose?.Rise(null) == true || !_host.Speech.AtEase) return (false, null);   // 正蹲着的先起来，站好了再做
            if (MoodTag.Actions.Count == 0) _host.Speech.ProbeMoodGraphs();   // 刚启动，还没查过形象里有哪些动作
            string? tag = BodyCues.Pick(cue, again ? _host.Speech.CanAct : _host.Speech.Fresh, Random.Shared.NextDouble);
            return (true, tag != null && _host.Speech.TryAct(tag, duringWork: true, again) ? tag : null);
        }

        // ---------------- 调试 ----------------

        private string Try(string name)
        {
            if (BodyCues.Find(name) is not { } known) return "没有这件事。认得的：" + string.Join("、", BodyCues.All.Select(c => c.Name));
            if (Tuned(known) is not { } cue) return "这件事你关掉了，或者一个动作也没选（设置「动作 · 有事时」）";
            var (free, did) = _host.MW.Dispatcher.Invoke(() => Act(cue, again: true));
            return !free ? "她这会儿腾不出来（在说话、做动作、睡着……）" : did == null ? "这会儿没有做得出来的（形象里没有、和心情不合）" : $"{name}：做了「{did}」";
        }

        private string Describe() => _host.MW.Dispatcher.Invoke(() => $"有事时做个动作：{(On ? "开" : "关")}\n" + string.Join("\n", BodyCues.All.Select(known =>
        {
            if (Tuned(known) is not { } c) return $"· {known.Name}：关着";
            string acts = string.Join("、", c.Acts.Select(t => _host.Speech.CanAct(t) ? t : $"（{t}）"));
            string when = c.WhileThinking ? "想着怎么回时插一段" : _desk.LastDone(c) is DateTime at ? $"上次 {at:MM-dd HH:mm}" : "还没做过";
            return $"· {c.Name}：{acts}；{when}";
        }))) + "\n括号里的这会儿做不出来";

        public void Dispose()
        {
            if (_k == null) return;
            _k.Journal.Added -= OnJournal;
            _host.Events.CameBack -= OnBack;
            _host.Agent.ToolStarted -= OnTool;
        }
    }
}
