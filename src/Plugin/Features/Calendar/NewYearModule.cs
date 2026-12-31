#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using LolisChat.Core;
using LolisChat.Features.Bond;
using LolisChat.Features.Calendar;
using LolisChat.Kernel;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.Time;
using LolisChat.Kernel.Voice;
using LolisChat.Kernel.World;
// 旧插件里有个同名的 Presence 类，用别名区分
using UserPresence = LolisChat.Kernel.World.Presence;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 元旦跨年（规矩在 <see cref="NewYear"/>）：12-31 晚上她先不睡（夜间睡眠问 <see cref="StaysUp"/>），跟他说一声；小纸条上的祝福提前写好；
    /// 23:55 身边出倒数的小卡片；最后十秒她一声声数，零点喊新年快乐、放烟花，过几分钟塞给他那张小纸条。没接模型、没写成的，纸条用现成的。零点没说成的（他不在、她睡着了、他让她安静），
    /// 白天由 <see cref="SpecialDaysModule"/> 补一句。走到哪一步记在它那份 state\days.json 里。
    /// </summary>
    internal sealed class NewYearModule : ILolisModule
    {
        private const string Tag = "newyear";
        private const int Hearts = 24;
        private const double CardStaySeconds = 60, TryStaySeconds = 8, InviteAgainMinutes = 20, BlessAgainMinutes = 1, LateAgainMinutes = 5, TellMinutes = 5, TryNoteSeconds = 6;

        private LolisChatPlugin _host = null!;
        private KernelHost _k = null!;
        private SpecialDaysModule _days = null!;
        private NewYearCard? _card, _try;
        private int _writing, _lit;   // _lit：哪一年的烟花放过了
        private bool _inviting, _blessing, _holding, _telling, _noPaper;   // _noPaper：小纸条没存上，改成说出来
        private DateTime _inviteAgain, _writeAgain, _blessAgain, _tellAgain;

        public string Name => "跨年";

        // 回拨后委托心跳可能先到，不能等当晚的结束标记刷新。
        internal bool QuestsWait(DateTime at) => On && NewYear.QuestsWait(at);

        private bool On => _host.Settings.Days.Value.NewYear && !_host.ProactiveConfig.OnlyAsked;

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，跨年不启动");
            _days = host.Days ?? throw new InvalidOperationException("特殊日子没启动，跨年不启动");
            host.NewYear = this;
            host.State.AddFragment(() => On && NewYear.NightOf(_k.Clock.Now) != null ? NewYear.Fragment(Night(), _k.Clock.Now) : null);
            _k.Heartbeat.Every("跨年", TimeSpan.FromSeconds(1), _ => Tick(), TimeSpan.FromSeconds(8));
            _k.Console.Register("跨年", "跨年 [试]：跨年夜走到哪一步了；试 = 马上倒数十秒看样子（不花钱、不记）", args => args.Length > 0 && args[0] == "试" ? Try() : Describe());
        }

        private NewYearNight? Night()
        {
            NewYearNight? n = null;
            _days.Read(s => n = s.Night);
            return n;
        }

        /// <summary>那一刻她是不是为了跨年先不睡。开关关着：照平常的夜里。状态暂时读不到：零点半之前都先不睡，睡下了就叫不起来了。</summary>
        public bool StaysUp(DateTime at)
        {
            if (!On || NewYear.NightOf(at) is not int year) return false;
            bool up = at < NewYear.BlessUntil(year);
            _days.Read(s => up = NewYear.StayUp(s.Night, at));
            return up;
        }

        private void Tick()
        {
            try
            {
                var now = _k.Clock.Now;
                if (!On || NewYear.NightOf(now) is not int year) { StandDown(); return; }
                var w = _k.World.Current;
                bool here = Here(w), around = Around(w);
                NewYearNight? n = null;
                bool was = false;
                _days.Write(s =>
                {
                    var night = s.Night;
                    was = night is { Over: false } && night.Year == year;
                    bool changed = NewYear.Beat(ref night, now, around);
                    n = s.Night = night;
                    return changed;
                });
                if (n == null || n.Year != year) return;
                if (w.InCharge && NewYear.ShouldNote(n, now)) GiveNote(n, year);   // 他走开了也给：纸条在角上等着他
                if (n.Over)
                {
                    if (was) { Release(); Log.Write("跨年：他走开半小时了，今晚到这，她可以去睡了"); }
                    return;
                }
                if (!w.InCharge || !here) return;
                bool awake = w.Activity != PetActivity.Sleeping, calm = WhyNot() == null;
                if (_host.ModelReady)
                {
                    if (NewYear.ShouldInvite(n, now) && !_inviting && Later.Due(_inviteAgain, now, InviteAgainMinutes)) Invite(now);
                    if (NewYear.ShouldWrite(n, now) && Later.Due(_writeAgain, now, NewYear.WriteAgainMinutes(now)) && Interlocked.Exchange(ref _writing, 1) == 0) _ = Task.Run(() => WriteAsync(year));
                    if (NewYear.ShouldCall(n, now) && calm && awake) Call(now);
                }
                if (NewYear.ShouldCount(n, now) && calm && awake && _card?.Open != true) _host.MW.Dispatcher.BeginInvoke(new Action(() => Count(year)));
                if (NewYear.ShouldBless(n, now))
                {
                    if (now < NewYear.OnTimeUntil(year))
                    {
                        if (!_holding) { _holding = true; _k.Voice.Hold(NewYear.Midnight(year).AddMinutes(2), "等着零点那声"); }
                        if (NewYear.ShouldCry(n, now) && !_blessing) _host.MW.Dispatcher.BeginInvoke(new Action(() => StartCrying(NewYear.Midnight(year), year)));
                    }
                    else if (calm && awake && !_blessing && Later.Due(_blessAgain, now, BlessAgainMinutes)) BlessLate(year);
                }
            }
            catch (Exception ex) { Log.Write("跨年出错：" + ex.Message); }
        }

        /// <summary>他半路把开关关了，或者时钟拨到了别的日子：不再占着零点那个位置，倒数的小卡片也收起来。排着的别的话轮到时自己会作废。</summary>
        private void StandDown()
        {
            if (_holding)
            {
                Release();
                Log.Write("跨年：不等零点那声了（开关关了，或者改了时间）");
            }
            if (_card?.Open == true) _host.MW.Dispatcher.BeginInvoke(new Action(() => _card.Close()));
        }

        private void Release()
        {
            _holding = false;
            _k.Voice.Hold(null);
        }

        /// <summary>他还没走：平常十分钟没碰键鼠就当他走开了，今晚多半是在看晚会。全屏打着游戏也算，她接着陪。</summary>
        private static bool Around(WorldSnapshot w) => w.Presence != UserPresence.ScreenOff && w.IdleSeconds <= NewYear.WatchingMinutes * 60;

        /// <summary>他在，而且看得见她。</summary>
        private static bool Here(WorldSnapshot w) => Around(w) && !w.Fullscreen;

        /// <summary>这会儿为什么不该出声；没什么拦着是 null。</summary>
        private string? WhyNot()
        {
            var w = _k.World.Current;
            if (!On) return "开关关了";
            // 仲裁开始后还可能换聊天插件或让她睡下。界面线程能看见刚发生的变化，不等下一次快照。
            bool ui = _host.MW.Dispatcher.CheckAccess();
            if (!w.InCharge || ui && _host.Talking() is not (TalkMode.Ours or TalkMode.Original)) return "当前不由她接话";
            if (w.Activity == PetActivity.Sleeping || ui && _host.MW.Main.State == VPet_Simulator.Core.Main.WorkingState.Sleep) return "她在睡觉";
            return w.HushUntil != null ? "他让她安静" : w.Trip?.Watching == true ? "他在看旅行的故事" : !Here(w) ? "他看不见" : null;
        }

        private void Mark(Action<NewYearNight> set) => _days.Write(s =>
        {
            if (s.Night == null) return false;
            set(s.Night);
            return true;
        });

        // ---------------- 晚上那句、快到了那句 ----------------

        private void Invite(DateTime now)
        {
            _inviting = true;
            void Done(string? why)
            {
                _inviteAgain = _k.Clock.Now.AddMinutes(why == null ? 2 : InviteAgainMinutes);
                _inviting = false;
            }
            var until = now.Date.AddHours(23.5);
            _k.Voice.Offer(new Utterance(Name, ct => AskAsync(NewYear.InviteInstruction(now), NewYear.InviteStub, _ => Mark(n => n.Invited = true), ct))
            {
                Key = Tag + ":invite", Priority = VoicePriority.High, NeedsAwake = true, NeedsPresence = false, AllowInQuiet = true, Expires = until,
                StillValid = () => WhyNot() == null && _k.Clock.Now < until, Spoken = _ => Done(null), Dropped = Done,
            });
        }

        private void Call(DateTime now)
        {
            Mark(n => n.Called = true);   // 只叫一次，没叫成就算了：卡片已经摆着
            var until = now.AddMinutes(2);
            _k.Voice.Offer(new Utterance(Name, ct => AskAsync(NewYear.CallInstruction, NewYear.CallStub, _ => { }, ct))
            {
                Key = Tag + ":call", Priority = VoicePriority.High, NeedsAwake = true, NeedsPresence = false, AllowInQuiet = true, Yields = true, Expires = until,
                StillValid = () => WhyNot() == null && _k.Clock.Now < until,   // 想得太久、过了时候就不喊「还有五分钟」了
            });
        }

        /// <param name="whyNot">冒出来之前再看一眼还该不该说；不给就只看 <see cref="WhyNot"/>。</param>
        private async Task<SpokenLine?> AskAsync(string instruction, string stub, Action<string> shown, CancellationToken ct, Func<string?>? whyNot = null)
        {
            var r = await _k.Muse.AskAsync(new MuseRequest(Tag, instruction) { RecentChat = 2, MaxTokens = 300, Matter = Matter.Always }, ct).ConfigureAwait(false);
            if (!r.Ok || r.Silent || string.IsNullOrWhiteSpace(r.Text)) return null;
            string text = r.Text.Trim();
            return new SpokenLine(text) { Mood = r.Mood, Tag = Tag, HistoryStub = stub, HistoryState = r.StateLine, Receipt = new QuietReceipt(_host, Name, text, _ => (whyNot ?? WhyNot)(), () => shown(text)) };
        }

        // ---------------- 小纸条上的祝福 ----------------

        private async Task WriteAsync(int year)
        {
            try
            {
                if (!On || !_k.MayLead || !_host.ModelReady) return;
                int? days = _host.FirstDay?.Invoke() is DateTime first ? (NewYear.Midnight(year) - first.Date).Days + 1 : null;
                var r = await _k.Muse.AskAsync(new MuseRequest(Tag, NewYear.NoteInstruction(year, days)) { System = QuestPrompts.NoteTask, AllowMood = false, WithState = false, MaxTokens = 500, Matter = Matter.Always }).ConfigureAwait(false);
                string text = r.Ok && !r.Silent ? QuestPrompts.NoteText(r.Text) : "";
                bool ok = text.Length > 0;
                Mark(n =>
                {
                    if (ok) n.Line = text;
                    else if (r.Tried) n.Tries++;
                });
                var now = _k.Clock.Now;
                if (!ok) _writeAgain = now.AddMinutes(NewYear.WriteAgainMinutes(now));
                Log.Write("跨年：小纸条" + (ok ? "写好了" : "没写成（" + (r.Error ?? "没出声") + "）"));
            }
            catch (Exception ex) { Log.Write("跨年：小纸条没写成 " + ex.Message); _writeAgain = _k.Clock.Now.AddMinutes(3); }
            finally { Interlocked.Exchange(ref _writing, 0); }
        }

        /// <summary>把祝福的小纸条给他；没写成的用现成的。小纸条关着的就说出来：等他看得见、她醒着再说，说出口了才算给过，中午之前没说成的隔一会儿再来。</summary>
        private void GiveNote(NewYearNight n, int year)
        {
            string text = n.Line ?? NewYearLines.Pick(NewYearLines.Note);
            if (_noPaper || _host.Settings.Quests.Value is not { Enabled: true, Notes: true }) { TellNote(text, year); return; }
            Mark(x => x.Noted = true);
            if (_host.GiveNote?.Invoke(NewYear.NoteReason(year), n.Line ?? text + "\n——" + (_host.MW.Core.Save?.Name ?? "")) == true) Log.Write("跨年：给了他祝福的小纸条" + (n.Line == null ? "（现成的）" : ""));
            else
            {
                _noPaper = true;
                Mark(x => x.Noted = false);
                Log.Write("跨年：小纸条没给成，改成说出来");
            }
        }

        private void TellNote(string text, int year)
        {
            var now = _k.Clock.Now;
            if (_telling || WhyNot() != null || !Later.Due(_tellAgain, now, TellMinutes)) return;
            _telling = true;
            void Done(string? why)
            {
                _tellAgain = _k.Clock.Now.AddMinutes(TellMinutes);
                _telling = false;
            }
            string? Off() => WhyNot() ?? (Night() is { Noted: false } n && n.Year == year && NewYear.ShouldNote(n, _k.Clock.Now) ? null : "说过了，或者时间变了");
            _k.Voice.Offer(new Utterance(Name, _ => Task.FromResult<SpokenLine?>(new SpokenLine(text) { Mood = "害羞", Tag = Tag, HistoryStub = NewYear.BlessStub(year), Receipt = new QuietReceipt(_host, Name, text, _ => Off(), () => Mark(n => n.Noted = true)) }))
            {
                Key = Tag + ":note", Priority = VoicePriority.High, NeedsAwake = true, NeedsPresence = false, AllowInQuiet = true, Expires = now.AddMinutes(TellMinutes), StillValid = () => Off() == null, Spoken = _ => Done(null), Dropped = Done,
            });
        }

        // ---------------- 零点 ----------------

        /// <summary>过了零点几分钟才等到他：现写一句；没接模型、没写成的，说现成的。</summary>
        private void BlessLate(int year)
        {
            _blessing = true;
            void Done(string? why)
            {
                _blessAgain = _k.Clock.Now.AddMinutes(why == null ? BlessAgainMinutes : LateAgainMinutes);
                _blessing = false;
                if (why != null) Release();
            }
            var now = _k.Clock.Now;
            string? Off() => WhyNot() ?? (NewYear.CanDeliver(Night(), year, _k.Clock.Now, late: true) ? null : "时间变了");
            async Task<SpokenLine?> LateAsync(CancellationToken ct)
            {
                void Shown(string said) => Blessed(year, said, late: true);
                string stub = NewYear.LateStub(year), ready = NewYearLines.Pick(NewYearLines.Late);
                var line = _host.ModelReady ? await AskAsync(NewYear.LateInstruction(year, (int)(now - NewYear.Midnight(year)).TotalMinutes), stub, Shown, ct, Off).ConfigureAwait(false) : null;
                return line ?? (ct.IsCancellationRequested ? null : new SpokenLine(ready) { Mood = "撇头", Tag = Tag, HistoryStub = stub, Receipt = new QuietReceipt(_host, Name, ready, _ => Off(), () => Shown(ready)) });
            }
            _k.Voice.Offer(new Utterance(Name, LateAsync)
            {
                Key = Tag + ":bless", Priority = VoicePriority.High, Expires = NewYear.BlessUntil(year), NeedsAwake = true, NeedsPresence = false, AllowInQuiet = true,
                StillValid = () => Off() == null, Spoken = _ => Done(null), Dropped = Done,
            });
        }

        private void Blessed(int year, string text, bool late)
        {
            Release();
            _days.Said(SpecialDays.Table[0], NewYear.Midnight(year), text, s => { if (s.Night?.Year == year) (s.Night.Blessed, s.Night.Noted) = (true, late); });
            if (!late) return;   // 祝福在过一会儿的那张小纸条上
            _host.Celebrate?.Invoke(Hearts);
            if (_host.Settings.Quests.Value is { Enabled: true, Notes: true }) _host.Quests?.QueueNote(Num.Format($"你们一起跨进了 {year} 年：你那晚没睡，过了零点才等到他"));
        }

        // ---------------- 她喊的（界面线程） ----------------

        private DispatcherTimer? _crier, _tryNote, _after;
        private bool _disposed;   // 心跳停下以前排到界面线程的回调也得作废
        private DateTime _cryTo;
        private int? _cryYear;   // null = 试着看的
        private int _cried;      // 喊到几了
        private bool _faced, _leapt, _leaping;   // 转过来了；零点那个动作试过了、做起来了

        /// <summary>零点前十几秒开始看着钟，喊完就停。先试着看的，也走这里。</summary>
        private void StartCrying(DateTime to, int? year)
        {
            // 心跳那边看的是排队前的样子：轮到时零点那声可能已经喊了、只是还没画出来，再从头来就喊成两声
            if (_disposed || year != null && _blessing || _crier != null && (year == null || _cryYear == year)) return;
            _crier?.Stop();
            (_cryTo, _cryYear, _cried, _faced, _leapt, _leaping) = (to, year, 0, false, false, false);
            _host.Speech.ReadyCheer();
            _crier = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(50) };
            _crier.Tick += (_, _) =>
            {
                try { Cry(); }
                catch (Exception ex) { Log.Write("跨年：倒数没喊出来 " + ex.Message); StopCrying(); }
            };
            _crier.Start();
        }

        private void StopCrying()
        {
            _crier?.Stop();
            _crier = null;
        }

        private void Cry()
        {
            var now = _k.Clock.Now;
            double left = (_cryTo - now).TotalSeconds;
            var card = _cryYear == null ? _try : _card;
            if (_cryYear == null ? card?.Open != true || left < -5 : !On || Night() is not { } n || n.Year != _cryYear || !NewYear.ShouldCry(n, now)) { StopCrying(); return; }   // 收起了、关了、改了时间
            if (_k.World.Current.Activity == PetActivity.Sleeping || _cryYear != null && WhyNot() != null) return;   // 他看不见、让她安静：零点五分之前等着
            bool midway = _cried > 0;   // 已经数起来了
            // 动作比那一声早一点点起，蹦出去时正好零点。正回着他的话，等她说完
            if (!_leapt && left <= NewYear.CheerLead && (midway || !_host.Agent.Busy)) (_leapt, _leaping) = (true, _host.Speech.Cheer());
            if (left > 0)
            {
                // 数数跟着卡片：他把卡片收起了就只喊零点那声。正回着他的话，不插嘴
                if (card?.Showing != true || !midway && _host.Agent.Busy) return;
                if (!_faced && left <= NewYear.CryFrom + PetSpeech.TurnSeconds) { _faced = true; _host.Speech.FaceHim(); }
                int second = (int)Math.Ceiling(left);
                if (second == _cried || NewYear.Cry(second) is not { } cry) return;
                _cried = second;
                _host.Speech.Shout(cry.text, cry.loud);
                return;
            }
            if (!midway && left > -6 && _host.Agent.Busy) return;   // 正回着他的话：让她说完，最多等几秒
            StopCrying();
            if (!_leapt) _leaping = _host.Speech.Cheer();
            if (!midway && !_leaping) _host.Speech.FaceHim();
            if (_cryYear is int year)
            {
                _blessing = true;
                string? state = _host.State.Line(foreground: false, side: true);
                _host.Speech.Shout(NewYear.Cheer, 1, new Cheered(new QuietReceipt(_host, Name, NewYear.Cheer, _ => WhyNot() ?? (NewYear.CanDeliver(Night(), year, _k.Clock.Now, late: false) ? null : "时间变了"), () =>
                {
                    _host.Agent.AppendShown(NewYear.BlessStub(year), state, NewYear.CheerSaid, Tag, null);
                    Blessed(year, NewYear.CheerSaid, late: false);
                }), () => _blessing = false));
                After(() => Light(year));
                Log.Write(Num.Format($"跨年：零点喊了，{(midway ? "数着数过来的" : "没数数")}{(_leaping ? "，蹦起来喊的" : "")}"));
                return;
            }
            _host.Speech.Shout(NewYear.Cheer, 1, new QuietReceipt(_host, Name, NewYear.Cheer, _ => null, () => { }));
            After(Fireworks);
            ShowTryNote();
        }

        /// <summary>等那一声的气泡画出来、弹完再做（一秒还没画出来就不等了）：开烟花的窗口要卡住界面一两百毫秒，先开它，那一声就慢了。</summary>
        private void After(Action then)
        {
            int waited = 0, shown = 0;
            _after?.Stop();
            var wait = _after = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(50) };
            wait.Tick += (_, _) =>
            {
                if (_host.Speech.Cried == NewYear.Cheer) shown++;
                if (shown < 9 && ++waited < 20) return;
                wait.Stop();
                _after = null;
                try { then(); }
                catch (Exception ex) { Log.Write("跨年：烟花没放成 " + ex.Message); }
            };
            wait.Start();
        }

        /// <summary>零点那声有结果了没有：没画出来的，下一拍再喊。</summary>
        private sealed class Cheered : IShowReceipt
        {
            private readonly IShowReceipt _inner;
            private readonly Action _done;
            public Cheered(IShowReceipt inner, Action done) => (_inner, _done) = (inner, done);
            public bool Before(bool last)
            {
                if (_inner.Before(last)) return true;
                _done();
                return false;
            }
            public bool After(bool shown)
            {
                bool kept = _inner.After(shown);
                if (shown) _ = Task.Delay(3000).ContinueWith(_ => _done()); else _done();   // 记账在后台写，写完之前别又喊一声
                return kept;
            }
        }

        /// <summary>试着看的：隔几秒弹一张小纸条看样子。真到那天隔几分钟，写什么先不说。</summary>
        private void ShowTryNote()
        {
            _tryNote?.Stop();
            var wait = _tryNote = new DispatcherTimer { Interval = TimeSpan.FromSeconds(TryNoteSeconds) };
            wait.Tick += (_, _) =>
            {
                wait.Stop();
                _tryNote = null;
                CornerCards.Show(new CornerCard { Key = "note:try", Head = "她给你写了张小纸条", Look = CardLook.Note, Body = () => PaperCard.Letter(Num.Format($"（预览）新年零点过后 {NewYear.NoteAfterMinutes} 分钟会发给你，\n这里显示她写的新年祝福。")) });
            };
            wait.Start();
        }

        // ---------------- 倒数的小卡片（界面线程） ----------------

        private void Count(int year)
        {
            if (_disposed || _card?.Open == true || SideCard.AnyOpen || _host.Play?.Playing == true) return;
            // 从心跳排到界面期间，他可能收起了卡片、改了设置或拨了钟。
            if (WhyNot() != null || Night() is not { } night || night.Year != year || !NewYear.ShouldCount(night, _k.Clock.Now)) return;
            _card ??= new NewYearCard(_host) { Quit = () => { _card!.Close(); Mark(n => n.CardClosed = true); }, Replaced = () => _card!.Close() };
            _card.Count(NewYear.Midnight(year), year, CardStaySeconds);
            Log.Write("跨年：倒数的小卡片出来了");
        }

        /// <summary>零点的烟花：一年一回，过了零点那几分钟（电脑睡了一夜才醒）就不放了。</summary>
        private void Light(int year)
        {
            if (NewYear.OnTime(year, _k.Clock.Now) && WhyNot() == null && Interlocked.Exchange(ref _lit, year) != year) Fireworks();
        }

        /// <summary>她睡着时不放；全屏、她藏起来、关了特效时由 <see cref="ShowModule"/> 拦着。</summary>
        private void Fireworks() { if (_k.World.Current.Activity != PetActivity.Sleeping) _host.Fireworks?.Invoke(); }

        /// <summary>先看看倒数的样子：她数十秒，喊新年快乐、放烟花，再弹一张小纸条看样子。不花钱、不记。</summary>
        public string Try() => _host.MW.Dispatcher.Invoke(() =>
        {
            if (_k.World.Current.Activity == PetActivity.Sleeping) return "她睡着呢，喊不出来：先发「/调试 叫醒」，再试一次。真到那晚她不睡";
            if (SideCard.AnyOpen) return "她身边已经有一张小卡片开着，收起它再试";
            var to = _k.Clock.Now.AddSeconds(NewYear.CryFrom + 2);
            _try ??= new NewYearCard(_host) { Quit = () => _try!.Close(), Replaced = () => _try!.Close() };
            _try.Count(to, to.Year + 1, TryStaySeconds);
            StopCrying();
            StartCrying(to, null);
            return "倒数十秒，看她旁边";
        });

        private string Describe()
        {
            if (!On) return "跨年夜陪你：关着";
            var now = _k.Clock.Now;
            if (NewYear.NightOf(now) is not int year) return Num.Format($"还没到：12 月 31 日 {NewYear.FromHour} 点起");
            var n = Night();
            if (n?.Year != year) return "今晚没赶上，照平常的夜里";
            return Num.Format($"跨进 {year} 年：") + (n.Over ? "结束了，她可以去睡" : StaysUp(now) ? "她先不睡" : "照平常的夜里")
                + $"；说今晚不睡：{(n.Invited ? "说了" : "还没")}；零点那声：{(n.Blessed ? "喊了" : "还没到")}；小纸条：{(n.Noted ? "给了" : n.Line != null ? "写好了" : "还没写好，到时候还没有就用现成的")}；倒数卡片：{(n.CardClosed ? "他收起了" : "还在")}";
        }

        public void Dispose()
        {
            try
            {
                _host?.MW.Dispatcher.Invoke(() =>
                {
                    _disposed = true;
                    StopCrying();
                    _after?.Stop();
                    _tryNote?.Stop();
                    _card?.Dispose();
                    _try?.Dispose();
                });
            }
            catch (Exception ex) { Log.Write("跨年：收尾没做完 " + ex.Message); }
        }
    }
}
