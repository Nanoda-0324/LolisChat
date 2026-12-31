using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Threading;
using LolisChat.Core;
using LolisChat.Features.Companion;
using LolisChat.Kernel.World;
using VPet_Simulator.Core;
using PetActivity = LolisChat.Kernel.World.PetActivity;
using LolisChat.Kernel.Time;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 身体语言：情绪落到身体上（规矩在 <see cref="BodyLanguage"/>，设置是「body」节）。
    ///   · 闲着时：她闲着、他在电脑前、没在聊天，隔一阵（默认 6 分钟上下）按心气做个动作；心气平常时看场合，或者做 VPet 自己的闲时动作
    ///   · 干活时：工作、学习隔一阵（默认 20 分钟上下）歇一下，伸个懒腰、打个哈欠；播完 VPet 自己会接着播干活的动画，计时不断
    ///   · VPet 自己要做闲时动作时：先看我们有没有合适的（<see cref="IdleSwap"/>），一样的挑法
    ///   · 摸她：当场挑一个做，不总是 VPet 那一段（<see cref="TouchSwap"/>）
    ///   · 送她礼物：VPet 那段先放到她把东西收起来，再接我们的；喂她：从头到尾看她吃，规矩里加了动作的才在吃完以后做一个
    /// 动作怎么播、防重复、能不能打断都在 <see cref="PetSpeech.TryAct"/>。每秒看一次（心跳）。
    /// </summary>
    internal sealed class BodyLanguageModule : ILolisModule
    {
        private LolisChatPlugin _host;
        private KernelHost _k;
        private readonly Random _rand = Random.Shared;   // 心跳、VPet 的后台线程、界面线程都来摇
        private DateTime _nextIdle;
        private bool _working;
        private DateTime _lastIdleCheck = DateTime.MinValue;
        private readonly ActTurns _turns = new ActTurns();
        private readonly object _sync = new object();
        private sealed record Reaction(ActOccasion Rule, string Tag, DateTime From, DateTime Until);
        private Reaction _pending;
        private IdleSwap _idle;
        private TouchSwap _touch;

        public string Name => "身体语言";

        private BodyConfig Cfg => _host.Settings.Body.Value;

        /// <summary>哪时候做哪几样：默认的，加上他改过的。</summary>
        private ActRules Rules => new ActRules(Cfg.Rules);

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，身体语言不启动");
            _nextIdle = BodyLanguage.NextIdle(_k.Clock.Now, Cfg.IdleMinutes, _rand.NextDouble);
            host.Pet.TookItemFrom += OnTookItem;
            host.MW.Dispatcher.Invoke(() => { _idle = new IdleSwap(host.MW.Main, Instead); host.Touch = _touch = new TouchSwap(host, at => Cfg.Reactions ? Turn(at) : null, () => Cfg.Reactions && Rules.On(BodyLanguage.Touched(Poke.Asleep, MoraleBand.Usual, null))); });
            VPetPatches.Apply(VPetPatches.FoodAgain);
            _k.Heartbeat.Every("身体语言", TimeSpan.FromSeconds(1), _ => Tick(), TimeSpan.FromSeconds(5));
            _k.Console.Register("身体语言", "身体语言 [现在]：下一次小动作大概几点、会挑哪个；加「现在」马上做一个", args =>
            {
                var m = _host.Morale;
                if (m == null) return "心气没启动，不做动作";
                string pick = Choose(m.Value, _k.World.Current);
                string next = $"下一次小动作 {_nextIdle:HH:mm}（{(_working ? "干活时歇一下" : "闲着时")}）；这会儿会挑：{pick}";
                return args.Length > 0 && args[0] == "现在" ? next + (Do(pick) ? "，做了" : "，这会儿做不了（她在做别的，或刚做过）") : next;
            });
            var c = Cfg;
            Log.Write($"身体语言就绪：自己做小动作={c.IdleActions}（闲着约 {c.IdleMinutes:0} 分钟一次，干活约 {c.WorkBreakMinutes:0} 分钟歇一下），碰她时做我们的={c.Reactions}");
        }

        /// <summary>碰了她，这回轮到哪个动作；关着、都做不出来是 null。UI 线程。</summary>
        private string Turn(Poke at)
        {
            var morale = _host.ProactiveConfig.Morale;
            var o = BodyLanguage.Touched(at, morale.Enabled ? _host.Morale?.Value ?? MoraleBand.Usual : MoraleBand.Usual, morale.LowStyle);
            return _turns.Next(o, Rules, _host.Speech.CanStart, _rand.NextDouble);
        }

        private void OnTookItem(FoodInfo f)
        {
            // 只认他给的（VPet 报的来源）；VPet 自己买的不算
            if (!_host.FedByHim(f)) return;
            lock (_sync) _pending = null;
            if (!Cfg.Reactions) return;
            var kind = f.Type == "Gift" ? Poke.Gift : Poke.Feed;
            string tag = _host.MW.Dispatcher.Invoke(() => Turn(kind));
            if (tag is null or BodyLanguage.Native) return;
            var now = _k.Clock.Now;
            var p = new Reaction(BodyLanguage.Touched(kind, MoraleBand.Usual, null), tag, now.AddSeconds(0.8), now.AddSeconds(15));
            lock (_sync) _pending = p;
            if (kind == Poke.Gift) _host.MW.Dispatcher.BeginInvoke(() => Unwrapped(p));
        }

        /// <summary>
        /// 礼物递到她手里了：等 VPet 那段动画放到东西收起来，换成我们的。没等到那段动画、没换成，就等她站好了再做（<see cref="Tick"/>）。UI 线程。
        /// </summary>
        private void Unwrapped(Reaction p)
        {
            var main = _host.MW.Main;
            FoodAnimation show = null;
            long until = Environment.TickCount64 + 4000;   // 商店里点完「购买」，动画一会儿就来
            var look = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
            look.Tick += (_, _) =>
            {
                var now = FoodShow.Now(main);
                if (show == null && now?.GraphInfo.Name == "gift") { show = now; until = Environment.TickCount64 + FoodShow.Seen(now); return; }
                if (show != null && now != show) { look.Stop(); return; }   // 被拎起来了，或者又喂了她
                if (Environment.TickCount64 < until) return;
                look.Stop();
                if (show == null || !Wanted(p)) return;
                FoodShow.Finish(show);
                Respond(p);
            };
            look.Start();
        }

        private bool Wanted(Reaction p)
        {
            lock (_sync) if (!ReferenceEquals(_pending, p)) return false;
            return _k.Clock.Now <= p.Until && Cfg.Reactions && Rules.Acts(p.Rule.Group, p.Rule.Name).Contains(p.Tag);
        }

        private void Respond(Reaction p)
        {
            if (!Wanted(p)) { Settled(p); return; }
            if (!AtRest() || _host.Speech.Answer(p.Tag) == null) return;
            Settled(p);
            Log.Write($"身体语言：{p.Rule.Name}，做了「{p.Tag}」");
        }

        private void Tick()
        {
            try
            {
                var now = _k.Clock.Now;
                Reaction p;
                lock (_sync) p = _pending;
                if (p != null && now >= p.From) _host.MW.Dispatcher.Invoke(() => Respond(p));
                if ((now - _lastIdleCheck).TotalSeconds >= 30) { _lastIdleCheck = now; IdleCheck(now); }
            }
            catch (Exception ex) { Log.Write("身体语言出错：" + ex.Message); }
        }

        /// <summary>这个反应办完了（做了、过期了）。等她吃完的工夫里他又送了礼，新记的那个留着。</summary>
        private void Settled(Reaction p) { lock (_sync) if (ReferenceEquals(_pending, p)) _pending = null; }

        /// <summary>VPet 自己那段做完了：回到默认站姿，或者接着干活了。</summary>
        private bool AtRest()
        {
            var main = _host.MW.Main;
            return main.State == Main.WorkingState.Nomal && main.DisplayType?.Type == GraphInfo.GraphType.Default
                || main.State == Main.WorkingState.Work && main.DisplayType?.Type == GraphInfo.GraphType.Work;
        }

        private void IdleCheck(DateTime now)
        {
            var c = Cfg;
            var m = _host.Morale;
            var w = _k.World.Current;
            bool working = Working(w);
            double every = working ? c.WorkBreakMinutes : c.IdleMinutes;
            // 开工、收工：从这会儿重新算，别刚坐下就歇
            if (working != _working) { _working = working; _nextIdle = BodyLanguage.NextIdle(now, every, _rand.NextDouble); }
            if (now < _nextIdle) return;
            if (!c.IdleActions || every <= 0 || m == null || !_host.ProactiveConfig.Morale.Enabled) { _nextIdle = BodyLanguage.NextIdle(now, every, _rand.NextDouble); return; }
            // 他在电脑前看得见、她闲着或在干活、没在聊天、刚做过动作的别再来
            if (!w.CanSee || !(working || w.Activity == PetActivity.Idle) || w.Speaking || _host.CountingDown(now) || Later.Within(_host.Speech.LastActionAt, now, TimeSpan.FromMinutes(3))) { _nextIdle = now.AddMinutes(1); return; }
            string tag = Choose(m.Value, w);
            if (Do(tag)) Did(tag, now, working, working ? "干活歇一下" : "闲着");
            else _nextIdle = now.AddMinutes(1);   // 这会儿做不了（在做 VPet 自己的动作）：一分钟后再看
        }

        private void Did(string tag, DateTime now, bool working, string when)
        {
            var c = Cfg;
            _nextIdle = BodyLanguage.NextIdle(now, working ? c.WorkBreakMinutes : c.IdleMinutes, _rand.NextDouble);
            lock (_did) _did[tag] = now;
            Log.Write($"身体语言：{when}，心气 {_host.Morale.Value:0}（{_host.Morale.Level}），做了个「{tag}」");
        }

        /// <summary>VPet 自己要做个闲时动作了：挑得出我们的就做我们的。返回做了没有。VPet 的后台线程上来。</summary>
        private bool Instead()
        {
            var w = _k.World.Current;
            bool working = Working(w);
            if (_host.CountingDown(_k.Clock.Now)) return true;   // 倒数着：VPet 自己的也不做
            if (!Cfg.IdleActions || working && Cfg.WorkBreakMinutes <= 0 || _host.Morale == null || !_host.ProactiveConfig.Morale.Enabled) return false;
            // 他看不见：留着等他在时再做。她正说着话、玩着小游戏、刚做过动作：照 VPet 的来
            if (!w.CanSee || w.Speaking || _host.Play?.Playing == true || Later.Within(_host.Speech.LastActionAt, _k.Clock.Now, TimeSpan.FromMinutes(3))) return false;
            return _host.MW.Dispatcher.Invoke(() =>
            {
                string tag = Choose(_host.Morale.Value, w);
                if (tag == BodyLanguage.Native || !_host.Speech.TryAct(tag, duringWork: true)) return false;
                Did(tag, _k.Clock.Now, working, "VPet 要做闲时动作，换成我们的");
                return true;
            });
        }

        /// <summary>在工作或学习（玩耍不算：玩着就不用歇了）。</summary>
        private static bool Working(WorldSnapshot w) => w.Activity is PetActivity.Working or PetActivity.Studying;

        /// <summary>自己起意做过的各是什么时候：隔一阵才再来，见 <see cref="BodyLanguage.Fresh"/>。</summary>
        private readonly Dictionary<string, DateTime> _did = new Dictionary<string, DateTime>();

        private string Choose(double morale, WorldSnapshot w)
        {
            var now = _k.Clock.Now;
            var rules = Rules;
            double? Since(string tag) { lock (_did) return _did.TryGetValue(tag, out var at) ? (now - at).TotalMinutes : null; }
            return BodyLanguage.Fresh(fits => Working(w)
                ? BodyLanguage.WorkBreak(now.Hour, _rand.NextDouble, fits, rules)
                : BodyLanguage.IdleAction(morale, _host.ProactiveConfig.Morale.LowStyle, _host.IdleHour(now), w.Food, w.Drink, _rand.NextDouble, fits, _host.Settings.Needs.Value.AskBelow, w.Scene, rules),
                _host.Speech.CanAct, Since);
        }

        private bool Do(string tag) => _host.MW.Dispatcher.Invoke(() =>
            tag == BodyLanguage.Native ? _host.Speech.TryNative(_rand.NextDouble(), _idle.Native) : _host.Speech.TryAct(tag, duringWork: true));

        public void Dispose()
        {
            if (_host?.Pet == null) return;
            _host.Pet.TookItemFrom -= OnTookItem;
            lock (_sync) _pending = null;
            VPetPatches.Remove(VPetPatches.FoodAgain);
            _host.Touch = null;
            try { _host.MW.Dispatcher.Invoke(() => { _idle?.Dispose(); _touch?.Dispose(); }); } catch { }
        }
    }
}
