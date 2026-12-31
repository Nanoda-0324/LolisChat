using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Kernel;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Muse;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 番茄钟（规矩在 <see cref="FocusTimer"/>，设置是「focus」节）：/专心、菜单栏「专心计时」、设置页那张卡开始和停下。
    ///   · 专心时她安静（设置开着的话）：只撤掉自己设的那次安静，他自己设的「安静一会儿」不动
    ///   · 到点：她按自己的性格叫他歇会儿 / 叫他回来（灵感服务一句，提前想好；没想好就说现成的），配个动作；怎么保证他看得到归到点提醒管
    ///   · 每专心完一轮记进事件簿（「她的一天」看得到）；实况里写着他在专心还是在歇
    /// 状态存在 state\focus.json，重启接着走。每 5 秒看一次到没到点。
    /// </summary>
    internal sealed class FocusModule : ILolisModule
    {
        private const string Tag = NudgeBox.FocusTag;
        private LolisChatPlugin _host;
        private KernelHost _k;
        private FocusDesk _desk;
        private DateTime? _ourHush;   // 我们设的那次安静到几点（撤的时候只撤这个）

        public string Name => "专心计时";

        private FocusConfig Cfg => _host.Settings.Focus.Value;
        private string StatePath => _k.Layout.State("focus.json");
        // 我们设的那次安静到几点也要存盘：重启后他提前停了专心，才知道该撤哪一次（他自己另设的更晚的不动）
        private string HushPath => _k.Layout.State("focus_hush.txt");

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，专心计时不启动");
            Load();
            host.Focus = this;
            host.State.AddFragment(_desk.Fragment);
            host.Settings.Focus.Changed += OnChanged;
            _k.Heartbeat.Every("专心计时", TimeSpan.FromSeconds(5), _ => Tick(), TimeSpan.FromSeconds(5));
            _k.Console.Register("专心", "专心 [番茄 | 分钟数 | 停 | 快进]：番茄钟（默认，在跑就停下）、只专心一次几分钟、停下；快进 = 这一段马上到点（测试用）", args =>
            {
                string a = string.Join(" ", args).Trim();
                if (a == "快进")
                {
                    if (!_desk.Hurry()) return "没在专心";
                    Tick();
                    return "到点了：" + (Describe() ?? "这次结束了");
                }
                return Run(a);
            });
            var s = _desk.State;
            Log.Write($"专心计时就绪：番茄钟 {Cfg.WorkMinutes:0}+{Cfg.RestMinutes:0} 分钟，每 {Cfg.LongEvery} 轮长休息 {Cfg.LongRestMinutes:0} 分钟"
                + (s.Running ? $"；接着上次：{Describe()}" : ""));
        }

        /// <summary>给他看的一句；没在跑是 null。</summary>
        public string Describe() => _desk.Describe();

        public bool Running => _desk.State.Running;

        /// <summary>
        /// /专心、菜单、设置页的入口：空 = 番茄钟（在跑就停下）、「停」、数字 = 只专心那么多分钟。
        /// 她当场说一句（不调模型），开始专心时给他加个油。返回她说的那句；认不出说的是提示。
        /// </summary>
        public string Run(string arg)
        {
            string line = Go(arg, out bool started);
            _host.Say(line, started ? "加油" : null);
            return line;
        }

        private string Go(string arg, out bool started)
        {
            started = false;
            var p = FocusTimer.ParseArg(arg);
            if (p == null) return "（/专心 后面填分钟数（5~180）或「停」，不填就开始番茄钟）";
            var (kind, minutes) = p.Value;
            string line;
            if (kind == "stop" || (kind == "pomodoro" && Running))
            {
                if (_desk.Stop(() => _host.Nudges?.Withdraw(Tag) ?? true) is not FocusState s) return "现在没在专心呀。";
                line = (s.DoneRounds > 0 ? $"好，这次专心了 {s.DoneRounds} 轮，辛苦啦。" : "好，不计时了。") + (_desk.Saved ? "" : "（未能保存，现在关闭 VPet 的话，下次打开可能又会接着计时）");
                Log.Write($"专心计时：停下（专心完 {s.DoneRounds} 轮）");
            }
            else if (kind == "pomodoro")
            {
                _desk.StartPomodoro(Cfg);
                line = $"好，专心 {Cfg.WorkMinutes:0} 分钟，我不吵你。" + Unsaved;
                Log.Write($"专心计时：开番茄钟（{Cfg.WorkMinutes:0}+{Cfg.RestMinutes:0}）");
            }
            else
            {
                _desk.StartSingle(minutes);
                line = $"好，专心 {minutes:0} 分钟，到点叫你。" + Unsaved;
                Log.Write($"专心计时：专心一次 {minutes:0} 分钟");
            }
            started = Running;
            SyncHush();
            return line;
        }

        private string Unsaved => _desk.Saved ? "" : "（未能保存，中途关闭 VPet 的话，这次不会接着计时）";

        private void Tick()
        {
            var c = Cfg;
            // 快到点了：提前把那句想好，到点就能说
            if (_host.Nudges != null && _desk.Soon(c, NudgeDesk.PrepareSeconds) is var (next, at) && Line(next) is { } line) _host.Nudges.Prepare(Tag, at, line);
            var e = _desk.Tick(c, Call, (call, late) => _host.Nudges?.Due(call, late) ?? true);
            if (e == null) return;
            SyncHush();
            if (e.Kind is FocusEventKind.WorkDone or FocusEventKind.SingleDone)
                _k.Journal.Add(JournalKinds.Focus, $"专心 · {e.Minutes:0} 分钟" + (e.Kind == FocusEventKind.WorkDone ? $"（番茄钟第 {e.Round} 轮）" : ""),
                    new System.Collections.Generic.Dictionary<string, string> { ["minutes"] = e.Minutes.ToString("0", System.Globalization.CultureInfo.InvariantCulture), ["round"] = e.Round.ToString(System.Globalization.CultureInfo.InvariantCulture) });
            Log.Write(e.Kind == FocusEventKind.Expired ? $"专心计时：VPet 关着错过了点，这次算结束（专心完 {e.DoneRounds} 轮），用卡片说一声"
                : $"专心计时：{e.Kind} 第 {e.Round} 轮 → {(e.Next == FocusPhase.None ? "结束" : e.Next + " " + e.NextMinutes.ToString("0") + " 分钟")}");
        }

        /// <summary>
        /// 专心时她安静：专心段开始时安静到这一段结束（他自己已经安静到更晚就不动）；不在专心了就把我们设的那次撤掉。
        /// </summary>
        private void SyncHush() { lock (_hushing) SyncHushLocked(); }

        private readonly object _hushing = new object();   // 菜单、斜杠指令、心跳都会来

        /// <summary>专心中途改了设置：安静马上跟着开关走；时长、轮数、「她说一句」变了，按旧设置备好的那句就不要了，到点前会重新想。</summary>
        private void OnChanged(FocusConfig old, FocusConfig now)
        {
            if ((old.WorkMinutes, old.RestMinutes, old.LongRestMinutes, old.LongEvery, old.HerLines) != (now.WorkMinutes, now.RestMinutes, now.LongRestMinutes, now.LongEvery, now.HerLines)) _host.Nudges?.Plain(Tag);
            SyncHush();
        }

        private void SyncHushLocked()
        {
            var hush = _k.Hush;
            var s = _desk.State;
            if (s.Focusing && Cfg.Quiet)
            {
                if (hush.Until is DateTime u && u >= s.Until && _ourHush != u) return;   // 他自己安静到更晚：不动
                hush.To(s.Until);
                SetOurHush(s.Until);
            }
            else if (_ourHush != null)
            {
                if (hush.Until == _ourHush) hush.Stop();
                SetOurHush(null);
            }
        }

        private void SetOurHush(DateTime? until)
        {
            if (_ourHush == until) return;
            _ourHush = until;
            try
            {
                if (until == null) File.Delete(HushPath);
                else AtomicFile.Write(HushPath, until.Value.ToString("o", System.Globalization.CultureInfo.InvariantCulture));
            }
            catch (Exception ex) { Log.Write("专心计时：安静的记录没存上 " + ex.Message); }
        }

        /// <summary>到点那一句：他自己定的闹钟，怎么送到他那儿归 <see cref="NudgeModule"/> 管。</summary>
        private NudgeCall Call(FocusEvent e, DateTime at)
        {
            string fallback = FocusTimer.Fallback(e);
            return new NudgeCall
            {
                Key = Tag, Source = "专心计时", Tag = Tag, At = at, Text = fallback, Mood = FocusTimer.Action(e),
                HistoryStub = "［系统·专心计时｜" + fallback + "］", Line = Line(e),
            };
        }

        /// <summary>请她写那一句；设置关着、没接模型时返回 null（说现成的）。</summary>
        private Func<CancellationToken, Task<(string, string)?>> Line(FocusEvent e)
        {
            if (e.Kind == FocusEventKind.Expired || !Cfg.HerLines || !_host.ModelReady || !_k.World.Current.InCharge) return null;
            return async ct =>
            {
                var r = await _k.Muse.AskAsync(new MuseRequest(Tag, FocusTimer.Instruction(e)) { Shape = MuseShape.Line, RecentChat = 4, MaxTokens = 300, Matter = Matter.Always }, ct).ConfigureAwait(false);
                if (r.Ok && !r.Silent && !string.IsNullOrWhiteSpace(r.Text)) return (r.Text, r.Mood);
                Log.Write("专心计时：她那句没写成（" + (r.Error ?? "没出声") + "）");
                return null;
            };
        }

        private void Load()
        {
            try
            {
                if (File.Exists(HushPath) && DateTime.TryParse(File.ReadAllText(HushPath).Trim(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var h)) _ourHush = h;
            }
            catch (Exception ex) { Log.Write("专心计时：上次让她安静到几点读不出来 " + ex.Message); }
            _desk = new FocusDesk(new StateFile<FocusState>(StatePath, KernelJson.Settings, m => Log.Write("专心计时：" + m)), _k.Clock);
        }

        public void Dispose()
        {
            try { _host.Settings.Focus.Changed -= OnChanged; } catch { }
            _desk?.Close();
        }
    }
}
