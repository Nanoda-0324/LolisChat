#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using LolisChat.Core;
using LolisChat.Features.Bond;
using LolisChat.Features.Expression;
using LolisChat.Kernel;
using LolisChat.Kernel.Journal;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 里程碑：每 10 分钟数一遍认识多久、陪伴了多少小时、一起听了多少歌、她画了多少张……新到一枚就记进事件簿、右下角弹一张卡，
    /// 给一点心气和爱心（<see cref="Milestones.Prize"/>），她再写张小纸条留作纪念（跟着「小纸条」的开关）。装上这一版时补齐的只弹卡。
    /// 第 7 / 30 / 100 天和周年当天，实况里提她一句。规则在 <see cref="Milestones"/>；状态 state\milestones.json。
    /// </summary>
    internal sealed class MilestoneModule : ILolisModule
    {
        private readonly object _sync = new object();
        private LolisChatPlugin _host = null!;
        private KernelHost _k = null!;
        private StateFile<MilestoneState> _state = null!;
        private CompanyClock _company = null!;
        private DateTime? _firstDay;
        private bool _looked;

        public string Name => "里程碑";

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，里程碑不启动");
            _state = new StateFile<MilestoneState>(_k.Layout.State("milestones.json"), JsonOptions.Data, m => Log.Write("里程碑：" + m), Fix, keepBackup: true);
            _company = new CompanyClock(host.MW);
            Task.Run(ReadCompany);   // 先读一次，回忆册一打开就有
            host.Milestones = Rows;
            host.FirstDay = () => { lock (_sync) return Milestones.Day(_state.Value.FirstDay); };
            host.State.AddOneShot(TodayLine);
            _k.Heartbeat.Every("里程碑", TimeSpan.FromMinutes(10), _ => Tick(), TimeSpan.FromMinutes(3));
            _k.Console.Register("里程碑", "里程碑：现在数到多少、到了哪几枚", _ => string.Join("\n", Rows().Select(r => $"{(r.Reached ? "✓" : "○")} {r.Name}：{r.Tip}")));
            Log.Write($"里程碑就绪：到了 {_state.Value.Reached.Count} 枚");
        }

        /// <summary>手改坏、旧文件缺的补齐。</summary>
        private static void Fix(MilestoneState s)
        {
            s.Told ??= new List<string>();
            (s.Reached ??= new List<MilestoneHit>()).RemoveAll(r => r == null);
            if (s.Owed == null) return;
            (s.Owed.Hits ??= new List<MilestoneHit>()).RemoveAll(r => r == null || Milestones.NameOf(r) == null);
            if (s.Owed.Hits.Count == 0) s.Owed = null;
        }

        private void ReadCompany()
        {
            try { _company.Refresh(); }
            catch (Exception ex) { Log.Write("里程碑：陪伴时长没读出来 " + ex.GetType().Name); }
        }

        private DateTime Today => DayTimeline.DayOf(_k.Clock.Now);

        private IReadOnlyList<Milestone> Rows()
        {
            var c = Count();
            lock (_sync) return Milestones.Rows(_state.Value, c, Today);
        }

        /// <summary>数一遍。认识那天要翻最早那个月的事件簿，每次启动只翻一次（读不到的下次再翻）。</summary>
        private MilestoneCounts Count()
        {
            if (!_looked && _k.Journal.TryFirstAt(Milestones.Earliest, out var at)) { (_firstDay, _looked) = (at is DateTime t ? DayTimeline.DayOf(t) : null, at != null); }   // 刚装上、还什么都没记过：下次再翻
            var skills = _host.Skills?.Invoke();
            return new MilestoneCounts
            {
                FirstDay = _firstDay,
                SongMinutes = _host.SongMinutes?.Invoke() ?? 0,
                Company = _company.Now,
                Paintings = skills?.paint.Works ?? 0,
                Research = skills?.research is { } study ? study.Works - study.Light : 0,   // 小记不算研究笔记
                Replies = _host.Quests?.Snapshot(_k.Clock.Now).notes.Count(n => n.Reply != null) ?? 0,
            };
        }

        private void Tick()
        {
            if (_host.Days?.CardsWait == true || LolisChat.Features.Life.Recap.NearNewYear(_k.Clock.Now)) return;   // 今天过节：先让她把祝贺说了
            try
            {
                ReadCompany();
                var c = Count();
                if (!_looked) return;   // 不知道哪天认识的，先不对：会把按日子算的那几枚收回去
                MilestoneState s;
                MilestoneOwed owed;
                lock (_sync)
                {
                    if (!_state.TryReload()) return;   // 记过哪几枚暂时读不到：先不数，不然会从头再报一遍
                    if (_state.Value.Owed == null && !Look(c) || _state.Value.Owed is not { } o) return;
                    if (!Note(owed = o)) return;
                    // 清掉了再弹：没存上就还欠着，下次再来（事件簿里有了的不会再记一条）
                    if (!Swap(s = _state.Value.With(null))) return;
                }
                Announce(s, owed.Hits, owed.Fill);
            }
            catch (Exception ex) { Log.Write("里程碑出错：" + ex.Message); }
        }

        /// <summary>对一遍，新到的记成「欠着」，一起存上。事件簿里早就有的不欠：状态坏了、从旧的备份恢复、日期往回调过又调回来，都会重新数出来。没存上、事件簿这会儿读不全返回 false。</summary>
        private bool Look(MilestoneCounts c)
        {
            var old = _state.Value;
            var (s, news) = Milestones.Check(old, c, Today);
            if (Milestones.Same(s, old)) return false;
            if (news.Count > 0)
            {
                if (Book() is not { } book) return false;
                foreach (var n in news)
                    if (!Milestones.ByDate(n) && Milestones.Noted(n, book, DayTimeline.DayOf) is DateTime day) n.Day = Milestones.Key(day);
                bool fill = !old.Primed;
                var fresh = fill ? (book.Count > 0 ? new List<MilestoneHit>() : news.ToList()) : news.Where(n => Milestones.Noted(n, book, DayTimeline.DayOf) == null).ToList();
                if (fresh.Count > 0) s.Owed = new MilestoneOwed { Fill = fill, Hits = fresh };
            }
            return Swap(s);
        }

        /// <summary>换上新的状态，存成了才算。</summary>
        private bool Swap(MilestoneState s)
        {
            var old = _state.Value;
            _state.Replace(s);
            if (_state.Save()) return true;
            _state.Replace(old);
            return false;
        }

        /// <summary>事件簿里关于里程碑的；有哪个月读不到是 null（说不准以前记没记过，先不下结论）。</summary>
        private IReadOnlyList<JournalEntry>? Book() =>
            _k.Journal.TryRead(Milestones.Earliest, _k.Clock.Now, e => e.Kind == JournalKinds.Milestone, out var book) ? book : null;

        /// <summary>欠着的记进事件簿（连同奖励），已经有的不再记；没记全返回 false。补齐的只记一条。</summary>
        private bool Note(MilestoneOwed owed)
        {
            if (Book() is not { } book) return false;
            if (owed.Fill) return book.Any(e => e.Data == null) || _k.Journal.TryAdd(JournalKinds.Milestone, $"补上了 {owed.Hits.Count} 枚里程碑");
            // 奖励写在那条事件里，纸条跟着这次真记上的走：一枚只记一次，也就只给一次
            var fresh = new List<string>();
            bool all = owed.Hits.All(n =>
            {
                if (Milestones.Noted(n, book, DayTimeline.DayOf) != null) return true;
                if (!_k.Journal.TryAdd(JournalKinds.Milestone, "里程碑 · " + Milestones.NameOf(n), Milestones.Prize.ToData(new Dictionary<string, string> { ["key"] = n.Key, ["at"] = Num.Format($"{n.At}") }))) return false;
                fresh.Add(Milestones.NameOf(n)!);
                return true;
            });
            if (fresh.Count > 0 && _host.Settings.Quests.Value is { Enabled: true, Notes: true }) _host.Quests?.QueueNote(Milestones.NoteReason(fresh));
            return all;
        }

        /// <summary>弹卡。装上这一版时补齐的只弹一张。</summary>
        private void Announce(MilestoneState s, IReadOnlyList<MilestoneHit> news, bool fill)
        {
            var names = news.Select(n => Milestones.NameOf(n)!).ToList();
            Log.Write($"里程碑：{(fill ? "补上" : "到了")} {string.Join("、", names)}");
            var card = new CornerCard
            {
                Key = "milestone:" + string.Join(",", news.Select(n => Num.Format($"{n.Key}:{n.At}"))),
                Head = fill ? $"补上了 {news.Count} 枚里程碑" : "到了一个里程碑",
                Body = () => Body(names, fill ? null : Since(s, news)),
                LinkText = "去回忆册看看",
                Link = () => MainPanel.Open(_host, MainPanel.Album),
            };
            _host.MW.Dispatcher.BeginInvoke(new Action(() => CornerCards.Show(card)));
        }

        /// <summary>按日子算的那枚：从哪天到哪天。几天没开，补弹出来的写它真正到的那天。</summary>
        private string? Since(MilestoneState s, IReadOnlyList<MilestoneHit> news) =>
            news.LastOrDefault(Milestones.ByDate) is { } hit && Milestones.Day(s.FirstDay) is DateTime first
                ? Num.Format($"从 {first:yyyy-MM-dd} 到{(hit.Day == Milestones.Key(Today) ? "今天" : " " + hit.Day)}") : null;

        internal static StackPanel Body(IReadOnlyList<string> names, string? note)
        {
            var p = new StackPanel();
            foreach (string name in names)
            {
                var line = SettingsTheme.Body(name);
                line.FontWeight = System.Windows.FontWeights.SemiBold;
                p.Children.Add(line);
            }
            if (note != null) p.Children.Add(SettingsTheme.Small(note));
            return p;
        }

        /// <summary>今天是第 N 天、周年：只提一次；记不下来就先不提，免得每句话都带着。</summary>
        private string? TodayLine()
        {
            lock (_sync)
            {
                if (!_state.TryReload() || Milestones.TodayLine(_state.Value, Today) is not string line) return null;
                string day = Milestones.Key(Today);
                _state.Value.Told.Add(day);
                if (_state.Save()) return line;
                _state.Value.Told.Remove(day);
                return null;
            }
        }

        public void Dispose() { }
    }
}
