using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Companion;
using LolisChat.Kernel;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Journal;
using LolisChat.Kernel.Muse;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 小助手（默认关，设置是「errand」节）：关着只聊天；打开以后聊天里能替他办事。
    ///   · 开关管着聊天里所有替他看、查、办的工具（<see cref="ToolRegistry.Errands"/>：看文件、看图、上网、查用量、转去工作台、别的 mod 登记的……），
    ///     说话规矩也跟着换（<see cref="LolisChat.Features.Dialogue.PromptAssembler.RulesFor"/>）；开关一次，提示缓存失效一次；
    ///   · 这个模块自己的几样：打开东西（<see cref="OpenThingTool"/>）、记进收藏（<see cref="AddFavoriteTool"/>）、看屏幕（<see cref="LookScreenTool"/>）、到点叫他（<see cref="SetTimerTool"/>）。关上时没点的卡片作废；
    ///   · 只有他自己开口的那一轮能用，看的是他每一条的原话（<see cref="TurnContext"/>），规矩在 <see cref="OpenRequest"/>、<see cref="ReminderBook"/>；
    ///   · 提醒存在 state\reminders.json；到点以后怎么送到他那儿归 <see cref="NudgeModule"/>。
    /// 这个文件管开关和提醒，打开东西在 ErrandModule.Open.cs，上网查、记收藏在 ErrandModule.Sites.cs，看屏幕在 ErrandModule.Look.cs。
    /// </summary>
    internal sealed partial class ErrandModule : ILolisModule
    {
        private readonly object _sync = new object();
        private readonly ErrandMemo _memo = new ErrandMemo();
        private LolisChatPlugin _host;
        private KernelHost _k;
        private ReminderDesk _desk;

        public string Name => "小助手";

        private ErrandConfig Cfg => _host.Settings.Errand.Value;
        private bool On => Cfg.Enabled;

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            host.ChatTools.Errands = On;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，小助手不启动");
            _desk = new ReminderDesk(new StateFile<ReminderState>(_k.Layout.State("reminders.json"), KernelJson.Settings, m => Log.Write("小助手：" + m), s => s.Items ??= new List<Reminder>()), _k.Clock);
            _memo.Switch(On);
            host.Errand = this;
            host.ExtraRules.Add(() => host.ChatTools.Errands ? ErrandConfig.Rule : null);
            host.ChatTools.Add(new OpenThingTool(this)).Add(new SetTimerTool(this));
            host.Agent?.ToolGate?.SetKeywords(OpenThingTool.ToolName, new[] { "打开", "启动", "开一下", "开下" });
            host.Agent?.ToolGate?.SetKeywords(SetTimerTool.ToolName, new[] { "叫我", "喊我", "提醒", "闹钟", "计时", "定时" });
            StartSites();
            StartLook();
            host.Settings.Errand.Changed += (old, now) =>
            {
                if (old.Enabled != now.Enabled) Switch(now.Enabled);
            };
            host.State.AddFragment(ReminderFragment);
            host.State.AddOneShot(() => On ? _memo.Take() : null);
            host.Events.UserSpoke += t => { if (ErrandIntent.SaysNo(t)) { VoidCard("他说不用了"); _memo.Dropped(); } };
            host.Events.TurnCompleted += CheckClaim;
            _k.Heartbeat.Every("小助手", TimeSpan.FromSeconds(2), _ => Tick(), TimeSpan.FromSeconds(10));
            _k.Console.Register("小助手", "小助手 [开 | 关 | 目录 | 试 他的话 | 真做 他的话 | 提醒 | 定 分钟 备注 | 快进]：拨开关；能打开多少东西；他这么说会直接开、出卡片还是不开（试：只看结果；真做：开着时照做）；列出提醒；定一个；下一个马上到点（测试用）", Debug);
            Log.Write($"小助手：{(On ? "开着" : "关着")}，提醒 {Reminders.Count} 个");
        }

        // ---------------- 开关 ----------------

        private void Switch(bool on)
        {
            _memo.Switch(on);
            _host.ChatTools.Errands = on;
            if (!on)
            {
                VoidCard("小助手关了");
                CloseKept();
                _host.Nudges?.Plain(NudgeBox.TimerTag + ":");   // 提醒留着照响，她写好的那句不要了，备注也不进聊天记录
                AskAboutRest();
            }
            else _host.MW.Dispatcher.BeginInvoke(new Action(() => CornerCards.Close(ErrandCards.RestKey)));   // 又打开了：「剩下的提醒怎么办」不用问了
            _host.RebuildSystemPrompt(on ? "小助手打开了" : "小助手关上了");
        }

        /// <summary>关的时候还有没到点的提醒：问他留着还是都取消。不点就是留着，设置页上随时能取消。</summary>
        private void AskAboutRest()
        {
            var left = Reminders;
            if (left.Count == 0) return;
            _host.MW.Dispatcher.BeginInvoke(new Action(() => { if (!On) CornerCards.Show(ErrandCards.Rest(left, _k.Clock.Now, cancelAll: () =>
            {
                if (left.Count(r => !Cancel(r.Id)) is int failed and > 0) _host.Say($"（有 {failed} 个提醒没能取消，请在设置的「小助手」里再试一次）");
            })); }));
        }

        // ---------------- 提醒 ----------------

        /// <summary>还没到点的提醒（设置页也用）。</summary>
        internal IReadOnlyList<Reminder> Reminders => _desk.Items;

        /// <summary>取消一个。返回 true 就不会再响，重启也不会；false：已经到点说出口了，或者没存上（那它还在）。</summary>
        internal bool Cancel(int id)
        {
            bool ok = _desk.Cancel(id, r => _host.Nudges?.Withdraw(NudgeKey(r.Id)) ?? true);
            Log.Write($"小助手：提醒 #{id} {(ok ? "取消了" : "没取消成（刚好到点了，或者没存上）")}");
            return ok;
        }

        private static string NudgeKey(int id) => NudgeBox.TimerTag + ":" + id.ToString(System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>实况里的一句：她记得自己答应了什么时候叫他。没有提醒、小助手关着（提醒留着照样会响）时不出现。</summary>
        private string ReminderFragment() => !On || _desk.Items.Count == 0 ? null : "他让你到点叫他的：" + _desk.List();

        /// <summary>set_timer：定、取消、看有哪些。返回给她看的结果。</summary>
        internal string Timer(string action, double minutes, string at, string note, string which)
        {
            var turn = _host.Agent.Turn;
            if (!On || turn == null || !turn.FromUser) return "不能用：只有他自己开口让你定的时候才行。";
            var now = _k.Clock.Now;
            var own = turn.Own;
            if (!_desk.Ready) return "没办成：提醒的记录暂时读不到，过一会儿再试。";
            switch (action)
            {
                case "list":
                    return _desk.Items.Count == 0 ? "现在没有提醒。" : "现在有：" + _desk.List();
                case "cancel":
                {
                    if (!own.Any(ErrandIntent.WantsUndo)) return "没有取消：他这次没说要取消，先问他一句。";
                    var hit = _desk.Match(which);
                    if (hit.Count == 0) return _desk.Items.Count == 0 ? "现在没有提醒，不用取消。" : "没有对得上的。现在有：" + _desk.List() + "。问他是哪一个。";
                    if (hit.Count > 1) return "对得上的不止一个：" + string.Join("；", hit.Select(r => ReminderBook.Describe(r, now))) + "。问他取消哪一个。";
                    return Cancel(hit[0].Id) ? "取消了：" + ReminderBook.Describe(hit[0], now) : "没取消成：它可能刚好到点了，也可能没存上。别说已经取消。";
                }
                default:
                {
                    bool wants = own.Any(ErrandIntent.WantsReminder);
                    if (!wants && !(_memo.Asked(now) && own.Any(l => SpokenTime.Durations(l).Count + SpokenTime.Clocks(l, now).Count > 0)))
                        return "没有定：他这次没让你到点叫他。想帮他定就先问一句。";
                    var (due, his, why) = ReminderBook.When(now, own, minutes, at, turn.ReadOutside);
                    if (due == null) { _memo.SetAsked(now); return "没有定：" + why + "。"; }
                    var (made, full) = _desk.Add(due.Value, note);
                    if (made == null) return "没有定：" + full + "。";
                    _memo.SetAsked(null);
                    Log.Write(Num.Format($"小助手：定了提醒 #{made.Id}，{made.Due:HH:mm:ss}（{(his ? "他说的时间" : "她算的时间")}）"));
                    return "定好了：" + ReminderBook.Describe(made, now) + "。" + (his ? "" : "时间是你算的，把几点叫他说清楚，让他核对。");
                }
            }
        }

        private void Tick()
        {
            ExpireCard();
            ExpireKept();
            if (_host.Nudges == null) return;
            // 这一批的提醒：她写的那句、他的备注，从现在起到说出口，中间开关拨过就都不要了，只说现成的
            int batch = _memo.Batch;
            bool on = _memo.Current(batch);
            Func<bool> still = () => _memo.Current(batch);
            int done = _desk.Tick(NudgeDesk.PrepareSeconds,
                soon: r => { if (Line(r, on) is { } line) _host.Nudges.Prepare(NudgeKey(r.Id), r.Due, line, still); },
                handOver: r => _host.Nudges.Due(new NudgeCall
                {
                    Key = NudgeKey(r.Id), Source = "提醒", Tag = NudgeBox.TimerTag, At = r.Due, Text = ReminderBook.Fallback(r), Mood = "招手",
                    // 小助手关着时响的：他写的备注不进聊天记录（关着就不该有小助手的话）
                    HistoryStub = !on ? null : "［系统·提醒｜他让你到点叫他的，到点了" + (r.Note.Length > 0 ? "：" + r.Note : "") + "］", Line = Line(r, on), Still = on ? still : null,
                }, late: (_k.Clock.Now - r.Due).TotalSeconds > NudgeDesk.LateSeconds));
            for (int i = 0; i < done; i++) _k.Journal.Add(JournalKinds.Errand, "到时间提醒了你一次");
        }

        /// <summary>请她按自己的性格说到点那句。小助手关着（留下来的提醒不为它多发请求）、没接模型时返回 null，说现成的。</summary>
        private Func<CancellationToken, Task<(string, string)?>> Line(Reminder r, bool on)
        {
            if (!on || !_host.ModelReady || !_k.World.Current.InCharge) return null;
            return async ct =>
            {
                var reply = await _k.Muse.AskAsync(new MuseRequest(NudgeBox.TimerTag, ReminderBook.Instruction(r)) { Shape = MuseShape.Line, RecentChat = 2, MaxTokens = 300, Matter = Matter.Always }, ct).ConfigureAwait(false);
                if (reply.Ok && !reply.Silent && !string.IsNullOrWhiteSpace(reply.Text)) return (reply.Text, reply.Mood);
                Log.Write("小助手：到点那句没写成（" + (reply.Error ?? "没出声") + "）");
                return null;
            };
        }

        // ---------------- 调试 ----------------

        private string Debug(string[] args)
        {
            string what = args.Length == 0 ? "目录" : args[0], rest = string.Join(" ", args.Skip(1));
            var now = _k.Clock.Now;
            switch (what)
            {
                case "目录":
                    var all = Catalog().Entries;
                    return $"能打开 {all.Count} 样：" + string.Join("、", all.GroupBy(e => e.IsSite ? "网站" : e.KindText).Select(g => $"{g.Key} {g.Count()}"));
                case "开":
                case "关":
                    _host.Settings.Errand.Section.Write(new Dictionary<string, JsonNode> { ["enabled"] = what == "开" });
                    return "小助手" + what + "了";
                case "试":
                case "真做":
                    var name = ErrandIntent.OpenTargets(rest).FirstOrDefault() ?? rest;
                    var d = OpenRequest.Decide(new TurnContext(null, new[] { new UserLine(rest, now) }), name, Catalog(), Trusted);
                    if (what == "真做")
                    {
                        if (!On) return "小助手没开着";
                        if (d.Direct != null) return Launch(_memo.Batch, d.Direct) is var (error, told) && error != null ? error : told ?? "打开了：" + d.Direct.Name;
                        if (d.Why == null) Offer(_memo.Batch, d.Choices);
                    }
                    return d.Direct != null ? $"直接开：{d.Direct.Name}（{d.Direct.KindText}）" : d.Unknown != null && Cfg.LookUp ? "上网查：" + d.Unknown : d.Why != null ? "不开：" + d.Why : "出卡片：" + string.Join("、", d.Choices.Select(c => $"{c.Name}（{c.KindText}）"));
                case "提醒":
                    return Reminders.Count == 0 ? "没有提醒" : _desk.List();
                case "定":
                    if (args.Length < 2 || !double.TryParse(args[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double min)) return "写成：小助手 定 5 泡面";
                    var (made, full) = _desk.Add(now.AddMinutes(min), string.Join(" ", args.Skip(2)));
                    return made == null ? full : "定好了：" + ReminderBook.Describe(made, now);
                case "快进":
                    if (!_desk.Hurry()) return "没有提醒";
                    Tick();
                    return "到点了";
                default: return "不认识：" + what;
            }
        }

        public void Dispose() => _desk?.Close();
    }
}
