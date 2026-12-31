using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Expression;
using LolisChat.Features.Life;
using LolisChat.Kernel;
using LolisChat.Kernel.Journal;
using PetActivity = LolisChat.Kernel.World.PetActivity;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 小计划：每天早上（她醒着、过了 makeFromHour 点）给自己定一到三件小事，本地挑，不花钱。
    /// · 进度：活到时间收工（VPet 的收工事件）、事件簿里的「画作完成」「涂鸦完成」「研究笔记」「小记」「读书」往前推。
    /// · 挑活：自理本地挑时先挑计划里的那件（host.PlanPrefer）；问她挑时带一句计划还剩什么（host.PlanHint）。
    /// · 晚上 reviewHour 点对一下，小结记进事件簿。计划写进实况，她聊天时能提起自己今天想干什么。
    /// 状态 state\day_plan.json。
    /// </summary>
    internal sealed class DayPlanModule : ILolisModule
    {
        private readonly object _sync = new object();
        private readonly Random _rand = new Random();
        private LolisChatPlugin _host;
        private KernelHost _k;
        private string _path;
        private StateFile<DayPlanState> _state;

        public string Name => "小计划";

        private PlanConfig Cfg => _host.Settings.Plan.Value;

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，小计划不启动");
            _path = _k.Layout.State("day_plan.json");
            _state = new StateFile<DayPlanState>(_path, JsonOptions.Data, m => Log.Write("小计划：" + m));

            host.State.AddFragment(() => Cfg.Enabled ? Today(s => DayPlanner.Fragment(s)) : null);
            host.PlanPrefer = (options, level) => Cfg.Enabled ? Today(s => DayPlanner.Prefer(s, options, level)) : null;
            host.PlanStatus = () => Today(s => s.Items.Count == 0 ? "今天没有定（没有她能做的活动）"
                : "今天的计划：" + string.Join("；", s.Items.Select(i => $"{i.Text}（{(i.Done ? "已完成" : i.Target > 1 ? $"{i.Progress}/{i.Target}" : "未完成")}）")) + (s.Review == null ? "" : "。晚上的小结：" + s.Review));
            host.PlanToday = () => Cfg.Enabled ? Today(s => (System.Collections.Generic.IReadOnlyList<string>)s.Items.Select(i => i.Text).ToList()) : null;
            host.PlanHint = () => Cfg.Enabled ? Today(s =>
            {
                var left = s.Items.Where(i => !i.Done).Select(i => i.Text).ToList();
                return left.Count == 0 ? null : "今天的小计划还剩：" + string.Join("、", left);
            }) : null;
            _k.Journal.Added += OnJournal;
            host.Pet.WorkEnded += i =>
            {
                if (i.work == null || i.Reason.ToString() != "TimeFinish") return;
                var done = Locked(s => DayPlanner.NoteActivity(s, SelfCareModule.DisplayName(i.work), _k.Clock.Now));
                if (done == null) lock (_sync) Save();   // 画画、研究干完了几回也要记住
                Finished(done);
            };

            _k.Heartbeat.EveryAsync("小计划", TimeSpan.FromMinutes(1), _ => TickAsync(), TimeSpan.FromSeconds(20));
            _k.Console.RegisterAsync("计划", "计划 [重订 | 对账]：看今天的小计划和进度；重订 = 马上重新定一份，对账 = 马上对一下", async args =>
            {
                string a = args.Length > 0 ? args[0] : "";
                if (a == "重订") await MakeAsync(_k.Clock.Now, force: true).ConfigureAwait(false);
                if (a == "对账") ReviewNow(_k.Clock.Now);
                return Locked(s => s.Items.Count == 0 ? $"{s.Day}：没有计划" : $"{s.Day}：" + string.Join("；", s.Items.Select(i => $"{i.Text}（{(i.Done ? "做完了" : $"{i.Progress}/{i.Target}")}）")) + (s.Review == null ? "" : "\n小结：" + s.Review));
            });
            Log.Write($"小计划就绪：早上 {Cfg.MakeFromHour} 点后定、晚上 {Cfg.ReviewHour} 点对一下，最多 {Cfg.MaxItems} 件，enabled={Cfg.Enabled}" + (_state.Value.Day == DayKey(_k.Clock.Now) ? "；今天的：" + DayPlanner.Line(_state.Value) : ""));
        }

        private static string DayKey(DateTime t) => DayTimeline.DayOf(t).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        private T Locked<T>(Func<DayPlanState, T> f) { lock (_sync) return f(_state.Value); }

        /// <summary>今天的计划（不是今天的当没有）。</summary>
        private T Today<T>(Func<DayPlanState, T> f) where T : class
        {
            lock (_sync) return _state.Value.Day == DayKey(_k.Clock.Now) ? f(_state.Value) : null;
        }

        private async Task TickAsync()
        {
            var cfg = Cfg;
            if (!cfg.Enabled) return;
            var now = _k.Clock.Now;
            string day = DayKey(now);
            bool needMake, needReview;
            lock (_sync)
            {
                if (!_state.TryReload()) return;   // 今天的计划暂时读不到：先不定（不然会再定一份把它盖掉）
                needMake = _state.Value.Day != day;
                needReview = _state.Value.Day == day && _state.Value.Review == null && _state.Value.Items.Count > 0 && now.Hour >= cfg.ReviewHour;
            }
            // 早上定：过了几点、她醒着（睡着的时候不定，醒了再说）
            if (needMake && cfg.TimeToMake(now) && _k.World.Current.Activity != PetActivity.Sleeping) await MakeAsync(now, force: false).ConfigureAwait(false);
            if (needReview) ReviewNow(now);
        }

        private async Task MakeAsync(DateTime now, bool force)
        {
            var cfg = Cfg;
            if (_host.ActivityOptions == null) { Log.Write("小计划：自理没启动，拿不到能干的活，今天不定"); return; }
            var (options, level) = await _host.MW.Dispatcher.InvokeAsync(() => _host.ActivityOptions()).Task.ConfigureAwait(false);
            var paint = _host.Settings.Paint.Value;
            var research = _host.Settings.Outputs.Value;
            var input = new PlanInputs
            {
                Options = options,
                Level = level,
                CanRead = _host.Settings.Bookshelf.Value.Enabled && HasBooks(),
                CanPaint = paint.Source != PaintSource.None,
                PaintWorks = paint.Works ?? new System.Collections.Generic.List<string>(),
                CanResearch = research.Enabled,
                ResearchWorks = research.Works ?? new System.Collections.Generic.List<string>(),
                Recent = RecentActivities(now),
                Scheduled = _host.Timetable?.ActsToday() ?? System.Array.Empty<string>(),
            };
            var items = DayPlanner.Make(input, cfg.MaxItems, _rand);
            DayPlanState made;
            lock (_sync)
            {
                if (!force && _state.Value.Day == DayKey(now)) return;   // 等 UI 线程的时候别处已经定了
                _state.Replace(new DayPlanState { Day = DayKey(now), Items = items, MadeAt = now });
                made = _state.Value;
                Save();
            }
            if (items.Count == 0) { Log.Write("小计划：今天能干的活一件都没有，画画、研究、书架也都关着，不定了"); return; }
            Log.Write("小计划：今天定了 " + DayPlanner.Line(made));
            _host.Note("life", "小计划 · " + DayPlanner.Line(made));
        }

        private void ReviewNow(DateTime now)
        {
            string review;
            int done, total;
            lock (_sync)
            {
                if (_state.Value.Items.Count == 0) return;
                review = _state.Value.Review = DayPlanner.Review(_state.Value);
                done = _state.Value.Items.Count(i => i.Done);
                total = _state.Value.Items.Count;
                Save();
            }
            Log.Write("小计划：晚上对一下，" + review);
            _host.Note(done == total ? "ok" : "life", $"对小计划 · 做完 {done}/{total} 件");
        }

        /// <summary>事件簿里来了一笔：画完了、研究笔记写好了、读了一页书，推一下对应的那件。</summary>
        private void OnJournal(JournalEntry e)
        {
            PlanKind? kind = e.Kind switch
            {
                "note.paint" when (e.Text ?? "").StartsWith("画作完成", StringComparison.Ordinal) || (e.Text ?? "").StartsWith("涂鸦完成", StringComparison.Ordinal) => PlanKind.Paint,
                "note.ok" when (e.Text ?? "").StartsWith("研究笔记", StringComparison.Ordinal) || (e.Text ?? "").StartsWith("小记 · ", StringComparison.Ordinal) => PlanKind.Research,
                "note.life" when (e.Text ?? "").StartsWith("读书", StringComparison.Ordinal) => PlanKind.Read,
                _ => null,
            };
            if (kind == null || !Cfg.Enabled) return;
            var done = Locked(s => s.Day == DayKey(e.At) ? DayPlanner.Note(s, kind.Value, e.At) : null);
            lock (_sync) Save();   // 进度变了也存（「读两页书」读完一页就重启，不能归零），不只是做完的时候
            Finished(done);
        }

        /// <summary>做完一件：存盘，记一笔。</summary>
        private void Finished(PlanItem done)
        {
            if (done == null) return;
            lock (_sync) Save();
            Log.Write("小计划：做完「" + done.Text + "」");
            _host.Note("ok", "小计划 · 做完「" + done.Text + "」");
        }

        private bool HasBooks()
        {
            try
            {
                string dir = _host.Settings.Bookshelf.Value.Dir;
                dir = string.IsNullOrWhiteSpace(dir) ? Path.Combine(LolisChatPlugin.WorkspaceDir(), "书架") : Environment.ExpandEnvironmentVariables(dir.Trim());
                // 和翻书用同一个认法（书架顶层的 .txt / .md，不算「书架说明」）：新装只有说明文件时不排读书
                return Bookshelf.Books(dir).Count > 0;
            }
            catch { return false; }
        }

        /// <summary>最近两天干完的活（事件簿里「完成 · 活名」）：定计划时尽量换换口味。</summary>
        private System.Collections.Generic.HashSet<string> RecentActivities(DateTime now)
        {
            var set = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var e in _k.Journal.Read(now.AddDays(-2), now, x => x.Kind == "note.life" && (x.Text ?? "").StartsWith("完成 · ", StringComparison.Ordinal)))
                    set.Add(e.Text.Substring("完成 · ".Length).Trim());
            }
            catch { }
            return set;
        }

        private void Save() => _state.Save();

        public void Dispose() { }
    }
}
