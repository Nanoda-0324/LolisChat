#nullable enable
using System;
using System.Collections.Generic;
using LolisChat.Kernel.Diagnostics;
using LolisChat.Kernel.Journal;

namespace LolisChat.Features.Play
{
    /// <summary>
    /// 一天模拟器里的「小游戏」：她主动来问，按 <see cref="PlayAsk"/> 真的那套规矩走。问了他一半的时候会玩，玩完心气涨一点。
    /// 剧本里没有全屏、专心计时，这两样当作没有；他自己点开玩的不算在里面。那句话早写好了，不花钱。
    /// </summary>
    public sealed class PlaySim : ISimPart
    {
        /// <summary>他答应的几率。</summary>
        public const double YesChance = 0.5;

        private readonly PlayConfig _cfg;
        private readonly bool _allowed, _played;
        private readonly Func<bool> _inMood;
        private readonly AskLedger _ask = new AskLedger();
        private readonly Random _rng;
        private DateTime _lastTalk = DateTime.MinValue, _lastPlay = DateTime.MinValue;
        private DateTime? _answer;
        private int _rewards;

        /// <param name="allowed">「主动找你说话」开着。</param>
        /// <param name="played">他和她玩过没有（没玩过她不会来问）。</param>
        /// <param name="inMood">她这会儿的心气够不够。</param>
        public PlaySim(PlayConfig cfg, bool allowed, bool played, Func<bool> inMood, int seed = 1)
        {
            _cfg = cfg;
            _allowed = allowed;
            _played = played;
            _inMood = inMood;
            _rng = new Random(seed);
        }

        public void Tick(SimWorld w, IList<SimEvent> events)
        {
            if (_lastTalk == DateTime.MinValue) _lastTalk = w.Now;
            if (_answer is DateTime at)
            {
                if (w.Now < at) return;
                _answer = null;
                bool yes = _rng.NextDouble() < YesChance;
                PlayAsk.Answered(_ask, yes, w.Now);
                if (!yes) return;
                _lastPlay = w.Now;
                bool reward = _rewards++ < PlayLog.RewardsPerDay;
                events.Add(new SimEvent { At = w.Now, Kind = "玩", Text = "一起玩了一局" + Games.Rps.Name, Together = true, Reward = reward ? new Reward { Morale = PlayLog.Morale } : null });
                return;
            }
            var m = new PlayMoment
            {
                Now = w.Now, Allowed = _allowed && _cfg.Enabled && _cfg.Invites, Played = _played, HasLines = true, PetIdle = !w.PetSleeping && !w.PetWorking,
                CanSee = w.Present, HeIsFree = !w.Coding, MayTalk = !w.Quiet, NothingOpen = true, InMood = _inMood(), SinceTalkMinutes = (w.Now - _lastTalk).TotalMinutes, SincePlayMinutes = (w.Now - _lastPlay).TotalMinutes,
            };
            if (!PlayAsk.Next(_ask, m, PlayLog.Key(w.Now.AddHours(-4)), _rng.NextDouble(), out _, out _)) return;
            PlayAsk.Asked(_ask, _ask.Day);
            _answer = w.Now.AddMinutes(1);
            events.Add(new SimEvent { At = w.Now, Kind = "邀请", Text = "叫你一起玩一局" });
        }

        public void UserSpoke(SimWorld w) => _lastTalk = w.Now;

        public void OnEvent(SimEvent e)
        {
            if (e.Kind is "开口" or "嘀咕" or "委托" or "报喜" or "邀请") _lastTalk = e.At;
        }
    }
}
