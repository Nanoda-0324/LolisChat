using System;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.World;
using PetActivity = LolisChat.Kernel.World.PetActivity;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 心气的几件小事（规矩在 <see cref="Moments"/>，设置是「陪伴 · 心气」卡里的「moments」节）：
    /// 心气掉进更低的一档时，她自己嘀咕一句。喂她算理她在身体记事那边（吃到东西的事件在那）；饿了、渴了来找他在「吃喝和心情」。每分钟看一次世界快照。
    /// </summary>
    internal sealed class MomentsModule : ILolisModule
    {
        private const string BandTag = "moments-band";
        private LolisChatPlugin _host;
        private KernelHost _k;
        private readonly Moments _moments = new Moments();

        public string Name => "心气小事";

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，心气小事不启动");
            _k.Heartbeat.Every("心气小事", TimeSpan.FromMinutes(1), _ => Tick(), TimeSpan.FromMinutes(1));
            var c = host.Settings.Moments.Value;
            Log.Write($"心气小事就绪：喂她算理她={c.Feed}；掉档嘀咕={c.BandLine}");
        }

        private void Tick()
        {
            try
            {
                var c = _host.Settings.Moments.Value;
                var w = _k.World.Current;
                var now = w.Now;
                if (!w.InCharge || !_host.ModelReady || _k.Muse.RestingFor(Matter.Mutter) != null) return;   // 线路歇着、时段内停用自言自语：先不占今天的次数，过后再说
                var mc = _host.ProactiveConfig.Morale;
                CodingNow coding = null;
                bool CanSay()
                {
                    if (w.Activity == PetActivity.Sleeping || !w.MayStart) return false;
                    coding = _host.Codemate?.Now(now);
                    if (coding == null || Codemate.WhyNot(coding) is not string hold) return true;   // 他正在写代码：和自言自语一样要等他停手，门没开这次就不说了
                    SpeakLog.Write("掉档嘀咕：不说（" + hold + "）");
                    return false;
                }
                if (mc.Enabled && _host.Morale != null && _moments.BandDropped(now, _host.Morale.Value, mc.LowStyle, c, CanSay) is MoraleBand band)
                    OfferBandLine(band, _host.Morale.Word(mc), now, coding);
            }
            catch (Exception ex) { Log.Write("心气小事出错：" + ex.Message); }
        }

        /// <summary>掉档那一句：自己嘀咕（不等他回、不算被晾）。</summary>
        private void OfferBandLine(MoraleBand band, string word, DateTime now, CodingNow coding)
        {
            string reason = word != null && word.IndexOf('（') is int a && a >= 0 && word.IndexOf('）', a) is int b && b > a ? word.Substring(a + 1, b - a - 1) : null;
            SpeakLog.Write($"心气掉档：到「{band.Name}」，她嘀咕一句" + (reason == null ? "" : "（" + reason + "）"));
            _k.Voice.Offer(new Utterance("掉档嘀咕", async ct =>
            {
                var r = await _k.Muse.AskAsync(new MuseRequest(BandTag, Moments.BandInstruction(band, reason)) { Shape = MuseShape.Mutter, WithState = coding == null, RecentChat = coding == null ? 6 : 0, MaxTokens = 300, Matter = Matter.Mutter }, ct).ConfigureAwait(false);
                if (!r.Ok) { SpeakLog.Write("掉档嘀咕：没说成 " + r.Error); return null; }
                if (r.Silent) { SpeakLog.Write("掉档嘀咕：她没出声"); return null; }
                SpeakLog.Write($"掉档嘀咕：「{Txt.Brief(r.Text, 40)}」");
                string mood = r.Mood ?? MoraleStyle.Action(_host.ProactiveConfig.Morale.LowStyle);
                void Said() => _k.Journal.Add(JournalKinds.Monologue, Txt.Brief(r.Text, 80));
                if (coding != null) return _host.Codemate.Line(coding, r.Text, mood, Monologue.TurnTag, ProactivePrompts.MonologueStub, Said);
                return new SpokenLine(r.Text) { Mood = mood, Tag = Monologue.TurnTag, HistoryStub = ProactivePrompts.MonologueStub, HistoryState = r.StateLine, RequireHistory = true, Settle = said => { if (said) Said(); } };
            })
            {
                Key = "moments:band",
                Priority = VoicePriority.Mutter,
                Expires = now.AddMinutes(5),
                NeedsPresence = false,
                DropWhenUserSpeaks = true,
                Yields = true,   // 要紧的（到点提醒）来了就让开
                StillValid = () => _host.Settings.Moments.Value.BandLine && _host.ProactiveConfig.Morale.Enabled && (coding == null || _host.Codemate.Moved(coding) == null),
                Dropped = why => SpeakLog.Write("掉档嘀咕：这次作罢（" + why + "）"),
            });
        }

        public void Dispose() { }
    }
}
