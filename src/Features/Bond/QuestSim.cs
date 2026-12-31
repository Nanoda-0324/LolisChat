#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Diagnostics;

namespace LolisChat.Features.Bond
{
    /// <summary>
    /// 一天模拟器里的「小委托」：一本只在内存里的心愿簿，按真的出题规则（今日委托几点出、随口一句的间隔、几率、每天上限）走一天。
    /// 他看得见、她醒着、不在安静时段才出题（和小委托模块一样）。陪聊按剧本实际对话推进，其他委托约六成模拟做到，其余到点过期。
    /// </summary>
    public sealed class QuestSim : ISimPart
    {
        private readonly QuestConfig _cfg;
        private readonly QuestBook _book = new QuestBook(null);
        private readonly Random _rng;
        private readonly SpendHours? _hours;
        private readonly Dictionary<string, DateTime> _willDo = new Dictionary<string, DateTime>();

        /// <param name="hours">分时段设置（用假时钟的那份）；null = 不看。</param>
        public QuestSim(QuestConfig cfg, int seed = 1, SpendHours? hours = null)
        {
            _hours = hours;
            _cfg = cfg;
            _rng = new Random(seed);
        }

        public void Tick(SimWorld w, IList<SimEvent> events)
        {
            // 先结算真正过期的（不吞掉同一拍到期的委托）
            foreach (var q in _book.Expire(w.Now))
            {
                _willDo.Remove(q.Id);
                if (!q.Announced) continue;
                events.Add(new SimEvent { At = q.Deadline, Kind = "过期", Text = "委托过期：" + QuestText.Title(q), Reward = QuestBook.ExpiredReward(q, w.Now) });
            }
            // 剧本模拟做到的（陪聊除外，陪聊由 UserSpoke 真实推进）
            foreach (var q in _book.Active().Where(q => _willDo.TryGetValue(q.Id, out var at) && at <= w.Now).ToList())
            {
                _willDo.Remove(q.Id);
                _book.Complete(q.Id, w.Now);
            }
            if (_hours?.Wait(Matter.Quest) != null) return;
            // 刚完成的（陪聊真实推进 + 上面模拟做到）：统一报喜并发奖励
            foreach (var q in _book.Unreported(w.Now))
            {
                _book.MarkReported(q.Id);
                _book.Close(q.Id, w.Now);
                events.Add(new SimEvent { At = w.Now, Kind = "报喜", Text = "委托做到了：" + QuestText.Title(q), CostTag = "quest", Reward = QuestBook.DoneReward(q) });
            }

            if (!_cfg.Enabled || !w.Present || w.PetSleeping || w.Quiet) return;
            var ctx = new QuestContext { Now = w.Now, Morale = 60, MusicSense = false, SleepAskedTonight = _book.SleepAskedTonight(w.Now) };
            Quest? fresh = null;
            if (_book.DailyDue(w.Now, _cfg)) fresh = QuestGen.Pick(true, ctx, _rng, _book.State.Recent, _cfg);
            if (fresh == null && _book.QuickDue(w.Now, _cfg.During(_hours?.Here), DaySim.Step.TotalMinutes, _rng.NextDouble())) fresh = QuestGen.Pick(false, ctx, _rng, _book.State.Recent, _cfg);
            if (fresh == null) return;
            _book.Issue(fresh);
            _book.MarkAnnounced(fresh.Id);   // 模拟里出题即算已说出口，后续 UserSpoke 才能推进陪聊进度
            events.Add(new SimEvent { At = w.Now, Kind = "委托", Text = (fresh.Daily ? "今日委托：" : "随口一句：") + QuestText.Title(fresh), CostTag = "quest", WantsReply = true });
            if (fresh.Kind != QuestKind.Chat && _rng.NextDouble() < 0.6)
            {
                double room = Math.Max(3, Math.Min(30, (fresh.Deadline - w.Now).TotalMinutes - 1));
                _willDo[fresh.Id] = w.Now.AddMinutes(3 + _rng.NextDouble() * (room - 3));
            }
        }

        public void UserSpoke(SimWorld w)
        {
            if (!_cfg.Enabled) return;
            _book.Chat(w.Now);
        }
    }
}
