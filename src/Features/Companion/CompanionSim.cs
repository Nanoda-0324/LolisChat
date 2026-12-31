#nullable enable
using System;
using System.Collections.Generic;
using LolisChat.Core;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Diagnostics;

namespace LolisChat.Features.Companion
{
    /// <summary>
    /// 一天模拟器里的「陪伴」：一套全新的心气、开口欲、搭话调度器（不碰真的状态），按 <see cref="CompanionLoop"/> 同一套规则走一天。
    /// 她开口、嘀咕、心气换档写进时间线；开口当作说出口了、他看得见的话剧本按几率回她。
    /// </summary>
    public sealed class CompanionSim : ISimPart
    {
        private readonly ProactiveConfig _cfg;
        private readonly SpeakDrive _drive;
        private readonly Morale _morale;
        private readonly CompanionLoop _loop;
        private readonly CodingSpan? _span;   // 「陪写代码」开着才有
        private readonly SpendHours? _hours;
        private DateTime _lastTalk;

        /// <param name="cfg">当前的设置（模拟时不改它）。</param>
        /// <param name="morale">从多少心气开始（一般是她现在的）。</param>
        /// <param name="drive">从多少开口欲开始。</param>
        /// <param name="codemate">「陪写代码」开没开。</param>
        /// <param name="hurt">她现在伤没伤心（会改，传一份抄的）；null = 没有。</param>
        /// <param name="hours">分时段设置（用假时钟的那份）；null = 不看。</param>
        public CompanionSim(ProactiveConfig cfg, double morale, double drive, DateTime start, int seed = 1, bool codemate = false, HurtState? hurt = null, SpendHours? hours = null)
        {
            _hours = hours;
            _cfg = cfg;
            _span = codemate ? new CodingSpan() : null;
            _lastTalk = start;
            var rng = new Random(seed);
            _drive = new SpeakDrive(rng.NextDouble);
            _drive.Restore(drive, DateTime.MinValue);
            _morale = new Morale(morale, "", start, hurt);
            var scheduler = new ProactiveScheduler(new ProactiveState(), start, rng.NextDouble);
            _loop = new CompanionLoop(scheduler, _drive, _morale, () => _cfg.During(_hours?.Here), rng.NextDouble);
        }

        public double Morale => _morale.Value;
        /// <summary>伤着心（低落）。</summary>
        public bool Hurt => _morale.IsHurt;

        public void Tick(SimWorld w, IList<SimEvent> events)
        {
            if (w.ActivityStarted) _loop.ActivityStarted();
            if (w.ActivityEnded) _loop.ActivityEnded();
            string? talk = _hours?.Wait(Matter.Talk);
            var step = _loop.Tick(new CompanionInputs
            {
                Now = w.Now, Away = !w.Present, IdleSeconds = w.IdleSeconds, Feeling = w.Feeling, Quiet = w.Quiet || talk != null, QuietRest = (_hours?.QuietAt(w.Now) ?? w.Quiet) ? "安静时段" : null, TalkRest = talk, MutterRest = _hours?.Wait(Matter.Mutter),
                PetState = w.PetSleeping ? "Sleep" : w.PetWorking ? "Work" : "Nomal", Coding = Coding(w),
            });
            if (step.MoraleTo != null) events.Add(new SimEvent { At = w.Now, Kind = "心气", Text = $"心气 · {step.MoraleTo.Replace("心气：", "")}（{_morale.Value:0}）" });
            var d = step.Decision;
            if (!d.Speak) return;
            if (d.Kind == ProactiveKind.Monologue)
            {
                _drive.Muttered(_cfg.Monologue.Keep);
                _lastTalk = w.Now;
                events.Add(new SimEvent { At = w.Now, Kind = "嘀咕", Text = $"自言自语一句（心气 {_morale.Value:0}）", CostTag = "自言自语" });
                return;
            }
            _lastTalk = w.Now;
            _loop.TurnDone(w.Now);
            if (d.Kind == ProactiveKind.Coding)
            {
                _loop.SheSpoke(w.Now, true, w.Present, expectReply: false);
                events.Add(new SimEvent { At = w.Now, Kind = "开口", Text = "陪你写代码时说了一句", CostTag = "陪写代码" });
                return;
            }
            // 主动开口：当作说出口了（一轮对话结束），他看得见就等他回
            _loop.SheSpoke(w.Now, true, w.Present);
            string what = d.Kind switch
            {
                ProactiveKind.Scheduled => "定点那句",
                ProactiveKind.Activity => "干完活来找你说",
                _ => "主动搭话",
            };
            events.Add(new SimEvent { At = w.Now, Kind = "开口", Text = what + (w.Present ? "" : "（你不在，回来补看）"), CostTag = "主动搭话", WantsReply = true });
        }

        /// <summary>他在写代码的情形（真的那边是 CodemateModule 现取的）。每拍都采一次，比真的密一倍，累计出来一样。</summary>
        private CodingNow? Coding(SimWorld w)
        {
            if (_span == null) return null;
            _span.Sample(w.Coding ? CodingSight.Coding : CodingSight.Elsewhere, !w.Present, w.Now);
            return !_span.Alive(w.Now) ? null : new CodingNow { AtEditor = w.Coding, Minutes = _span.Minutes(w.Now), IdleSeconds = w.IdleSeconds, SinceTalkMinutes = (w.Now - _lastTalk).TotalMinutes };
        }

        /// <summary>他说了一句：算聊过天，回的是她主动说的那句就算回了；她接着回他一轮。</summary>
        public void UserSpoke(SimWorld w)
        {
            _lastTalk = w.Now;
            _loop.UserSpoke(w.Now, "（模拟的一句）");
            if (w.Praised) _morale.Heard(ToneTag.Praise, w.Now, _cfg.Morale);
            _loop.TurnDone(w.Now);
            _loop.SheSpoke(w.Now, false, true);
        }

        public void OnEvent(SimEvent e)
        {
            if (e.Together) _loop.Interacted(e.At);
            if (e.Kind == "摸") _morale.Petted(e.At, _cfg.Morale);
            if (e.Kind == "邀请") { _loop.TurnDone(e.At); _loop.SheSpoke(e.At, false, true); }   // 她来叫他玩：算她说过话了
            _loop.ApplyReward(e.Reward, e.Text);
        }
    }
}
