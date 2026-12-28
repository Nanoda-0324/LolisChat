#nullable enable
using System;
using System.Collections.Generic;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.Voice;

namespace LolisChat.Plugin
{
    /// <summary>陪写代码那一句：从提交候选到说出口以后记账。</summary>
    internal sealed partial class CompanionModule
    {
        /// <summary>
        /// 他写代码停下手：在旁边说一句。走灵感服务，只带人设和几个数；花一次「主动开口」。
        /// 不等他回、不算被晾着；没冒出来的，历史、事件簿、开口欲都不动（次数照算，请求已经发出去了）。
        /// </summary>
        internal void OfferCoding(CodingNow coding, DateTime now)
        {
            var mate = _host.Codemate!;
            string prompt = ProactivePrompts.Fill(ProactivePrompts.Load(_promptPath, ProactiveKind.Coding), now, 0, "", coding: coding);
            SpeakLog.Write($"陪写代码：触发（这一段写了 {coding.Minutes:0} 分钟，停手 {coding.IdleSeconds:0} 秒，今日第 {Scheduler.State.TodayCount} 次）");
            _k.Voice.Offer(new Utterance("陪写代码", async ct =>
            {
                _host.ReloadConfig();
                var r = await _k.Muse.AskAsync(new MuseRequest(Codemate.TurnTag, prompt) { Shape = MuseShape.Line, WithState = false, MaxTokens = 300, Cost = CostKind.Proactive }, ct).ConfigureAwait(false);
                if (!r.Ok) { SpeakLog.Write("陪写代码：没说成 " + r.Error); return null; }
                if (r.Silent) { SpeakLog.Write("陪写代码：她没出声"); return null; }
                return mate.Line(coding, r.Text, r.Mood, Codemate.TurnTag, Codemate.Stub, said: () =>
                {
                    var at = _k.Clock.Now;
                    Loop.TurnDone(at);
                    Loop.SheSpoke(at, proactive: true, _k.World.Current.CanSee, expectReply: false);
                    Scheduler.Dirty = true;
                    SpeakLog.Write("陪写代码：她说了「" + Txt.Brief(r.Text, 40) + "」");
                    _k.Journal.Add(JournalKinds.HerInitiative, Txt.Brief(r.Text, 80), new Dictionary<string, string> { ["kind"] = ProactiveKind.Coding.ToString() });
                });
            })
            {
                Key = "companion:initiative",
                Priority = VoicePriority.Normal,
                NeedsAwake = true,
                Yields = true,
                StillValid = () => mate.Moved(coding) == null,
                Expires = now.AddMinutes(2),
                DropWhenUserSpeaks = true,
                Dropped = why => SpeakLog.Write("陪写代码：这次作罢（" + why + "）"),
            });
        }
    }
}
