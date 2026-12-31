#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Companion;
using LolisChat.Features.Dialogue;
using LolisChat.Kernel;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.World;
// 旧插件里有个同名的 Presence 类，搬家期间用别名区分
using UserPresence = LolisChat.Kernel.World.Presence;

namespace LolisChat.Plugin
{
    /// <summary>主动搭话从提交候选到结算历史的完整路径。</summary>
    internal sealed partial class CompanionModule
    {
        /// <summary>
        /// 主动搭话（定点、结算、平常）：交给开口仲裁。被选中时跑一整轮对话（带工具），说完对话层自己会记进历史。
        /// 调度器已经看过安静时段和他在不在，这里不再拦；他一开口就作废（他自己来说话了）。
        /// </summary>
        private void OfferInitiative(ProactiveDecision d, DateTime now)
        {
            string prompt = ProactivePrompts.Fill(ProactivePrompts.Load(_promptPath, d.Kind), now, d.IdleMinutes, d.Events);
            // 别的模块（发言本）挂的提醒：味道、错例、话头去重……只进这一轮
            foreach (var hint in _host.ProactiveHints)
            {
                string? extra = null;
                try { extra = hint(); } catch (Exception ex) { Log.Write("搭话提醒生成失败：" + ex.Message); }
                if (!string.IsNullOrWhiteSpace(extra)) prompt += "\n\n" + extra.Trim();
            }
            string stub = Who.T(ProactivePrompts.HistoryStub(d.Kind, now, d.IdleMinutes, d.Events));
            prompt = Who.T(prompt);   // 称呼按设置换（默认原样）；提醒里引号中的原话不动
            string tag = "proactive-" + ProactivePrompts.Section(d.Kind);
            SpeakLog.Write(d.Kind switch
            {
                ProactiveKind.Scheduled => "定点搭话：触发（" + Cfg.ScheduledTime + "）",
                ProactiveKind.Activity => "搭话机会：刚干完活，交给模型判断提不提",
                _ => $"主动搭话：触发（今日第 {Scheduler.State.TodayCount} 次，静默 {d.IdleMinutes:0.#} 分钟）",
            });

            // 仲裁的取消传进去（他开口了、想太久）：半截的那轮对话层会整轮丢掉。
            // 跑完了也先不算数（receipt）：这一轮先不进共享历史，说出口才接上；没说出口（迟到、他正好开口）就扔掉，历史里不多一句她没说过的话
            string? scheduled = d.Kind == ProactiveKind.Scheduled ? Cfg.ScheduledTime : null;
            bool Asleep() => _k.World.Current.Activity == PetActivity.Sleeping;
            // 定点是他自己定的时间，睡着也说；别的搭话睡着就算了
            var on = Utterance.StillOn(() => Cfg.Enabled && (scheduled != null || !Cfg.OnlyAsked));
            bool StillValid() => on() && (scheduled == null ? !Asleep() : Cfg.ScheduledTime == scheduled && _k.Clock.Now <= d.ScheduledUntil);
            _k.Voice.Offer(new Utterance("主动搭话", async ct =>
            {
                _host.ReloadConfig();
                // 线路都不通、还在歇着，或者正好进了停用主动搭话的时段：什么都别动（次数、只给一次的实况），过后再说。定点那句是他定的，不看时段
                if (_k.Muse.RestingFor(scheduled != null ? Matter.Always : Matter.Talk) is string rest) { SpeakLog.Write("主动搭话：" + rest); return null; }
                // 她自己开口要过花费账房的「主动开口」次数（他找她聊不算）。先占额度再拼实况：拼实况会用掉一次性的片段（刚写的游记这类），被拦下就白用了
                if (!_k.Budget.TryUse(CostKind.Proactive, "主动搭话", out string? over, out string day)) { SpeakLog.Write("主动搭话：" + over); return null; }
                string reply;
                bool dreaming = scheduled != null && Asleep();
                var receipt = new TurnReceipt();
                try
                {
                    // 她自己开口的回合不报前台窗口：给了标题，她就只会拿「你那边在看 xx」当话头
                    string state = _host.State.Line(foreground: false);
                    reply = await _host.Agent.RunTurnAsync(dreaming ? prompt + ProactivePrompts.Asleep : prompt, state, ct, tag, stub, receipt: receipt).ConfigureAwait(false);
                }
                catch { if (!receipt.Sent) _k.Budget.Refund(CostKind.Proactive, day); throw; }   // 请求发出去了就算用过，没发出去才退
                bool cut = _host.Agent.LastEnd == TurnEnd.Unfinished;   // 没写完（全用来想了、断在半句）：不是她不想说，也不拿半句话去找他
                if (cut || Speech.IsSilent(reply))
                {
                    receipt.DropPic();
                    // 沉默没有 SpokenLine，不会经过仲裁的 StillValid，结算前同样复查。
                    bool valid = !ct.IsCancellationRequested && StillValid();
                    _host.Agent.Settle(receipt, valid && !cut);
                    SpeakLog.Write(cut ? "主动搭话：没写完，不说了，不进历史" : valid ? "主动搭话：她选择不开口" : "主动搭话：候选已失效，沉默不进历史");
                    return null;
                }
                string text = reply.Trim();
                return new SpokenLine(text)
                {
                    Mood = _host.Agent.LastMood, Pic = _host.Agent.LastPic, Tag = tag, Murmur = dreaming,
                    Settle = said =>
                    {
                        _host.Agent.Settle(receipt, said);
                        if (!said) { SpeakLog.Write("主动搭话：想好了「" + Txt.Brief(text, 40) + "」但没说出口，不进历史"); return; }
                        SpeakLog.Write("主动搭话：她说了「" + Txt.Brief(text, 40) + "」");
                        _k.Journal.Add(JournalKinds.HerInitiative, Txt.Brief(text, 80), new Dictionary<string, string> { ["kind"] = d.Kind.ToString() });
                    },
                };
            })
            {
                Key = "companion:initiative",
                Priority = VoicePriority.Normal,
                NeedsAwake = scheduled == null,
                Asked = scheduled != null,   // 几点说是他定的
                Yields = scheduled == null,   // 定点那句有自己的截止时间，不让
                StillValid = StillValid,
                Expires = d.ScheduledUntil ?? now.AddMinutes(3),
                NeedsPresence = false,
                AllowInQuiet = true,
                DropWhenUserSpeaks = true,
                Dropped = why => SpeakLog.Write("主动搭话：这次作罢（" + why + "）"),
            });
        }
    }
}
