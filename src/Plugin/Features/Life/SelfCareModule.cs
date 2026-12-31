using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Life;
using LolisChat.Kernel;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.World;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;
using LolisChat.Kernel.Time;
using PetActivity = LolisChat.Kernel.World.PetActivity;   // VPet 也有一个同名的 PetActivity

namespace LolisChat.Plugin
{
    /// <summary>
    /// 自理：她闲着时自己找事做（别的自理 mod 在加载时让路，只播报不挑活；名单在设置里，默认是创意工坊的 SelfCare）。三层：
    ///   1. 她知道：实况挂「你正在学：学书法（自己想做的，大概还要 12 分钟）」；干完的结算由陪伴那边记。
    ///   2. 她能动手：start_activity / stop_activity 两个工具。
    /// 自己去工作、学习要有 VPet 日程表里签的套餐（<see cref="WorkPasses"/>，把关在 <see cref="StartOption"/>）；没签的来问他，见 SelfCareModule.Ask.cs。
    ///   3. 她自己挑：按设置里「选活动时问她的比例」（0 = 从不问）问她一句挑哪件（灵感服务的办事请求，不出声、不进聊天，
    ///      每天有上限；当前聊天接口不是 LolisChat、或正在对话时，退回本地按心情随机挑）。
    /// 每 5 秒（心跳）看一眼世界快照：夜间窗口、生病、饿/渴、他刚说过话、别的自理 mod 在加载时不挑。
    /// 本地挑活跟聊天接口无关（这是桌宠本体的行为）；只有交给模型那一步要求当前接口是 LolisChat。
    /// </summary>
    internal sealed partial class SelfCareModule : ILolisModule
    {
        private const int TickSeconds = 5;
        public const string TurnTag = "selfcare";

        private LolisChatPlugin _host;
        private SelfCareConfig _cfg => _host.Settings.SelfCare.Value.During(_k?.Hours.Here);
        private DateTime _lastYieldCheck = DateTime.MinValue;
        private string _yielding;
        private readonly SelfCareLogic _logic = new SelfCareLogic();
        private readonly Random _rand = new Random();
        private KernelHost _k;
        private int _modelRunning;
        private string _statePath;

        public string Name => "自理";
        internal LolisChatPlugin Host => _host;
        internal IMainWindow MW => _host.MW;

        public void RegisterTools(ToolRegistry tools)
        {
            tools.Add(new StartActivityTool(this)).Add(new StopActivityTool(this));
        }

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，自理不启动");
            _statePath = _k.Layout.State("selfcare.json");
            LoadModelUse();
            host.Settings.SelfCare.Changed += (_, c) => Log.Write($"自理：配置已更新，问她挑活={c.ModelPickChance:P0}，歇 {c.RestMinMinutes}~{c.RestMaxMinutes} 分钟，enabled={c.Enabled}");

            host.Events.UserSpoke += _ => _logic.NoteUserSpoke(_k.Clock.Now);
            host.OwnActivityRunning = () => _logic.OwnActivity;
            host.OwnActivityStarting = () => _logic.OwnStart;
            host.AloneActivityStarting = () => _logic.AloneStart;
            // 小计划只定她去得成的：自己能去的，加上能来问他的
            host.ActivityOptions = () => (Mine(_cfg.AskToWork), MW.Core.Save.Level);
            host.AllActivities = () => (Options(), MW.Core.Save.Level);
            host.GoPlanned = GoPlannedAsync;
            host.PlannedAgreed = Nodded;
            host.StopActivity = StopCurrent;
            host.State.AddFragment(() => _logic.Fragment(_k.Clock.Now, MW.Main.State == Main.WorkingState.Work));

            void OnStart(GraphHelper.Work w)
            {
                _logic.OnWorkStart(DisplayName(w), KindOf(w), w?.Time ?? 0, _k.Clock.Now);
                SyncCharge();
                _ask.Went();
                ForgetAsking("她去忙别的了");
            }
            host.Pet.WorkStarted += OnStart;
            _k.Console.Register("开活", "开活 <活名> [不加倍]：马上开一件活（正在干别的先停）", args => StartNow(string.Join(" ", args)));
            _k.Console.RegisterAsync("挑活", "挑活 [问她]：不等歇够，马上按规矩挑一件（默认本地挑；加「问她」交给她挑，花一个后台小请求）", async args =>
                await PickAsync(_k.Clock.Now, askModel: args.Length > 0 && args[0].Contains("问"), byUser: true).ConfigureAwait(false) ?? "她现在不闲着（在干活、睡觉或出门），没挑");
            host.Pet.WorkEnded += _ => { _logic.OnWorkEnd(); SyncCharge(); };
            StartAsking();
            if (host.Pet.Current is GraphHelper.Work now) OnStart(now);   // 启动时已经在干活（VPet 存档恢复）：先记上，来源算"不是你挑的"

            _k.Heartbeat.EveryAsync("自理", TimeSpan.FromSeconds(TickSeconds), _ => TickAsync(), TimeSpan.FromSeconds(TickSeconds));
            Log.Write($"自理就绪：歇 {_cfg.RestMinMinutes}~{_cfg.RestMaxMinutes} 分钟挑一件，问她挑活={(_cfg.ModelPickChance > 0 ? $"{_cfg.ModelPickChance:P0} 的时候（每天最多 {_cfg.ModelPickDailyCap} 次）" : "不问，全部本地挑")}，"
                + $"自动倍率={_cfg.AutoDouble}，enabled={_cfg.Enabled}");
        }

        /// <summary>心跳每 5 秒一次：按世界快照判断该不该挑；该挑了就去挑（同一时间只挑一件）。</summary>
        private async Task TickAsync()
        {
            try
            {
                var now = _k.Clock.Now;
                CheckYield(now);
                var w = _k.World.Current;
                WatchAsking(now, w);
                if (_host.Pose?.Staying != null) return;   // 正蹲着：等她起来再说，别从地上直接拽去干活
                bool schedule = await MW.Dispatcher.InvokeAsync(() => { SyncCharge(); return MW.ScheduleTask?.IsOn == true; }).Task.ConfigureAwait(false);
                var env = new SelfCareEnv
                {
                    YieldingTo = _yielding,
                    ScheduleOn = schedule,
                    HoursOff = _k.Hours.Here?.Activity == false,
                    Night = _host.Settings.Night.Value.InWindow(now),
                    PetState = w.Activity switch { PetActivity.Idle => "Nomal", PetActivity.Sleeping => "Sleep", PetActivity.Traveling => "Travel", PetActivity.Other => "Other", _ => "Work" },
                    Mode = w.Mode ?? "Nomal",
                    FoodRatio = w.Food < 0 ? 1 : w.Food,
                    DrinkRatio = w.Drink < 0 ? 1 : w.Drink,
                };
                var d = _logic.Tick(_cfg, now, env);
                if (d.Log != null) Log.Write("自理：" + d.Log);
                if (!d.Pick || Volatile.Read(ref _modelRunning) == 1 || _ask.Asking != null) return;
                bool askModel = w.InCharge && !_host.Agent.Busy && !_logic.PreferLocal(_cfg);
                await PickAsync(now, askModel).ConfigureAwait(false);
            }
            catch (Exception ex) { Log.Write("自理异常：" + ex.Message); }
        }

        /// <summary>
        /// 挑一件：askModel 就交给她自己挑（后台，不等），否则本地按心情挑一件马上开。
        /// 快照最多晚 3 秒：真开工前在 UI 线程上再看一眼她是不是还闲着。返回结果（她不闲着返回 null）。
        /// </summary>
        private async Task<string> PickAsync(DateTime now, bool askModel, bool byUser = false)
        {
            List<ActOption> opts = null; int level = 0; double feel = 1;
            bool mayAsk = MayAsk(now);
            bool idle = await MW.Dispatcher.InvokeAsync(() =>
            {
                if (Busy() != null) return false;
                SchedulePass.Renew(MW);
                opts = SelfCareLogic.Before(Mine(mayAsk), _host.NextPlanned?.Invoke())   // 日程上的下一件快到了：来不及干完的不挑
                    .Where(o => _host.Crafts?.Held(o.Name) == null).ToList();   // 时段内停用了画画、研究：去了也什么都没有，不挑
                level = MW.Core.Save.Level; feel = FeelingRatio();
                return true;
            }).Task.ConfigureAwait(false);
            if (!idle || (!byUser && _cfg.HoursOff)) return null;

            // 确认她闲着、真要发请求了才占今天的次数（存盘：重启后接着算）
            now = _k.Clock.Now;
            if (!byUser && askModel) askModel = _logic.WantModel(_cfg, now);
            if (askModel && opts.Any(o => o.LevelLimit <= level) && TryUseModel(now, byUser))
            {
                _logic.NotePicked(now, true);
                AskModel(opts, level, feel, now, byUser);
                return "交给她自己挑了，结果看日志";
            }
            return await PickLocalAsync(now, opts, level, feel, byUser: byUser).ConfigureAwait(false);
        }

        private async Task<string> PickLocalAsync(DateTime now, List<ActOption> opts, int level, double feel, DateTime? askedAt = null, bool byUser = false)
        {
            // 从挑活请求那边转过来的（预算不够改本地挑）：请求在路上时他来说话、或者自理被关了，就不挑了
            if (askedAt is DateTime at && !_logic.StillWanted(_cfg, at, _k.Clock.Now, byUser)) { _logic.NotePicked(_k.Clock.Now, false); Log.Write("自理：挑活请求回来时他在说话或自理关了，这次不挑"); return "不挑了"; }
            // 小计划里还没做的那件先来；没有再按心情挑
            ActOption planned = null;
            try { planned = _host.PlanPrefer?.Invoke(opts, level); } catch (Exception ex) { Log.Write("自理：问小计划出错 " + ex.Message); }
            // 他在放歌、歌舞应援开着：先去「\应援/」
            var cheer = planned == null && MusicOn() ? SelfCareLogic.MusicPick(opts, level, true, _cfg) : null;
            var o = planned ?? cheer ?? SelfCareLogic.Choose(opts, level, feel, _host.Settings.Needs.Value.PlayBelow, _rand);
            if (o == null) { _logic.NotePicked(now, false); Log.Write("自理：等级够的活一件都没有，10 分钟后再看"); return "等级够的活一件都没有"; }
            if (!AllowedNow(o, byUser)) { _logic.NotePicked(now, false); return "不挑了"; }
            if (await AskFirstAsync(o, now).ConfigureAwait(false) is string asked) return asked;
            string how = null;
            bool ok = await MW.Dispatcher.InvokeAsync(() => Busy() == null && AllowedNow(o, byUser) && StartOption(o, ActSource.Self, out how)).Task.ConfigureAwait(false);
            if (ok) _logic.ResetRests();
            _logic.NotePicked(now, ok);
            string line = ok ? $"自己去{SelfCareLogic.KindName(o.Kind)}「{o.Name}」{how}" + (planned != null ? "（照小计划）" : cheer != null ? "（你在放歌）" : "") : $"想去「{o.Name}」但 VPet 没让开工，10 分钟后再试";
            Log.Write("自理：" + line);
            return line;
        }

        private bool AllowedNow(ActOption o, bool byUser) => byUser || (!_cfg.HoursOff && _host.Crafts?.Held(o.Name) == null);

        /// <summary>
        /// 第三层：让她自己决定去干什么（或者接着歇）。灵感服务的办事请求：不进聊天历史、不出气泡——
        /// 做事和说话分开：她可以一声不吭就去干活；想说话由开口欲那边决定。
        /// 只给一句规矩 + 能做的活（system）、时间和心情（user）：不带人设、聊天、工具，最多回十几个字。
        /// </summary>
        private void AskModel(List<ActOption> opts, int level, double feel, DateTime askedAt, bool byUser)
        {
            Interlocked.Exchange(ref _modelRunning, 1);
            Log.Write($"自理：闲着了，交给她自己挑（今日第 {_logic.ModelPicksToday} 次，不出声）");
            Task.Run(async () =>
            {
                try
                {
                    string prompt = SelfCareLogic.ModelPrompt(_k.Clock.Now, feel);
                    try { if (_host.PlanHint?.Invoke() is string plan) prompt += "；" + plan; } catch { }
                    if (MusicOn() && _cfg.CheerWithMusic && SelfCareLogic.Find(opts, SelfCareLogic.CheerWork) != null) prompt += $"；他在放歌，想跟着跳的话可以去「{SelfCareLogic.CheerWork}」";
                    var r = await _k.Muse.AskAsync(MuseRequest.Errand(TurnTag, SelfCareLogic.SilentSystem(opts, level), prompt, 200, matter: Matter.Always)).ConfigureAwait(false);
                    if (!r.Ok)
                    {
                        if (r.OverBudget || r.Skipped || r.Unfinished) { Log.Write("自理：" + r.Error + "，这次本地挑"); await PickLocalAsync(_k.Clock.Now, opts, level, feel, askedAt, byUser).ConfigureAwait(false); }
                        else { _logic.NotePicked(_k.Clock.Now, false); Log.Write("自理：模型挑活失败，10 分钟后再看：" + r.Error); }
                        return;
                    }
                    var pick = SelfCareLogic.ParsePick(opts, level, r.Text);
                    if (pick != null && (!_logic.StillWanted(_cfg, askedAt, _k.Clock.Now, byUser) || !AllowedNow(pick, byUser)))
                    {
                        _logic.NotePicked(_k.Clock.Now, false);
                        Log.Write($"自理：她挑了「{pick.Name}」，但请求在路上时他来说话或自理关了，不开了");
                        return;
                    }
                    if (pick != null && await AskFirstAsync(pick, _k.Clock.Now).ConfigureAwait(false) != null) return;
                    if (pick != null)
                    {
                        string how = null;
                        bool idle = true;
                        bool ok = await MW.Dispatcher.InvokeAsync(() => (idle = Busy() == null) && AllowedNow(pick, byUser) && StartOption(pick, ActSource.Model, out how)).Task.ConfigureAwait(false);
                        Log.Write(ok ? $"自理：她挑了{SelfCareLogic.KindName(pick.Kind)}「{pick.Name}」{how}" : idle ? $"自理：她挑了「{pick.Name}」，但 VPet 没让开工" : $"自理：她挑了「{pick.Name}」，但这会儿已经不闲着了");
                    }
                    else Log.Write("自理：她回「" + Txt.Brief(r.Text, 20) + "」，没开活");
                    bool working = await MW.Dispatcher.InvokeAsync(() => MW.Main.State == Main.WorkingState.Work).Task.ConfigureAwait(false);
                    if (working) _logic.ResetRests();
                    else
                    {
                        _logic.RestFor(_k.Clock.Now, _cfg.ModelRestMinutes);
                        Log.Write($"自理：她决定先歇着，{_cfg.ModelRestMinutes:0} 分钟后本地挑一件给她");
                    }
                }
                catch (Exception ex) { _logic.NotePicked(_k.Clock.Now, false); Log.Write("自理：模型挑活失败，10 分钟后再看：" + ex.Message); }
                finally { Interlocked.Exchange(ref _modelRunning, 0); }
            });
        }

        /// <summary>他在放歌，而且「歌舞应援」开着（它才有「\应援/」这件活）。</summary>
        private bool MusicOn() => _k.World.Current.Song != null && _k.Partners.Has(PartnerKeys.Cheer);

        // ---------------- 给工具和自己用的 VPet 操作（都要在 UI 线程上调） ----------------

        internal List<ActOption> Options()
        {
            MW.Main.WorkList(out var ws, out var ss, out var ps);
            var list = new List<ActOption>();
            void AddAll(List<GraphHelper.Work> src, ActKind k)
            {
                if (src == null) return;
                foreach (var w in src)
                    if (w != null) list.Add(new ActOption { Kind = k, Name = DisplayName(w), LevelLimit = w.LevelLimit, Minutes = w.Time, Tag = w });
            }
            AddAll(ws, ActKind.Work);
            AddAll(ss, ActKind.Study);
            AddAll(ps, ActKind.Play);
            return list;
        }

        /// <summary>她自己挑活时摆出来的：没签套餐的，能去问他才算上；不让她自己画画、翻资料，那两样就不算。</summary>
        private List<ActOption> Mine(bool mayAsk)
        {
            var all = Options().Where(o => _cfg.OwnHobbies || !Hobbies.Is(o.Name));
            return mayAsk ? all.ToList() : SchedulePass.Read(MW).Allowed(all);
        }

        /// <summary>挑活时看的心情。她低落着、心情被压住时当它是满的：玩了也涨不上去，不然会一直挑玩的。</summary>
        internal double FeelingRatio()
        {
            if (_host.FeelingPress is { On: true }) return 1;
            var s = MW.Core.Save;
            return s.FeelingMax > 0 ? s.Feeling / s.FeelingMax : 1;
        }

        /// <summary>手上这件是她自己跑去干的工作、学习：照套餐抽成；别的不抽。界面线程上调，随时可以再调。</summary>
        private void SyncCharge() => SchedulePass.Charge(MW, _logic.OnOwnAccord && MW.Main.State == Main.WorkingState.Work);

        /// <summary>
        /// 开工。how 给日志/工具结果用（如「×13」），没开成时是为什么（VPet 没让开就是空的）。
        /// 没人点头、她自己要开的工作和学习在这里查套餐：不管从哪条路来，没有就不开。
        /// </summary>
        internal bool StartOption(ActOption o, ActSource src, out string how, bool allowDouble = true)
        {
            how = "";
            if (SelfCareLogic.Automatic(src) && SchedulePass.Read(MW).WhyNot(o.Kind, o.LevelLimit) is string no) { how = no; return false; }
            var w = (GraphHelper.Work)((GraphHelper.Work)o.Tag).Clone();
            if (_cfg.AutoDouble && allowDouble)
            {
                int n = SelfCareLogic.Multiplier(MW.Core.Save.Level, w.LevelLimit);
                if (n > 1)
                {
                    var dw = w.Double(n);
                    if (dw != null && !dw.IsOverLoad()) { w = dw; how = "×" + n; }
                }
            }
            _logic.SetPendingSource(src);
            bool ok = MW.Main.StartWork(w);
            if (!ok) _logic.ClearPendingSource();
            return ok;
        }

        /// <summary>调试：马上开一件活（「学画画 nodouble」/「学画画 不加倍」）。正在干别的先停；睡觉、出门时不开。返回结果。</summary>
        internal string StartNow(string raw)
        {
            bool noDouble = raw.Contains("nodouble") || raw.Contains("不加倍");
            string name = raw.Replace("nodouble", "").Replace("不加倍", "").Trim();
            if (name.Length == 0) return "开哪件活？";
            return MW.Dispatcher.Invoke(() =>
            {
                if (MW.Main.State == Main.WorkingState.Sleep || MW.Main.State == Main.WorkingState.Travel) return "她在睡觉或旅行，没开（睡着就先「叫醒」）";
                // 先确认这件活有、等级够，再停手上的（输错名字不该把正在干的停掉）
                var o = SelfCareLogic.Find(Options(), name, null);
                if (o == null) return $"没找到「{name}」";
                if (o.LevelLimit > MW.Core.Save.Level) return $"「{o.Name}」要 {o.LevelLimit} 级，她现在 {MW.Core.Save.Level} 级";
                if (MW.Main.State == Main.WorkingState.Work) { string was = CurrentDescription(); StopCurrent(); Log.Write("调试：开活，先停了手上的 " + was); }
                // 他打的命令，算他让干的：夜里也干完，不会马上被叫去睡
                return StartOption(o, ActSource.Other, out string how, allowDouble: !noDouble) ? $"开了「{o.Name}」{how}（{o.Minutes} 分钟{(how.Length > 0 ? "，再乘倍率" : "")}）" : $"「{o.Name}」没开起来（VPet 不让）";
            });
        }

        private sealed class ModelUseState { public string Day { get; set; } = ""; public int Count { get; set; } }

        private StateFile<ModelUseState> _modelUse;

        private void LoadModelUse()
        {
            _modelUse = new StateFile<ModelUseState>(_statePath, JsonOptions.Data, m => Log.Write("自理：今天问过几次 " + m));
            _logic.RestoreModelUse(_modelUse.Value.Day, _modelUse.Value.Count);
        }

        // 挑活次数和其他后台请求分开算，先记好这一次。读写失败时仍能本地挑。
        private bool TryUseModel(DateTime now, bool byUser)
        {
            lock (_modelUse)
            {
                if (!_modelUse.TryReload()) return false;
                var before = _modelUse.Value;
                _logic.RestoreModelUse(before.Day, before.Count);
                if (!_logic.UseModel(_cfg, now, byUser)) return false;
                var (day, count) = _logic.ModelUse;
                _modelUse.Replace(new ModelUseState { Day = day, Count = count });
                if (_modelUse.Save()) return true;
                _modelUse.Replace(before);
                _logic.RestoreModelUse(before.Day, before.Count);
                return false;
            }
        }

        internal bool StopCurrent()
        {
            if (MW.Main.State != Main.WorkingState.Work) return false;
            MW.Main.WorkTimer.Stop(null, WorkTimer.FinishWorkInfo.StopReason.MenualStop);
            return true;
        }

        internal string CurrentDescription() => _logic.Fragment(_k.Clock.Now, true) ?? "某件活";

        internal static string DisplayName(GraphHelper.Work w)
        {
            if (w == null) return "某件活";
            return !string.IsNullOrWhiteSpace(w.NameTrans) ? w.NameTrans : w.Name;
        }

        private static ActKind? KindOf(GraphHelper.Work w) => w?.Type switch
        {
            GraphHelper.Work.WorkType.Work => ActKind.Work,
            GraphHelper.Work.WorkType.Study => ActKind.Study,
            GraphHelper.Work.WorkType.Play => ActKind.Play,
            _ => null,
        };

        // ---------------- 配置 / 检测 ----------------

        /// <summary>每分钟看一眼：让路名单上的 mod 有没有在加载。</summary>
        private void CheckYield(DateTime now)
        {
            if (Later.Within(_lastYieldCheck, now, TimeSpan.FromSeconds(60))) return;
            _lastYieldCheck = now;
            string hit = _cfg.YieldingTo(AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetName().Name));
            if (hit != _yielding) Log.Write(hit != null ? $"自理：检测到别的自理 mod（{hit}），它挑活，这里只播报" : $"自理：{_yielding} 不在了，自己挑活");
            _yielding = hit;
        }

        public void Dispose() => StopAsking();
    }
}
