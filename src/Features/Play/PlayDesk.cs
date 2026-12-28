#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LolisChat.Kernel;
using LolisChat.Kernel.Journal;

namespace LolisChat.Features.Play
{
    /// <summary>
    /// 小游戏的账本：<see cref="PlayLog"/>、<see cref="PlayAsk"/> 的规矩，加上存盘。守三件事：
    ///   · 心气先记次数、存成了才发；没存成退回去，这一局不发
    ///   · 次数信不过的那天（文件坏了、从备份恢复）不发，也不来叫他玩；暂时读不到的，读到以前不发，玩过的先记在内存里，读到了补上
    ///   · 一阵玩完了写进事件簿，写成了、又存成了才清掉；没写成留着下次写（事件簿认得出一模一样的一条，不会重）
    /// 任意线程可调。
    /// </summary>
    public sealed class PlayDesk
    {
        private readonly object _sync = new object();
        private readonly StateFile<PlayState> _file;
        private readonly Func<DateTime> _now;
        private readonly Func<DateTime, DateTime> _dayOf;
        private readonly List<(MatchResult r, DateTime at, bool sheAsked)> _late = new List<(MatchResult, DateTime, bool)>();
        private bool _checked;
        private long _touched;   // 他上一次开局、出手是什么时候（没玩完的也算；不存，重启就忘）

        /// <param name="dayOf">某个时刻算哪一天（凌晨 4 点换天，和「她的一天」一样）。</param>
        public PlayDesk(StateFile<PlayState> file, Func<DateTime> now, Func<DateTime, DateTime> dayOf)
        {
            _file = file;
            _now = now;
            _dayOf = dayOf;
            lock (_sync) Ready();
        }

        private DateTime Today => _dayOf(_now());

        /// <summary>读到了没有；第一次读到时看看次数信不信得过，把等着的几局补上。</summary>
        private bool Ready()
        {
            if (!_file.TryReload()) return false;
            if (_checked) return true;
            _checked = true;
            bool doubt = _file.State is ReadState.FromBackup or ReadState.Damaged;
            if (doubt) { PlayLog.FullToday(_file.Value, Today); PlayAsk.Asked(_file.Value.Ask, PlayLog.Key(Today)); }
            foreach (var (r, at, asked) in _late) PlayLog.Finished(_file.Value, r, at, asked, _dayOf);
            if (doubt || _late.Count > 0) _file.Save();
            _late.Clear();
            return true;
        }

        /// <summary>玩完一局，记上。返回这一局发不发心气。</summary>
        public bool Finished(MatchResult r, bool sheAsked)
        {
            lock (_sync)
            {
                var now = _now();
                if (!Ready()) { _late.Add((r, now, sheAsked)); return false; }
                var s = _file.Value;
                PlayLog.Finished(s, r, now, sheAsked, _dayOf);
                bool reward = PlayLog.TakeReward(s, Today);
                if (_file.Save()) return reward;
                if (reward) s.Rewards--;
                return false;
            }
        }

        /// <summary>把玩完了的那几阵写进事件簿（write 写不进去要抛出来）。别在界面线程上调。返回写了几条。</summary>
        public int Flush(Action<JournalEntry> write)
        {
            List<PlaySession> owed;
            lock (_sync)
            {
                if (!Ready()) return 0;
                if (PlayLog.Close(_file.Value, _now(), _dayOf)) _file.Save();
                owed = _file.Value.Owed.ToList();
            }
            if (owed.Count == 0) return 0;
            foreach (var x in owed) write(PlayLog.Entry(x));
            lock (_sync)
            {
                var left = _file.Value.Owed;
                _file.Value.Owed = left.Where(x => !owed.Contains(x)).ToList();
                if (!_file.Save()) _file.Value.Owed = left;   // 没清掉：下次再写一遍，事件簿认得出
            }
            return owed.Count;
        }

        public string? Fragment()
        {
            lock (_sync) return Ready() ? PlayLog.Fragment(_file.Value, _now()) : null;
        }

        /// <summary>他和她玩过没有。</summary>
        public bool Played { get { lock (_sync) return Ready() && _file.Value.Played; } }

        /// <summary>每种玩过几局、他赢几局（调试命令看）。</summary>
        public string Describe()
        {
            lock (_sync)
            {
                if (!Ready()) return "记录暂时读不到";
                var s = _file.Value;
                string total = string.Join("，", Games.All.Where(g => s.Total.ContainsKey(g.Key)).Select(g => $"{g.Name} {s.Total[g.Key].Played} 局（他赢 {s.Total[g.Key].Won}）"));
                return (total.Length > 0 ? total : "还没玩过") + $"；今天发过 {(s.RewardDay == PlayLog.Key(Today) ? s.Rewards : 0)}/{PlayLog.RewardsPerDay} 次心气，等着写进事件簿的 {s.Owed.Count} 条；{s.Ask.Describe(_now())}";
            }
        }

        // ---------------- 她主动来问 ----------------

        /// <summary>他开了一局、出了手：过一阵她才会来叫。</summary>
        public void Touch() => System.Threading.Interlocked.Exchange(ref _touched, _now().Ticks);

        /// <summary>补上账本里才知道的：玩过没有、离上一次玩过了多久。</summary>
        private PlayMoment With(PlayMoment m)
        {
            var last = new DateTime(System.Threading.Interlocked.Read(ref _touched));
            if (_file.Value.Session is PlaySession s && s.Last > last) last = s.Last;
            return m with { Played = _file.Value.Played, SincePlayMinutes = Math.Abs((m.Now - last).TotalMinutes) };
        }

        /// <summary>这会儿该不该去问（该问就记一次「试过」）。why：为什么不问。</summary>
        public bool ShouldAsk(PlayMoment m, double roll, out string? why)
        {
            lock (_sync)
            {
                why = "记录暂时读不到";
                if (!Ready()) return false;
                bool go = PlayAsk.Next(_file.Value.Ask, With(m), PlayLog.Key(Today), roll, out why, out bool changed);
                if (changed && !_file.Save() && go) { why = "没存上，先不问"; return false; }   // 存不进就不问：重启后会忘了今天问过
                return go;
            }
        }

        /// <summary>问的过程里再看一眼：现在为什么不该问了；还能问是 null。</summary>
        public string? WhyNot(PlayMoment m)
        {
            lock (_sync) return !Ready() ? "记录暂时读不到" : PlayAsk.Why(_file.Value.Ask, With(m));
        }

        /// <summary>话真的说出来了：今天问过了。</summary>
        public void Asked() => Ask(a => PlayAsk.Asked(a, PlayLog.Key(Today)));

        /// <summary>他答了（true 玩、false 不玩或没理）。</summary>
        public void Answered(bool yes) => Ask(a => PlayAsk.Answered(a, yes, _now()));

        private void Ask(Action<AskLedger> change)
        {
            lock (_sync)
            {
                if (!Ready()) return;
                change(_file.Value.Ask);
                _file.Save();
            }
        }
    }
}
